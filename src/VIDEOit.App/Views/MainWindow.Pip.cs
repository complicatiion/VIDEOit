using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using VIDEOit.App.Services;
using VIDEOit.Core.Settings;

namespace VIDEOit.App.Views;

/// <summary>
/// Picture in picture: the same window becomes small, topmost and frameless (bottom right of the screen). Mini controls appear on
/// hover; dragging moves (corners snap), the edges resize with the video's aspect ratio, double click or Esc returns.
/// </summary>
public partial class MainWindow
{
    private const double PipMargin = 16;
    private const double PipSnap = 48;
    private const double PipEdge = 8;

    private bool _pip;
    private bool _pipMuted;
    private PixelPoint _restorePosition;
    private Size _restoreSize;
    private WindowState _restoreState;
    private bool _restoreTopmost;
    private bool _pipAdjusting;
    private DispatcherTimer? _pipSettle;

    public bool IsPip => _pip;

    private double PipAspect => ViewModel is { VideoWidth: > 0, VideoHeight: > 0 } vm ? (double)vm.VideoWidth / vm.VideoHeight : 16.0 / 9;

    private void InitPip()
    {
        PipBack.Click += (_, _) => TogglePip();
        PipClose.Click += (_, _) => Close();
        PipRewind.Click += (_, _) => ViewModel?.SeekBy(-10);
        PipForward.Click += (_, _) => ViewModel?.SeekBy(10);
        PipSeek.SeekRequested += (seconds, final) => ViewModel?.SeekTo(seconds, final);

        Stage.PointerEntered += (_, _) => PipHover(true);
        Stage.PointerExited += (_, _) => PipHover(false);

        // End of the video in picture in picture: back to the normal window (settings).
        DataContextChanged += (_, _) =>
        {
            if (ViewModel is { } vm)
            {
                vm.EndOfFile += () =>
                {
                    if (_pip && AppServices.Settings.PipReturnAtEnd)
                    {
                        Dispatcher.UIThread.Post(LeavePip);
                    }
                };
            }
        };

        // Moving and resizing end with a short pause: then snap to a corner and keep the aspect ratio.
        _pipSettle = new DispatcherTimer(TimeSpan.FromMilliseconds(180), DispatcherPriority.Background, (_, _) =>
        {
            _pipSettle!.Stop();
            SettlePip();
        });
        PositionChanged += (_, _) => RestartPipSettle();
        Resized += (_, _) => RestartPipSettle();

        // Minimizing a playing window can switch to picture in picture instead (settings).
        PropertyChanged += (_, e) =>
        {
            // Maximize or full screen (Win+Up, taskbar, title bar menu) while small: back to the normal window first.
            if (e.Property == WindowStateProperty && _pip && e.NewValue is WindowState.Maximized or WindowState.FullScreen && !_pipAdjusting)
            {
                var target = (WindowState)e.NewValue!;
                Dispatcher.UIThread.Post(() =>
                {
                    _pipAdjusting = true;
                    WindowState = WindowState.Normal;
                    _pipAdjusting = false;
                    LeavePip();
                    if (target == WindowState.Maximized)
                    {
                        WindowState = WindowState.Maximized;
                    }
                    else
                    {
                        ToggleFullScreen();
                    }
                });
                return;
            }

            if (e.Property == WindowStateProperty && e.NewValue is WindowState.Minimized && !_pip && AppServices.Settings.PipOnMinimize &&
                ViewModel is { HasFile: true, IsPaused: false, IsAudioOnly: false })
            {
                Dispatcher.UIThread.Post(() =>
                {
                    WindowState = WindowState.Normal;
                    TogglePip();
                });
            }
        };
    }

    public void TogglePip()
    {
        if (_pip)
        {
            LeavePip();
        }
        else if (ViewModel is { HasFile: true })
        {
            EnterPip();
        }
    }

