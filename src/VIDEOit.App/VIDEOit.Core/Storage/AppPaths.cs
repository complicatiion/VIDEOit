namespace VIDEOit.Core.Storage;

/// <summary>
/// Where VIDEOit keeps its data. Installed: settings and resume positions roam with the user profile (%AppData%), the cache and
/// logs stay local (%LocalAppData%, exclude it from UPM/FSLogix sync), machine-wide defaults come from %ProgramData% (written
/// by the setup or an administrator). Portable (marker file next to the exe): everything in .\data.
/// </summary>
public sealed class AppPaths
{
    public const string AppName = "VIDEOit";
    public const string PortableMarker = "VIDEOit.portable";

    public bool Portable { get; }

    /// <summary>settings.json, positions.json and the per-user defaults.json of a "just for me" installation.</summary>
    public string UserData { get; }

    /// <summary>Disposable data (temporary files of exports).</summary>
    public string Cache { get; }

    /// <summary>Machine-wide defaults.json (setup, administrator).</summary>
    public string MachineData { get; }

    public string UserSettingsFile => Path.Combine(UserData, "settings.json");

    /// <summary>Last playback position per file ("continue where I stopped").</summary>
    public string ResumeFile => Path.Combine(UserData, "positions.json");

    public string UserDefaultsFile => Path.Combine(UserData, "defaults.json");

    public string MachineDefaultsFile => Path.Combine(MachineData, "defaults.json");

    public string TempFolder => Path.Combine(Cache, "temp");

    /// <summary>Error log (%LocalAppData%\VIDEOit\Logs, portable: .\data\logs) – local, never roams.</summary>
    public string Logs => Path.Combine(Path.GetDirectoryName(Cache) ?? Cache, Portable ? "logs" : "Logs");

    private AppPaths(bool portable, string userData, string cache, string machineData)
    {
        Portable = portable;
        UserData = userData;
        Cache = cache;
        MachineData = machineData;
    }

    /// <summary>Paths for the running app (portable when the marker file sits next to the executable).</summary>
    public static AppPaths Detect(string? appDirectory = null)
    {
        appDirectory ??= AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(appDirectory, PortableMarker)))
        {
            var data = Path.Combine(appDirectory, "data");
            return new AppPaths(true, data, Path.Combine(data, "cache"), Path.Combine(data, "machine"));
        }

        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        // Never relative paths (service accounts or broken profiles can return empty folders).
        var fallback = Path.Combine(Path.GetTempPath(), AppName);
        roaming = string.IsNullOrEmpty(roaming) ? fallback : roaming;
        local = string.IsNullOrEmpty(local) ? fallback : local;
        common = string.IsNullOrEmpty(common) ? fallback : common;
        return new AppPaths(false, Path.Combine(roaming, AppName), Path.Combine(local, AppName, "Cache"), Path.Combine(common, AppName));
    }

    /// <summary>Explicit locations (tests).</summary>
    public static AppPaths ForRoot(string root) =>
        new(true, Path.Combine(root, "user"), Path.Combine(root, "cache"), Path.Combine(root, "machine"));
}
