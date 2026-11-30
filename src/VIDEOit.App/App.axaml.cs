using Avalonia;
using VIDEOit.Core.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.App.ViewModels;
using VIDEOit.App.Views;

namespace VIDEOit.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // The platform (and with it the UI dispatcher) exists only from here on.
        CrashGuard.InstallUiThread();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Loc.Apply(AppServices.Settings.Language ?? Loc.Detect());
            ThemeService.Apply();
            ThemeService.ApplyMotion();
            AppServices.SettingsChanged += ThemeService.ApplyMotion;
            AppServices.WatchForOtherWindows(action => Dispatcher.UIThread.Post(action));

            var start = Program.Start;
            if (start.Convert)
            {
                // Explorer "Convert …": only the job window; later selections are added to its list.
                var job = new ConvertViewModel(start.Files.Where(File.Exists));
                if (ConvertViewModel.PresetFormat(start.Preset) is { } preset)
                {
                    job.Format = job.Formats.First(f => f.Value == preset);
                }

                var window = new ConvertWindow(job);
                desktop.MainWindow = window;
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                desktop.ShutdownRequested += (_, _) => AppServices.EndSession();
                RequestHub.Attach(request => Dispatcher.UIThread.Post(() =>
                {
                    job.AddPaths(request.Files);
                    window.Activate();
                }));
                base.OnFrameworkInitializationCompleted();
                return;
            }

            var viewModel = new MainViewModel();
            var main = new MainWindow { DataContext = viewModel };
            desktop.MainWindow = main;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            // Sign-out or shutdown of Windows ends the session cleanly (no "closed unexpectedly" at the next start).
            desktop.ShutdownRequested += (_, _) => AppServices.EndSession();
            if (start.Errors.Count > 0)
            {
                VIDEOit.Core.Diagnostics.Log.Warn("Command line: unknown or invalid " + string.Join(", ", start.Errors));
            }

            main.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                // Kiosk: --kiosk, or the kiosk setting when started without files (sign-in autostart, start menu).
                var kiosk = start.Kiosk || AppServices.Settings.KioskMode && start.Files.Count == 0;
                if (kiosk)
                {
                    main.EnterKiosk();
                    viewModel.StartKioskPlaybackAsync(start.Files.FirstOrDefault()).Forget("StartKioskPlaybackAsync");
                }
                else
                {
                    if (start.FullScreen || start.FullScreenTaskbar)
                    {
                        main.ToggleFullScreen(start.FullScreenTaskbar);
                    }

                    if (start.Files.Count > 0)
                    {
                        viewModel.OpenRequestAsync(start).Forget("OpenRequestAsync");
                    }
                }

                if (SafeMode.IsOn)
                {
                    viewModel.ShowToast(Loc.T("ToastSafeMode"));
                }

                if (AppServices.AbandonedReports.Count > 0)
                {
                    ShowCrashNoticeAsync(main, viewModel).Forget("ShowCrashNoticeAsync");
                }
            }, DispatcherPriority.Loaded);

            // Files from later starts with "reuse window" (only the first window of the session listens).
            RequestHub.Attach(request => Dispatcher.UIThread.Post(async () =>
            {
                if (!main.IsVisible)
                {
                    main.Show();
                }

                if (main.WindowState == WindowState.Minimized)
                {
                    main.WindowState = WindowState.Normal;
                }

                main.Activate();
                if (request.Kiosk)
                {
                    // Jump list "Kiosk": switches the running window (again: back).
                    if (main.IsKiosk)
                    {
                        main.LeaveKiosk();
                    }
                    else
                    {
                        main.EnterKiosk();
                        if (request.Files.Count > 0 || !viewModel.HasFile)
                        {
                            await viewModel.StartKioskPlaybackAsync(request.Files.FirstOrDefault());
                        }
                    }

                    return;
                }

                if (request.FullScreen || request.FullScreenTaskbar)
                {
                    // Jump list tasks toggle; a full screen of the other kind is switched over.
                    var wasOn = main.IsFullScreen;
                    if (wasOn)
                    {
                        main.ToggleFullScreen();
                    }

                    if (!wasOn || request.Files.Count > 0)
                    {
                        main.ToggleFullScreen(request.FullScreenTaskbar);
                    }
                }

                await viewModel.OpenRequestAsync(request);
            }));
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>An earlier session ended without closing: report saved, offer the log folder and a restart in safe mode.</summary>
    private static async Task ShowCrashNoticeAsync(MainWindow owner, MainViewModel vm)
    {
        var buttons = new List<DialogButton> { new("logs", Loc.T("BtnOpenLogFolder"), "IconFolderOpenOutline") };
        if (!SafeMode.IsOn)
        {
            buttons.Add(new DialogButton("safe", Loc.T("BtnSafeMode"), "IconShieldOutline"));
        }

        buttons.Add(new DialogButton("ok", Loc.T("BtnOk"), "IconCheck", Primary: true));
        var result = await Dialogs.ShowAsync(owner, Loc.T("DlgCrashTitle"), Dialogs.Text(Loc.T("DlgCrashText")), buttons);
        if (result == "logs" && AppServices.Paths.Logs is { } folder && OperatingSystem.IsWindows())
        {
            VIDEOit.Platform.Windows.Shell.ShellActions.OpenFolder(folder);
        }
        else if (result == "safe" && Environment.ProcessPath is { } exe)
        {
            try
            {
                var args = new List<string> { "--safe", "--new-window" };
                if (vm.CurrentPath is { } path)
                {
                    args.Add(path);
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false });
                owner.Close();
            }
            catch (Exception e)
            {
                VIDEOit.Core.Diagnostics.Log.Warn("Safe mode restart", e);
            }
        }
    }
}
