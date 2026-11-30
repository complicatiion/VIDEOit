using Avalonia.Threading;
using VIDEOit.Core.Diagnostics;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.App.ViewModels;

namespace VIDEOit.App.Views;

public enum MediaAction
{
    PlayPause,
    Play,
    Pause,
    Stop,
    Next,
    Previous
}

/// <summary>
/// Media keys and the Windows media controls: keyboard media keys, Bluetooth remotes and headsets – also while VIDEOit is in the
/// background – and the title in the Windows media overlay. Taskbar jump list with the full screen and kiosk tasks.
/// </summary>
public partial class MainWindow
{
    private VIDEOit.Platform.Windows.Native.MediaControls? _media;
    private readonly Dictionary<MediaAction, long> _lastMedia = [];

    private void InitMedia()
    {
        Opened += (_, _) =>
        {
            if (!OperatingSystem.IsWindows() || !AppServices.Settings.MediaControls || TryGetPlatformHandle()?.Handle is not { } hwnd)
            {
                return;
            }

            _media = VIDEOit.Platform.Windows.Native.MediaControls.TryCreate(hwnd);
            if (_media is null)
            {
                return;
            }

            _media.ButtonPressed += button => Dispatcher.UIThread.Post(async () => await MediaActionAsync(button switch
            {
                VIDEOit.Platform.Windows.Native.MediaButton.Play => MediaAction.Play,
                VIDEOit.Platform.Windows.Native.MediaButton.Pause => MediaAction.Pause,
                VIDEOit.Platform.Windows.Native.MediaButton.Stop => MediaAction.Stop,
                VIDEOit.Platform.Windows.Native.MediaButton.Next => MediaAction.Next,
                VIDEOit.Platform.Windows.Native.MediaButton.Previous => MediaAction.Previous,
                _ => MediaAction.PlayPause
            }));
            UpdateMedia();
        };
        DataContextChanged += (_, _) =>
        {
            if (ViewModel is { } vm)
            {
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(MainViewModel.IsPaused) or nameof(MainViewModel.CurrentPath))
                    {
                        UpdateMedia();
                    }
                };
            }
        };
        Closing += (_, _) =>
        {
            _media?.Dispose();
            _media = null;
        };
        Opened += (_, _) => UpdateJumpList();
    }

    private void UpdateMedia()
    {
        if (_media is null || ViewModel is not { } vm)
        {
            return;
        }

        _media.SetState(vm.HasFile, !vm.IsPaused);
        _media.SetTitle(vm.CurrentPath is { } path ? Path.GetFileNameWithoutExtension(path) : "VIDEOit");
    }

    /// <summary>One way for media keys and media session buttons; the same action twice within 300 ms acts once.</summary>
    public async Task MediaActionAsync(MediaAction action)
    {
        if (ViewModel is not { HasFile: true } vm || _kiosk)
        {
            return;
        }

        var group = action is MediaAction.Play or MediaAction.Pause ? MediaAction.PlayPause : action;
        var now = Environment.TickCount64;
        if (_lastMedia.TryGetValue(group, out var last) && now - last < 300)
        {
            return;
        }

        _lastMedia[group] = now;
        // Headsets and the media session sometimes send "pause" while a new window registers: right after opening a video
        // (1.5 s) a pause from there is ignored – the setting "play when opened" wins.
        if (action is MediaAction.Pause or MediaAction.PlayPause && !vm.IsPaused && now - vm.OpenedAt < 1500)
        {
            VIDEOit.Core.Diagnostics.Log.Debug($"Media {action} ignored right after opening");
            return;
        }

        switch (action)
        {
            case MediaAction.PlayPause:
            case MediaAction.Play when vm.IsPaused:
            case MediaAction.Pause when !vm.IsPaused:
                vm.TogglePlayCommand.Execute("media key / Windows media overlay: " + action);
                break;
            case MediaAction.Stop:
                vm.StopCommand.Execute(null);
                break;
            case MediaAction.Next:
                await vm.NextCommand.ExecuteAsync(null);
                break;
            case MediaAction.Previous:
                await vm.PreviousCommand.ExecuteAsync(null);
                break;
        }
    }

    /// <summary>Right-click on the taskbar button: full screen, full screen with taskbar, kiosk, new window.</summary>
    private static void UpdateJumpList()
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } exe)
        {
            return;
        }

        Task.Run(() => VIDEOit.Platform.Windows.Shell.JumpList.SetTasks(exe,
        [
            new(Loc.T("JumpFullScreen"), "--reuse --fullscreen"),
            new(Loc.T("JumpFullScreenTaskbar"), "--reuse --fullscreen-taskbar"),
            new(Loc.T("JumpKiosk"), "--reuse --kiosk"),
            new(Loc.T("JumpNewWindow"), "--new-window")
        ])).Forget("jump list");
    }
}