    private void EnterPip()
    {
        if (IsFullScreen)
        {
            ToggleFullScreen();
        }

        _pip = true;
        _restoreState = WindowState;
        _restoreTopmost = Topmost;
        if (WindowState != WindowState.Normal)
        {
            WindowState = WindowState.Normal;
        }

        _restorePosition = Position;
        _restoreSize = new Size(Width, Height);
        if (ViewModel is { } vm)
        {
            vm.IsPip = true;
            if (vm.ShowShortcuts)
            {
                vm.ShowShortcuts = false;
            }
        }

        // No frame and no bars: only the video (and the mini controls on hover).
        ExtendClientAreaToDecorationsHint = false;
        SystemDecorations = SystemDecorations.None;
        Root.RowDefinitions[0].Height = new GridLength(0);
        TopBar.IsVisible = TopBarBack.IsVisible = false;
        MinWidth = 160;
        MinHeight = 90;
        Topmost = true;

        var (position, size) = PipStartBounds();
        _pipAdjusting = true;
        Width = size.Width;
        Height = size.Height;
        Position = position;
        _pipAdjusting = false;
        PipHover(Stage.IsPointerOver);
        if (AppServices.Settings.PipMute && ViewModel is { IsMuted: false } m)
        {
            _pipMuted = true;
            m.ToggleMuteCommand.Execute(null);
        }
        Stage.Cursor = new Cursor(StandardCursorType.SizeAll);
    }

    private void LeavePip()
    {
        StorePipBounds();
        _pip = false;
        PipControls.IsVisible = false;
        if (_pipMuted && ViewModel is { IsMuted: true } m)
        {
            m.ToggleMuteCommand.Execute(null);
        }

        _pipMuted = false;
        Opacity = 1;
        Stage.Cursor = Cursor.Default;
        if (ViewModel is { } vm)
        {
            vm.IsPip = false;
        }

        Topmost = _restoreTopmost;
        MinWidth = 560;
        MinHeight = 360;
        SystemDecorations = SystemDecorations.Full;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 48;
        Root.RowDefinitions[0].Height = new GridLength(48);
        TopBar.IsVisible = TopBarBack.IsVisible = true;
        _pipAdjusting = true;
        Width = _restoreSize.Width;
        Height = _restoreSize.Height;
        Position = _restorePosition;
        _pipAdjusting = false;
        if (_restoreState == WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        ThemeService.RefreshFrames();
        FocusVideo();
    }

    /// <summary>Remembered bounds (if on and still on a screen), else the start size bottom right of the current screen.</summary>
    private (PixelPoint Position, Size Size) PipStartBounds()
    {
        var s = AppServices.Settings;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var scaling = screen?.Scaling ?? RenderScaling;
        if (s.PipRemember && s.PipWidth > 0 && s.PipHeight > 0 && s.PipX >= 0 &&
            Screens.All.Any(sc => sc.WorkingArea.Contains(new PixelPoint(s.PipX + 20, s.PipY + 20))))
        {
            var w = s.PipWidth / scaling;
            return (new PixelPoint(s.PipX, s.PipY), new Size(w, w / PipAspect));
        }

        var width = PipSizes.Width(s.PipSize);
        var size = new Size(width, Math.Round(width / PipAspect));
        if (screen is null)
        {
            return (Position, size);
        }

        var work = screen.WorkingArea;
        var corner = s.PipCorner;
        var left = corner is Corners.TopLeft or Corners.BottomLeft;
        var top = corner is Corners.TopLeft or Corners.TopRight;
        var margin = (int)Math.Round(PipMargin * scaling);
        var x = left ? work.X + margin : work.Right - (int)Math.Round((size.Width + PipMargin) * scaling);
        var y = top ? work.Y + margin : work.Bottom - (int)Math.Round((size.Height + PipMargin) * scaling);
        return (new PixelPoint(x, y), size);
    }

    private void StorePipBounds()
    {
        if (!_pip || !AppServices.Settings.PipRemember)
        {
            return;
        }

        var s = AppServices.Settings;
        s.PipX = Position.X;
        s.PipY = Position.Y;
        s.PipWidth = (int)Math.Round(Width * RenderScaling);
        s.PipHeight = (int)Math.Round(Height * RenderScaling);
        AppServices.SaveSettings();
    }

    private void PipHover(bool over)
    {
        if (!_pip)
        {
            return;
        }

        var s = AppServices.Settings;
        PipControls.IsVisible = s.PipControls switch
        {
            PipControlModes.Always => true,
            PipControlModes.Never => false,
            _ => over
        };
        Opacity = over && s.PipFadeOnHover ? s.PipHoverOpacity / 100.0 : 1;
    }

    /// <summary>Mouse down on the video in PiP: double click returns, near an edge resizes, else the window is moved.</summary>
    private bool OnPipPressed(PointerPressedEventArgs e)
    {
        if (!_pip)
        {
            return false;
        }

        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            TogglePip();
            return true;
        }

        var p = e.GetPosition(this);
        var w = Bounds.Width;
        var h = Bounds.Height;
        var left = p.X < PipEdge;
        var right = p.X > w - PipEdge;
        var top = p.Y < PipEdge;
        var bottom = p.Y > h - PipEdge;
        WindowEdge? edge = (left, right, top, bottom) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest,
            (_, true, true, _) => WindowEdge.NorthEast,
            (true, _, _, true) => WindowEdge.SouthWest,
            (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.West,
            (_, true, _, _) => WindowEdge.East,
            (_, _, true, _) => WindowEdge.North,
            (_, _, _, true) => WindowEdge.South,
            _ => null
        };
        if (edge is { } resize)
        {
            BeginResizeDrag(resize, e);
        }
        else
        {
            BeginMoveDrag(e);
        }

        return true;
    }

