using System.Globalization;
using System.Text;

namespace VIDEOit.Core.Audio;

/// <summary>Equalizer presets (gain per band in dB, same order as <see cref="AudioEffects.Frequencies"/>).</summary>
public static class EqualizerPresets
{
    public const string Flat = "Flat";
    public const string Bass = "Bass";
    public const string Treble = "Treble";
    public const string Voice = "Voice";
    public const string Cinema = "Cinema";
    public const string Custom = "Custom";

    public static readonly IReadOnlyList<string> All = [Flat, Bass, Treble, Voice, Cinema];

    public static double[] Gains(string preset) => preset switch
    {
        Bass => [7, 6, 5, 3, 1, 0, 0, 0, 0, 0],
        Treble => [0, 0, 0, 0, 0, 1, 3, 5, 6, 6],
        Voice => [-4, -3, -1, 1, 3, 4, 4, 2, 0, -2],
        Cinema => [5, 4, 2, 0, -1, 0, 1, 3, 4, 3],
        _ => new double[AudioEffects.Frequencies.Length]
    };

    /// <summary>The preset with exactly these gains, else <see cref="Custom"/>.</summary>
    public static string Match(IReadOnlyList<double> gains) =>
        All.FirstOrDefault(p => Gains(p).Zip(gains).All(x => Math.Abs(x.First - x.Second) < 0.05)) ?? Custom;
}

/// <summary>
/// Sound settings of the player and the libmpv audio filter chain built from them:
/// 10-band equalizer → night mode (compressor) → gain above 100 % → limiter.
/// Every filter has a label, so gains change live with af-command instead of rebuilding the chain (no dropout).
/// </summary>
public sealed class AudioEffects
{
    public const double MinGain = -12;
    public const double MaxGain = 12;

    /// <summary>Centre frequencies of the bands (Hz), like the 10-band equalizers of other players.</summary>
    public static readonly int[] Frequencies = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    /// <summary>Bands of the simple sliders: bass, mids, treble.</summary>
    public static readonly int[][] Groups = [[0, 1, 2, 3], [4, 5, 6], [7, 8, 9]];

    public bool EqualizerOn { get; set; }

    public double[] Gains { get; set; } = new double[Frequencies.Length];

    public bool NightMode { get; set; }

    /// <summary>Volume in percent (0 – 200).</summary>
    public double Volume { get; set; } = 80;

    public bool Limiter { get; set; } = true;

    /// <summary>Volume libmpv plays at (0 – 100).</summary>
    public double OutputVolume => Math.Clamp(Volume, 0, 100);

    /// <summary>Gain factor of the boost filter (1 up to 100 %).</summary>
    public double Boost => Volume > 100 ? Math.Min(Volume, 200) / 100.0 : 1;

    /// <summary>Equalizer gains that actually change something.</summary>
    public bool EqualizerActive => EqualizerOn && Gains.Any(g => Math.Abs(g) >= 0.05);

    /// <summary>Limiter after a boost or a raised band – catches peaks that would clip.</summary>
    public bool LimiterActive => Limiter && (Boost > 1 || (EqualizerActive && Gains.Any(g => g > 0)) || NightMode);

    /// <summary>
    /// Identifies the structure of the chain: when it changes the chain is rebuilt, otherwise only values are sent.
    /// The equalizer stays in the chain while it is on (also when flat) so a slider never rebuilds it.
    /// </summary>
    public string Shape => $"{(EqualizerOn ? 1 : 0)}{(NightMode ? 1 : 0)}{(Boost > 1 ? 1 : 0)}{(LimiterActive ? 1 : 0)}";

    public static string Label(int band) => "vieq" + band.ToString(CultureInfo.InvariantCulture);

    /// <summary>ffmpeg filter of a band: shelves at both ends, peaking filters between them.</summary>
    public static string FilterOf(int band) => band == 0 ? "lowshelf" : band == Frequencies.Length - 1 ? "highshelf" : "equalizer";

    public const string BoostLabel = "viboost";

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The value of the gain command of band <paramref name="band"/> (dB).</summary>
    public string GainArgument(int band) => N(Math.Clamp(Gains[band], MinGain, MaxGain));

    public string BoostArgument => N(Boost);

    /// <summary>libmpv "af" value; "" when nothing is active (no filter, no cost).</summary>
    public string BuildChain()
    {
        var parts = new List<string>();
        if (EqualizerOn)
        {
            for (var i = 0; i < Frequencies.Length; i++)
            {
                // Peaking filter one octave wide; the outer bands as shelves so they reach below 31 Hz / above 16 kHz.
                var kind = FilterOf(i);
                var width = kind == "equalizer" ? ":t=o:w=1" : "";
                parts.Add($"@{Label(i)}:lavfi-{kind}=f={Frequencies[i]}{width}:g={GainArgument(i)}");
            }
        }

        if (NightMode)
        {
            // Lifts quiet dialogue, tames loud scenes.
            parts.Add("@vinight:lavfi-acompressor=threshold=0.125:ratio=4:attack=20:release=250:makeup=2");
        }

        if (Boost > 1)
        {
            parts.Add($"@{BoostLabel}:lavfi-volume=volume={BoostArgument}");
        }

        if (LimiterActive)
        {
            parts.Add("@vilimit:lavfi-alimiter=limit=0.95:attack=5:release=50:level=0");
        }

        return string.Join(",", parts);
    }

    /// <summary>ffmpeg -af value for an export that takes over the sound settings (null = nothing to apply).</summary>
    public string? BuildExportFilter()
    {
        var sb = new StringBuilder();
        void Add(string f)
        {
            if (sb.Length > 0)
            {
                sb.Append(',');
            }

            sb.Append(f);
        }

        if (EqualizerActive)
        {
            for (var i = 0; i < Frequencies.Length; i++)
            {
                if (Math.Abs(Gains[i]) < 0.05)
                {
                    continue;
                }

                var kind = FilterOf(i);
                var width = kind == "equalizer" ? ":t=o:w=1" : "";
                Add($"{kind}=f={Frequencies[i]}{width}:g={GainArgument(i)}");
            }
        }

        if (NightMode)
        {
            Add("acompressor=threshold=0.125:ratio=4:attack=20:release=250:makeup=2");
        }

        if (Math.Abs(Volume - 100) > 0.5)
        {
            Add($"volume={N(Math.Clamp(Volume, 0, 200) / 100.0)}");
        }

        if (sb.Length > 0 && Limiter)
        {
            Add("alimiter=limit=0.95:attack=5:release=50:level=0");
        }

        return sb.Length == 0 ? null : sb.ToString();
    }

    /// <summary>Average gain of a simple slider (bass, mids, treble).</summary>
    public double GroupGain(int group) => Groups[group].Average(i => Gains[i]);

    /// <summary>Sets a simple slider: the bands of the group move by the same amount (their shape inside the group is kept).</summary>
    public void SetGroupGain(int group, double value)
    {
        var delta = value - GroupGain(group);
        foreach (var i in Groups[group])
        {
            Gains[i] = Math.Clamp(Math.Round(Gains[i] + delta, 1), MinGain, MaxGain);
        }
    }

    /// <summary>"0,1.5,…" – the form stored in the settings.</summary>
    public static string FormatGains(IReadOnlyList<double> gains) => string.Join(",", gains.Select(N));

    public static double[] ParseGains(string? text)
    {
        var result = new double[Frequencies.Length];
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        for (var i = 0; i < Math.Min(parts.Length, result.Length); i++)
        {
            if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
            {
                result[i] = Math.Clamp(v, MinGain, MaxGain);
            }
        }

        return result;
    }
}
