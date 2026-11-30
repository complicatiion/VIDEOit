using Microsoft.Win32;

namespace VIDEOit.Platform.Windows.Shell;

/// <summary>Texts of the context menu entries (the language of whoever writes them: setup or settings).</summary>
public sealed record ShellMenuTexts(string Root, string Open, string OpenNewWindow, string OpenReuse, string OpenMuted, string OpenFullScreen, string Trim, string Info,
    string Convert, string Compress, string Still);

/// <summary>
/// "VIDEOit ▸" in the classic Explorer context menu (Windows 11: "Show more options") – static registry verbs only:
/// no shell extension DLL, no certificate, nothing locked during updates.
/// <list type="bullet">
/// <item>Per extension: <c>Software\Classes\SystemFileAssociations\.ext\shell\VIDEOit</c> with
/// <c>ExtendedSubCommandsKey</c> – independent of the default app, nothing is taken over.</item>
/// <item>The entries live once under <c>Software\Classes\VIDEOit.Menu</c>.</item>
/// <item><c>MultiSelectModel=Player</c>: shown for any number of selected files – one process (window) per file, so three
/// selected videos open side by side; with "reuse window" or "--reuse" they go into the running window instead.</item>
/// </list>
/// The setup (videoit.iss) writes exactly the same keys – keep both in sync.
/// </summary>
public static class ShellMenu
{
    public const string VerbName = "VIDEOit";
    public const string MenuKey = "VIDEOit.Menu";

    private sealed record Entry(string Name, Func<ShellMenuTexts, string> Text, string Arguments, int Group, string? Icon = null);

    private static readonly Entry[] Entries =
    [
        new("01open", t => t.Open, "\"%1\"", 0, "play"),
        new("02new", t => t.OpenNewWindow, "--new-window \"%1\"", 0),
        new("03reuse", t => t.OpenReuse, "--reuse \"%1\"", 0),
        new("10mute", t => t.OpenMuted, "--new-window --mute \"%1\"", 1),
        new("11full", t => t.OpenFullScreen, "--new-window --fullscreen \"%1\"", 1),
        new("20trim", t => t.Trim, "--new-window --trim \"%1\"", 2),
        new("21info", t => t.Info, "--new-window --info \"%1\"", 2),
        new("30convert", t => t.Convert, "--convert \"%1\"", 3),
        new("31compress", t => t.Compress, "--convert --preset web \"%1\"", 3),
        new("32still", t => t.Still, "--still \"%1\"", 3)
    ];

    /// <summary>Menu variant for an extension (one menu for all video types in this version).</summary>
    public static string VariantFor(string extension) => MenuKey;

    /// <summary>All variants with their entries – also used by the tests.</summary>
    public static IEnumerable<(string Key, IReadOnlyList<string> Entries)> Layout() =>
        [(MenuKey, Entries.Select(e => e.Name).ToList())];

    /// <summary>Command line of an entry (tests, setup sync).</summary>
    public static string ArgumentsOf(string name) => Entries.First(e => e.Name == name).Arguments;

    /// <summary>Writes (enabled) or removes the menu for the current user (HKCU). Extensions not in the list lose the entry.</summary>
    public static bool ApplyForUser(string exePath, bool enabled, IReadOnlyCollection<string> extensions, IEnumerable<string> allKnown, ShellMenuTexts texts)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            using (classes)
            {
                foreach (var ext in allKnown)
                {
                    var path = $@"SystemFileAssociations\{ext}\shell\{VerbName}";
                    if (enabled && extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    {
                        using var verb = classes.CreateSubKey(path);
                        verb.SetValue("MUIVerb", texts.Root);
                        verb.SetValue("Icon", $"\"{exePath}\",0");
                        verb.SetValue("ExtendedSubCommandsKey", VariantFor(ext));
                        verb.SetValue("MultiSelectModel", "Player");
                    }
                    else
                    {
                        classes.DeleteSubKeyTree(path, false);
                    }
                }

                foreach (var (key, names) in Layout())
                {
                    classes.DeleteSubKeyTree(key, false);
                    if (!enabled)
                    {
                        continue;
                    }

                    var group = 0;
                    foreach (var entry in Entries.Where(e => names.Contains(e.Name)))
                    {
                        var separator = entry.Group != group;
                        group = entry.Group;
                        using var verb = classes.CreateSubKey($@"{key}\shell\{entry.Name}");
                        verb.SetValue("MUIVerb", entry.Text(texts));
                        verb.SetValue("MultiSelectModel", "Player");
                        if (separator)
                        {
                            verb.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord); // ECF_SEPARATORBEFORE
                        }

                        if (entry.Icon is not null)
                        {
                            verb.SetValue("Icon", $"\"{exePath}\",0");
                        }

                        using var command = verb.CreateSubKey("command");
                        command.SetValue("", $"\"{exePath}\" {entry.Arguments}");
                    }
                }
            }

            FileAssociations.NotifyChanged();
            return true;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("ShellMenu:117", caught);
            return false;
        }
    }

    /// <summary>True when the menu is registered for the current user or the machine (setup).</summary>
    public static (bool User, bool Machine) State()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, false);
        }

        static bool Has(RegistryKey hive)
        {
            try
            {
                using var key = hive.OpenSubKey($@"Software\Classes\{MenuKey}\shell");
                return key is not null;
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("ShellMenu:138", caught);
                return false;
            }
        }

        return (Has(Registry.CurrentUser), Has(Registry.LocalMachine));
    }
}
