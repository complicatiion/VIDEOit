using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using VIDEOit.App.Services;
using VIDEOit.Core.Settings;

namespace VIDEOit.App.Views;

/// <summary>
/// Kiosk mode: full screen over the taskbar, topmost, no controls, no cursor, optional company logo in a corner; keys are locked
/// except Alt+F4 (close) and Alt+F2 (back to the normal window). Playback (source, loop, shuffle) is set up by the view model.
/// </summary>
public partial class MainWindow
{
    private bool _kiosk;

    public bool IsKiosk => _kiosk;

    private void InitKiosk()
    {
        // No context menu and no double click in the kiosk.
        Stage.AddHandler(ContextRequestedEvent, (_, e) =>
        {
            if (_kiosk)
            {
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        SizeChanged += (_, _) =>
        {
            if (_kiosk && KioskLogo.IsVisible)
            {
                KioskLogo.Width = Math.Max(24, Bounds.Width * AppServices.Settings.KioskLogoSize / 100.0);
            }
        };
    }

    public void EnterKiosk()
    {
        if (_kiosk)
        {
            return;
        }

        if (_pip)
        {
            LeavePip();
        }

        if (IsFullScreen)
        {
            LeaveFullScreen();
        }

        _kiosk = true;
        EnterFullScreen(keepTaskbar: false);
        Topmost = true;
        HideControlsNow();
        var s = AppServices.Settings;
        if (s.KioskHideCursor)
        {
            Cursor = new Cursor(StandardCursorType.None);
            Stage.Cursor = new Cursor(StandardCursorType.None);
        }

        ShowKioskLogo();
        if (ViewModel is { } vm)
        {
            vm.IsKiosk = true;
        }
    }

    public void LeaveKiosk()
    {
        if (!_kiosk)
        {
            return;
        }

        _kiosk = false;
        Topmost = false;
        Cursor = Cursor.Default;
        Stage.Cursor = Cursor.Default;
        KioskLogo.IsVisible = false;
        (KioskLogo.Source as IDisposable)?.Dispose();
        KioskLogo.Source = null;
        LeaveFullScreen();
        if (ViewModel is { } vm)
        {
            vm.IsKiosk = false;
        }
    }

    /// <summary>Logo from the settings: corner, width in percent of the window, opacity.</summary>
    private void ShowKioskLogo()
    {
        var s = AppServices.Settings;
        KioskLogo.IsVisible = false;
        if (string.IsNullOrWhiteSpace(s.KioskLogo) || !File.Exists(s.KioskLogo))
        {
            return;
        }

        try
        {
            KioskLogo.Source = new Bitmap(s.KioskLogo);
            KioskLogo.HorizontalAlignment = s.KioskLogoCorner is Corners.TopLeft or Corners.BottomLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            KioskLogo.VerticalAlignment = s.KioskLogoCorner is Corners.TopLeft or Corners.TopRight ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            KioskLogo.Opacity = s.KioskLogoOpacity / 100.0;
            KioskLogo.Width = Math.Max(24, Bounds.Width * s.KioskLogoSize / 100.0);
            KioskLogo.IsVisible = true;
        }
        catch (Exception e)
        {
            Core.Diagnostics.Log.Warn("Kiosk logo " + s.KioskLogo, e);
        }
    }

    /// <summary>Kiosk keys: Alt+F2 leaves, Alt+F4 closes (Windows), everything else is swallowed when the keys are locked.</summary>
    private bool OnKioskKey(KeyEventArgs e)
    {
        if (!_kiosk)
        {
            return false;
        }

        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (alt && e.Key == Key.F2)
        {
            LeaveKiosk();
            e.Handled = true;
            return true;
        }

        if (alt && e.Key == Key.F4)
        {
            return true;
        }

        if (AppServices.Settings.KioskLockKeys)
        {
            e.Handled = true;
            return true;
        }

        return false;
    }

    private void HideControlsNow()
    {
        _hideTimer.Stop();
        _controlsHidden = true;
        ControlBar.Opacity = 0;
        ControlBar.IsHitTestVisible = false;
    }
}
