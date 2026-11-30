using System.Diagnostics;
using VIDEOit.Core.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VIDEOit.App.Controls;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.App.ViewModels;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;

namespace VIDEOit.App.Views;

public partial class MainWindow : Window, IViewHost
{
    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _clickTimer;
    private Point _lastMouse;
    private bool _controlsHidden;
    private bool _closing;
    private readonly HashSet<Key> _pressed = [];
    private bool _syncFilm;

    public MainWindow()
    {
        InitializeComponent();
        ThemeService.Track(this);
        PlaceWindow();

        // Maximized windows with an extended client area reach a few pixels beyond the screen: keep the bars inside.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty)
            {
                UpdateOffScreenMargin();
            }
        };
        LayoutUpdated += (_, _) => UpdateCenterWidth();

        // Single click pauses, double click toggles full screen: the single click waits for the double-click time.
        _clickTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(260), DispatcherPriority.Input, (_, _) =>
        {
            _clickTimer!.Stop();
            if (AppServices.Settings.ClickPauses)
            {
                ViewModel?.TogglePlayCommand.Execute("click on the video");
            }
        });
        Stage.PointerPressed += OnStagePressed;
        Stage.PointerWheelChanged += OnStageWheel;
        Stage.PointerReleased += OnStageReleased;
        InitHoverPreview();
        InitPip();
        InitKiosk();
        InitMedia();
        ShortcutOverlay.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, ShortcutOverlay) && ViewModel is { } vm)
            {
                vm.ShowShortcuts = false;
                e.Handled = true;
            }
        };
        Stage.PointerMoved += (_, e) =>
        {
            OnMouseActivity(e.GetPosition(this));
            OnPipMoved(e);
        };
        ControlBar.PointerMoved += (_, e) => OnMouseActivity(e.GetPosition(this));

        // Full screen: control bar and cursor hide after a few seconds without mouse movement.
        _hideTimer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => HideControls());

        Seek.SeekRequested += (seconds, final) => ViewModel?.SeekTo(seconds, final);
        TrimTimeline.SeekRequested += (seconds, final) => ViewModel?.SeekTo(seconds, final);
        TrimTimeline.MenuRequested += ShowTimelineMenu;
        RemainingButton.Click += (_, _) => ViewModel?.ToggleRemaining();
        Video.ModeChanged += (mode, reason) =>
        {
            ViewModel?.BuildInfo();
            if (reason is not null && ViewModel is { } vm)
            {
                vm.ShowToast(Loc.T("ToastSoftwareFallback"));
            }
        };

        Activated += (_, _) => ViewModel?.OnWindowActiveChanged(true);
        Deactivated += (_, _) => ViewModel?.OnWindowActiveChanged(false);

        // Avalonia 11.3 marks the DataObject API obsolete in favour of DataTransfer; it still works and keeps 11.x compatibility.
