using System.Globalization;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Cli;

/// <summary>
/// The map options <c>check</c>, <c>fix</c> and <c>to-dds</c> share: <c>--texconv &lt;path&gt;</c>,
/// <c>--decode-timeout</c>, and for the commands that write, <c>--dds-format</c>, <c>--bc7-encoder</c> and
/// <c>--encode-timeout</c>. Each applies for one run, over the saved setting.
/// </summary>
sealed record MapOptions(string? Texconv, MapWriteOptions Write, TexconvTimes Times)
{
    /// <summary>
    /// Takes the map options out of <paramref name="args"/>, wherever they stand, as <see cref="CliApp.TakeMemoryLimit"/>
    /// does; the options that write are taken only when <paramref name="writing"/> (otherwise they stay in the rest, for
    /// the command's own parse to reject). <c>Bad</c> is true for a missing or unknown value: a format, an encoder, or a
    /// minute count that isn't among the choices (<see cref="TexconvLimits"/>), or <c>unlimited</c>.
    /// </summary>
    public static (string[] Others, MapOptions Options, bool Bad) Take(string[] args, AppSettings settings, bool writing)
    {
        var others = new List<string>(args.Length);
        string? texconv = null, format = null, encoder = null;
        int? decode = null, encode = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            bool mine = arg is "--texconv" or "--decode-timeout" || (writing && arg is "--dds-format" or "--bc7-encoder" or "--encode-timeout");
            if (!mine)
            {
                others.Add(arg);
                continue;
            }
            string? value = i + 1 < args.Length ? args[++i] : null;
            bool ok = true;
            switch (arg)
            {
                case "--texconv":
                    texconv = value;
                    ok = !string.IsNullOrEmpty(value);
                    break;
                case "--dds-format":
                    format = value;
                    ok = value != null && MapWriteOptions.Formats.Contains(value);
                    break;
                case "--bc7-encoder":
                    encoder = value;
                    ok = value != null && MapWriteOptions.Encoders.Contains(value);
                    break;
                case "--decode-timeout":
                    decode = Minutes(value, TexconvLimits.DecodeChoices);
                    ok = decode != null;
                    break;
                case "--encode-timeout":
                    encode = Minutes(value, TexconvLimits.EncodeChoices);
                    ok = encode != null;
                    break;
            }
            if (!ok)
                return (args, Default(settings), true);
        }
        var write = new MapWriteOptions(format ?? settings.MapWrite.Format, encoder ?? settings.MapWrite.Bc7Encoder);
        var times = TexconvTimes.FromMinutes(decode ?? settings.DecodeTimeoutMinutes, encode ?? settings.EncodeTimeoutMinutes);
        return (others.ToArray(), new MapOptions(texconv, write, times), false);
    }

    static MapOptions Default(AppSettings settings) => new(null, settings.MapWrite, settings.TexconvTimes);

    /// <summary>A minute count among <paramref name="choices"/> (not 0, which is written <c>unlimited</c>), or 0 for <c>unlimited</c>; null otherwise.</summary>
    static int? Minutes(string? value, IReadOnlyList<int> choices) =>
        value == "unlimited" ? 0
        : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 && choices.Contains(n) ? n
        : null;

    /// <summary>The texconv this run uses: <c>--texconv</c>, or else the saved path.</summary>
    public string TexconvPath(AppSettings settings) => Texconv ?? settings.TexconvPath;
}