    /// <summary>Cursor shows where a drag resizes.</summary>
    private void OnPipMoved(PointerEventArgs e)
    {
        if (!_pip)
        {
            return;
        }

        var p = e.GetPosition(this);
        var w = Bounds.Width;
        var h = Bounds.Height;
        var horizontal = p.X < PipEdge || p.X > w - PipEdge;
        var vertical = p.Y < PipEdge || p.Y > h - PipEdge;
        var diagonalDown = p.X < PipEdge == p.Y < PipEdge;
        Stage.Cursor = new Cursor(horizontal && vertical
            ? diagonalDown ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner
            : horizontal ? StandardCursorType.SizeWestEast
            : vertical ? StandardCursorType.SizeNorthSouth
            : StandardCursorType.SizeAll);
    }

    private void RestartPipSettle()
    {
        if (_pip && !_pipAdjusting && _pipSettle is { } t)
        {
            t.Stop();
            t.Start();
        }
    }

    /// <summary>Aspect ratio of the video, then a corner close by pulls the window in.</summary>
    private void SettlePip()
    {
        if (!_pip || Screens.ScreenFromWindow(this) is not { } screen)
        {
            return;
        }

        _pipAdjusting = true;
        try
        {
            var height = Math.Round(Width / PipAspect);
            if (Math.Abs(height - Height) > 1)
            {
                Height = height;
            }

            var scaling = screen.Scaling;
            var work = screen.WorkingArea;
            var w = (int)Math.Round(Width * scaling);
            var h = (int)Math.Round(Height * scaling);
            var margin = (int)Math.Round(PipMargin * scaling);
            var snap = PipSnap * scaling;
            var x = Position.X;
            var y = Position.Y;
            var nearLeft = Math.Abs(x - (work.X + margin)) < snap;
            var nearRight = Math.Abs(x + w - (work.Right - margin)) < snap;
            var nearTop = Math.Abs(y - (work.Y + margin)) < snap;
            var nearBottom = Math.Abs(y + h - (work.Bottom - margin)) < snap;
            if ((nearLeft || nearRight) && (nearTop || nearBottom))
            {
                x = nearLeft ? work.X + margin : work.Right - margin - w;
                y = nearTop ? work.Y + margin : work.Bottom - margin - h;
                if (x != Position.X || y != Position.Y)
                {
                    Position = new PixelPoint(x, y);
                }
            }
        }
        finally
        {
            _pipAdjusting = false;
        }

        StorePipBounds();
    }
}
