using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Every read-error kind, the normal-map ones of phase 5a included, has its own key and text.</summary>
public class ReadErrorKindTests
{
    [Fact]
    public void EveryKindHasItsOwnKeyAndAStringInBothLanguages()
    {
        var kinds = Enum.GetValues<ReadErrorKind>();
        var keys = kinds.Select(ResultsJson.KindKey).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        foreach (var key in keys)
            foreach (var culture in new[] { Text.English, Text.Chinese })
                Assert.NotEqual($"read.{key}", Text.Get($"read.{key}", culture));
    }

    [Theory]
    [InlineData(ReadErrorKind.NoTexconv, "no_texconv")]
    [InlineData(ReadErrorKind.NotImage, "not_image")]
    [InlineData(ReadErrorKind.NotDds, "not_dds")]
    [InlineData(ReadErrorKind.Truncated, "truncated")]
    [InlineData(ReadErrorKind.Not2D, "not_2d")]
    [InlineData(ReadErrorKind.TexconvFailed, "texconv_failed")]
    [InlineData(ReadErrorKind.TexconvTimedOut, "texconv_timed_out")]
    [InlineData(ReadErrorKind.CantOpen, "cant_open")]
    public void TheMapKindsKeys(ReadErrorKind kind, string key) => Assert.Equal(key, ResultsJson.KindKey(kind));
}
