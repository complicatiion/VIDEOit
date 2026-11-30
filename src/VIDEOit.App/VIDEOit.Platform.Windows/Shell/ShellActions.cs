using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VIDEOit.Platform.Windows.Shell;

/// <summary>Explorer integration: recycle bin, "Open with", show in folder, print, wallpaper, Windows settings.</summary>
public static class ShellActions
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;
    private const ushort FofWantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr Hwnd;
        public uint Func;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct op);

    /// <summary>
    /// Moves files to the recycle bin. Where there is none (network share, removable drive), Windows asks before deleting
    /// permanently (FOF_WANTNUKEWARNING). Returns false if the user cancelled or an error occurred.
    /// </summary>
    public static bool MoveToRecycleBin(IntPtr owner, IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0)
        {
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            foreach (var p in list)
            {
                File.Delete(p);
            }

            return true;
        }

        var op = new ShFileOpStruct
        {
            Hwnd = owner,
            Func = FoDelete,
            From = string.Join('\0', list) + "\0\0",
            Flags = (ushort)(FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofWantNukeWarning)
        };
        var result = SHFileOperation(ref op);
        return result == 0 && !op.AnyOperationsAborted && list.All(p => !File.Exists(p));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenAsInfo
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string File;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Class;
        public int Flags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHOpenWithDialog(IntPtr parent, ref OpenAsInfo info);

    /// <summary>The Windows "Open with" dialog for a file.</summary>
    public static void OpenWith(IntPtr owner, string path)
    {
        // OAIF_ALLOW_REGISTRATION | OAIF_EXEC
        var info = new OpenAsInfo { File = path, Flags = 0x1 | 0x4 };
        if (SHOpenWithDialog(owner, ref info) < 0)
        {
            Start("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}");
        }
    }

    /// <summary>Opens Explorer with the file selected.</summary>
    public static void ShowInExplorer(string path) => Start("explorer.exe", $"/select,\"{path}\"");

    public static void OpenFolder(string folder) => Start("explorer.exe", $"\"{folder}\"");

    /// <summary>Windows Settings › Apps › Default apps (the only place to make VIDEOit the default player).</summary>
    public static void OpenDefaultAppsSettings() => OpenUri("ms-settings:defaultapps");

    public static void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("ShellActions:101", caught);
        }
    }

    private static void Start(string file, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true });
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("ShellActions:112", caught);
        }
    }
}
