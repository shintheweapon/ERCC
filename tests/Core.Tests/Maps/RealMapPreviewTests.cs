using ERConventionChecker.Core.Maps;
using ERConventionChecker.Tests.Regression;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5c part 5, opt-in (ERCC_PARTS, ERCC_CONVENTIONS and ERCC_TEXCONV): the lit preview's read on game maps with the
/// real texconv. A sample, every 40th unique map by path, so the run stays short.
/// </summary>
public sealed class RealMapPreviewTests(ITestOutputHelper log)
{
    [MapRegressionFact]
    public void ASampleOfGameMapsIsReadAndLitWithoutAnError()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        var texconv = new TexconvProcess(TexconvFactAttribute.Path);
        var maps = Directory.EnumerateFiles(parts, "*_n.dds", SearchOption.AllDirectories)
            .GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).First())
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Where((_, i) => i % 40 == 0).ToList();
        Assert.NotEmpty(maps);
        var failures = new List<string>();
        int withFix = 0;
        foreach (var map in maps)
        {
            var check = MapFiles.Check(map, texconv);
            var layout = check.Results.FirstOrDefault(r => r.CheckId == LayoutCheck.Id);
            string? fix = layout != null && MapFixChoice.IsFixable(layout) ? MapFixChoice.Outcome(layout.DetailKey) : null;
            var preview = MapPreviews.Make(map, texconv, fix);
            if (preview.Unread != null || preview.SignedFormat != null || preview.AsIs is null
                || preview.AsIs.Length != preview.Width * preview.Height || Math.Max(preview.Width, preview.Height) > MapShading.PreviewSide
                || preview.ContentHash != check.ContentHash || (fix != null) != (preview.AsFixed != null))
                failures.Add($"{Path.GetFileName(map)}: {preview.Unread?.ReadError ?? preview.SignedFormat ?? $"{preview.Width}x{preview.Height}"}");
            withFix += fix != null ? 1 : 0;
        }
        log.WriteLine($"{maps.Count} maps previewed, {withFix} with a layout fix; {failures.Count} failed");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
