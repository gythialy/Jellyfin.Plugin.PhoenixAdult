using System.Text;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

public class RscTests
{
    [Fact]
    public void Extract_TextChunks_ConcatenatesOnlyFlightPayloads()
    {
        const string page = """
            <html><head><script src="/_next/static/chunks/main.js"></script></head><body>
            <script>document.write("not flight data")</script>
            <script>(self.__next_f=self.__next_f||[]).push([0])</script>
            <script>self.__next_f.push([1,"1:\"$Sreact.fragment\"\n2:I[123,[],\"default\"]\n"])</script>
            <script>self.__next_f.push([1,"6:[\"$\",\"main\",null,{\"children\":[[\"$\",\"$L2\",null,{\"src\":\"https://example.test/a.m3u8\","])</script>
            <script>self.__next_f.push([1,"\"poster\":\"https://example.test/a.jpg\",\"movieSeq\":1}]]}]\n"])</script>
            <script>self.__next_f.push([2,"ignored"])</script>
            </body></html>
            """;

        var payload = Rsc.Extract(page);

        Assert.Equal(
            "1:\"$Sreact.fragment\"\n2:I[123,[],\"default\"]\n" +
            "6:[\"$\",\"main\",null,{\"children\":[[\"$\",\"$L2\",null,{\"src\":\"https://example.test/a.m3u8\"," +
            "\"poster\":\"https://example.test/a.jpg\",\"movieSeq\":1}]]}]\n",
            payload);
    }

