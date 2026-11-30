using System.Runtime.InteropServices;

namespace VIDEOit.Platform.Windows.Native;

public enum MediaButton
{
    Play = 0,
    Pause = 1,
    Stop = 2,
    FastForward = 4,
    Rewind = 5,
    Next = 6,
    Previous = 7
}

/// <summary>
/// Windows media controls (SystemMediaTransportControls) for a desktop window: media keys of keyboards, Bluetooth remotes and
/// headsets work while VIDEOit is in the background, and the Windows media overlay shows the title. Plain COM through the WinRT
/// ABI (no Windows SDK projection): ISystemMediaTransportControlsInterop.GetForWindow, a few property setters and one
/// ButtonPressed delegate. Every failure only switches the feature off.
/// </summary>
public sealed unsafe class MediaControls : IDisposable
{
    private static readonly Guid IidInterop = new("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
    private static readonly Guid IidSmtc = new("99fa3ff4-1742-42a6-902e-087d41f965ec");
    private static readonly Guid IidVideoProperties = new("5609fdb1-5d2d-4872-8170-45dee5bc2f5c");
    private static readonly Guid IidButtonArgs = new("b7f47116-a56f-4dc8-9e11-92031f4a87c2");

    // TypedEventHandler<SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs>
    private static readonly Guid IidButtonHandler = new("0557e996-7b23-5bae-aa81-ea0d671143a4");
    private static readonly Guid IidUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IidAgile = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");

    private IntPtr _smtc;
    private IntPtr _updater;
    private long _token;
    private IntPtr _handler;
    private GCHandle _self;

    private MediaControls()
    {
    }

    /// <summary>Raised on a thread of Windows – marshal to the UI thread.</summary>
    public event Action<MediaButton>? ButtonPressed;

    /// <summary>Media controls for the window, or null (older Windows, no WinRT, any error).</summary>
    public static MediaControls? TryCreate(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10) || hwnd == IntPtr.Zero)
        {
            return null;
        }

