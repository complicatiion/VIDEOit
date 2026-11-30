using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace VIDEOit.Platform.Windows.Shell;

/// <summary>A task of the taskbar jump list (right-click on the VIDEOit button).</summary>
public sealed record JumpTask(string Title, string Arguments, int IconIndex = 0);

/// <summary>
/// Taskbar jump list with tasks (full screen, full screen with taskbar, kiosk …). The tasks start VIDEOit with <c>--reuse</c>, so
/// the running window takes them over. Classic COM (ICustomDestinationList + IShellLink); failures are logged and ignored.
/// </summary>
public static class JumpList
{
    private static readonly PropertyKey TitleKey = new(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);

    public static void SetTasks(string exe, IReadOnlyList<JumpTask> tasks)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var list = (ICustomDestinationList)new CDestinationList();
            list.BeginList(out _, typeof(IObjectArray).GUID, out _);
            var collection = (IObjectCollection)new CEnumerableObjectCollection();
            foreach (var task in tasks)
            {
                var link = (IShellLinkW)new CShellLink();
                link.SetPath(exe);
                link.SetArguments(task.Arguments);
                link.SetIconLocation(exe, task.IconIndex);
                var store = (IPropertyStore)link;
                var key = TitleKey;
                var value = new PropVariant(task.Title);
                store.SetValue(ref key, ref value);
                store.Commit();
                value.Dispose();
                collection.AddObject(link);
            }

            list.AddUserTasks((IObjectArray)collection);
            list.CommitList();
        }
        catch (Exception e)
        {
            Core.Diagnostics.Log.Info("Jump list: " + e.Message);
        }
    }

    [ComImport, Guid("77f10cf0-3db5-4966-b520-b7c54fd35ed6")]
    private class CDestinationList;

    [ComImport, Guid("2d3468c1-36a7-43b6-ac24-d3f02fd9607a")]
    private class CEnumerableObjectCollection;

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("6332debf-87b5-4670-90c0-5e57b408a49e")]
    private interface ICustomDestinationList
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);

        void BeginList(out uint minSlots, [In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object removed);

        void AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string category, IObjectArray items);

        void AppendKnownCategory(int category);

        void AddUserTasks(IObjectArray tasks);

        void CommitList();

        void GetRemovedDestinations([In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object removed);

        void DeleteList([MarshalAs(UnmanagedType.LPWStr)] string? appId);

        void AbortList();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9")]
    private interface IObjectArray
    {
        void GetCount(out uint count);

        void GetAt(uint index, [In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object obj);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5632b1a4-e38a-400a-928a-d4cd63230295")]
    private interface IObjectCollection
    {
        void GetCount(out uint count);

        void GetAt(uint index, [In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object obj);

        void AddObject([MarshalAs(UnmanagedType.Interface)] object obj);

        void AddFromArray(IObjectArray source);

        void RemoveObjectAt(uint index);

        void Clear();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int max, IntPtr findData, uint flags);

        void GetIDList(out IntPtr idl);

        void SetIDList(IntPtr idl);

        void GetDescription(IntPtr name, int max);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetWorkingDirectory(IntPtr dir, int max);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);

        void GetArguments(IntPtr args, int max);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);

        void GetHotkey(out short hotkey);

        void SetHotkey(short hotkey);

        void GetShowCmd(out int cmd);

        void SetShowCmd(int cmd);

        void GetIconLocation(IntPtr path, int max, out int icon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);

        void Resolve(IntPtr hwnd, uint flags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        void GetCount(out uint count);

        void GetAt(uint index, out PropertyKey key);

        void GetValue(ref PropertyKey key, out PropVariant value);

        void SetValue(ref PropertyKey key, ref PropVariant value);

        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid fmtid, uint pid)
    {
        public Guid FormatId = fmtid;
        public uint PropertyId = pid;
    }

    /// <summary>PROPVARIANT holding a string (VT_LPWSTR).</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant : IDisposable
    {
        [FieldOffset(0)]
        private ushort _vt;

        [FieldOffset(8)]
        private IntPtr _pointer;

        [FieldOffset(16)]
        private IntPtr _pad;

        public PropVariant(string value)
        {
            _vt = 31; // VT_LPWSTR
            _pointer = Marshal.StringToCoTaskMemUni(value);
            _pad = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_pointer != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(_pointer);
                _pointer = IntPtr.Zero;
            }
        }
    }
}
