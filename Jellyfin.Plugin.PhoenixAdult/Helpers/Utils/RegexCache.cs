using System;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// One Regex instance per pattern: patterns built inside loops (site name normalisation,
    /// abbreviation rewriting) were recompiled on every call.
    /// </summary>
    internal static class RegexCache
    {
        private static readonly ConcurrentDictionary<(string Pattern, RegexOptions Options), Regex> Cache = new();

        private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

        public static Regex Get(string pattern, RegexOptions options = RegexOptions.None)
            => Cache.GetOrAdd(
                (pattern, options),
                key => new Regex(
                    key.Pattern,
                    key.Options | RegexOptions.CultureInvariant | RegexOptions.Compiled,
                    MatchTimeout));
    }
}