        var mc = new MediaControls();
        try
        {
            if (!mc.Init(hwnd))
            {
                mc.Dispose();
                return null;
            }

            return mc;
        }
        catch (Exception e)
        {
            Core.Diagnostics.Log.Info("Media controls not available: " + e.Message);
            mc.Dispose();
            return null;
        }
    }

    private bool Init(IntPtr hwnd)
    {
        var cls = HString.Create("Windows.Media.SystemMediaTransportControls");
        IntPtr interop;
        try
        {
            var iid = IidInterop;
            if (RoGetActivationFactory(cls, &iid, &interop) < 0 || interop == IntPtr.Zero)
            {
                return false;
            }
        }
        finally
        {
            HString.Delete(cls);
        }

        try
        {
            // IInspectable (6) + GetForWindow
            var iid = IidSmtc;
            IntPtr smtc;
            var getForWindow = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)Slot(interop, 6);
            if (getForWindow(interop, hwnd, &iid, &smtc) < 0 || smtc == IntPtr.Zero)
            {
                return false;
            }

            _smtc = smtc;
        }
        finally
        {
            Marshal.Release(interop);
        }

        SetBool(11, true); // IsEnabled
        SetBool(13, true); // IsPlayEnabled
        SetBool(17, true); // IsPauseEnabled
        SetBool(15, true); // IsStopEnabled
        SetBool(25, true); // IsPreviousEnabled
        SetBool(27, true); // IsNextEnabled

        IntPtr updater;
        var getUpdater = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(_smtc, 8);
        if (getUpdater(_smtc, &updater) >= 0)
        {
            _updater = updater;
            // MediaPlaybackType.Video = 2
            ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(_updater, 7))(_updater, 2);
        }

        // ButtonPressed: a tiny COM object with IUnknown + Invoke.
        _self = GCHandle.Alloc(this);
        _handler = HandlerObject.Create(GCHandle.ToIntPtr(_self));
        long token;
        var add = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, long*, int>)Slot(_smtc, 32);
        if (add(_smtc, _handler, &token) >= 0)
        {
            _token = token;
        }

        return true;
    }

    /// <summary>Playing / paused / stopped for the overlay and the play-pause key.</summary>
    public void SetState(bool hasFile, bool playing)
    {
        if (_smtc == IntPtr.Zero)
        {
            return;
        }

        // MediaPlaybackStatus: Closed 0, Stopped 2, Playing 3, Paused 4
        var status = !hasFile ? 0 : playing ? 3 : 4;
        ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(_smtc, 7))(_smtc, status);
    }

    /// <summary>Title in the Windows media overlay.</summary>
    public void SetTitle(string? title)
    {
        if (_updater == IntPtr.Zero)
        {
            return;
        }

        try
        {
            IntPtr video;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(_updater, 13))(_updater, &video) >= 0 && video != IntPtr.Zero)
            {
                var h = HString.Create(title ?? "");
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(video, 7))(video, h);
                HString.Delete(h);
                Marshal.Release(video);
            }

            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(_updater, 17))(_updater); // Update
        }
        catch (Exception e)
        {
            Core.Diagnostics.Log.Info("Media controls title: " + e.Message);
        }
    }

    private void SetBool(int slot, bool value) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Slot(_smtc, slot))(_smtc, value ? (byte)1 : (byte)0);

    private static IntPtr Slot(IntPtr obj, int index) => (*(IntPtr**)obj)[index];

    private void OnButton(IntPtr args)
    {
        var iid = IidButtonArgs;
        if (Marshal.QueryInterface(args, in iid, out var a) < 0)
        {
            return;
        }

        try
        {
            int button;
            if (((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(a, 6))(a, &button) >= 0 && Enum.IsDefined(typeof(MediaButton), button))
            {
                ButtonPressed?.Invoke((MediaButton)button);
            }
        }
        finally
        {
            Marshal.Release(a);
        }
    }

    public void Dispose()
    {
        try
        {
            if (_smtc != IntPtr.Zero && _token != 0)
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Slot(_smtc, 33))(_smtc, _token);
            }

            if (_smtc != IntPtr.Zero)
            {
                SetBool(11, false);
            }
        }
        catch (Exception caught)
        {
            // best effort
            VIDEOit.Core.Diagnostics.Log.Debug("MediaControls:219", caught);
        }

        if (_updater != IntPtr.Zero)
        {
            Marshal.Release(_updater);
            _updater = IntPtr.Zero;
        }

        if (_smtc != IntPtr.Zero)
        {
            Marshal.Release(_smtc);
            _smtc = IntPtr.Zero;
        }

        if (_handler != IntPtr.Zero)
        {
            Marshal.Release(_handler);
            _handler = IntPtr.Zero;
        }

        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr classId, Guid* iid, IntPtr* factory);

    private static class HString
    {
        [DllImport("combase.dll", ExactSpelling = true)]
        private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string source, int length, out IntPtr hstring);

        [DllImport("combase.dll", ExactSpelling = true)]
        private static extern int WindowsDeleteString(IntPtr hstring);

        public static IntPtr Create(string s) => WindowsCreateString(s, s.Length, out var h) >= 0 ? h : IntPtr.Zero;

        public static void Delete(IntPtr h)
        {
            if (h != IntPtr.Zero)
            {
                WindowsDeleteString(h);
            }
        }
    }

    /// <summary>The ButtonPressed delegate as a hand-made COM object: vtable QueryInterface, AddRef, Release, Invoke.</summary>
    private static class HandlerObject
    {
        private static readonly IntPtr VTable = CreateVTable();

        private struct Instance
        {
            public IntPtr VTable;
            public int RefCount;
            public IntPtr Owner;
        }

        private static IntPtr CreateVTable()
        {
            var vt = (IntPtr*)NativeMemory.Alloc(4, (nuint)sizeof(IntPtr));
            vt[0] = (IntPtr)(delegate* unmanaged[Stdcall]<Instance*, Guid*, IntPtr*, int>)&QueryInterface;
            vt[1] = (IntPtr)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
            vt[2] = (IntPtr)(delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
            vt[3] = (IntPtr)(delegate* unmanaged[Stdcall]<Instance*, IntPtr, IntPtr, int>)&Invoke;
            return (IntPtr)vt;
        }

        public static IntPtr Create(IntPtr owner)
        {
            var p = (Instance*)NativeMemory.Alloc((nuint)sizeof(Instance));
            p->VTable = VTable;
            p->RefCount = 1;
            p->Owner = owner;
            return (IntPtr)p;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
        private static int QueryInterface(Instance* self, Guid* iid, IntPtr* result)
        {
            if (*iid == IidUnknown || *iid == IidAgile || *iid == IidButtonHandler)
            {
                Interlocked.Increment(ref self->RefCount);
                *result = (IntPtr)self;
                return 0;
            }

            *result = IntPtr.Zero;
            return unchecked((int)0x80004002); // E_NOINTERFACE
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
        private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->RefCount);

        [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
        private static uint Release(Instance* self)
        {
            var n = Interlocked.Decrement(ref self->RefCount);
            if (n == 0)
            {
                NativeMemory.Free(self);
            }

            return (uint)n;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
        private static int Invoke(Instance* self, IntPtr sender, IntPtr args)
        {
            try
            {
                if (GCHandle.FromIntPtr(self->Owner).Target is MediaControls owner)
                {
                    owner.OnButton(args);
                }
            }
            catch (Exception caught)
            {
                // never throw into Windows
                VIDEOit.Core.Diagnostics.Log.Debug("MediaControls:340", caught);
            }

            return 0;
        }
    }
}
