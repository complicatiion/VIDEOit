using System.Diagnostics;
using System.Text;
using VIDEOit.Core.Editing;

namespace VIDEOit.Engine.Mpv;

/// <summary>Result of an export.</summary>
public sealed record ExportResult(bool Success, bool Cancelled, string? Error);

/// <summary>
/// The shipped ffmpeg.exe (GPL build next to VIDEOit.exe) as a separate process: exports never run inside the player process,
/// a crash or a hanging encoder cannot take the window with it, and cancelling simply ends the process.
/// </summary>
public static class FfmpegTool
{
    private static readonly SemaphoreSlim ProbeGate = new(1, 1);
    private static VideoEncoder? _encoder;
    private static bool _probed;

    /// <summary>Explicit path (tests, portable setups). Otherwise ffmpeg(.exe) next to the app, or VIDEOIT_FFMPEG.</summary>
    public static string? Override { get; set; }

    public static string? Locate()
    {
        var candidates = new List<string?>
        {
            Override,
            Environment.GetEnvironmentVariable("VIDEOIT_FFMPEG"),
            Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")
        };
        return candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && File.Exists(c));
    }

    public static bool IsAvailable => Locate() is not null;

    /// <summary>
    /// The first H.264 encoder from <see cref="VideoEncoder.Candidates"/> that really encodes on this machine (a listed NVENC
    /// without NVIDIA card fails the one-frame test). Cached per process.
    /// </summary>
    public static async Task<VideoEncoder?> FindEncoderAsync(CancellationToken token = default)
    {
        if (_probed)
        {
            return _encoder;
        }

        await ProbeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_probed)
            {
                return _encoder;
            }

            var exe = Locate();
            if (exe is null)
            {
                return null;
            }

            var list = await RunCaptureAsync(exe, ["-hide_banner", "-encoders"], token).ConfigureAwait(false);
            foreach (var candidate in VideoEncoder.Candidates)
            {
                if (!list.Contains(" " + candidate.Name + " ", StringComparison.Ordinal))
                {
                    continue;
                }

                // One frame through the real encoder: proves driver/hardware are present.
                var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=320x240:r=25:d=0.2" };
                args.AddRange(candidate.Arguments(2_000_000));
                args.AddRange(["-frames:v", "3", "-f", "null", "-"]);
                var (code, _) = await RunAsync(exe, args, null, null, token).ConfigureAwait(false);
                if (code == 0)
                {
                    _encoder = candidate;
                    break;
                }
            }

            _probed = true;
            return _encoder;
        }
        finally
        {
            ProbeGate.Release();
        }
    }

    private static readonly Dictionary<bool, ConvertEncoder?> ConvertEncoders = [];

    /// <summary>
    /// Converter: the first H.264 or HEVC encoder that really encodes here (graphics card first, then x264/x265, Media
    /// Foundation). Cached per process. <paramref name="allowHardware"/> false skips the graphics card encoders.
    /// </summary>
    public static async Task<ConvertEncoder?> FindConvertEncoderAsync(bool hevc, bool allowHardware = true, CancellationToken token = default)
    {
        var key = hevc; // one cache per codec; software-only probes are not cached
        if (allowHardware && ConvertEncoders.TryGetValue(key, out var cached))
        {
            return cached;
        }

        await ProbeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (allowHardware && ConvertEncoders.TryGetValue(key, out cached))
            {
                return cached;
            }

            var exe = Locate();
            if (exe is null)
            {
                return null;
            }

            var list = await RunCaptureAsync(exe, ["-hide_banner", "-encoders"], token).ConfigureAwait(false);
            ConvertEncoder? found = null;
            foreach (var candidate in hevc ? ConvertEncoder.Hevc : ConvertEncoder.H264)
            {
                if ((candidate.Hardware && !allowHardware) || !list.Contains(" " + candidate.Name + " ", StringComparison.Ordinal))
                {
                    continue;
                }

                var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=320x240:r=25:d=0.2" };
                args.AddRange(candidate.Arguments(ConvertQuality.Medium, null, 240));
                args.AddRange(["-frames:v", "3", "-f", "null", "-"]);
                var (code, _) = await RunAsync(exe, args, null, null, token).ConfigureAwait(false);
                if (code == 0)
                {
                    found = candidate;
                    break;
                }
            }

            if (allowHardware)
            {
                ConvertEncoders[key] = found;
            }

            return found;
        }
        finally
        {
            ProbeGate.Release();
        }
    }

    /// <summary>Length and height of a file from ffmpeg's input summary ("Duration: 00:01:23.45", "1920x1080"); 0 when unknown.</summary>
    public static async Task<(double Duration, int Width, int Height, bool HasVideo, bool HasAudio)> ProbeAsync(string path, CancellationToken token = default)
    {
        var exe = Locate();
        if (exe is null)
        {
            return (0, 0, 0, false, false);
        }

        var (_, error) = await RunAsync(exe, ["-hide_banner", "-nostdin", "-i", path], null, null, token, 400).ConfigureAwait(false);
        return ExportPlanner.ParseProbe(error);
    }

    /// <summary>Runs all calls of the plan; progress 0 … 1. Temporary files are removed in any case, the output on failure.</summary>
    public static async Task<ExportResult> RunAsync(ExportPlan plan, IProgress<double>? progress, CancellationToken token)
    {
        var exe = Locate();
        if (exe is null)
        {
            return new ExportResult(false, false, "ffmpeg.exe not found");
        }

        var total = Math.Max(0.001, plan.TotalDuration);
        var done = 0.0;
        try
        {
            foreach (var (path, content) in plan.Files)
            {
                await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), token).ConfigureAwait(false);
            }

            foreach (var job in plan.Jobs)
            {
                var offset = done;
                var (code, error) = await RunAsync(exe, job.Arguments, line =>
                {
                    if (ExportPlanner.ParseProgress(line) is { } t)
                    {
                        progress?.Report(Math.Clamp((offset + Math.Min(t, job.Duration)) / total, 0, 1));
                    }
                }, null, token).ConfigureAwait(false);
                if (code != 0)
                {
                    TryDelete(plan.Output);
                    return new ExportResult(false, false, string.IsNullOrWhiteSpace(error) ? $"ffmpeg exit code {code}" : error.Trim());
                }

                done += job.Duration;
                progress?.Report(Math.Clamp(done / total, 0, 1));
            }

            return File.Exists(plan.Output) ? new ExportResult(true, false, null) : new ExportResult(false, false, "no output written");
        }
        catch (OperationCanceledException)
        {
            TryDelete(plan.Output);
            return new ExportResult(false, true, null);
        }
        finally
        {
            foreach (var temp in plan.TempFiles)
            {
                TryDelete(temp);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("FfmpegTool:227", caught);
        }
    }

    private static async Task<string> RunCaptureAsync(string exe, IReadOnlyList<string> args, CancellationToken token)
    {
        var output = new StringBuilder();
        await RunAsync(exe, args, line => output.AppendLine(line), null, token).ConfigureAwait(false);
        return output.ToString();
    }

    /// <summary>Starts ffmpeg without a window; stdout lines go to <paramref name="onLine"/>, the last stderr lines are returned.</summary>
    private static async Task<(int Code, string Error)> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? onLine, string? workDir, CancellationToken token, int keepLines = 8)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workDir ?? Path.GetTempPath()
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        var errors = new Queue<string>();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is { } line)
            {
                onLine?.Invoke(line);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 } line)
            {
                lock (errors)
                {
                    errors.Enqueue(line);
                    while (errors.Count > keepLines)
                    {
                        errors.Dequeue();
                    }
                }
            }
        };

        process.Start();
        try
        {
            // Below normal: an export on a terminal server must not slow down the other sessions.
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("FfmpegTool:288", caught);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("FfmpegTool:304", caught);
            }

            throw;
        }

        lock (errors)
        {
            return (process.ExitCode, string.Join(Environment.NewLine, errors));
        }
    }
}
