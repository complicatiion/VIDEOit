using System.Reflection;
using System.Runtime.InteropServices;

namespace VIDEOit.Engine.Mpv;

/// <summary>
/// Minimal binding of the libmpv client API (client.h) and render API (render.h, render_gl.h).
/// The library is loaded from the app folder: libmpv-2.dll (Windows, GPL build shipped with the setup, replaceable) or libmpv.so.2 (Linux, tests).
/// Only the calls VIDEOit needs; every string crosses as UTF-8.
/// </summary>
internal static unsafe partial class MpvNative
{
    public const string Library = "mpv";

    // ------------------------------------------------------------------------------ formats, events, errors
    public const int FormatNone = 0;
    public const int FormatString = 1;
    public const int FormatFlag = 3;
    public const int FormatInt64 = 4;
    public const int FormatDouble = 5;
    public const int FormatNode = 6;

    public const int EventNone = 0;
    public const int EventShutdown = 1;
    public const int EventLogMessage = 2;
    public const int EventGetPropertyReply = 3;
    public const int EventSetPropertyReply = 4;
    public const int EventCommandReply = 5;
    public const int EventStartFile = 6;
    public const int EventEndFile = 7;
    public const int EventFileLoaded = 8;
    public const int EventIdle = 11;
    public const int EventVideoReconfig = 17;
    public const int EventAudioReconfig = 18;
    public const int EventSeek = 20;
    public const int EventPlaybackRestart = 21;
    public const int EventPropertyChange = 22;

    public const int EndFileEof = 0;
    public const int EndFileStop = 2;
    public const int EndFileQuit = 3;
    public const int EndFileError = 4;
    public const int EndFileRedirect = 5;

    // ------------------------------------------------------------------------------ render API
    public const int RenderParamInvalid = 0;
    public const int RenderParamApiType = 1;
    public const int RenderParamOpenGlInitParams = 2;
    public const int RenderParamOpenGlFbo = 3;
    public const int RenderParamFlipY = 4;
    public const int RenderParamAdvancedControl = 10;
    public const int RenderParamBlockForTargetTime = 12;
    public const int RenderParamSwSize = 17;
    public const int RenderParamSwFormat = 18;
    public const int RenderParamSwStride = 19;
    public const int RenderParamSwPointer = 20;

    public const ulong RenderUpdateFrame = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EndFileData
    {
        public int Reason;
        public int Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventLog
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
        public int LogLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderParam
    {
        public int Type;
        public IntPtr Data;

        public RenderParam(int type, IntPtr data)
        {
            Type = type;
            Data = data;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlInitParams
    {
        public IntPtr GetProcAddress;
        public IntPtr GetProcAddressCtx;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlFbo
    {
        public int Fbo;
        public int W;
        public int H;
        public int InternalFormat;
    }

    static MpvNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(MpvNative).Assembly, Resolve);
    }

    /// <summary>Path of the loaded library (diagnostics), null until the first call.</summary>
    public static string? LoadedFrom { get; private set; }

    /// <summary>Extra file names or full paths tried first (tests, portable setups).</summary>
    public static string? Override { get; set; }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Library)
        {
            return IntPtr.Zero;
        }

        var dir = AppContext.BaseDirectory;
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(Override))
        {
            candidates.Add(Override);
        }

        if (OperatingSystem.IsWindows())
        {
            // Own folder only: never pick up a foreign libmpv from PATH (other players, GPL builds).
            candidates.Add(Path.Combine(dir, "libmpv-2.dll"));
            candidates.Add(Path.Combine(dir, "mpv-2.dll"));
            candidates.Add(Path.Combine(dir, "mpv", "libmpv-2.dll"));
        }
        else
        {
            candidates.Add(Path.Combine(dir, "libmpv.so.2"));
            candidates.Add("libmpv.so.2");
            candidates.Add("libmpv.so");
        }

        foreach (var c in candidates)
        {
            if (NativeLibrary.TryLoad(c, out var handle))
            {
                LoadedFrom = c;
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    [LibraryImport(Library, EntryPoint = "mpv_client_api_version")]
    public static partial ulong ClientApiVersion();

    [LibraryImport(Library, EntryPoint = "mpv_create")]
    public static partial IntPtr Create();

    [LibraryImport(Library, EntryPoint = "mpv_initialize")]
    public static partial int Initialize(IntPtr ctx);

    [LibraryImport(Library, EntryPoint = "mpv_terminate_destroy")]
    public static partial void TerminateDestroy(IntPtr ctx);

    [LibraryImport(Library, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetOptionString(IntPtr ctx, string name, string data);

    [LibraryImport(Library, EntryPoint = "mpv_set_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyString(IntPtr ctx, string name, string data);

    [LibraryImport(Library, EntryPoint = "mpv_set_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetProperty(IntPtr ctx, string name, int format, void* data);

    [LibraryImport(Library, EntryPoint = "mpv_get_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int GetProperty(IntPtr ctx, string name, int format, void* data);

    [LibraryImport(Library, EntryPoint = "mpv_get_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr GetPropertyString(IntPtr ctx, string name);

    [LibraryImport(Library, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ObserveProperty(IntPtr ctx, ulong userdata, string name, int format);

    [LibraryImport(Library, EntryPoint = "mpv_command")]
    public static partial int Command(IntPtr ctx, IntPtr* args);

    [LibraryImport(Library, EntryPoint = "mpv_command_async")]
    public static partial int CommandAsync(IntPtr ctx, ulong userdata, IntPtr* args);

    [LibraryImport(Library, EntryPoint = "mpv_free")]
    public static partial void Free(IntPtr data);

    [LibraryImport(Library, EntryPoint = "mpv_wait_event")]
    public static partial Event* WaitEvent(IntPtr ctx, double timeout);

    [LibraryImport(Library, EntryPoint = "mpv_wakeup")]
    public static partial void Wakeup(IntPtr ctx);

    [LibraryImport(Library, EntryPoint = "mpv_error_string")]
    public static partial IntPtr ErrorString(int error);

    [LibraryImport(Library, EntryPoint = "mpv_request_log_messages", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int RequestLogMessages(IntPtr ctx, string minLevel);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_create")]
    public static partial int RenderContextCreate(IntPtr* res, IntPtr ctx, RenderParam* parameters);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_render")]
    public static partial int RenderContextRender(IntPtr res, RenderParam* parameters);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_set_update_callback")]
    public static partial void RenderContextSetUpdateCallback(IntPtr res, IntPtr callback, IntPtr ctx);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_update")]
    public static partial ulong RenderContextUpdate(IntPtr res);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_report_swap")]
    public static partial void RenderContextReportSwap(IntPtr res);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_free")]
    public static partial void RenderContextFree(IntPtr res);

    public static string Utf8(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";

    public static string Error(int code) => code >= 0 ? "ok" : Utf8(ErrorString(code));

    /// <summary>Runs mpv_command with a NULL-terminated UTF-8 argument array.</summary>
    public static int RunCommand(IntPtr ctx, params string[] args) => WithArgs(args, p => Command(ctx, p));

    public static int RunCommandAsync(IntPtr ctx, ulong userdata, params string[] args) => WithArgs(args, p => CommandAsync(ctx, userdata, p));

    private delegate int ArgsCall(IntPtr* args);

    private static int WithArgs(string[] args, ArgsCall call)
    {
        var pointers = new IntPtr[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                pointers[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            }

            fixed (IntPtr* p = pointers)
            {
                return call(p);
            }
        }
        finally
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (pointers[i] != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(pointers[i]);
                }
            }
        }
    }
}
