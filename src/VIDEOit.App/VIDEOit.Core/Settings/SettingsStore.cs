using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using VIDEOit.Core.Storage;

namespace VIDEOit.Core.Settings;

/// <summary>Source of administrator policies (registry on Windows).</summary>
public interface IPolicySource
{
    /// <summary>Setting name → value (string, int, bool). Unknown names are ignored.</summary>
    IReadOnlyDictionary<string, object> Read();
}

/// <summary>
/// Settings in layers, each later layer wins:
/// built-in defaults → machine defaults.json (%ProgramData%, setup "for all users") → user defaults.json (setup "just for me")
/// → settings.json of the user → policies (locked, cannot be changed in the app).
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly Dictionary<string, PropertyInfo> Properties = typeof(AppSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is null)
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    private readonly AppPaths _paths;
    private readonly IPolicySource? _policies;

    public SettingsStore(AppPaths paths, IPolicySource? policies = null)
    {
        _paths = paths;
        _policies = policies;
    }

    /// <summary>Names of all settings (= policy value names).</summary>
    public static IReadOnlyCollection<string> Names => Properties.Keys;

    /// <summary>
    /// Converts a settings file of an older layout to the current one. Files without "SchemaVersion" come from
    /// 0.0.1 – 0.0.3 (schema 0): "Language": "System" meant automatic and becomes null (= Auto).
    /// </summary>
    private static JsonObject? Migrate(JsonObject? user)
    {
        if (user is null)
        {
            return null;
        }

        var schema = user.TryGetPropertyValue("SchemaVersion", out var v) && v is JsonValue value && value.TryGetValue<int>(out var n) ? n : 0;
        if (schema < 1 && user.TryGetPropertyValue("Language", out var language) &&
            language?.GetValueKind() == JsonValueKind.String && language.GetValue<string>() is "System" or "system" or "auto")
        {
            user["Language"] = null;
        }

        // Schema 2 (0.0.7): hover hints after 0.75 s instead of the old default 1.5 s – once, a value set later (or by a policy) stays.
        if (schema < 2 && user.TryGetPropertyValue("TooltipDelay", out var tip) && tip is JsonValue tv &&
            tv.TryGetValue<int>(out var delay) && delay == 1500)
        {
            user["TooltipDelay"] = 750;
        }

        // Schema 3 (0.0.9): files open in the running window by default – the old default "new window" is moved once.
        if (schema < 3 && user.TryGetPropertyValue("ReuseWindow", out var reuse) && reuse is JsonValue rv && rv.TryGetValue<bool>(out var r) && !r)
        {
            user["ReuseWindow"] = true;
        }

        // Schema 2 (0.0.7): the old default of 3 s for hiding the full screen controls becomes the new default of 5 s.
        if (schema < 2 && user.TryGetPropertyValue("HideControlsAfter", out var hide) && hide is JsonValue hv &&
            hv.TryGetValue<int>(out var seconds) && seconds == 3)
        {
            user["HideControlsAfter"] = 5;
        }

        user["SchemaVersion"] = AppSettings.CurrentSchema;
        return user;
    }

    public AppSettings Load()
    {
        var merged = JsonSerializer.SerializeToNode(new AppSettings(), Json)!.AsObject();
        Merge(merged, ReadObject(_paths.MachineDefaultsFile));
        Merge(merged, ReadObject(_paths.UserDefaultsFile));
        Merge(merged, Migrate(ReadObject(_paths.UserSettingsFile)));

        var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_policies is not null)
        {
            IReadOnlyDictionary<string, object> policy;
            try
            {
                policy = _policies.Read();
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("SettingsStore:91", caught);
                policy = new Dictionary<string, object>();
            }

            foreach (var (name, value) in policy)
            {
                if (!Properties.TryGetValue(name, out var property) || ToNode(value, property.PropertyType) is not { } node)
                {
                    continue;
                }

                merged[property.Name] = node;
                locked.Add(property.Name);
            }
        }

        AppSettings settings;
        try
        {
            settings = merged.Deserialize<AppSettings>(Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            settings = new AppSettings();
        }

        Sanitize(settings);
        settings.Locked = locked;
        return settings;
    }

    /// <summary>Writes the user's settings (locked values are left out so a lifted policy restores the user's choice).</summary>
    public void Save(AppSettings settings) => Save(settings, null);

    /// <summary>
    /// Several VIDEOit windows run as separate processes and share one settings.json. With a <paramref name="baseline"/> (the values
    /// this process loaded or saved last) only the settings that changed since then are written on top of the current file –
    /// a window that only stores its size does not undo what another window changed on the settings page.
    /// </summary>
    public void Save(AppSettings settings, AppSettings? baseline)
    {
        // Several windows (processes) save at the same time: read-merge-write under one lock, no change of another window is lost.
        Directory.CreateDirectory(_paths.UserData);
        using var fileLock = Files.FileLock.Acquire(_paths.UserSettingsFile);
        var node = JsonSerializer.SerializeToNode(settings, Json)!.AsObject();
        var previous = ReadObject(_paths.UserSettingsFile);
        if (baseline is not null && previous is not null)
        {
            var before = JsonSerializer.SerializeToNode(baseline, Json)!.AsObject();
            var merged = previous.DeepClone().AsObject();
            foreach (var (key, value) in node)
            {
                if (!JsonNode.DeepEquals(value, before[key]))
                {
                    merged[key] = value?.DeepClone();
                }
            }

            node = merged;
        }

        // A written file always has the current layout – otherwise the next load would migrate it again.
        node["SchemaVersion"] = AppSettings.CurrentSchema;

        foreach (var name in settings.Locked)
        {
            if (Properties.TryGetValue(name, out var property))
            {
                if (previous?[property.Name] is { } kept)
                {
                    node[property.Name] = kept.DeepClone();
                }
                else
                {
                    node.Remove(property.Name);
                }
            }
        }

        Directory.CreateDirectory(_paths.UserData);
        var text = node.ToJsonString(Json);
        var temp = _paths.UserSettingsFile + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, _paths.UserSettingsFile, overwrite: true);
    }

    /// <summary>Clamps values that came from files or policies into their valid range.</summary>
    internal static void Sanitize(AppSettings s)
    {
        s.Theme = One(s.Theme, ThemeModes.System, ThemeModes.Dark, ThemeModes.Light, ThemeModes.MicaDark, ThemeModes.MicaLight);
        s.TrimExportMode = One(s.TrimExportMode, TrimModes.Fast, TrimModes.Exact);
        s.MouseWheel = string.Equals(s.MouseWheel, WheelModes.Seek, StringComparison.OrdinalIgnoreCase) ? WheelModes.Seek : WheelModes.Volume;
        s.HardwareAcceleration = One(s.HardwareAcceleration, HardwareModes.Auto, HardwareModes.Off);
        s.HardwareDecoding = One(s.HardwareDecoding, HardwareModes.Auto, HardwareModes.Off);
        s.Renderer = One(s.Renderer, RendererModes.Auto, RendererModes.Software);
        if (string.Equals(s.EndAction, EndActions.Repeat, StringComparison.OrdinalIgnoreCase))
        {
            // Up to 0.0.3 "repeat" was an end action; since 0.0.4 it is the repeat button.
            s.Repeat = s.DefaultRepeat = true;
        }

        s.EndAction = One(s.EndAction, EndActions.Stop, EndActions.Next, EndActions.Close);
        s.PlayOrder = One(s.PlayOrder, "Off", "Linear", "Shuffle");
        s.TooltipDelay = Math.Clamp(s.TooltipDelay, 0, 5000);
        s.GallerySort = One(s.GallerySort, "Name", "Date", "Size", "Type");
        s.GalleryFilter = One(s.GalleryFilter, "All", "Unwatched", "Started", "Watched");
        s.GalleryTileSize = Math.Clamp(s.GalleryTileSize, 140, 420);
        s.PipSize = PipSizes.All.FirstOrDefault(v => string.Equals(v, s.PipSize, StringComparison.OrdinalIgnoreCase)) ?? PipSizes.Medium;
        s.PipCorner = One(s.PipCorner, Corners.BottomRight, Corners.BottomLeft, Corners.TopRight, Corners.TopLeft);
        s.PipControls = One(s.PipControls, PipControlModes.Hover, PipControlModes.Always, PipControlModes.Never);
        s.PipHoverOpacity = Math.Clamp(s.PipHoverOpacity, 30, 90);
        s.FullScreenMode = One(s.FullScreenMode, FullScreenModes.Cover, FullScreenModes.KeepTaskbar);
        s.KioskLogoCorner = One(s.KioskLogoCorner, Corners.TopRight, Corners.TopLeft, Corners.BottomLeft, Corners.BottomRight);
        s.KioskLogoSize = Math.Clamp(s.KioskLogoSize, 3, 40);
        s.KioskLogoOpacity = Math.Clamp(s.KioskLogoOpacity, 10, 100);
        s.KioskSource ??= "";
        s.KioskLogo ??= "";
        s.SeekStep = Math.Clamp(s.SeekStep, 1, 600);
        s.SeekStepLarge = Math.Clamp(s.SeekStepLarge, 2, 3600);
        if (s.PipWidth is < 160 or > 4000 || s.PipHeight is < 90 or > 4000)
        {
            s.PipWidth = s.PipHeight = s.PipX = s.PipY = -1;
        }
        s.DefaultPlayOrder = One(s.DefaultPlayOrder, "Off", "Linear", "Shuffle");
        s.MaxVolume = s.MaxVolume >= 175 ? 200 : s.MaxVolume >= 125 ? 150 : 100;
        s.ThumbnailCacheMB = Math.Clamp(s.ThumbnailCacheMB, 32, 16384);
        s.EqualizerGains = Audio.AudioEffects.FormatGains(Audio.AudioEffects.ParseGains(s.EqualizerGains));
        s.GalleryFolder = (s.GalleryFolder ?? "").Trim();
        s.StillFormat = string.Equals(s.StillFormat, "jpg", StringComparison.OrdinalIgnoreCase) || string.Equals(s.StillFormat, "jpeg", StringComparison.OrdinalIgnoreCase) ? "jpg" : "png";
        s.SortMode = s.SortMode switch
        {
            _ when string.Equals(s.SortMode, SortModes.Date, StringComparison.OrdinalIgnoreCase) => SortModes.Date,
            _ when string.Equals(s.SortMode, SortModes.Size, StringComparison.OrdinalIgnoreCase) => SortModes.Size,
            _ when string.Equals(s.SortMode, SortModes.Type, StringComparison.OrdinalIgnoreCase) => SortModes.Type,
            _ => SortModes.Name
        };
        if (string.Equals(s.Language, "auto", StringComparison.OrdinalIgnoreCase) || string.Equals(s.Language, "system", StringComparison.OrdinalIgnoreCase))
        {
            s.Language = null; // automatic = Windows display language
        }
        else if (s.Language is not null && s.Language is not ("en" or "de"))
        {
            s.Language = s.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
        }

        s.Volume = Math.Clamp(s.Volume, 0, s.MaxVolume);
        s.SubtitleScale = Math.Clamp(s.SubtitleScale, 50, 300);
        s.HideControlsAfter = Math.Clamp(s.HideControlsAfter, 0, 60);
        s.SoftwareMaxHeight = s.SoftwareMaxHeight <= 0 ? 0 : Math.Clamp(s.SoftwareMaxHeight, 240, 4320);
        s.CacheMB = Math.Clamp(s.CacheMB, 8, 2048);
        s.AudioLanguages = CleanLanguages(s.AudioLanguages);
        s.SubtitleLanguages = CleanLanguages(s.SubtitleLanguages);
        s.WindowWidth = double.IsFinite(s.WindowWidth) && s.WindowWidth >= 640 ? Math.Min(s.WindowWidth, 20000) : 0;
        s.WindowHeight = double.IsFinite(s.WindowHeight) && s.WindowHeight >= 420 ? Math.Min(s.WindowHeight, 20000) : 0;
        if (Files.CopyNaming.Validate(s.CopySuffix) != Files.SuffixProblem.None)
        {
            s.CopySuffix = "_copy";
        }
    }

    /// <summary>Case-insensitive match against the allowed values; anything else becomes the first (default) value.</summary>
    private static string One(string? value, params string[] allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value, StringComparison.OrdinalIgnoreCase)) ?? allowed[0];

    /// <summary>"de, EN;fr" → "de,en,fr" (letters only, 2–3 characters each, at most 8).</summary>
    public static string CleanLanguages(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant())
            .Where(p => p.Length is 2 or 3 && p.All(char.IsAsciiLetter))
            .Distinct()
            .Take(8);
        return string.Join(',', parts);
    }

    private static void Merge(JsonObject target, JsonObject? layer)
    {
        if (layer is null)
        {
            return;
        }

        foreach (var (key, value) in layer)
        {
            if (Properties.TryGetValue(key, out var property) && value is not null)
            {
                target[property.Name] = value.DeepClone();
            }
        }
    }

    private static JsonObject? ReadObject(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) as JsonObject;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("SettingsStore:304", caught);
            // A broken file must never stop the app: that layer is skipped.
            return null;
        }
    }

    /// <summary>Converts a registry value (REG_SZ / REG_DWORD) into the JSON type of the setting.</summary>
    internal static JsonNode? ToNode(object value, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        try
        {
            if (type == typeof(bool))
            {
                return value switch
                {
                    bool b => JsonValue.Create(b),
                    int i => JsonValue.Create(i != 0),
                    long l => JsonValue.Create(l != 0),
                    string s when bool.TryParse(s, out var b) => JsonValue.Create(b),
                    string s when int.TryParse(s, out var i) => JsonValue.Create(i != 0),
                    _ => null
                };
            }

            if (type == typeof(int))
            {
                return value switch
                {
                    int i => JsonValue.Create(i),
                    long l => JsonValue.Create((int)Math.Clamp(l, int.MinValue, int.MaxValue)),
                    string s when int.TryParse(s, out var i) => JsonValue.Create(i),
                    _ => null
                };
            }

            if (type == typeof(double))
            {
                return value switch
                {
                    int i => JsonValue.Create((double)i),
                    long l => JsonValue.Create((double)l),
                    string s when double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) => JsonValue.Create(d),
                    _ => null
                };
            }

            if (type == typeof(string))
            {
                return JsonValue.Create(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("SettingsStore:357", caught);
        }

        return null;
    }
}
