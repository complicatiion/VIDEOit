using Avalonia.Controls;

namespace VIDEOit.App.ViewModels;

/// <summary>What the view models need from the main window.</summary>
public interface IViewHost
{
    Window Window { get; }

    IntPtr Handle { get; }

    void ToggleFullScreen();

    bool IsFullScreen { get; }

    /// <summary>Picture in picture: the window is small, topmost and without frame.</summary>
    bool IsPip { get; }

    void EnterKiosk();

    void TogglePip();

    /// <summary>Gives the keyboard focus back to the video (after menus and dialogs).</summary>
    void FocusVideo();

    /// <summary>The window should close (end action "Close").</summary>
    void CloseWindow();

    /// <summary>The user drags the seek bar: position updates from the player must not move the knob.</summary>
    bool IsSeekBarDragging();

    /// <summary>Video output in use ("OpenGL", "Software").</summary>
    string RendererName { get; }
}
