using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VIDEOit.App.Services;
using VIDEOit.App.ViewModels;
using VIDEOit.Engine.Mpv;
using VIDEOit.Core.Settings;

namespace VIDEOit.App.Views;

/// <summary>Seek bar frame preview, touchpad and touch gestures on the video.</summary>
public partial class MainWindow
{
    private HoverPreview? _hoverPreview;
    private DispatcherTimer? _hoverIdle;
    private double? _hoverTime;
    private Bitmap? _hoverBitmap;
    private double _wheelX;
    private double _wheelY;
    private Point? _touchStart;
    private int _touchClicks;

    // ------------------------------------------------------------------------------------------------ seek bar preview

    private void InitHoverPreview()
    {
        Seek.HoverTimeChanged += time =>
        {
            _hoverTime = time;
            if (time is null)
            {
                Seek.PreviewImage = null;
                return;
            }

            RequestHoverFrame(time.Value);
        };

        // The decoder of the preview is closed after a while without hovering (memory).
        _hoverIdle = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, (_, _) =>
        {
            _hoverIdle!.Stop();
            StopHoverPreview();
        });
    }

    private void RequestHoverFrame(double time)
    {
        var s = AppServices.Settings;
        if (!s.SeekPreview || !s.SeekThumbnails || ViewModel is not { HasFile: true, IsAudioOnly: false } vm || vm.CurrentPath is not { } path ||
            vm.VideoWidth <= 0 || vm.VideoHeight <= 0 || !MpvPlayer.IsLocalPath(path) || SafeMode.IsOn)
        {
            return;
        }

        if (_hoverPreview is null || !string.Equals(_hoverPreview.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            StopHoverPreview();
            var scaling = RenderScaling;
            var w = (int)Math.Round(176 * scaling);
            var h = (int)Math.Clamp(Math.Round(w * (double)vm.VideoHeight / vm.VideoWidth), 60 * scaling, 240 * scaling);
            _hoverPreview = new HoverPreview(path, w, h);
            _hoverPreview.FrameReady += OnHoverFrame;
        }

        _hoverPreview.Request(time);
        _hoverIdle?.Stop();
        _hoverIdle?.Start();
    }

    private void OnHoverFrame(Thumbnail frame) => Dispatcher.UIThread.Post(() =>
    {
        if (_hoverTime is null || _closing)
        {
            return;
        }

        var old = _hoverBitmap;
        var bitmap = TrimViewModel.ToBitmap(frame);
        _hoverBitmap = bitmap;
        // Logical size: the bitmap is made in device pixels.
        Seek.PreviewImage = new ScaledImage(bitmap, RenderScaling);
        old?.Dispose();
    }, DispatcherPriority.Background);

    private void StopHoverPreview()
    {
        if (_hoverPreview is { } preview)
        {
            _hoverPreview = null;
            preview.FrameReady -= OnHoverFrame;
            // Disposing waits for libmpv – keep the UI thread free.
            Task.Run(preview.Dispose);
        }

        Seek.PreviewImage = null;
        _hoverBitmap?.Dispose();
        _hoverBitmap = null;
    }

    // ------------------------------------------------------------------------------------------------ wheel and touchpad

    /// <summary>
    /// Wheel over the video: a mouse wheel notch is ±1, a precision touchpad sends many small steps – they are summed up so one
    /// notch and one finger "notch" do the same. Two fingers sideways seek, up/down change the volume (or seek, see settings).
    /// </summary>
    private void OnStageWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        e.Handled = true;
        if (_kiosk)
        {
            return;
        }

        var s = AppServices.Settings;
        if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
        {
            _wheelY = 0;
            _wheelX += e.Delta.X;
            while (Math.Abs(_wheelX) >= 1 && vm.CanSeek)
            {
                var sign = Math.Sign(_wheelX);
                _wheelX -= sign;
                // Delta.X < 0 = fingers to the left = content to the right: forward.
                vm.SeekBy(-sign * s.SeekStep);
            }

            return;
        }

        _wheelX = 0;
        _wheelY += e.Delta.Y;
        while (Math.Abs(_wheelY) >= 1)
        {
            var up = _wheelY > 0;
            _wheelY -= Math.Sign(_wheelY);
            if (s.MouseWheel == WheelModes.Seek && vm.CanSeek)
            {
                vm.SeekBy(up ? s.SeekStep : -s.SeekStep);
            }
            else
            {
                vm.SetVolume(Math.Round(vm.Volume) + (up ? 5 : -5));
            }
        }
    }

    // ------------------------------------------------------------------------------------------------ touch

    /// <summary>Touch on the video: tap = like a click, swipe sideways = seek, swipe up/down = volume.</summary>
    private bool OnStageTouchPressed(PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Touch)
        {
            return false;
        }

        _touchStart = e.GetPosition(Stage);
        _touchClicks = e.ClickCount;
        e.Handled = true;
        return true;
    }

    private void OnStageReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Touch || _touchStart is not { } start || ViewModel is not { HasFile: true } vm)
        {
            return;
        }

        _touchStart = null;
        var d = e.GetPosition(Stage) - start;
        var s = AppServices.Settings;
        if (Math.Abs(d.X) < 24 && Math.Abs(d.Y) < 24)
        {
            StageClick(_touchClicks);
        }
        else if (Math.Abs(d.X) > Math.Abs(d.Y))
        {
            // Longer swipe = larger jump: one step per 120 px.
            if (vm.CanSeek)
            {
                var steps = Math.Max(1, (int)(Math.Abs(d.X) / 120));
                vm.SeekBy(Math.Sign(d.X) * steps * s.SeekStep);
            }
        }
        else
        {
            var steps = Math.Max(1, (int)(Math.Abs(d.Y) / 60));
            vm.SetVolume(Math.Round(vm.Volume) - Math.Sign(d.Y) * steps * 5);
        }

        e.Handled = true;
    }
}

/// <summary>A device-pixel bitmap drawn at its logical size (seek bar preview on scaled screens).</summary>
internal sealed class ScaledImage(Bitmap bitmap, double scaling) : Avalonia.Media.IImage
{
    public Size Size { get; } = new(bitmap.PixelSize.Width / scaling, bitmap.PixelSize.Height / scaling);

    public void Draw(Avalonia.Media.DrawingContext context, Rect sourceRect, Rect destRect)
    {
        var sx = bitmap.PixelSize.Width / Size.Width;
        var sy = bitmap.PixelSize.Height / Size.Height;
        context.DrawImage(bitmap, new Rect(sourceRect.X * sx, sourceRect.Y * sy, sourceRect.Width * sx, sourceRect.Height * sy), destRect);
    }
}
