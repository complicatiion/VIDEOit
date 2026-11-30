using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Core.Storage;
using VIDEOit.Platform.Windows.Native;

namespace VIDEOit.App.Services;

/// <summary>Process-wide services (created once before the window opens). Every VIDEOit window is its own process.</summary>
public static class AppServices
{
    private static AppSettings _baseline = new();
    private static FileSystemWatcher? _watcher;
    private static DateTime _ownWrite;

    public static AppPaths Paths { get; private set; } = AppPaths.Detect();

    public static SettingsStore Store { get; private set; } = null!;

    public static AppSettings Settings { get; private set; } = new();

    public static ResumeStore Resume { get; private set; } = null!;

    public static WatchedStore Watched { get; private set; } = null!;

    /// <summary>RDP/ICA session: software video output, fewer effects (when the setting allows).</summary>
    public static bool IsRemoteSession { get; private set; }

    public static bool ReduceEffects => IsRemoteSession && Settings.ReduceEffectsInRemoteSession;

    /// <summary>Video output in software (setting, or remote session with "reduce effects").</summary>
    public static bool UseSoftwareVideo => Settings.Renderer == RendererModes.Software || ReduceEffects || SafeMode.IsOn;

    public static string Version { get; private set; } = "?";

    /// <summary>libmpv ring buffer, session marker and crash reports.</summary>
    public static VIDEOit.Core.Diagnostics.CrashReport? Crash { get; private set; }

    /// <summary>Reports of earlier sessions that ended without closing (shown once after the start).</summary>
    public static IReadOnlyList<string> AbandonedReports { get; private set; } = [];

    private static Timer? _crashFlush;
    private static bool _sessionEnded;

    /// <summary>Log and crash report switches → the static switches of the diagnostics (start, settings page, other windows).</summary>
    public static void ApplyDiagnostics()
    {
        VIDEOit.Core.Diagnostics.Log.Enabled = Settings.LogEnabled;
        VIDEOit.Core.Diagnostics.Log.Verbose = Settings.LogVerbose;
        var crash = Settings.CrashReports;
        if (crash == VIDEOit.Core.Diagnostics.CrashReport.Enabled)
        {
            return;
        }

        VIDEOit.Core.Diagnostics.CrashReport.Enabled = crash;
        if (Crash is null)
        {
            return; // before BeginSession: the session starts with the right state
        }

        // Switched while running: marker and mirror follow at once.
        if (crash && !System.Diagnostics.Debugger.IsAttached)
        {
            Crash.Begin(Version);
        }
        else if (!crash)
        {
            Crash.End();
        }
    }

    public static void BeginSession()
    {
        Crash = new VIDEOit.Core.Diagnostics.CrashReport(Paths.Logs);
        AbandonedReports = VIDEOit.Core.Diagnostics.CrashReport.CollectAbandoned(Paths.Logs, Environment.ProcessId);
        // Under a debugger "Stop debugging" kills the process – that is no crash, so no marker (also when attached later).
        if (!System.Diagnostics.Debugger.IsAttached)
        {
            Crash.Begin(Version);
        }

        _crashFlush = new Timer(_ =>
        {
            if (System.Diagnostics.Debugger.IsAttached)
            {
                Crash.End();
                return;
            }

            Crash.Flush();
        }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public static void EndSession()
    {
        if (_sessionEnded)
        {
            return;
        }

        _sessionEnded = true;
        _crashFlush?.Dispose();
        Crash?.End();
    }

    public static event Action? SettingsChanged;

    public static void Initialize()
    {
        Paths = AppPaths.Detect();
        Version = typeof(AppServices).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "?";
        VIDEOit.Core.Diagnostics.Log.Initialize(Paths.Logs, Version);
        Store = new SettingsStore(Paths, OperatingSystem.IsWindows() ? new RegistryPolicySource() : null);
        Settings = Store.Load();
        _baseline = Settings.Clone();
        ApplyDiagnostics();
        Resume = new ResumeStore(Paths.ResumeFile);
        Watched = new WatchedStore(Path.Combine(Path.GetDirectoryName(Paths.ResumeFile)!, "watched.json"));
        IsRemoteSession = SessionInfo.IsRemoteSession;
    }

    /// <summary>
    /// Other VIDEOit windows change settings.json (settings page): this window takes the new values over. Only settings this
    /// window has not changed itself are replaced (see <see cref="SettingsStore.Save(AppSettings, AppSettings?)"/>).
    /// </summary>
    public static void WatchForOtherWindows(Action<Action> onUiThread)
    {
        try
        {
            Directory.CreateDirectory(Paths.UserData);
            _watcher = new FileSystemWatcher(Paths.UserData, "settings.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            FileSystemEventHandler changed = (_, _) =>
            {
                if ((DateTime.UtcNow - _ownWrite).TotalMilliseconds < 800)
                {
                    return;
                }

                onUiThread(ReloadFromDisk);
            };
            _watcher.Changed += changed;
            _watcher.Created += changed;
            _watcher.Renamed += (_, _) => changed(null!, null!);
        }
        catch (Exception e)
        {
            // Network profile without change notifications: each window keeps its own values until restart.
            VIDEOit.Core.Diagnostics.Log.Warn("Settings watcher", e);
        }
    }

    private static void ReloadFromDisk()
    {
        var fresh = Store.Load();
        var changed = false;
        foreach (var property in typeof(AppSettings).GetProperties().Where(p => p.CanWrite && p.Name != nameof(AppSettings.Locked)))
        {
            var mine = property.GetValue(Settings);
            var before = property.GetValue(_baseline);
            var theirs = property.GetValue(fresh);
            // Keep what this window changed itself; take everything else from the file.
            if (Equals(mine, before) && !Equals(mine, theirs))
            {
                property.SetValue(Settings, theirs);
                changed = true;
            }
        }

        _baseline = fresh.Clone();
        if (changed)
        {
            ApplyDiagnostics();
            SettingsChanged?.Invoke();
        }
    }

    public static void SaveSettings()
    {
        try
        {
            _ownWrite = DateTime.UtcNow;
            Store.Save(Settings, _baseline);
            _baseline = Settings.Clone();
        }
        catch (Exception caught)
        {
            // Read-only profile or full disk: keep working with the values in memory.
            VIDEOit.Core.Diagnostics.Log.Debug("AppServices:191", caught);
        }

        SettingsChanged?.Invoke();
    }
}
