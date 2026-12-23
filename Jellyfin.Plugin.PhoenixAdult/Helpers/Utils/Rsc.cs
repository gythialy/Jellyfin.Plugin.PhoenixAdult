using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using JsonIgnoreAttribute = Newtonsoft.Json.JsonIgnoreAttribute;
using JsonPropertyAttribute = Newtonsoft.Json.JsonPropertyAttribute;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Reads Next.js Flight data without evaluating page scripts.
    /// </summary>
    internal static class Rsc
    {
        internal const int MaxPageBytes = 8 * 1024 * 1024;
        internal const int MaxPayloadBytes = 4 * 1024 * 1024;
        internal const int MaxJsonDepth = 64;

        private const int MaxJsonRows = 100000;
        private const int MaxJsonNodes = 200000;
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
        private static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
        {
            Culture = CultureInfo.InvariantCulture,
            DateParseHandling = DateParseHandling.None,
            MaxDepth = MaxJsonDepth,
        };

        private static readonly Regex PushRegex = new Regex(
            @"(?<![\w$])(?:self\s*\.\s*__next_f|\(\s*self\s*\.\s*__next_f\s*=\s*self\s*\.\s*__next_f\s*\|\|\s*\[\s*\]\s*\))\s*\.\s*push\s*\(",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly ConcurrentDictionary<Type, List<TargetMember>> MemberCache =
            new ConcurrentDictionary<Type, List<TargetMember>>();

        public static string Extract(string page)
            => Extract(page, DefaultTimeout);

        internal static string Extract(string page, TimeSpan timeout)
        {
            var context = new ParserContext(timeout);
            try
            {
                return ExtractCore(page, context);
            }
            catch (RscException)
            {
                throw;
            }
            catch (Exception exception) when (IsParsingException(exception))
            {
                throw new RscFormatException("The RSC page could not be parsed.", exception);
            }
        }

        private static string ExtractCore(string page, ParserContext context)
        {
            context.CheckTimeout();
            if (page == null)
            {
                throw new RscFormatException("The RSC page cannot be null.");
            }

            if (Encoding.UTF8.GetByteCount(page) > MaxPageBytes)
            {
                throw new RscLimitException($"The RSC page exceeds the {MaxPageBytes}-byte limit.");
            }

            var document = new HtmlDocument();
            document.LoadHtml(page);
            using var payload = new MemoryStream();
            var text = new StringBuilder();
            var scripts = document.DocumentNode.SelectNodes("//script[not(@src)]") ?? Enumerable.Empty<HtmlNode>();
            foreach (var script in scripts)
            {
                context.CheckTimeout();
                var source = script.InnerText;
                if (!PushRegex.IsMatch(source))
                {
                    continue;
                }

                var searchStart = 0;
                while (searchStart < source.Length)
                {
                    context.CheckTimeout();
                    var match = PushRegex.Match(source, searchStart);
                    if (!match.Success)
                    {
                        break;
                    }

                    var parser = new PushLiteralParser(source, match.Index + match.Length, context);
                    var literal = parser.Parse();
                    AppendChunk(literal, text, payload, context);
                    searchStart = parser.Position;
                }
            }

            FlushTextChunks(text, payload, context);
            context.CheckTimeout();
            return Encoding.UTF8.GetString(payload.GetBuffer(), 0, (int)payload.Length);
        }

        public static void FindObject<T>(string payload, ref T target, params string[] requireKeys)
            => FindObject(payload, ref target, DefaultTimeout, requireKeys);

        internal static void FindObject<T>(string payload, ref T target, TimeSpan timeout, params string[] requireKeys)
        {
            var context = new ParserContext(timeout);
            try
            {
                FindObjectCore(payload, ref target, context, requireKeys);
            }
            catch (RscException)
            {
                throw;
            }
            catch (Exception exception) when (IsParsingException(exception))
            {
                throw new RscFormatException("The RSC payload could not be parsed.", exception);
            }
        }

        private static void FindObjectCore<T>(string payload, ref T target, ParserContext context, string[] requireKeys)
        {
            context.CheckTimeout();
            if (target is null)
            {
                throw new RscFormatException("The RSC target cannot be null.");
            }

            if (payload == null)
            {
                throw new RscFormatException("The RSC payload cannot be null.");
            }

            var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            var isMap = !targetType.IsValueType && typeof(IDictionary).IsAssignableFrom(targetType);
            var members = MemberCache.GetOrAdd(targetType, GetTargetMembers);
            var fields = new HashSet<string>(members.Select(member => member.Name), StringComparer.OrdinalIgnoreCase);
            var keys = requireKeys ?? Array.Empty<string>();
            if (fields.Count == 0 && keys.Length == 0)
            {
                throw new RscFormatException($"No fields or required keys are available for {typeof(T)}.");
            }

            var payloadByteCount = Encoding.UTF8.GetByteCount(payload);
            if (payloadByteCount > MaxPayloadBytes)
            {
                throw new RscLimitException($"The RSC payload exceeds the {MaxPayloadBytes}-byte limit.");
            }

            var payloadBytes = Encoding.UTF8.GetBytes(payload);

            var bestScore = Math.Min(fields.Count, 1);
            var candidates = new List<JObject>();
            foreach (var row in JsonRows(payloadBytes, context))
            {
                WalkObjects(row, 0, context, candidate =>
                {
                    if (keys.Any(key => candidate.Property(key) == null))
                    {
                        return;
                    }

                    var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var property in candidate.Properties())
                    {
                        if (fields.Contains(property.Name))
                        {
                            matched.Add(property.Name);
                        }
                    }

                    var score = matched.Count;
                    if (score > bestScore)
                    {
                        candidates.Clear();
                        bestScore = score;
                        candidates.Add(candidate);
                    }
                    else if (score == bestScore)
                    {
                        candidates.Add(candidate);
                    }
                });
            }

            if (candidates.Count == 0)
            {
                throw new RscNotFoundException($"No RSC object matches {typeof(T)}.");
            }

            var hasMatch = false;
            JToken match = null;
            JToken firstValue = null;
            Exception decodeError = null;
            foreach (var candidate in candidates)
            {
                context.CheckTimeout();
                JToken decoded;
                T candidateValue;
                try
                {
                    decoded = DecodeSpecialValues(candidate, context);
                    candidateValue = JsonConvert.DeserializeObject<T>(decoded.ToString(Formatting.None), SerializerSettings);
                }
                catch (Exception exception) when (
                    exception is JsonException or ArgumentException or InvalidOperationException
                        or TargetInvocationException or OverflowException or FormatException)
                {
                    decodeError ??= exception;
                    continue;
                }

                if (candidateValue is null)
                {
                    decodeError ??= new JsonSerializationException("The RSC candidate decoded to null.");
                    continue;
                }

                var comparable = JToken.Parse(JsonConvert.SerializeObject(candidateValue, SerializerSettings));
                if (!hasMatch)
                {
                    hasMatch = true;
                    match = decoded;
                    firstValue = comparable;
                }
                else if (!JToken.DeepEquals(firstValue, comparable))
                {
                    throw new RscAmbiguousException($"Multiple RSC objects match {typeof(T)} with different values.");
                }
            }

            if (!hasMatch)
            {
                throw new RscFormatException("No RSC candidate could be decoded into the target type.", decodeError);
            }

            T originalCopy;
            T merged;
            try
            {
                originalCopy = CreateMergeCopy(target, new JObject(), members, isMap);
                merged = CreateMergeCopy(target, match, members, isMap);
                JsonConvert.PopulateObject(match.ToString(Formatting.None), merged, SerializerSettings);
            }
            catch (Exception exception) when (
                exception is JsonException or ArgumentException or InvalidOperationException
                    or TargetInvocationException or MissingMethodException)
            {
                throw new RscFormatException("The RSC object could not be merged into the target type.", exception);
            }

            try
            {
                Commit(ref target, merged, members, isMap);
            }
            catch (Exception exception)
            {
                try
                {
                    Commit(ref target, originalCopy, members, isMap);
                }
                catch (Exception restoreException)
                {
                    throw new RscFormatException("The RSC merge failed and the target could not be fully restored.", exception)
                    {
                        Data = { ["RestoreError"] = restoreException.Message },
                    };
                }

                throw new RscFormatException("The RSC object could not be merged into the target type.", exception);
            }
        }

        private static void AppendChunk(string literal, StringBuilder text, MemoryStream payload, ParserContext context)
        {
            context.CheckTimeout();
            var chunk = JArray.Parse(literal);
            if (chunk.Count != 2 || chunk[0].Type != JTokenType.Integer || chunk[1].Type != JTokenType.String)
            {
                FlushTextChunks(text, payload, context);
                return;
            }

            var type = chunk[0].Value<int>();
            var data = chunk[1].Value<string>();
            if (data == null)
            {
                throw new RscFormatException("An RSC text chunk cannot be null.");
            }

            if (type == 1)
            {
                text.Append(DecodeTextChunk(literal));
                return;
            }

            FlushTextChunks(text, payload, context);
            byte[] bytes;
            if (type == 3)
            {
                if (data.Length / 4 * 3 > MaxPayloadBytes)
                {
                    throw new RscLimitException($"The RSC payload exceeds the {MaxPayloadBytes}-byte limit.");
                }

                try
                {
                    bytes = Convert.FromBase64String(data);
                }
                catch (Exception exception) when (exception is FormatException or ArgumentException)
                {
                    throw new RscFormatException("An RSC binary chunk contains invalid base64 text.", exception);
                }
            }
            else
            {
                return;
            }

            if (payload.Length + bytes.Length > MaxPayloadBytes)
            {
                throw new RscLimitException($"The RSC payload exceeds the {MaxPayloadBytes}-byte limit.");
            }

            context.CheckTimeout();
            payload.Write(bytes, 0, bytes.Length);
        }

        private static string DecodeTextChunk(string literal)
        {
            // Json.NET replaces an unpaired surrogate while materializing each JToken. Decode the
            // validated string literal without validating surrogate pairs so adjacent text chunks
            // can be joined in UTF-16 before they are encoded.
            var position = 0;
            SkipWhitespace(literal, ref position);
            if (position >= literal.Length || literal[position++] != '[')
            {
                throw new RscFormatException("An RSC text chunk is not a JSON array.");
            }

            while (position < literal.Length && literal[position] != ',')
            {
                position++;
            }

            if (position >= literal.Length)
            {
                throw new RscFormatException("An RSC text chunk is missing its string value.");
            }

            position++;
            SkipWhitespace(literal, ref position);
            if (position >= literal.Length || literal[position++] != '"')
            {
                throw new RscFormatException("An RSC text chunk is missing its string value.");
            }

            var text = new StringBuilder();
            while (position < literal.Length)
            {
                var value = literal[position++];
                if (value == '"')
                {
                    SkipWhitespace(literal, ref position);
                    if (position >= literal.Length || literal[position] != ']')
                    {
                        throw new RscFormatException("An RSC text chunk has an invalid JSON container.");
                    }

                    return text.ToString();
                }

                if (value != '\\')
                {
                    text.Append(value);
                    continue;
                }

                if (position >= literal.Length)
                {
                    throw new RscFormatException("An RSC text chunk ends with an incomplete escape.");
                }

                var escape = literal[position++];
                switch (escape)
                {
                    case '"':
                    case '\\':
                    case '/':
                        text.Append(escape);
                        break;
                    case 'b':
                        text.Append('\b');
                        break;
                    case 'f':
                        text.Append('\f');
                        break;
                    case 'n':
                        text.Append('\n');
                        break;
                    case 'r':
                        text.Append('\r');
                        break;
                    case 't':
                        text.Append('\t');
                        break;
                    case 'u':
                        ushort code = 0;
                        for (var i = 0; i < 4; i++)
                        {
                            if (position >= literal.Length)
                            {
                                throw new RscFormatException("An RSC text chunk contains an invalid Unicode escape.");
                            }

                            var digit = HexValue((byte)literal[position++]);
                            if (digit < 0)
                            {
                                throw new RscFormatException("An RSC text chunk contains an invalid Unicode escape.");
                            }

                            code = (ushort)((code * 16) + digit);
                        }

                        text.Append((char)code);
                        break;
                    default:
                        throw new RscFormatException("An RSC text chunk contains an invalid escape.");
                }
            }

            throw new RscFormatException("An RSC text chunk contains an unterminated string.");
        }

        private static void SkipWhitespace(string value, ref int position)
        {
            while (position < value.Length && char.IsWhiteSpace(value[position]))
            {
                position++;
            }
        }

        private static void FlushTextChunks(StringBuilder text, MemoryStream payload, ParserContext context)
        {
            context.CheckTimeout();
            if (text.Length == 0)
            {
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(text.ToString());
            if (payload.Length + bytes.Length > MaxPayloadBytes)
            {
                throw new RscLimitException($"The RSC payload exceeds the {MaxPayloadBytes}-byte limit.");
            }

            context.CheckTimeout();
            payload.Write(bytes, 0, bytes.Length);
            text.Clear();
        }

        private static bool IsParsingException(Exception exception)
            => exception is JsonException or ArgumentException or InvalidCastException or InvalidOperationException
                or NotSupportedException or TargetInvocationException or MissingMethodException or OverflowException
                or FormatException or EncoderFallbackException or IOException;

        private static IEnumerable<JToken> JsonRows(byte[] payload, ParserContext context)
        {
            var position = 0;
            var rowCount = 0;
            while (position < payload.Length)
            {
                context.CheckTimeout();
                if (++rowCount > MaxJsonRows)
                {
                    throw new RscLimitException($"The RSC payload exceeds the {MaxJsonRows}-row limit.");
                }

                var headerEnd = position;
                if (!TryReadHex(payload, ref headerEnd) || headerEnd >= payload.Length || payload[headerEnd] != ':')
                {
                    position = NextLine(payload, position);
                    continue;
                }

                headerEnd++;
                var dataStart = headerEnd;
                var hasLength = false;
                if (headerEnd < payload.Length && IsLengthPrefixType(payload[headerEnd]))
                {
                    headerEnd++;
                    if (TryReadHex(payload, ref headerEnd)
                        && headerEnd < payload.Length
                        && payload[headerEnd] == ',')
                    {
                        hasLength = true;
                    }
                }

                if (hasLength)
                {
                    var lengthStart = dataStart + 1;
                    ulong length;
                    if (!TryParseHex(payload, lengthStart, headerEnd - lengthStart, out length)
                        || length > (ulong)(payload.Length - headerEnd - 1))
                    {
                        yield break;
                    }

                    position = headerEnd + 1 + (int)length;
                    continue;
                }

                var dataEnd = Array.IndexOf(payload, (byte)'\n', dataStart);
                if (dataEnd < 0)
                {
                    dataEnd = payload.Length;
                }

                if (dataStart < dataEnd && (payload[dataStart] == '[' || payload[dataStart] == '{'))
                {
                    var row = ParseRow(payload, dataStart, dataEnd - dataStart, context);
                    if (row != null)
                    {
                        yield return row;
                    }
                }

                position = dataEnd < payload.Length ? dataEnd + 1 : payload.Length;
            }
        }

        private static JToken ParseRow(byte[] payload, int start, int length, ParserContext context)
        {
            context.CheckTimeout();
            var json = Encoding.UTF8.GetString(payload, start, length);
            using var textReader = new StringReader(json);
            using var reader = new JsonTextReader(textReader)
            {
                DateParseHandling = DateParseHandling.None,
                MaxDepth = MaxJsonDepth,
            };

            try
            {
                var row = JToken.ReadFrom(reader);
                return reader.Read() ? null : row;
            }
            catch (JsonReaderException exception)
            {
                if (exception.Message.Contains("MaxDepth", StringComparison.OrdinalIgnoreCase))
                {
                    throw new RscLimitException($"The RSC JSON exceeds the maximum depth of {MaxJsonDepth}.", exception);
                }

                return null;
            }
        }

        private static bool TryReadHex(byte[] payload, ref int position)
        {
            var start = position;
            while (position < payload.Length && IsHex(payload[position]))
            {
                position++;
            }

            return position > start;
        }

        private static bool TryParseHex(byte[] payload, int start, int length, out ulong value)
        {
            value = 0;
            if (length == 0)
            {
                return false;
            }

            for (var i = 0; i < length; i++)
            {
                var digit = HexValue(payload[start + i]);
                if (digit < 0 || value > (ulong.MaxValue - (ulong)digit) / 16)
                {
                    return false;
                }

                value = value * 16 + (ulong)digit;
            }

            return true;
        }

        private static bool IsHex(byte value)
            => value is >= (byte)'0' and <= (byte)'9'
                or >= (byte)'a' and <= (byte)'f'
                or >= (byte)'A' and <= (byte)'F';

        private static int HexValue(byte value)
            => value switch
            {
                >= (byte)'0' and <= (byte)'9' => value - '0',
                >= (byte)'a' and <= (byte)'f' => value - 'a' + 10,
                >= (byte)'A' and <= (byte)'F' => value - 'A' + 10,
                _ => -1,
            };

        private static bool IsLengthPrefixType(byte value)
            => value is (byte)'T' or (byte)'A' or (byte)'O' or (byte)'o' or (byte)'U'
                or (byte)'S' or (byte)'s' or (byte)'L' or (byte)'l' or (byte)'G' or (byte)'g'
                or (byte)'M' or (byte)'m' or (byte)'V' or (byte)'b';

        private static int NextLine(byte[] payload, int position)
        {
            var newline = Array.IndexOf(payload, (byte)'\n', position);
            return newline < 0 ? payload.Length : newline + 1;
        }

        private static JToken DecodeSpecialValues(JToken token, ParserContext context)
        {
            context.CheckTimeout();
            return token switch
            {
                JObject obj => new JObject(obj.Properties().Select(property =>
                    new JProperty(property.Name, DecodeSpecialValues(property.Value, context)))),
                JArray array => new JArray(array.Select(item => DecodeSpecialValues(item, context))),
                JValue value when value.Type == JTokenType.String => DecodeSpecialString(value.Value<string>()),
                _ => token.DeepClone(),
            };
        }

        private static JToken DecodeSpecialString(string value)
        {
            if (value.StartsWith("$$", StringComparison.Ordinal))
            {
                return new JValue(value.Substring(1));
            }

            if (value is "$undefined" or "$NaN" or "$Infinity" or "$-Infinity")
            {
                return JValue.CreateNull();
            }

            if (value == "$-0")
            {
                return new JValue(0L);
            }

            if (value.StartsWith("$D", StringComparison.Ordinal))
            {
                return new JValue(value.Substring(2));
            }

            if (value.StartsWith("$n", StringComparison.Ordinal)
                && BigInteger.TryParse(value.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                return new JValue(number);
            }

            return new JValue(value);
        }

        private static void WalkObjects(JToken token, int depth, ParserContext context, Action<JObject> visit)
        {
            context.CheckTimeout();
            if (depth > MaxJsonDepth || ++context.NodeCount > MaxJsonNodes)
            {
                throw new RscLimitException("The RSC JSON exceeds its depth or node limit.");
            }

            switch (token)
            {
                case JObject obj:
                    visit(obj);
                    foreach (var property in obj.Properties().OrderBy(property => property.Name, StringComparer.Ordinal))
                    {
                        WalkObjects(property.Value, depth + 1, context, visit);
                    }

                    break;

                case JArray array:
                    foreach (var item in array)
                    {
                        WalkObjects(item, depth + 1, context, visit);
                    }

                    break;
            }
        }

        private static List<TargetMember> GetTargetMembers(Type type)
        {
            var members = new List<TargetMember>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            foreach (var field in type.GetFields(flags))
            {
                if (field.IsInitOnly || IsIgnored(field))
                {
                    continue;
                }

                members.Add(new TargetMember(GetMemberName(field), field));
            }

            foreach (var property in type.GetProperties(flags))
            {
                if (property.GetIndexParameters().Length != 0 || property.SetMethod == null || IsIgnored(property))
                {
                    continue;
                }

                members.Add(new TargetMember(GetMemberName(property), property));
            }

            return members;
        }

        private static string GetMemberName(MemberInfo member)
        {
            var systemTextName = member.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>();
            if (systemTextName != null)
            {
                return systemTextName.Name;
            }

            var newtonsoftName = member.GetCustomAttribute<JsonPropertyAttribute>();
            return newtonsoftName == null || string.IsNullOrEmpty(newtonsoftName.PropertyName)
                ? member.Name
                : newtonsoftName.PropertyName;
        }

        private static bool IsIgnored(MemberInfo member)
        {
            var name = GetMemberName(member);
            if (name == "-" || name == "-1")
            {
                return true;
            }

            return member.IsDefined(typeof(JsonIgnoreAttribute), inherit: true)
                || member.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), inherit: true);
        }

        private static T CreateMergeCopy<T>(T target, JToken match, List<TargetMember> members, bool isMap)
        {
            var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (isMap)
            {
                var source = (IDictionary)target;
                var copy = (IDictionary)Activator.CreateInstance(targetType);
                var mapMatch = match as JObject;
                foreach (var key in source.Keys)
                {
                    var value = source[key];
                    var keyText = Convert.ToString(key, CultureInfo.InvariantCulture);
                    if (mapMatch?.Property(keyText) != null && NeedsDeepClone(value))
                    {
                        value = JsonConvert.DeserializeObject(
                            JsonConvert.SerializeObject(value, SerializerSettings),
                            value.GetType(),
                            SerializerSettings);
                    }

                    copy.Add(key, value);
                }

                return (T)copy;
            }

            var cloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
            if (cloneMethod == null)
            {
                throw new MissingMethodException("The RSC target cannot be cloned.");
            }

            var clone = (T)cloneMethod.Invoke(target, null);
            var matchObject = match as JObject;
            if (matchObject == null)
            {
                return clone;
            }

            foreach (var member in members)
            {
                var hasProperty = matchObject.Properties().Any(property =>
                    string.Equals(property.Name, member.Name, StringComparison.OrdinalIgnoreCase));
                if (!hasProperty)
                {
                    continue;
                }

                var value = GetMemberValue(clone, member);
                if (NeedsDeepClone(value))
                {
                    value = JsonConvert.DeserializeObject(
                        JsonConvert.SerializeObject(value, SerializerSettings),
                        value.GetType(),
                        SerializerSettings);
                    SetMemberValue(clone, member, value);
                }
            }

            return clone;
        }

        private static bool NeedsDeepClone(object value)
            => value != null && !value.GetType().IsValueType && value is not string;

        private static object GetMemberValue(object target, TargetMember member)
            => member.Field != null
                ? member.Field.GetValue(target)
                : member.Property.GetValue(target);

        private static void SetMemberValue(object target, TargetMember member, object value)
        {
            if (member.Field != null)
            {
                member.Field.SetValue(target, value);
                return;
            }

            var property = member.Property;
            var backingField = property.DeclaringType?.GetField(
                $"<{property.Name}>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (backingField != null && backingField.FieldType == property.PropertyType)
            {
                backingField.SetValue(target, value);
            }
            else
            {
                property.SetValue(target, value);
            }
        }

        private static void Commit<T>(ref T target, T source, List<TargetMember> members, bool isMap)
        {
            var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (targetType.IsValueType)
            {
                target = (T)source;
                return;
            }

            if (isMap)
            {
                var destination = (IDictionary)target;
                var sourceDictionary = (IDictionary)source;
                var entries = sourceDictionary.Keys.Cast<object>()
                    .Select(key => new DictionaryEntry(key, sourceDictionary[key]))
                    .ToArray();
                destination.Clear();
                foreach (var entry in entries)
                {
                    destination.Add(entry.Key, entry.Value);
                }

                return;
            }

            foreach (var member in members)
            {
                SetMemberValue(target, member, GetMemberValue(source, member));
            }
        }

        private sealed class ParserContext
        {
            private readonly Stopwatch stopwatch = Stopwatch.StartNew();
            private readonly TimeSpan timeout;
            private int operations;

            public ParserContext(TimeSpan timeout)
            {
                if (timeout < TimeSpan.Zero)
                {
                    throw new ArgumentOutOfRangeException(nameof(timeout));
                }

                this.timeout = timeout;
            }

            public int NodeCount { get; set; }

            public void CheckTimeout()
            {
                if ((operations++ & 255) == 0 && stopwatch.Elapsed >= timeout)
                {
                    throw new RscTimeoutException($"RSC parsing exceeded the {timeout} time limit.");
                }
            }
        }

        private sealed class TargetMember
        {
            public TargetMember(string name, PropertyInfo property)
            {
                Name = name;
                Property = property;
            }

            public TargetMember(string name, FieldInfo field)
            {
                Name = name;
                Field = field;
            }

            public string Name { get; }

            public PropertyInfo Property { get; }

            public FieldInfo Field { get; }
        }

        private sealed class PushLiteralParser
        {
            private readonly string source;
            private readonly ParserContext context;
            private int position;

            public PushLiteralParser(string source, int position, ParserContext context)
            {
                this.source = source;
                this.position = position;
                this.context = context;
            }

            public int Position { get; private set; }

            public string Parse()
            {
                var start = position;
                ParseValue(0);
                SkipWhitespace();
                if (position >= source.Length || source[position] != ')')
                {
                    if (position < source.Length)
                    {
                        throw new RscUnsupportedException("self.__next_f.push accepts only a JSON literal argument.");
                    }

                    throw new RscFormatException("self.__next_f.push has an unterminated argument.");
                }

                Position = ++position;
                return source.Substring(start, Position - start - 1);
            }

            private void ParseValue(int depth)
            {
                CheckPosition();
                if (depth > MaxJsonDepth)
                {
                    throw new RscLimitException($"The RSC push literal exceeds the maximum depth of {MaxJsonDepth}.");
                }

                SkipWhitespace();
                if (position >= source.Length)
                {
                    throw new RscFormatException("self.__next_f.push has an empty or truncated argument.");
                }

                switch (source[position])
                {
                    case '"':
                        ParseString();
                        return;

                    case '[':
                        ParseArray(depth);
                        return;

                    case '{':
                        ParseObject(depth);
                        return;

                    case 't':
                        ParseKeyword("true");
                        return;

                    case 'f':
                        ParseKeyword("false");
                        return;

                    case 'n':
                        ParseKeyword("null");
                        return;

                    case '-':
                    case >= '0' and <= '9':
                        ParseNumber();
                        return;

                    default:
                        if (source[position] is '\'' or '`' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or '$' or '(')
                        {
                            throw new RscUnsupportedException("self.__next_f.push contains a JavaScript expression instead of a JSON literal.");
                        }

                        throw new RscFormatException("self.__next_f.push contains an invalid JSON literal.");
                }
            }

            private void ParseArray(int depth)
            {
                position++;
                SkipWhitespace();
                if (Take(']'))
                {
                    return;
                }

                while (true)
                {
                    ParseValue(depth + 1);
                    SkipWhitespace();
                    if (Take(']'))
                    {
                        return;
                    }

                    if (!Take(','))
                    {
                        throw ExpectedContainerDelimiter(']');
                    }

                    SkipWhitespace();
                    if (position < source.Length && source[position] == ']')
                    {
                        throw new RscFormatException("Trailing commas are not valid JSON literals.");
                    }
                }
            }

            private void ParseObject(int depth)
            {
                position++;
                SkipWhitespace();
                if (Take('}'))
                {
                    return;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (position >= source.Length)
                    {
                        throw new RscFormatException("self.__next_f.push has a truncated JSON object.");
                    }

                    if (source[position] != '"')
                    {
                        if (source[position] is '\'' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or '$')
                        {
                            throw new RscUnsupportedException("JavaScript object expressions are not supported in self.__next_f.push.");
                        }

                        throw new RscFormatException("JSON object property names must be double-quoted.");
                    }

                    ParseString();
                    SkipWhitespace();
                    if (!Take(':'))
                    {
                        throw new RscFormatException("A JSON object property is missing its colon.");
                    }

                    ParseValue(depth + 1);
                    SkipWhitespace();
                    if (Take('}'))
                    {
                        return;
                    }

                    if (!Take(','))
                    {
                        throw ExpectedContainerDelimiter('}');
                    }

                    SkipWhitespace();
                    if (position < source.Length && source[position] == '}')
                    {
                        throw new RscFormatException("Trailing commas are not valid JSON literals.");
                    }
                }
            }

            private void ParseString()
            {
                position++;
                while (position < source.Length)
                {
                    CheckPosition();
                    var value = source[position++];
                    if (value == '"')
                    {
                        return;
                    }

                    if (value < 0x20)
                    {
                        throw new RscFormatException("A JSON string contains an unescaped control character.");
                    }

                    if (value != '\\')
                    {
                        continue;
                    }

                    if (position >= source.Length)
                    {
                        throw new RscFormatException("A JSON string ends with an incomplete escape.");
                    }

                    var escape = source[position++];
                    if (escape == 'u')
                    {
                        for (var i = 0; i < 4; i++)
                        {
                            if (position >= source.Length || !IsHex(source[position]))
                            {
                                throw new RscFormatException("A JSON string contains an invalid Unicode escape.");
                            }

                            position++;
                        }
                    }
                    else if (escape is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't'))
                    {
                        throw new RscFormatException("A JSON string contains an invalid escape.");
                    }
                }

                throw new RscFormatException("self.__next_f.push contains an unterminated JSON string.");
            }

            private void ParseNumber()
            {
                Take('-');
                if (position >= source.Length || !IsAsciiDigit(source[position]))
                {
                    throw new RscFormatException("A JSON number is missing its integer part.");
                }

                if (source[position] == '0')
                {
                    position++;
                }
                else
                {
                    while (position < source.Length && IsAsciiDigit(source[position]))
                    {
                        position++;
                    }
                }

                if (Take('.'))
                {
                    if (position >= source.Length || !IsAsciiDigit(source[position]))
                    {
                        throw new RscFormatException("A JSON number is missing its fractional part.");
                    }

                    while (position < source.Length && IsAsciiDigit(source[position]))
                    {
                        position++;
                    }
                }

                if (position < source.Length && (source[position] == 'e' || source[position] == 'E'))
                {
                    position++;
                    if (position < source.Length && (source[position] == '+' || source[position] == '-'))
                    {
                        position++;
                    }

                    if (position >= source.Length || !IsAsciiDigit(source[position]))
                    {
                        throw new RscFormatException("A JSON number has an invalid exponent.");
                    }

                    while (position < source.Length && IsAsciiDigit(source[position]))
                    {
                        position++;
                    }
                }
            }

            private void ParseKeyword(string keyword)
            {
                if (position + keyword.Length > source.Length
                    || !source.AsSpan(position, keyword.Length).SequenceEqual(keyword))
                {
                    throw new RscFormatException($"Invalid JSON keyword; expected '{keyword}'.");
                }

                position += keyword.Length;
            }

            private RscException ExpectedContainerDelimiter(char delimiter)
                => position < source.Length
                    ? new RscUnsupportedException($"Expected '{delimiter}' in a JSON literal; JavaScript expressions are not supported.")
                    : new RscFormatException("self.__next_f.push contains a truncated JSON container.");

            private void SkipWhitespace()
            {
                while (position < source.Length && char.IsWhiteSpace(source[position]))
                {
                    position++;
                }
            }

            private bool Take(char value)
            {
                if (position >= source.Length || source[position] != value)
                {
                    return false;
                }

                position++;
                return true;
            }

            private void CheckPosition()
            {
                if ((position & 255) == 0)
                {
                    context.CheckTimeout();
                }
            }

            private static bool IsAsciiDigit(char value)
                => value is >= '0' and <= '9';

            private static bool IsHex(char value)
                => value is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
        }
    }

    internal class RscException : Exception
    {
        protected RscException(string message, Exception innerException = null)
            : base(message, innerException)
        {
        }
    }

    internal class RscFormatException : RscException
    {
        public RscFormatException(string message, Exception innerException = null)
            : base(message, innerException)
        {
        }
    }

    internal sealed class RscUnsupportedException : RscFormatException
    {
        public RscUnsupportedException(string message)
            : base(message)
        {
        }
    }

    internal sealed class RscNotFoundException : RscException
    {
        public RscNotFoundException(string message)
            : base(message)
        {
        }
    }

    internal sealed class RscAmbiguousException : RscException
    {
        public RscAmbiguousException(string message)
            : base(message)
        {
        }
    }

    internal sealed class RscLimitException : RscException
    {
        public RscLimitException(string message, Exception innerException = null)
            : base(message, innerException)
        {
        }
    }

    internal sealed class RscTimeoutException : RscException
    {
        public RscTimeoutException(string message)
            : base(message)
        {
        }
    }
}
