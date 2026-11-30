using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using VIDEOit.App.Localization;
using VIDEOit.Core.Diagnostics;

namespace VIDEOit.App.Services;

/// <summary>
/// Last line of defence: every unhandled exception is written to the local log. Errors on the UI thread are caught,
/// shown in a dialog (copy text, open log folder) and the app keeps running – open edits are not lost.
/// Background task errors are logged and marked observed. Only a fatal error outside of both ends the process (logged first).
/// </summary>
public static class CrashGuard
{
    private static bool _showing;

    /// <summary>
    /// Process-wide handlers. Safe before Avalonia starts: it must NOT touch <see cref="Dispatcher.UIThread"/> –
    /// creating the dispatcher before the platform is set up locks in a dispatcher without a main loop
    /// (PlatformNotSupportedException in Dispatcher.MainLoop, 0.0.4 bug).
    /// </summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("Fatal unhandled exception" + (e.IsTerminating ? " (terminating)" : ""), e.ExceptionObject as Exception);
            if (e.IsTerminating && AppServices.Crash is { } crash)
            {
                crash.Write(AppServices.Version, e.ExceptionObject as Exception, e.ExceptionObject?.ToString());
                // The report is written: the marker must not produce a second one at the next start.
                crash.End();
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Warn("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    /// <summary>UI-thread handler; call once the platform is initialized (App.OnFrameworkInitializationCompleted).</summary>
    public static void InstallUiThread()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            // Cancellation is never an error.
            if (e.Exception is OperationCanceledException)
            {
                e.Handled = true;
                return;
            }

            Log.Error("Unhandled exception on the UI thread", e.Exception);
            // The log is off by default: the crash report (own switch) keeps the details of the error.
            AppServices.Crash?.Write(AppServices.Version, e.Exception, "Unhandled exception on the UI thread (the app kept running)");
            e.Handled = true;
            Dispatcher.UIThread.Post(() => ShowAsync(e.Exception).Forget("ShowAsync"), DispatcherPriority.Background);
        };
    }

    private static async Task ShowAsync(Exception exception)
    {
        if (_showing || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { IsVisible: true } owner })
        {
            return; // one dialog at a time; repeated errors only go to the log
        }

        _showing = true;
        try
        {
            var details = Log.Describe(exception);
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(Dialogs.Text(Loc.T("ErrUnexpected")));
            panel.Children.Add(new TextBox
            {
                Text = details,
                IsReadOnly = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
                FontSize = 11,
                Height = 160,
                AcceptsReturn = true
            });
            var result = await Dialogs.ShowAsync(owner, Loc.T("ErrUnexpectedTitle"), panel,
            [
                new DialogButton("logs", Loc.T("BtnOpenLogs"), "IconFolderOpenOutline"),
                new DialogButton("copy", Loc.T("BtnCopy"), "IconContentCopy"),
                new DialogButton("ok", Loc.T("BtnOk"), "IconCheck", Primary: true)
            ], 560);
            if (result == "copy" && owner.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(details);
            }
            else if (result == "logs" && Log.Folder is { } folder && OperatingSystem.IsWindows())
            {
                VIDEOit.Platform.Windows.Shell.ShellActions.OpenFolder(folder);
            }
        }
        catch (Exception e)
        {
            Log.Warn("Error dialog failed", e);
        }
        finally
        {
            _showing = false;
        }
    }
}
