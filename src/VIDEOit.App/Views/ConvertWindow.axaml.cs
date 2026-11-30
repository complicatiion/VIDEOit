using Avalonia.Controls;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.App.ViewModels;

namespace VIDEOit.App.Views;

/// <summary>Job window of the converter (from the player, the gallery or Explorer).</summary>
public partial class ConvertWindow : Window
{
    public ConvertWindow()
    {
        InitializeComponent();
    }

    public ConvertWindow(ConvertViewModel vm) : this()
    {
        DataContext = vm;
        vm.CloseRequested += Close;
        vm.PickFiles = () => Dialogs.OpenFilesAsync(this, Loc.T("ConvAdd"), [Dialogs.VideoTypes()]);
        vm.PickFolder = () => Dialogs.OpenFolderAsync(this, Loc.T("ConvOutput"));
        ThemeService.Track(this);
        ThemeService.ApplyTooltips(this);
        Closing += (_, e) =>
        {
            // A running job is cancelled first (files of a cancelled run are removed by the runner).
            if (vm.IsRunning)
            {
                vm.CancelCommand.Execute(null);
            }
        };
    }

    /// <summary>Opens the converter for <paramref name="files"/>; the player passes its edit filters.</summary>
    public static ConvertWindow Open(Window? owner, IEnumerable<string> files, string? editFilters = null, double? clipStart = null)
    {
        var window = new ConvertWindow(new ConvertViewModel(files, editFilters, clipStart));
        if (owner is not null)
        {
            window.Show(owner);
        }
        else
        {
            window.Show();
        }

        return window;
    }
}
