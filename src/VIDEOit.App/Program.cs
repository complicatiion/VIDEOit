using Avalonia;
using VIDEOit.App.Services;
using VIDEOit.Core.Cli;
using VIDEOit.Core.Settings;
using VIDEOit.Platform.Windows.Native;

namespace VIDEOit.App;

internal static class Program
{
    /// <summary>The parsed command line of this process.</summary>
    internal static CommandLine Start { get; private set; } = new(CliAction.Activate, []);

    internal static SingleInstance? Instance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Elevated helper calls from the settings page (UAC): default associations policy for all users.
        if (OperatingSystem.IsWindows() && args.Length >= 1 && args[0] == "--set-default-policy")
        {
            var extensions = args.Length > 1 ? args[1].Split(',', StringSplitOptions.RemoveEmptyEntries) : [];
            return VIDEOit.Platform.Windows.Shell.FileAssociations.WritePolicy(extensions, out var conflict) ? 0 : conflict is null ? 1 : 2;
        }

        if (OperatingSystem.IsWindows() && args.Length >= 1 && args[0] == "--clear-default-policy")
        {
            return VIDEOit.Platform.Windows.Shell.FileAssociations.RemovePolicy() ? 0 : 1;
        }

        var absolute = CommandLine.Absolutize(args, Environment.CurrentDirectory);
        Start = CommandLine.Parse(absolute);

        // Settings first (fast): they decide whether this start opens its own window or hands the file to a running one.
        AppServices.Initialize();
        if (Start.Safe || SessionInfo.IsShiftDown())
        {
            SafeMode.Enable();
            VIDEOit.Core.Diagnostics.Log.Info("Safe mode");
        }

        // Explorer "Save still frame": no window, a PNG next to each file.
        if (Start.Still)
        {
            return StillFrames.Run(Start.Files);
        }

        // Explorer "Convert …": one job window collects the files of a multi-selection (one process per file starts).
        if (Start.Convert && OperatingSystem.IsWindows())
        {
            var convert = SingleInstance.Create("convert");
            if (!convert.IsFirst && convert.Forward(absolute))
            {
                convert.Dispose();
                return 0;
            }

            if (convert.IsFirst)
            {
                convert.Listen(forwarded => RequestHub.Enqueue(CommandLine.Parse(forwarded)));
            }

            Instance = convert;
            CrashGuard.Install();
            AppServices.BeginSession();
            try
            {
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally
            {
                AppServices.EndSession();
                Instance?.Dispose();
            }
        }

        // One process per window: double-clicking three videos opens three players side by side. The first window of the
        // session listens on a pipe; with "reuse window" (setting or --reuse) later starts pass their files to it and exit
        // within milliseconds – before Avalonia is loaded.
        if (OperatingSystem.IsWindows())
        {
            var instance = SingleInstance.Create();
            var reuse = !Start.NewWindow && !SafeMode.IsOn && (Start.Reuse || AppServices.Settings.ReuseWindow);
            if (!instance.IsFirst && reuse && instance.Forward(absolute.Count == 0 ? [] : absolute))
            {
                instance.Dispose();
                return 0;
            }

            Instance = instance;
            if (instance.IsFirst)
            {
                // Listen right away: starts arriving while Avalonia loads are kept until the UI attaches.
                instance.Listen(forwarded => RequestHub.Enqueue(CommandLine.Parse(forwarded)));
            }
        }

        CrashGuard.Install();
        AppServices.BeginSession();
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            AppServices.EndSession();
            Instance?.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        // Window drawing in software (setting/policy): GPU-less terminal servers, broken drivers. The video itself then also
        // uses the software output (no OpenGL context available).
        if (AppServices.Settings.HardwareAcceleration == HardwareModes.Off || SafeMode.IsOn)
        {
            builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
        }
        else
        {
            // ANGLE (OpenGL ES on Direct3D 11) first – the OpenGL control of the video needs a GL context; WGL as second choice.
            builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software] });
        }

        return builder;
    }
}
