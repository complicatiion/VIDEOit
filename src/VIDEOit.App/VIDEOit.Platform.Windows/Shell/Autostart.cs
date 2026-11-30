using Microsoft.Win32;

namespace VIDEOit.Platform.Windows.Shell;

/// <summary>"Start with Windows": a value in the user's Run key (no task, no service). Policies can still switch it off.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "VIDEOit";

    public static bool IsOn()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("Autostart:23", caught);
            return false;
        }
    }

    /// <summary>Writes or removes the Run value; the started window gets <c>--autostart</c> (kiosk mode starts its playback).</summary>
    public static bool Set(bool on, string exe)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (on)
            {
                key.SetValue(ValueName, $"\"{exe}\" --autostart --new-window");
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }

            return true;
        }
        catch (Exception e)
        {
            Core.Diagnostics.Log.Warn("Autostart", e);
            return false;
        }
    }
}
