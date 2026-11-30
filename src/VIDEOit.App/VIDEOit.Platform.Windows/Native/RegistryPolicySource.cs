using Microsoft.Win32;
using VIDEOit.Core.Settings;

namespace VIDEOit.Platform.Windows.Native;

/// <summary>
/// Administrator policies: values under HKLM\Software\Policies\VIDEOit (machine, wins) and HKCU\Software\Policies\VIDEOit
/// (user GPO). The value names are the setting names (Theme, UseWindowsAccent, CacheLimitMB …) – see docs/nfo/INSTALL.md.
/// </summary>
public sealed class RegistryPolicySource : IPolicySource
{
    public const string KeyPath = @"Software\Policies\VIDEOit";

    public IReadOnlyDictionary<string, object> Read()
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows())
        {
            return result;
        }

        // User first, machine afterwards (overwrites).
        ReadInto(Registry.CurrentUser, result);
        ReadInto(Registry.LocalMachine, result);
        return result;
    }

    private static void ReadInto(RegistryKey root, Dictionary<string, object> target)
    {
        try
        {
            using var key = root.OpenSubKey(KeyPath);
            if (key is null)
            {
                return;
            }

            foreach (var name in key.GetValueNames())
            {
                if (key.GetValue(name) is { } value and (string or int or long))
                {
                    target[name] = value;
                }
            }
        }
        catch (Exception caught)
        {
            // No access – no policy.
            VIDEOit.Core.Diagnostics.Log.Debug("RegistryPolicySource:46", caught);
        }
    }
}
