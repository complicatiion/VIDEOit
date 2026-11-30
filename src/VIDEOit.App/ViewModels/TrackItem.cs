using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using VIDEOit.Core.Media;

namespace VIDEOit.App.ViewModels;

/// <summary>Entry of the audio / subtitle menu ("Off" has no track).</summary>
public sealed partial class TrackItem : ObservableObject
{
    public TrackItem(MediaTrack? track, string label)
    {
        Track = track;
        Label = label;
    }

    public MediaTrack? Track { get; }

    public string Label { get; }

    /// <summary>Select command of the window (menu items in a flyout cannot reach the window's data context).</summary>
    public ICommand? Command { get; init; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Entry of the chapter menu.</summary>
public sealed record ChapterItem(int Index, string Label, double Time)
{
    public ICommand? Command { get; init; }
}

/// <summary>Entry of the speed menu.</summary>
public sealed partial class SpeedItem : ObservableObject
{
    public SpeedItem(double speed)
    {
        Speed = speed;
        Label = TimeFormat.Speed(speed);
    }

    public double Speed { get; }

    public string Label { get; }

    public ICommand? Command { get; init; }

    [ObservableProperty]
    private bool _isSelected;
}