#pragma warning disable CS0618
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
#pragma warning restore CS0618
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => _pressed.Remove(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _pressed.Clear();

        // Mouse wheel over the volume (slider, mute button, percentage): louder / quieter without dragging.
        MuteButton.PointerWheelChanged += OnVolumeWheel;
        FilmList.SelectionChanged += OnFilmSelected;
        // Tunnel: the list's own scroll viewer would take the wheel first (vertical, which it cannot scroll).
        FilmList.AddHandler(PointerWheelChangedEvent, OnFilmWheel, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnMouseSideButton, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        ApplySettings();
        AppServices.SettingsChanged += ApplySettings;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>A click on a button (or the PiP seek bar) inside the stage is not a click on the video.</summary>
    private static bool IsInButton(object? source) => source is Visual v &&
        (v is Button or ToggleButton or SeekBar || v.FindAncestorOfType<Button>() is not null || v.FindAncestorOfType<SeekBar>() is not null);

    /// <summary>
    /// Size from the settings (or 70 % of the screen). The first window may start maximized; further windows (each its own process)
    /// are cascaded so two or three videos open side by side instead of exactly on top of each other.
    /// </summary>
    private void PlaceWindow()
    {
        var s = AppServices.Settings;
        var screen = Screens.Primary;
        var scaling = screen?.Scaling ?? 1;
        var work = screen is null ? new Size(1280, 800) : screen.WorkingArea.Size.ToSize(scaling);
        Width = s.WindowWidth > 0 ? Math.Min(s.WindowWidth, work.Width) : Math.Round(work.Width * 0.7);
        Height = s.WindowHeight > 0 ? Math.Min(s.WindowHeight, work.Height) : Math.Round(work.Height * 0.7);

        var others = OtherWindowCount();
        if (s.WindowMaximized && others == 0)
        {
            WindowState = WindowState.Maximized;
        }

        if (screen is null)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var offset = s.CascadeWindows ? others % 6 * 36 : 0;
        var x = (work.Width - Width) / 2 + offset;
        var y = (work.Height - Height) / 2 + offset;
        Position = new PixelPoint(screen.WorkingArea.X + (int)Math.Max(0, x * scaling), screen.WorkingArea.Y + (int)Math.Max(0, y * scaling));
    }

    private static int OtherWindowCount()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            return Process.GetProcessesByName(self.ProcessName).Count(p =>
            {
                using (p)
                {
                    return p.Id != self.Id && p.SessionId == self.SessionId;
                }
            });
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("MainWindow.axaml:167", caught);
            return 0;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is { } vm)
        {
            vm.Host = this;
            Video.PreferSoftware = AppServices.UseSoftwareVideo;
            Video.SoftwareMaxHeight = AppServices.Settings.SoftwareMaxHeight;
            Video.Player = vm.Player;
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(MainViewModel.CurrentIndex) or nameof(MainViewModel.ShowFilmstripBar))
                {
                    Dispatcher.UIThread.Post(SyncFilmstrip, DispatcherPriority.Background);
                }

                if (args.PropertyName == nameof(MainViewModel.CurrentPath) && vm.CurrentPath is not null)
                {
                    // A new video fades in (the class restarts the animation; without animations nothing happens).
                    Video.Classes.Remove("fadein");
                    Dispatcher.UIThread.Post(() => Video.Classes.Add("fadein"), DispatcherPriority.Background);
                }

                if (args.PropertyName == nameof(MainViewModel.IsPaused) && IsFullScreen && !_kiosk)
                {
                    // Play/pause in full screen: the controls show and hide again after the set time.
                    ShowControls();
                    RestartHideTimer();
                }
            };
        }
    }

    private void ApplySettings()
    {
        var s = AppServices.Settings;
        _hideTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, s.HideControlsAfter));
        Seek.ShowPreview = s.SeekPreview;
        ThemeService.ApplyTooltips(this);
    }

    private void UpdateOffScreenMargin()
    {
        Root.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
    }

    /// <summary>The centred title may use the space between the left and right bars (symmetrical, so it stays centred).</summary>
    private void UpdateCenterWidth()
    {
        if (CenterArea.Parent is not Control parent)
        {
            return;
        }

        // Centred on the whole window: the wider of both bars decides the room on each side (also when only the left bar is
        // long, e.g. gallery with "Back").
        var width = parent.Bounds.Width;
        var left = LeftBar.IsVisible ? LeftBar.Bounds.Right + 6 : 0;
        var right = RightBar.IsVisible && RightBar.Bounds.Width > 0 ? width - RightBar.Bounds.X : 146;
        var max = Math.Max(0, width - 2 * Math.Max(left, right) - 24);
        if (Math.Abs(CenterArea.MaxWidth - max) > 0.5)
        {
            CenterArea.MaxWidth = max;
        }
    }

    // ------------------------------------------------------------------------------------------------ mouse

    private void OnStagePressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(Stage);
        if (_kiosk)
        {
            e.Handled = true;
            return;
        }

        // Full screen: any click on the video shows the controls again (and restarts the hide time).
        if (IsFullScreen)
        {
            ShowControls();
            RestartHideTimer();
        }

        if (!point.Properties.IsLeftButtonPressed || ViewModel is not { HasFile: true } || IsInButton(e.Source))
        {
            return;
        }

        if (OnPipPressed(e))
        {
            return;
        }

        if (OnStageTouchPressed(e))
        {
            return;
        }

        StageClick(e.ClickCount);
        e.Handled = true;
    }

    /// <summary>Single click pauses (after the double-click time), double click toggles full screen.</summary>
    private void StageClick(int clickCount)
    {
        if (clickCount >= 2)
        {
            _clickTimer.Stop();
            if (AppServices.Settings.DoubleClickFullScreen)
            {
                ToggleFullScreen();
            }
        }
        else
        {
            _clickTimer.Stop();
            _clickTimer.Interval = TimeSpan.FromMilliseconds(AppServices.Settings.DoubleClickFullScreen ? 260 : 1);
            _clickTimer.Start();
        }
    }

    private void OnVolumeWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is { } vm && e.Delta.Y != 0)
        {
            var step = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? 1 : 5;
            vm.SetVolume(Math.Round(vm.Volume) + Math.Sign(e.Delta.Y) * step);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------------------------------------ filmstrip

    private async void OnFilmSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncFilm || ViewModel is not { } vm || FilmList.SelectedIndex < 0 || FilmList.SelectedIndex == vm.CurrentIndex)
        {
            return;
        }

        await vm.GoToAsync(FilmList.SelectedIndex);
        Stage.Focus();
    }

    /// <summary>
    /// The wheel scrolls the filmstrip sideways: wheel up/down and two fingers sideways or up/down on the touchpad. A wheel
    /// notch moves about one thumbnail, a touchpad follows the fingers.
    /// </summary>
    private void OnFilmWheel(object? sender, PointerWheelEventArgs e)
    {
        if (FilmList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } sv)
        {
            return;
        }

        // Touchpad: fingers to the left (Delta.X < 0) move the strip on to the right, like any sideways list.
        var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
        var max = Math.Max(0, sv.Extent.Width - sv.Viewport.Width);
        sv.Offset = sv.Offset.WithX(Math.Clamp(sv.Offset.X - delta * 140, 0, max));
        e.Handled = true;
    }

    /// <summary>Mouse back / forward buttons: previous / next video in the player, back in the settings (gallery: its own folders).</summary>
    private async void OnMouseSideButton(object? sender, PointerPressedEventArgs e)
    {
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind is not (PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed) || ViewModel is not { } vm || _kiosk || vm.IsGallery)
        {
            return;
        }

        e.Handled = true;
        var back = kind == PointerUpdateKind.XButton1Pressed;
        if (vm.IsSettings)
        {
            if (back)
            {
                vm.Escape();
            }
        }
        else if (vm.IsPlayerMode && vm.HasFile)
        {
            await (back ? vm.PreviousCommand : vm.NextCommand).ExecuteAsync(null);
        }
    }

    /// <summary>The current video is selected and scrolled into view.</summary>
    private void SyncFilmstrip()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        _syncFilm = true;
        try
        {
            FilmList.SelectedIndex = vm.CurrentIndex;
            if (vm.CurrentIndex >= 0 && vm.ShowFilmstripBar)
            {
                FilmList.ScrollIntoView(vm.CurrentIndex);
            }
        }
        finally
        {
            _syncFilm = false;
        }
    }

    private void OnMouseActivity(Point position)
    {
        // Ignore tiny jitter (some mice / remote sessions report movement without the mouse moving).
        if (Math.Abs(position.X - _lastMouse.X) + Math.Abs(position.Y - _lastMouse.Y) < 3)
        {
            return;
        }

        _lastMouse = position;
        if (IsFullScreen && !_kiosk)
        {
            ShowControls();
            RestartHideTimer();
        }
    }

    /// <summary>Full screen: the controls hide after the set seconds (also while paused); mouse movement or a click restarts it.</summary>
    private void RestartHideTimer()
    {
        _hideTimer.Stop();
        if (IsFullScreen && !_kiosk && AppServices.Settings.HideControlsAfter > 0)
        {
            _hideTimer.Interval = TimeSpan.FromSeconds(AppServices.Settings.HideControlsAfter);
            _hideTimer.Start();
        }
    }

    private void HideControls()
    {
        if (!IsFullScreen)
        {
            _hideTimer.Stop();
            return;
        }

        // Pointer on the control bar or a menu open: keep them and try again after the next interval (the timer keeps running).
        if (ControlBar.IsPointerOver || HasOpenFlyout())
        {
            return;
        }

        _hideTimer.Stop();

        _controlsHidden = true;
        ControlBar.Opacity = 0;
        ControlBar.IsHitTestVisible = false;
        Stage.Cursor = new Cursor(StandardCursorType.None);
    }

    private void ShowControls()
    {
        if (!_controlsHidden)
        {
            return;
        }

        _controlsHidden = false;
        ControlBar.Opacity = 1;
        ControlBar.IsHitTestVisible = true;
        Stage.Cursor = Cursor.Default;
    }

    private bool HasOpenFlyout() =>
        ControlBar.GetVisualDescendants().OfType<DropDownButton>().Any(b => b.Flyout?.IsOpen == true);

    // ------------------------------------------------------------------------------------------------ drop

    private async void OnDrop(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        if (ViewModel is not { } vm || e.Data.GetFiles() is not { } items)
#pragma warning restore CS0618
        {
            return;
        }

        var paths = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0)
        {
            return;
        }

        // A subtitle file dropped onto a playing video is loaded into it.
        if (paths.Count == 1 && SupportedFormats.IsSubtitle(paths[0]) && vm.HasFile)
        {
            vm.LoadSubtitle(paths[0]);
            return;
        }

        await vm.OpenRequestAsync(new Core.Cli.CommandLine(Core.Cli.CliAction.Open, paths));
    }

    // ------------------------------------------------------------------------------------------------ keyboard

    /// <summary>Keys that toggle something: a held key must not toggle again and again (Windows key repeat).</summary>
    private static bool IsToggleKey(Key key) => key is Key.Space or Key.K or Key.M or Key.F or Key.Enter or Key.R or Key.I or Key.T or Key.E or Key.G
        or Key.B or Key.Q or Key.V or Key.Back or Key.N or Key.P or Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.MediaPlayPause
        or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop or Key.Apps or Key.BrowserBack or Key.Delete or Key.C or Key.X or Key.O or Key.F11 or Key.F1 or Key.Escape
        or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9;

    private async void OnKey(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (OnKioskKey(e))
        {
            return;
        }

        var repeat = !_pressed.Add(e.Key);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var typing = e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox or NumericUpDown or ComboBox;
        if (repeat && IsToggleKey(e.Key))
        {
            e.Handled = !typing;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape or Key.BrowserBack:
                vm.Escape();
                e.Handled = true;
                return;
            case Key.F11:
                ToggleFullScreen();
                e.Handled = true;
                return;
            case Key.OemComma when ctrl:
                vm.OpenSettingsCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.F1 when !typing:
                vm.ToggleShortcutsCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.E when ctrl && shift && !typing && vm.HasFile:
                vm.ConvertCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.P when ctrl && !typing && vm.Mode == AppMode.Player:
                TogglePip();
                e.Handled = true;
                return;
        }

        // "?" wherever it sits on the layout (Shift+ß on German keyboards).
        if (!typing && e.KeySymbol == "?")
        {
            vm.ToggleShortcutsCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Gallery: Alt+← / Alt+→ = folder back / forward like in Explorer (wherever the focus is).
        if (!typing && vm.IsGallery && e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            await (e.Key == Key.Left ? vm.Gallery.BackCommand : vm.Gallery.ForwardCommand).ExecuteAsync(null);
            return;
        }

        if (typing || vm.Mode != AppMode.Player)
        {
            return;
        }

        var shortcuts = AppServices.Settings.KeyboardShortcuts;
        if (shortcuts && vm.Trim is { IsExporting: false } trim && HandleTrimKey(vm, trim, e.Key, ctrl, shift))
        {
            e.Handled = true;
            return;
        }

        if (ctrl)
        {
            // The usual Windows shortcuts – also with the keyboard shortcuts switched off.
            switch (e.Key)
            {
                case Key.O when shift:
                    await vm.OpenFolderCommand.ExecuteAsync(null);
                    break;
                case Key.O:
                    await vm.OpenCommand.ExecuteAsync(null);
                    break;
                case Key.N when shift:
                    vm.DuplicateWindowCommand.Execute(null);
                    break;
                case Key.N:
                    vm.NewWindowCommand.Execute(null);
                    break;
                case Key.S when e.KeyModifiers.HasFlag(KeyModifiers.Alt):
                    await vm.SaveVideoCopyAsCommand.ExecuteAsync(null);
                    break;
                case Key.S when shift:
                    await vm.SaveVideoAsCommand.ExecuteAsync(null);
                    break;
                case Key.S when shortcuts:
                    await vm.SaveStillCommand.ExecuteAsync(null);
                    break;
                case Key.C when shift:
                    await vm.CopyPathCommand.ExecuteAsync(null);
                    break;
                case Key.W:
                    Close();
                    break;
                case Key.Left or Key.A when shortcuts:
                    vm.SeekBy(-AppServices.Settings.SeekStepLarge);
                    break;
                case Key.Right or Key.D when shortcuts:
                    vm.SeekBy(AppServices.Settings.SeekStepLarge);
                    break;
                case Key.OemPlus or Key.Add when shortcuts && shift:
                    vm.SubtitleDelayUpCommand.Execute(null);
                    break;
                case Key.OemMinus or Key.Subtract when shortcuts && shift:
                    vm.SubtitleDelayDownCommand.Execute(null);
                    break;
                case Key.OemPlus or Key.Add when shortcuts:
                    vm.AudioDelayUpCommand.Execute(null);
                    break;
                case Key.OemMinus or Key.Subtract when shortcuts:
                    vm.AudioDelayDownCommand.Execute(null);
                    break;
                case Key.Back when shortcuts:
                    vm.ResetDelaysCommand.Execute(null);
                    break;
                default:
                    return;
            }

            e.Handled = true;
            return;
        }

        if (!shortcuts && e.Key is not (Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop or Key.VolumeMute))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop:
                // Same path as the Windows media controls; a key that arrives twice (key + media session) acts once.
                await MediaActionAsync(e.Key switch
                {
                    Key.MediaPlayPause => MediaAction.PlayPause,
                    Key.MediaNextTrack => MediaAction.Next,
                    Key.MediaPreviousTrack => MediaAction.Previous,
                    _ => MediaAction.Stop
                });
                break;
            case Key.Space or Key.K:
                vm.TogglePlayCommand.Execute("key " + e.Key);
                break;
            case Key.Enter when FocusManager?.GetFocusedElement() is Button or ToggleButton or MenuItem:
                // Remote "OK" on a focused button: the button acts.
                return;
            case Key.Enter:
                // Remote control "OK" on the video: play / pause.
                vm.TogglePlayCommand.Execute("remote OK");
                break;
            case Key.Apps:
                Stage.ContextMenu?.Open(Stage);
                break;
            case Key.Left or Key.A when shift:
                vm.SeekBy(-1);
                break;
            case Key.Right or Key.D when shift:
                vm.SeekBy(1);
                break;
            case Key.L when shift && !repeat:
                vm.CycleAbLoopCommand.Execute(null);
                break;
            case Key.Left or Key.J or Key.A:
                vm.SeekBy(-AppServices.Settings.SeekStep);
                break;
            case Key.Right or Key.L or Key.D:
                vm.SeekBy(AppServices.Settings.SeekStep);
                break;
            case Key.Up or Key.W:
                vm.VolumeUpCommand.Execute(null);
                break;
            case Key.Down or Key.S:
                vm.VolumeDownCommand.Execute(null);
                break;
            case Key.M or Key.VolumeMute:
                vm.ToggleMuteCommand.Execute(null);
                break;
            case Key.F:
                ToggleFullScreen();
                break;
            case Key.OemPeriod:
                vm.FrameStepCommand.Execute(null);
                break;
            case Key.OemComma:
                vm.FrameBackStepCommand.Execute(null);
                break;
            case Key.OemCloseBrackets:
                vm.SpeedUpCommand.Execute(null);
                break;
            case Key.OemOpenBrackets:
                vm.SpeedDownCommand.Execute(null);
                break;
            case Key.Back when shift:
                vm.ResetSpeedCommand.Execute(null);
                break;
            case Key.Back:
                await vm.CloseFileCommand.ExecuteAsync(null);
                break;
            case Key.PageDown or Key.N or Key.MediaNextTrack:
                await vm.NextCommand.ExecuteAsync(null);
                break;
            case Key.PageUp or Key.P or Key.MediaPreviousTrack:
                await vm.PreviousCommand.ExecuteAsync(null);
                break;
            case Key.Home:
                vm.RestartFileCommand.Execute(null);
                break;
            case Key.End when vm.CanSeek:
                vm.SeekTo(Math.Max(0, vm.Duration - 1), true);
                break;
            case Key.V:
                vm.CycleSubtitleCommand.Execute(null);
                break;
            case Key.U:
                vm.CycleAudioCommand.Execute(null);
                break;
            case Key.R:
                vm.CycleRepeatCommand.Execute(null);
                break;
            case Key.I:
                vm.ToggleInfoCommand.Execute(null);
                break;
            case Key.T:
                await vm.ToggleTrimCommand.ExecuteAsync(null);
                break;
            case Key.E:
                vm.ToggleEditCommand.Execute(null);
                break;
            case Key.G:
                await vm.ToggleGalleryCommand.ExecuteAsync(null);
                break;
            case Key.B:
                vm.ToggleFilmstripCommand.Execute(null);
                break;
            case Key.Q when vm.ShowEqualizerButton:
                EqButton.Flyout?.ShowAt(EqButton);
                break;
            case >= Key.D0 and <= Key.D9:
                vm.SeekToPercent(e.Key - Key.D0);
                break;
            case >= Key.NumPad0 and <= Key.NumPad9:
                vm.SeekToPercent(e.Key - Key.NumPad0);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // ------------------------------------------------------------------------------------------------ trimming

    /// <summary>Keys of the trim mode (they win over the player keys while the trim bar is open).</summary>
    private static bool HandleTrimKey(MainViewModel vm, TrimViewModel trim, Key key, bool ctrl, bool shift)
    {
        if (ctrl)
        {
            switch (key)
            {
                case Key.Z when shift:
                case Key.Y:
                    trim.RedoCommand.Execute(null);
                    return true;
                case Key.Z:
                    trim.UndoCommand.Execute(null);
                    return true;
                case Key.S when shift:
                    trim.SaveAsCommand.ExecuteAsync(null).Forget("trim.SaveAsCommand.ExecuteAsync");
                    return true;
                case Key.S:
                    trim.SaveCopyCommand.ExecuteAsync(null).Forget("trim.SaveCopyCommand.ExecuteAsync");
                    return true;
                default:
                    return false;
            }
        }

        switch (key)
        {
            case Key.S or Key.C or Key.X:
                // S = Schnitt, C = cut
                trim.SplitCommand.Execute(null);
                return true;
            case Key.I:
                trim.SetInCommand.Execute(null);
                return true;
            case Key.O:
                trim.SetOutCommand.Execute(null);
                return true;
            case Key.Delete:
                trim.ToggleSegmentCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Right-click on the timeline: scissors here, start/end point, remove/restore the part, remove the cut.</summary>
    private void ShowTimelineMenu(double time, int cut)
    {
        if (ViewModel?.Trim is not { } trim)
        {
            return;
        }

        MenuItem Item(string text, string icon, Action action)
        {
            var item = new MenuItem
            {
                Header = text,
                Icon = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(icon)! }
            };
            item.Click += (_, _) => action();
            return item;
        }

        var segment = trim.Document.SegmentAt(time);
        var menu = new MenuFlyout { Placement = PlacementMode.Pointer };
        var split = Item(Loc.F("CtxTrimSplit", Core.Media.TimeFormat.FormatShortPrecise(time)), "IconContentCut", () => trim.SplitAt(time));
        split.IsEnabled = trim.Document.CanSplitAt(time);
        menu.Items.Add(split);
        menu.Items.Add(Item(Loc.T("CtxTrimIn"), "IconArrowRight", () => trim.SetInAt(time)));
        menu.Items.Add(Item(Loc.T("CtxTrimOut"), "IconArrowLeft", () => trim.SetOutAt(time)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(segment.Keep ? Loc.T("CtxTrimRemovePart") : Loc.T("CtxTrimRestorePart"), segment.Keep ? "IconSelectionRemove" : "IconRestore",
            () => trim.ToggleSegmentAt(time)));
        if (cut >= 0)
        {
            menu.Items.Add(Item(Loc.T("CtxTrimRemoveCut"), "IconClose", () => trim.Document.RemoveCut(cut)));
        }

        menu.ShowAt(TrimTimeline, showAtPointer: true);
    }

    // ------------------------------------------------------------------------------------------------ closing

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        SaveWindow();
        StopHoverPreview();
        if (ViewModel is { } vm)
        {
            vm.Dispose();
            // Render context first, then libmpv (required order).
            Video.Release();
            vm.Player?.Dispose();
        }
    }

    private void SaveWindow()
    {
        var s = AppServices.Settings;
        if (_pip)
        {
            // The normal window behind picture in picture counts, not the small one.
            StorePipBounds();
            s.WindowMaximized = _restoreState == WindowState.Maximized;
            if (_restoreState == WindowState.Normal)
            {
                s.WindowWidth = _restoreSize.Width;
                s.WindowHeight = _restoreSize.Height;
            }
        }
        else if (!IsFullScreen)
        {
            s.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                s.WindowWidth = Bounds.Width;
                s.WindowHeight = Bounds.Height;
            }
        }

        AppServices.SaveSettings();
    }

    // ------------------------------------------------------------------------------------------------ IViewHost

    Window IViewHost.Window => this;

    public IntPtr Handle => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    private enum FullMode
    {
        None,
        Cover,
        Taskbar
    }

    private FullMode _fullScreenMode;
    private (PixelPoint Position, Size Size) _boundsBeforeFullScreen;

    public bool IsFullScreen => _fullScreenMode != FullMode.None;

    public string RendererName => Video.Mode switch
    {
        VideoOutputMode.OpenGl => "OpenGL",
        VideoOutputMode.Software => Loc.T("RendererSoftware"),
        _ => "–"
    };

    public bool IsSeekBarDragging() => Seek.IsDragging || TrimTimeline.IsBusy;

    public void FocusVideo() => Stage.Focus();

    public void CloseWindow() => Dispatcher.UIThread.Post(Close);

    /// <summary>F / F11 / double click: full screen in the mode of the settings (over the taskbar, or with the taskbar).</summary>
    public void ToggleFullScreen() =>
        ToggleFullScreen(AppServices.Settings.FullScreenMode == Core.Settings.FullScreenModes.KeepTaskbar);

    public void ToggleFullScreen(bool keepTaskbar)
    {
        if (IsFullScreen)
        {
            LeaveFullScreen();
        }
        else
        {
            EnterFullScreen(keepTaskbar);
        }
    }

    private void EnterFullScreen(bool keepTaskbar)
    {
        // The video fills the screen (or the work area), the control bar floats over it and hides.
        _stateBeforeFullScreen = WindowState;
        _fullScreenMode = keepTaskbar ? FullMode.Taskbar : FullMode.Cover;
        ExtendClientAreaToDecorationsHint = false;
        SystemDecorations = SystemDecorations.None;
        if (keepTaskbar)
        {
            // Normal window without frame exactly over the work area: the taskbar (and its auto-hide) keeps working.
            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }

            _boundsBeforeFullScreen = (Position, new Size(Width, Height));
            if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
            {
                var work = screen.WorkingArea;
                Position = work.Position;
                Width = work.Width / screen.Scaling;
                Height = work.Height / screen.Scaling;
            }
        }
        else
        {
            WindowState = WindowState.FullScreen;
        }

        Root.RowDefinitions[0].Height = new GridLength(0);
        TopBar.IsVisible = TopBarBack.IsVisible = false;
        Grid.SetRow(ControlBar, 1);
        Grid.SetRowSpan(ContentArea, 2);
        ControlBar.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
        ControlBar.Classes.Add("overlay");
        FullIcon.Data = (Avalonia.Media.Geometry)this.FindResource("IconFullscreenExit")!;
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } hwnd)
        {
            VIDEOit.Platform.Windows.Native.DwmTitleBar.HideBorder(hwnd);
        }

        RestartHideTimer();
        UpdateOffScreenMargin();
    }

    private void LeaveFullScreen()
    {
        // Back to the extended title bar with the native frame; control bar below the video again.
        var mode = _fullScreenMode;
        _fullScreenMode = FullMode.None;
        if (mode == FullMode.Taskbar)
        {
            Position = _boundsBeforeFullScreen.Position;
            Width = _boundsBeforeFullScreen.Size.Width;
            Height = _boundsBeforeFullScreen.Size.Height;
        }

        WindowState = _stateBeforeFullScreen;
        SystemDecorations = SystemDecorations.Full;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 48;
        Root.RowDefinitions[0].Height = new GridLength(48);
        TopBar.IsVisible = TopBarBack.IsVisible = true;
        Grid.SetRow(ControlBar, 2);
        Grid.SetRowSpan(ContentArea, 1);
        ControlBar.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        ControlBar.Classes.Remove("overlay");
        _hideTimer.Stop();
        ShowControls();
        FullIcon.Data = (Avalonia.Media.Geometry)this.FindResource("IconFullscreen")!;
        Services.ThemeService.RefreshFrames();
        UpdateOffScreenMargin();
    }
}