    [Fact]
    public void Extract_NoChunks_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, Rsc.Extract("<html><body><script>self.__next_f; while (true) {}</script></body></html>"));
    }

    [Fact]
    public void Extract_MalformedPush_ThrowsFormatException()
    {
        var exception = Assert.Throws<RscFormatException>(() => Rsc.Extract("<script>self.__next_f.push([1,\"unterminated])</script>"));

        Assert.Contains("self.__next_f.push", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Extract_NonArrayChunk_ThrowsRscFormatException()
    {
        var page = "<script>self.__next_f.push({})</script>";

        var exception = Assert.Throws<RscFormatException>(() => Rsc.Extract(page));

        Assert.IsAssignableFrom<Newtonsoft.Json.JsonReaderException>(exception.InnerException);
    }

    [Fact]
    public void Extract_ChunkTypeOverflow_ThrowsRscFormatException()
    {
        var page = "<script>self.__next_f.push([2147483648,\"x\"])</script>";

        var exception = Assert.Throws<RscFormatException>(() => Rsc.Extract(page));

        Assert.IsType<OverflowException>(exception.InnerException);
    }

    [Theory]
    [InlineData("[١,\"x\"]")]
    [InlineData("[1١,\"x\"]")]
    [InlineData("[1.١,\"x\"]")]
    [InlineData("[1e١,\"x\"]")]
    public void Extract_NonAsciiNumber_IsRejectedByLiteralParser(string argument)
    {
        var page = $"<script>self.__next_f.push({argument})</script>";

        var exception = Assert.ThrowsAny<RscFormatException>(() => Rsc.Extract(page));

        Assert.Null(exception.InnerException);
    }

    [Fact]
    public void Extract_AdjacentTextChunks_PreservesSurrogatePair()
    {
        const string page = """
            <script>self.__next_f.push([1,"0:\"\ud83d"])</script>
            <script>self.__next_f.push([1,"\ude00\"\n"])</script>
            """;

        Assert.Equal("0:\"😀\"\n", Rsc.Extract(page));
    }

    [Fact]
    public void Extract_TextChunk_DecodesJsonEscapesAndPairedSurrogates()
    {
        const string page = """
            <script>self.__next_f.push([1,"0:\"slash/\\tab\tline\n\ud83d\ude00\"\n"])</script>
            """;

        Assert.Equal("0:\"slash/\\tab\tline\n😀\"\n", Rsc.Extract(page));
    }

    [Theory]
    [InlineData("[1, \"a\" + \"b\"]")]
    [InlineData("[1, payload]")]
    [InlineData("[1, `template`]")]
    [InlineData("[1, (() => \"0:{}\")()]")]
    public void Extract_JavaScriptExpression_ThrowsUnsupportedWithoutExecutingIt(string argument)
    {
        var page = $"<script>self.__next_f.push({argument})</script>";

        Assert.Throws<RscUnsupportedException>(() => Rsc.Extract(page));
    }

    [Fact]
    public void Extract_Base64Chunks_DecodesAcrossTextChunks()
    {
        const string page = """
            <script>self.__next_f.push([1,"0:[\"a"])</script>
            <script>self.__next_f.push([3,"YmM="])</script>
            <script>self.__next_f.push([1,"\"]\n"])</script>
            """;

        Assert.Equal("0:[\"abc\"]\n", Rsc.Extract(page));
    }

    [Fact]
    public void Extract_InvalidBase64_ThrowsFormatException()
    {
        var exception = Assert.Throws<RscFormatException>(() => Rsc.Extract("<script>self.__next_f.push([3,\"!!!\"])</script>"));

        Assert.Contains("base64", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Extract_PageOverSizeLimit_ThrowsLimitException()
    {
        var page = new string('x', Rsc.MaxPageBytes + 1);

        Assert.Throws<RscLimitException>(() => Rsc.Extract(page));
    }

    [Fact]
    public void Extract_ExpiredTimeout_ThrowsTimeoutException()
    {
        Assert.Throws<RscTimeoutException>(() => Rsc.Extract("<script>self.__next_f.push([1,\"0:{}\"])</script>", TimeSpan.Zero));
    }

    [Fact]
    public void FindObject_ScoresFieldsAndAppliesCaseSensitiveRequiredKeys()
    {
        const string payload = "0:[{\"src\":\"a.jpg\",\"alt\":\"a\"},{\"src\":\"b.m3u8\",\"poster\":\"b.jpg\",\"movieseq\":2}]\n";
        var best = new Player();
        var narrowed = new Player();

        Rsc.FindObject(payload, ref best);
        Rsc.FindObject(payload, ref narrowed, "alt");

        Assert.Equal(new Player { Src = "b.m3u8", Poster = "b.jpg", MovieSeq = 2 }, best);
        Assert.Equal(new Player { Src = "a.jpg" }, narrowed);
        Assert.Throws<RscNotFoundException>(() => Rsc.FindObject(payload, ref best, "missing"));
        Assert.Throws<RscNotFoundException>(() => Rsc.FindObject(payload, ref best, "SRC"));
    }

    [Fact]
    public void FindObject_ObjectWithoutTargetFields_IsNotFoundEvenWithRequiredKeys()
    {
        var target = new UnknownObject();
        const string payload = "0:{\"src\":\"a.jpg\"}\n";

        Assert.Throws<RscNotFoundException>(() => Rsc.FindObject(payload, ref target, "src"));
    }

    [Fact]
    public void FindObject_TiedObjectsWithSameTypedValue_Succeed()
    {
        const string payload = "0:{\"src\":\"a\",\"poster\":\"b\",\"id\":1}\n1:[{\"src\":\"a\",\"poster\":\"b\",\"id\":2}]\n";
        var target = new Player();

        Rsc.FindObject(payload, ref target);

        Assert.Equal(new Player { Src = "a", Poster = "b" }, target);
    }

    [Fact]
    public void FindObject_TiedObjectsWithDifferentValues_ThrowAmbiguousWithoutChangingTarget()
    {
        const string payload = "0:[{\"src\":\"a\",\"poster\":\"b\"},{\"src\":\"c\",\"poster\":\"d\"}]\n";
        var target = new Player { Src = "untouched", Title = "keep" };

        Assert.Throws<RscAmbiguousException>(() => Rsc.FindObject(payload, ref target));
        Assert.Equal("untouched", target.Src);
        Assert.Equal("keep", target.Title);
    }

    [Fact]
    public void FindObject_HigherScoreBreaksTieAndCaseVariantsCountOnce()
    {
        const string payload = "0:[{\"src\":\"a\",\"poster\":\"b\"},{\"src\":\"c\",\"poster\":\"d\",\"movieSeq\":1}]\n";
        var target = new Player();

        Rsc.FindObject(payload, ref target);

        Assert.Equal(new Player { Src = "c", Poster = "d", MovieSeq = 1 }, target);

        const string casePayload = "0:{\"src\":\"x\",\"SRC\":\"y\"}\n1:{\"src\":\"a\",\"poster\":\"b\"}\n";
        Rsc.FindObject(casePayload, ref target);
        Assert.Equal(new Player { Src = "a", Poster = "b", MovieSeq = 1 }, target);
    }

    [Fact]
    public void FindObject_MapRequiresKeysAndMergesExistingEntries()
    {
        const string payload = "0:[{\"src\":\"a.jpg\",\"alt\":\"a\"},{\"src\":\"b.m3u8\",\"poster\":\"b.jpg\"}]\n";
        var target = new Dictionary<string, object> { ["keep"] = 1 };

        Assert.Throws<RscFormatException>(() => Rsc.FindObject(payload, ref target));
        Assert.Single(target);

        Rsc.FindObject(payload, ref target, "poster");

        Assert.IsType<int>(target["keep"]);
        Assert.Equal(1, target["keep"]);
        Assert.Equal("b.m3u8", target["src"]);
        Assert.Equal("b.jpg", target["poster"]);
    }

    [Fact]
    public void FindObject_NullTarget_ThrowsFormatException()
    {
        Player target = null!;
        const string payload = "0:{\"src\":\"a\"}\n";

        Assert.Throws<RscFormatException>(() => Rsc.FindObject(payload, ref target));
    }

    [Fact]
    public void FindObject_LengthPrefixedRowsAreSkippedEvenWhenTheyContainNewlines()
    {
        const string text = "a\n7:{\"src\":\"fake\"}\n";
        var prefixed = $"5:T{text.Length:x},{text}6:{{\"src\":\"real\"}}\n";
        var target = new Player();

        Rsc.FindObject(prefixed, ref target);

        Assert.Equal("real", target.Src);
    }

    [Fact]
    public void FindObject_LengthPrefixUsesUtf8ByteCount()
    {
        const string text = "あ\n7:{\"src\":\"fake\"}\n";
        var byteCount = Encoding.UTF8.GetByteCount(text);
        var target = new Player();

        Rsc.FindObject($"5:T{byteCount:x},{text}6:{{\"src\":\"real\"}}\n", ref target);

        Assert.Equal("real", target.Src);
    }

    [Fact]
    public void FindObject_BinaryLengthPrefixedRowIsSkipped()
    {
        var target = new Player();

        Rsc.FindObject("5:A4,\0\x01\x02\u00036:{\"src\":\"real\"}\n", ref target);

        Assert.Equal("real", target.Src);
    }

    [Fact]
    public void FindObject_LengthPrefixRejectsNonAsciiDigits()
    {
        var target = new Player();
        const string payload = "5:T３,{\"src\":\"fake\"}\n6:{\"src\":\"real\"}\n";

        Rsc.FindObject(payload, ref target);

        Assert.Equal("real", target.Src);
    }

    [Fact]
    public void FindObject_MalformedRowsAreSkippedAndTruncatedPrefixStopsScanning()
    {
        var target = new Player();
        const string malformed = "not-a-row\n0:{bad}\n1:{\"src\":\"real\"}\n";

        Rsc.FindObject(malformed, ref target);
        Assert.Equal("real", target.Src);

        const string truncated = "5:Tff,7:{\"src\":\"fake\"}\n6:{\"src\":\"also-fake\"}\n";
        Assert.Throws<RscNotFoundException>(() => Rsc.FindObject(truncated, ref target));
        Assert.Equal("real", target.Src);
    }

    [Fact]
    public void FindObject_AllCandidatesFailDecode_LeavesTargetUntouched()
    {
        var target = new TaggedObject { Src = "untouched", Tags = new List<string> { "keep" } };
        const string payload = "0:{\"src\":\"a\",\"tags\":\"$4\"}\n";

        Assert.Throws<RscFormatException>(() => Rsc.FindObject(payload, ref target));
        Assert.Equal("untouched", target.Src);
        Assert.Equal(new[] { "keep" }, target.Tags);
    }

    [Fact]
    public void FindObject_TiedCandidateThatCannotDecodeIsSkipped()
    {
        var target = new TaggedObject();
        const string payload = "0:[{\"src\":\"a\",\"tags\":\"$4\"},{\"src\":\"b\",\"tags\":[\"x\"]}]\n";

        Rsc.FindObject(payload, ref target);

        Assert.Equal("b", target.Src);
        Assert.Equal(new[] { "x" }, target.Tags);
    }

    [Fact]
    public void FindObject_SuccessMergesExistingValues()
    {
        var target = new Player { Title = "default", Src = "old" };
        const string payload = "0:{\"src\":\"a\",\"poster\":\"b\"}\n";

        Rsc.FindObject(payload, ref target);

        Assert.Equal(new Player { Src = "a", Poster = "b", Title = "default" }, target);
    }

    [Fact]
    public void FindObject_DecodesFlightSpecialValues()
    {
        var target = new SpecialValues();
        const string payload = "0:{\"src\":\"$undefined\",\"price\":\"$$5\",\"date\":\"$D2026-11-23T00:00:00.000Z\",\"size\":\"$n123\",\"nan\":\"$NaN\"}\n";

        Rsc.FindObject(payload, ref target);

        Assert.Null(target.Src);
        Assert.Equal("$5", target.Price);
        Assert.Equal(new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc), target.Date);
        Assert.Equal(123, target.Size);
        Assert.Null(target.NaN);
    }

    [Fact]
    public void FindObject_PayloadOverSizeLimit_ThrowsLimitException()
    {
        var target = new Player();
        var payload = new string(' ', Rsc.MaxPayloadBytes + 1);

        Assert.Throws<RscLimitException>(() => Rsc.FindObject(payload, ref target));
    }

    [Fact]
    public void FindObject_RecursionOverLimit_ThrowsLimitException()
    {
        var target = new Player();
        var payload = "0:" + new string('[', 65) + "{\"src\":\"deep\"}" + new string(']', 65) + "\n";

        Assert.Throws<RscLimitException>(() => Rsc.FindObject(payload, ref target));
    }

    [Fact]
    public void FindObject_ExpiredTimeout_ThrowsTimeoutExceptionWithoutChangingTarget()
    {
        var target = new Player { Src = "untouched" };
        const string payload = "0:{\"src\":\"a\"}\n";

        Assert.Throws<RscTimeoutException>(() => Rsc.FindObject(payload, ref target, TimeSpan.Zero));
        Assert.Equal("untouched", target.Src);
    }

    private sealed record Player
    {
        [Newtonsoft.Json.JsonProperty("src")]
        public string? Src { get; set; }

        [Newtonsoft.Json.JsonProperty("poster")]
        public string? Poster { get; set; }

        public int MovieSeq { get; set; }

        [Newtonsoft.Json.JsonProperty("title")]
        public string? Title { get; set; }
    }

    private sealed class UnknownObject
    {
        public string? Foo { get; set; }
    }

    private sealed class TaggedObject
    {
        [Newtonsoft.Json.JsonProperty("src")]
        public string? Src { get; set; }

        [Newtonsoft.Json.JsonProperty("tags")]
        public List<string>? Tags { get; set; }
    }

    private sealed class SpecialValues
    {
        [Newtonsoft.Json.JsonProperty("src")]
        public string? Src { get; set; }

        [Newtonsoft.Json.JsonProperty("price")]
        public string? Price { get; set; }

        [Newtonsoft.Json.JsonProperty("date")]
        public DateTime Date { get; set; }

        [Newtonsoft.Json.JsonProperty("size")]
        public long Size { get; set; }

        [Newtonsoft.Json.JsonProperty("nan")]
        public double? NaN { get; set; }
    }
}
