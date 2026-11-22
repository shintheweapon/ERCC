using System.Diagnostics;
using System.Text;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Runs the built <c>ercc</c> as a process of its own (<c>dotnet ercc.dll</c> from the tests' folder), with the given
/// environment variables, for tests that need a fresh process: its own settings folder, or its own memory limit. A run
/// past its time limit is stopped with its children (texconv among them) and fails with what the outputs held.
/// </summary>
static class ErccProcess
{
    public static async Task<(int Code, string Output, string Error)> Run(IEnumerable<string> args, IReadOnlyDictionary<string, string> environment,
        TimeSpan timeLimit)
    {
        string ercc = Path.Combine(AppContext.BaseDirectory, "ercc.dll");
        Assert.True(File.Exists(ercc), $"no {ercc}");
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(ercc);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        using var limit = new CancellationTokenSource(timeLimit);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            Assert.Fail($"ercc {string.Join(' ', args)} ran past {timeLimit} and was stopped.\n{await output}\n{await error}");
        }
        return (process.ExitCode, await output, await error);
    }
}
