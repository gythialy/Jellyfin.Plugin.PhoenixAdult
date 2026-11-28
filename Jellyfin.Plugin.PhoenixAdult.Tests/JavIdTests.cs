using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline tests for code normalisation: the hyphen must survive and slugs must not be misread.
/// </summary>
public class JavIdTests
{
    [Theory]
    [InlineData("ABP-123", "ABP-123")]
    [InlineData("ABP 123", "ABP-123")]
    [InlineData("abp123", "ABP-123")]
    [InlineData("ABP_123", "ABP-123")]
    [InlineData("ssis277", "SSIS-277")]
    [InlineData("SSIS-277", "SSIS-277")]
    [InlineData("dldss339", "DLDSS-339")]
    [InlineData("300MIUM-1234", "300MIUM-1234")]
    [InlineData("START-114-V", "START-114-V")]
    [InlineData("FC2-PPV-1234567", "FC2-PPV-1234567")]
    [InlineData("fc2-1234567", "FC2-PPV-1234567")]
    [InlineData("071319_870", "071319_870")]
    [InlineData("050422-001", "050422-001")]
    public void Normalize_PreservesDash(string input, string expected)
    {
        Assert.Equal(expected, JavId.Normalize(input));
    }

    [Theory]
    [InlineData("ABP-030-LTX", "ABP-030")]
    [InlineData("ABP-030-ltx", "ABP-030")]
    [InlineData("ABP-030_LTX.mp4", "ABP-030")]
    [InlineData("ABP-030-LTX.mkv", "ABP-030")]
    [InlineData("ABP-030-LTX-LTX", "ABP-030")]
    [InlineData("ABP-030-LTX_BasicVSR++-ltx.mp4", "ABP-030")]
    [InlineData("ABP-030-BasicVSR++", "ABP-030")]
    [InlineData("abp-030-basicvsr++.MP4", "ABP-030")]
    [InlineData("ABP-030_BasicVSR++.mkv", "ABP-030")]
    [InlineData("FC2-PPV-123456-LTX.mp4", "FC2-PPV-123456")]
    [InlineData("FC2-PPV-1234567_LTX.mkv", "FC2-PPV-1234567")]
    [InlineData("SSIS-277.mp4", "SSIS-277")]
    [InlineData("LTX-030", "LTX-030")]
    [InlineData("LTX-030-LTX", "LTX-030")]
    public void Normalize_TrimsRestorationSuffixesAndFileExtensions(string input, string expected)
    {
        Assert.Equal(expected, JavId.Normalize(input));
    }

    [Theory]
    [InlineData("ABP-030-LTX", "ABP-030")]
    [InlineData("ABP-030_LTX.mp4", "ABP-030")]
    [InlineData("ABP-030-LTX_LTX-BasicVSR++.mkv", "ABP-030")]
    [InlineData("ABP-030-BasicVSR++", "ABP-030")]
    [InlineData("SSIS-329-LTX-C.mp4", "SSIS-329")]
    [InlineData("hhd800.com@SSIS-329-LTX-4K.mp4", "SSIS-329")]
    [InlineData("FC2-PPV-123456-LTX.mp4", "FC2-PPV-123456")]
    [InlineData("FC2-PPV-1234567_LTX.mkv", "FC2-PPV-1234567")]
    [InlineData("FC2-PPV-1234567", "FC2-PPV-1234567")]
    [InlineData("LTX-030", "LTX-030")]
    [InlineData("LTX-030_LTX.mp4", "LTX-030")]
    public void TryExtract_TrimsRestorationSuffixesBeforeParsing(string input, string expected)
    {
        Assert.True(Helper.TryExtractJavId(input, out var id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData("Cum4K Aubry Babcock")]
    [InlineData("EvilAngel 26 10 20 Cherry Kiss")]
    [InlineData("Some Scene Title")]
    public void TryParse_RejectsNonIds(string input)
    {
        Assert.False(JavId.TryParse(input, out _));
    }

    [Fact]
    public void TryExtract_FromFileName()
    {
        Assert.True(Helper.TryExtractJavId("SSIS-277.mp4", out var id1));
        Assert.Equal("SSIS-277", id1);

        Assert.True(Helper.TryExtractJavId("blacked.24.01.14.the.real.thing.1080p", out var id2) == false);
        Assert.Null(id2);
    }
}
