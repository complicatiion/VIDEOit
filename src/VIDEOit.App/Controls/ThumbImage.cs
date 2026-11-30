using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using VIDEOit.App.Services;
using VIDEOit.Core.Files;

namespace VIDEOit.App.Controls;

/// <summary>Thumbnail of a video: loaded when the control is shown, cancelled when it scrolls away (virtualised lists).</summary>
public sealed class ThumbImage : Image
{
    public static readonly StyledProperty<MediaFileInfo?> FileProperty = AvaloniaProperty.Register<ThumbImage, MediaFileInfo?>(nameof(File));

    private CancellationTokenSource? _load;

    static ThumbImage()
    {
        StretchProperty.OverrideDefaultValue<ThumbImage>(Stretch.UniformToFill);
    }

    public MediaFileInfo? File
    {
        get => GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Image);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FileProperty && this.GetVisualRoot() is not null)
        {
            Load();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Cancel();
    }

    private void Cancel()
    {
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
    }

    private void Load()
    {
        Cancel();
        if (File is not { } f)
        {
            Source = null;
            return;
        }

        if (Thumbnails.Peek(f.Path, f.Size, f.Modified) is { } ready)
        {
            Source = ready;
            return;
        }

        Source = null;
        var cts = new CancellationTokenSource();
        _load = cts;
        Thumbnails.Request(f.Path, f.Size, f.Modified, image =>
        {
            if (!cts.IsCancellationRequested && ReferenceEquals(File, f))
            {
                Source = image;
            }
        }, cts.Token);
    }
}
