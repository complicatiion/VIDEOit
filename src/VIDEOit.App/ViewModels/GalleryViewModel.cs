using System.Collections.ObjectModel;
using VIDEOit.Core.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Files;
using VIDEOit.Core.Gallery;
using VIDEOit.Core.Settings;

namespace VIDEOit.App.ViewModels;

/// <summary>A gallery tile: a sub-folder (four previews) or a video (progress, watched tick).</summary>
public sealed partial class GalleryItem : ObservableObject
{
    public GalleryItem(GalleryFolder folder)
    {
        IsFolder = true;
        Path = folder.Path;
        Name = folder.Name;
        Previews = folder.Previews;
        Detail = Loc.F(folder.CountCapped ? "GalVideosMore" : "GalVideos", folder.VideoCount);
    }

    public GalleryItem(MediaFileInfo file, bool current, double progress, bool watched)
    {
        File = file;
        Path = file.Path;
        Name = file.Name;
        Previews = [];
        IsCurrent = current;
        Progress = progress;
        IsWatched = watched;
        Detail = Loc.Size(file.Size);
    }

    public bool IsFolder { get; }

    public bool IsVideo => !IsFolder;

    public string Path { get; }

    public string Name { get; }

    public string Detail { get; }

    public MediaFileInfo? File { get; }

    public IReadOnlyList<MediaFileInfo> Previews { get; }

    public MediaFileInfo? Preview0 => Previews.Count > 0 ? Previews[0] : null;

    public MediaFileInfo? Preview1 => Previews.Count > 1 ? Previews[1] : null;

    public MediaFileInfo? Preview2 => Previews.Count > 2 ? Previews[2] : null;

    public MediaFileInfo? Preview3 => Previews.Count > 3 ? Previews[3] : null;

    public bool IsCurrent { get; }

    /// <summary>Resume position as share of the length (0 = not started).</summary>
    public double Progress { get; }

    public bool HasProgress => Progress > 0.001 && !IsWatched;

    public bool IsWatched { get; }

    /// <summary>Eye top right: watched and switched on in the settings.</summary>
    public bool ShowWatchedMarker => IsWatched && AppServices.Settings.ShowWatchedMarker;

    /// <summary>Started but not finished.</summary>
    public bool IsStarted => HasProgress;

    /// <summary>Part of the gallery selection (round check box top left).</summary>
    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One row of tiles – rows are what the list virtualises, so thousands of videos stay fluid.</summary>
public sealed class GalleryRow(IReadOnlyList<GalleryItem> items)
{
    public IReadOnlyList<GalleryItem> Items { get; } = items;
}

/// <summary>
/// Gallery page: the fixed gallery folder of the settings, or the folder of the current video. Sub-folders become tiles with four
/// previews (switchable), a click opens them; a video tile plays the video. Sort, filter (watched / started / unwatched) and search
/// work on the loaded level without reading the folder again; a file system watcher refreshes the level when files change.
/// </summary>
public sealed partial class GalleryViewModel : ObservableObject, IDisposable
{
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _refresh;
    private readonly DispatcherTimer _searchDelay;
    private List<GalleryItem> _all = [];
    private List<GalleryItem> _items = [];
    private CancellationTokenSource? _scan;
    private FileSystemWatcher? _watcher;
    private int _columns = 5;

    public GalleryViewModel(MainViewModel main)
    {
        _main = main;
        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(900), DispatcherPriority.Background, (_, _) =>
        {
            _refresh!.Stop();
            if (_main.IsGallery)
            {
                LoadAsync(Folder, keepScroll: true).Forget("LoadAsync");
            }
        });
        _searchDelay = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) =>
        {
            _searchDelay!.Stop();
            ApplyView();
        });
        var s = AppServices.Settings;
        _sort = SortChoices.FirstOrDefault(c => c.Value == s.GallerySort) ?? SortChoices[0];
        _filter = FilterChoices.FirstOrDefault(c => c.Value == s.GalleryFilter) ?? FilterChoices[0];
    }

    public ObservableCollection<GalleryRow> Rows { get; } = [];

    /// <summary>Raised after a rebuild that should keep the scroll position (automatic refresh).</summary>
    public event Action? RowsRebuilt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolder), nameof(CanGoUp), nameof(FolderName))]
    private string? _folder;

    public bool HasFolder => Folder is not null;

    public string FolderName => Folder is null ? "" : System.IO.Path.GetFileName(Folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Folder;

    public string? Root => AppServices.Settings.GalleryFolder is { Length: > 0 } fixedFolder && Directory.Exists(fixedFolder)
        ? fixedFolder
        : _main.CurrentFolder;

    public bool CanGoUp => Folder is not null && Directory.GetParent(Folder) is not null &&
                           (AppServices.Settings.GalleryFolder.Length == 0 || !SamePath(Folder, Root));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isScanning;

    public bool IsEmpty => !IsScanning && HasFolder && _items.Count == 0;

    public bool ShowNoFolder => !HasFolder;

    /// <summary>"12 of 340 videos" while a search or filter hides some.</summary>
    public string CountText => _all.Count(i => i.IsVideo) is var total && _items.Count(i => i.IsVideo) is var shown && shown != total
        ? Loc.F("GalCountOf", shown, total)
        : Loc.F("GalVideos", total);

    public bool SubFolders
    {
        get => AppServices.Settings.GallerySubfolders;
        set
        {
            AppServices.Settings.GallerySubfolders = value;
            AppServices.SaveSettings();
            OnPropertyChanged();
            LoadAsync(Folder).Forget("LoadAsync");
        }
    }

    // ------------------------------------------------------------------------------------------------ sort, filter, search, size

    public IReadOnlyList<LocChoice<string>> SortChoices { get; } =
    [
        new(SortModes.Name, "SortName"),
        new(SortModes.Date, "SortDate"),
        new(SortModes.Size, "SortSize"),
        new(SortModes.Type, "SortType")
    ];

    public IReadOnlyList<LocChoice<string>> FilterChoices { get; } =
    [
        new("All", "GalFilterAll"),
        new("Unwatched", "GalFilterUnwatched"),
        new("Started", "GalFilterStarted"),
        new("Watched", "GalFilterWatched")
    ];

    [ObservableProperty]
    private LocChoice<string>? _sort;

    partial void OnSortChanged(LocChoice<string>? value)
    {
        if (value is null)
        {
            return;
        }

        AppServices.Settings.GallerySort = value.Value;
        AppServices.SaveSettings();
        ApplyView();
    }

    public bool SortDescending
    {
        get => AppServices.Settings.GallerySortDescending;
        set
        {
            AppServices.Settings.GallerySortDescending = value;
            AppServices.SaveSettings();
            OnPropertyChanged();
            ApplyView();
        }
    }

    [ObservableProperty]
    private LocChoice<string>? _filter;

    partial void OnFilterChanged(LocChoice<string>? value)
    {
        if (value is null)
        {
            return;
        }

        AppServices.Settings.GalleryFilter = value.Value;
        AppServices.SaveSettings();
        ApplyView();
    }

    [ObservableProperty]
    private string _search = "";

    partial void OnSearchChanged(string value)
    {
        _searchDelay.Stop();
        _searchDelay.Start();
    }

    /// <summary>Tile width (settings); Ctrl+wheel and pinch change it.</summary>
    public double TileSize
    {
        get => AppServices.Settings.GalleryTileSize;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 140, 420));
            if (v == AppServices.Settings.GalleryTileSize)
            {
                return;
            }

            AppServices.Settings.GalleryTileSize = v;
            OnPropertyChanged();
            _saveSize ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) =>
            {
                _saveSize!.Stop();
                AppServices.SaveSettings();
            });
            _saveSize.Stop();
            _saveSize.Start();
        }
    }

    private DispatcherTimer? _saveSize;

    // ------------------------------------------------------------------------------------------------ loading

    public Task ShowAsync()
    {
        var root = Root;
        var keep = Folder is not null && root is not null && Folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(Folder);
        OnPropertyChanged(nameof(ShowNoFolder));
        return LoadAsync(keep ? Folder : root, keepScroll: keep);
    }

    public int Columns => _columns;

    public void SetColumns(int columns)
    {
        columns = Math.Clamp(columns, 1, 16);
        if (columns != _columns)
        {
            _columns = columns;
            BuildRows();
        }
    }

    private async Task LoadAsync(string? folder, bool keepScroll = false, bool fromHistory = false)
    {
        _scan?.Cancel();
        if (!SamePath(folder, Folder))
        {
            // Folder history for back / forward (mouse buttons, Alt+arrows, two-finger swipe).
            if (!fromHistory && Folder is not null && folder is not null)
            {
                _back.Push(Folder);
                _forward.Clear();
            }

            Search = "";
            foreach (var i in _all)
            {
                i.IsSelected = false;
            }

            _anchor = null;
        }

        Folder = folder;
        Watch(folder);
        OnPropertyChanged(nameof(ShowNoFolder));
        _main.RefreshPageTitle();
        if (folder is null)
        {
            _all = [];
            ApplyView();
            return;
        }

        var cts = _scan = new CancellationTokenSource();
        IsScanning = !keepScroll;
        try
        {
            var s = AppServices.Settings;
            var current = _main.CurrentPath;
            var all = await Task.Run(() =>
            {
                var level = GalleryScanner.Scan(folder, s.GallerySubfolders, SortModes.Name, false, s.IncludeAudioFiles, cts.Token);
                var positions = AppServices.Resume.All();
                var watched = AppServices.Watched.All();
                return (List<GalleryItem>)
                [
                    .. level.Folders.Select(f => new GalleryItem(f)),
                    .. level.Videos.Select(v =>
                    {
                        var progress = positions.TryGetValue(v.Path, out var e) && e.Duration > 0 ? Math.Clamp(e.Position / e.Duration, 0, 1) : 0;
                        return new GalleryItem(v, SamePath(v.Path, current), progress, watched.Contains(v.Path));
                    })
                ];
            }, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            // The selection survives a reload of the same level (refresh, watched mark, file watcher).
            var keep = _all.Where(i => i.IsSelected).Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in all)
            {
                item.IsSelected = keep.Contains(item.Path);
            }

            _all = all;
            ApplyView(keepScroll);
            UpdateSelection();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Warn("Gallery: " + e.Message);
            _all = [];
            ApplyView();
        }
        finally
        {
            if (ReferenceEquals(_scan, cts))
            {
                IsScanning = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    /// <summary>Sort, filter and search on the loaded level – folders first (by name), then the videos.</summary>
    private void ApplyView(bool keepScroll = false)
    {
        var s = AppServices.Settings;
        var term = Search.Trim();
        var videos = _all.Where(i => i.IsVideo && i.File is not null).Select(i => i).ToList();
        var files = videos.Select(v => v.File!).ToList();
        FolderScanner.Sort(files, s.GallerySort, s.GallerySortDescending);
        var byPath = videos.ToDictionary(v => v.Path, StringComparer.OrdinalIgnoreCase);
        IEnumerable<GalleryItem> sorted = files.Select(f => byPath[f.Path]);
        sorted = s.GalleryFilter switch
        {
            "Unwatched" => sorted.Where(i => !i.IsWatched && !i.HasProgress),
            "Started" => sorted.Where(i => i.HasProgress),
            "Watched" => sorted.Where(i => i.IsWatched),
            _ => sorted
        };
        IEnumerable<GalleryItem> folders = _all.Where(i => i.IsFolder);
        if (term.Length > 0)
        {
            sorted = sorted.Where(i => i.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase));
            folders = folders.Where(i => i.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase));
        }

        _items = [.. folders, .. sorted];
        // Hidden by search or filter: no longer part of the selection.
        foreach (var hidden in _all.Where(i => i.IsSelected).Except(_items))
        {
            hidden.IsSelected = false;
        }

        UpdateSelection();
        BuildRows();
        OnPropertyChanged(nameof(CountText));
        if (keepScroll)
        {
            RowsRebuilt?.Invoke();
        }
    }

    private void BuildRows()
    {
        Rows.Clear();
        for (var i = 0; i < _items.Count; i += _columns)
        {
            Rows.Add(new GalleryRow(_items.Skip(i).Take(_columns).ToList()));
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Files added, removed or renamed in the folder: the level is read again shortly after the last change.</summary>
    private void Watch(string? folder)
    {
        _watcher?.Dispose();
        _watcher = null;
        if (folder is null)
        {
            return;
        }

        try
        {
            var w = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = AppServices.Settings.GallerySubfolders,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 64 * 1024
            };
            FileSystemEventHandler changed = (_, e) =>
            {
                // Own temp files of the trim export are no reason to refresh.
                if (!e.Name?.Contains(".~videoit", StringComparison.OrdinalIgnoreCase) ?? true)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        _refresh.Stop();
                        _refresh.Start();
                    });
                }
            };
            w.Created += changed;
            w.Deleted += changed;
            w.Renamed += (s, e) => changed(s, e);
            w.Error += (_, _) => Dispatcher.UIThread.Post(() => _refresh.Start());
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch (Exception e)
        {
            // Some network shares do not support change notifications – Refresh still works.
            VIDEOit.Core.Diagnostics.Log.Info($"Gallery: no change notifications for {folder}: {e.Message}");
        }
    }

    private static bool SamePath(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        try
        {
            return string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(b).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("GalleryViewModel:480", caught);
            return false;
        }
    }

    // ------------------------------------------------------------------------------------------------ selection

    private GalleryItem? _anchor;

    public int SelectionCount => _items.Count(i => i.IsSelected);

    public bool HasSelection => SelectionCount > 0;

    /// <summary>"3 selected" next to the count.</summary>
    public string SelectionText => Loc.F("GalSelected", SelectionCount);

    /// <summary>Dual button: select all visible videos, or clear the selection.</summary>
    public string SelectAllText => HasSelection ? Loc.T("GalSelectNone") : Loc.T("GalSelectAll");

    private void UpdateSelection()
    {
        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectAllText));
    }

    [RelayCommand]
    private void ToggleSelectAll()
    {
        if (HasSelection)
        {
            ClearSelection();
        }
        else
        {
            SelectAll();
        }
    }

    public void SelectAll()
    {
        foreach (var item in _items.Where(i => i.IsVideo))
        {
            item.IsSelected = true;
        }

        UpdateSelection();
    }

    public void ClearSelection()
    {
        foreach (var item in _all.Where(i => i.IsSelected))
        {
            item.IsSelected = false;
        }

        _anchor = null;
        UpdateSelection();
    }

    /// <summary>Check box on a tile, Ctrl+click: one video in or out of the selection.</summary>
    [RelayCommand]
    public void ToggleSelect(GalleryItem? item)
    {
        if (item is not { IsVideo: true })
        {
            return;
        }

        item.IsSelected = !item.IsSelected;
        _anchor = item;
        UpdateSelection();
    }

    /// <summary>Shift+click: everything from the last clicked video to this one (in the shown order).</summary>
    public void SelectRange(GalleryItem item, bool add)
    {
        var from = _anchor is not null ? _items.IndexOf(_anchor) : -1;
        var to = _items.IndexOf(item);
        if (to < 0)
        {
            return;
        }

        if (from < 0)
        {
            from = to;
        }

        if (!add)
        {
            foreach (var i in _all)
            {
                i.IsSelected = false;
            }
        }

        for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
        {
            if (_items[i].IsVideo)
            {
                _items[i].IsSelected = true;
            }
        }

        UpdateSelection();
    }

    /// <summary>
    /// A click on a tile: Ctrl toggles, Shift selects a range; while something is selected a plain click selects too (like the
    /// Photos app) – otherwise it opens.
    /// </summary>
    public async Task ClickAsync(GalleryItem item, bool ctrl, bool shift)
    {
        if (item.IsVideo && shift)
        {
            SelectRange(item, ctrl);
            return;
        }

        if (item.IsVideo && (ctrl || HasSelection))
        {
            ToggleSelect(item);
            return;
        }

        await Open(item);
    }

    /// <summary>The videos a context menu command works on: the selection when the clicked tile is part of it, else the tile.</summary>
    private List<GalleryItem> Targets(GalleryItem? item)
    {
        if (item is null)
        {
            return [];
        }

        return item.IsSelected && SelectionCount > 1 ? _items.Where(i => i.IsSelected).ToList() : [item];
    }

    /// <summary>Visible items in order (keyboard navigation of the view).</summary>
    public IReadOnlyList<GalleryItem> Items => _items;

    // ------------------------------------------------------------------------------------------------ commands

    [RelayCommand]
    private async Task Open(GalleryItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.IsFolder)
        {
            await LoadAsync(item.Path);
            return;
        }

        await _main.PlayFromGalleryAsync(item.Path);
    }

    /// <summary>Context menu "Play": several selected videos become the playlist.</summary>
    [RelayCommand]
    private async Task Play(GalleryItem? item)
    {
        var targets = Targets(item);
        if (targets.Count > 1)
        {
            await _main.PlayListFromGalleryAsync(targets.Select(t => t.Path).ToList());
        }
        else if (item is not null)
        {
            await Open(item);
        }
    }

    [RelayCommand]
    private void PlayInNewWindow(GalleryItem? item)
    {
        if (item is { IsVideo: true })
        {
            _main.OpenInNewWindow(item.Path);
        }
    }

    [RelayCommand]
    private async Task Details(GalleryItem? item)
    {
        if (item is { IsVideo: true })
        {
            await _main.PlayFromGalleryAsync(item.Path);
            _main.ShowDetails();
        }
    }

    [RelayCommand]
    private async Task TrimItem(GalleryItem? item)
    {
        if (item is { IsVideo: true })
        {
            await _main.PlayFromGalleryAsync(item.Path);
            await _main.OpenTrimWhenReadyAsync();
        }
    }

    [RelayCommand]
    private async Task EditItem(GalleryItem? item)
    {
        if (item is { IsVideo: true })
        {
            await _main.PlayFromGalleryAsync(item.Path);
            _main.OpenEditPanel();
        }
    }

    [RelayCommand]
    private void ShowInExplorer(GalleryItem? item)
    {
        if (item is not null && OperatingSystem.IsWindows())
        {
            Platform.Windows.Shell.ShellActions.ShowInExplorer(item.Path);
        }
    }

    [RelayCommand]
    private async Task CopyPath(GalleryItem? item)
    {
        var targets = Targets(item);
        if (targets.Count > 0 && _main.Host.Window.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(string.Join(Environment.NewLine, targets.Select(t => t.Path)));
            _main.ShowToast(targets.Count > 1 ? Loc.F("ToastPathsCopied", targets.Count) : Loc.T("ToastPathCopied"));
        }
    }

    /// <summary>Watched / not watched – for the selection the clicked tile decides the direction.</summary>
    [RelayCommand]
    private async Task MarkWatched(GalleryItem? item)
    {
        if (item is not { IsVideo: true })
        {
            return;
        }

        var mark = !item.IsWatched;
        var paths = Targets(item).Where(t => t.IsVideo).Select(t => t.Path).ToList();
        await Task.Run(() =>
        {
            foreach (var path in paths)
            {
                AppServices.Watched.Mark(path, mark);
                if (mark)
                {
                    AppServices.Resume.Set(path, 0, 0);
                }
            }
        });
        await LoadAsync(Folder, keepScroll: true);
    }

    /// <summary>Moves the video(s) to the recycle bin after one question (never a folder). The playing video is closed first.</summary>
    [RelayCommand]
    private async Task Delete(GalleryItem? item)
    {
        var targets = Targets(item).Where(t => t.IsVideo).ToList();
        if (targets.Count == 0 || !OperatingSystem.IsWindows())
        {
            return;
        }

        var text = targets.Count == 1 ? Loc.F("DlgDeleteText", targets[0].Name) : Loc.F("DlgDeleteMany", targets.Count);
        var (ok, _) = await Dialogs.ConfirmAsync(_main.Host.Window, Loc.T("DlgDeleteTitle"), text, Loc.T("BtnDelete"), "IconDeleteOutline", danger: true);
        if (!ok)
        {
            return;
        }

        await ReleaseIfPlayingAsync(targets);
        var handle = _main.Host.Window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (Platform.Windows.Shell.ShellActions.MoveToRecycleBin(handle, targets.Select(t => t.Path)))
        {
            _main.ShowToast(targets.Count == 1 ? Loc.F("ToastDeleted", targets[0].Name) : Loc.F("ToastDeletedMany", targets.Count));
            ClearSelection();
            await LoadAsync(Folder, keepScroll: true);
        }
        else
        {
            _main.ShowToast(Loc.T("ErrDelete"), true);
        }
    }

    /// <summary>Delete key in the gallery: the selection, else the focused tile.</summary>
    public Task DeleteSelectionAsync(GalleryItem? focused) =>
        DeleteCommand.ExecuteAsync(HasSelection ? _items.First(i => i.IsSelected) : focused);

    /// <summary>Converter for the video(s) – the selection when the tile is part of it.</summary>
    [RelayCommand]
    private void Convert(GalleryItem? item)
    {
        var targets = Targets(item).Where(t => t.IsVideo).Select(t => t.Path).ToList();
        if (targets.Count > 0)
        {
            Views.ConvertWindow.Open(_main.Host.Window, targets);
        }
    }

    [RelayCommand]
    private Task MoveTo(GalleryItem? item) => TransferAsync(item, move: true);

    [RelayCommand]
    private Task CopyTo(GalleryItem? item) => TransferAsync(item, move: false);

    /// <summary>Move or copy the video(s) into a picked folder; names that exist get a number ("clip (2).mp4").</summary>
    private async Task TransferAsync(GalleryItem? item, bool move)
    {
        var targets = Targets(item).Where(t => t.IsVideo).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        var folder = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T(move ? "GalDlgMoveTo" : "GalDlgCopyTo"), Folder);
        if (folder is null || SamePath(folder, Folder) && move)
        {
            return;
        }

        if (move)
        {
            await ReleaseIfPlayingAsync(targets);
        }

        _main.ShowToast(Loc.F(move ? "ToastMoving" : "ToastCopying", targets.Count));
        var (done, failed) = await Task.Run(() =>
        {
            var ok = 0;
            var bad = 0;
            foreach (var t in targets)
            {
                try
                {
                    var target = Core.Files.CopyNaming.TargetIn(folder, t.Path);
                    if (move)
                    {
                        File.Move(t.Path, target);
                    }
                    else
                    {
                        File.Copy(t.Path, target);
                    }

                    ok++;
                }
                catch (Exception e)
                {
                    bad++;
                    VIDEOit.Core.Diagnostics.Log.Warn($"Gallery {(move ? "move" : "copy")} {t.Path}", e);
                }
            }

            return (ok, bad);
        });
        _main.ShowToast(failed > 0 ? Loc.F("ToastTransferFailed", failed) : Loc.F(move ? "ToastMoved" : "ToastCopied", done), failed > 0);
        if (move)
        {
            ClearSelection();
            await LoadAsync(Folder, keepScroll: true);
        }
    }

    /// <summary>F2 / context menu: new file name, same folder and extension.</summary>
    [RelayCommand]
    private async Task Rename(GalleryItem? item)
    {
        if (item is not { IsVideo: true })
        {
            return;
        }

        var ext = System.IO.Path.GetExtension(item.Path);
        var name = await Dialogs.InputAsync(_main.Host.Window, Loc.T("GalDlgRename"), Loc.T("GalRenameLabel"),
            System.IO.Path.GetFileNameWithoutExtension(item.Path), Loc.T("BtnRename"), "IconRenameOutline");
        if (name is null)
        {
            return;
        }

        var safe = Core.Files.CopyNaming.SafeFileName(name);
        var target = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(item.Path)!, safe + ext);
        if (SamePath(target, item.Path))
        {
            return;
        }

        if (File.Exists(target))
        {
            _main.ShowToast(Loc.F("ErrRenameExists", safe + ext), true);
            return;
        }

        await ReleaseIfPlayingAsync([item]);
        try
        {
            File.Move(item.Path, target);
            AppServices.Resume.Move(item.Path, target);
            AppServices.Watched.Move(item.Path, target);
            await LoadAsync(Folder, keepScroll: true);
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Warn("Gallery rename", e);
            _main.ShowToast(Loc.T("ErrRename"), true);
        }
    }

    private async Task ReleaseIfPlayingAsync(IEnumerable<GalleryItem> items)
    {
        if (_main.CurrentPath is { } current && items.Any(i => SamePath(i.Path, current)))
        {
            await _main.CloseFileCommand.ExecuteAsync(null);
        }
    }

    // ------------------------------------------------------------------------------------------------ tile size presets

    public static readonly int[] TilePresets = [160, 210, 280, 360];

    /// <summary>Button left of the slider: next preset (S, M, L, XL, then S again).</summary>
    [RelayCommand]
    private void CycleTileSize()
    {
        var next = TilePresets.FirstOrDefault(p => p > TileSize + 1);
        TileSize = next == 0 ? TilePresets[0] : next;
    }

    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();

    /// <summary>Previous folder of the history; without history one folder up.</summary>
    [RelayCommand]
    private Task Back()
    {
        while (_back.Count > 0)
        {
            var folder = _back.Pop();
            if (Directory.Exists(folder))
            {
                if (Folder is not null)
                {
                    _forward.Push(Folder);
                }

                return LoadAsync(folder, fromHistory: true);
            }
        }

        return CanGoUp ? Up() : Task.CompletedTask;
    }

    [RelayCommand]
    private Task Forward()
    {
        while (_forward.Count > 0)
        {
            var folder = _forward.Pop();
            if (Directory.Exists(folder))
            {
                if (Folder is not null)
                {
                    _back.Push(Folder);
                }

                return LoadAsync(folder, fromHistory: true);
            }
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task Up() => Folder is not null && Directory.GetParent(Folder) is { } parent ? LoadAsync(parent.FullName) : Task.CompletedTask;

    [RelayCommand]
    private Task Refresh() => LoadAsync(Folder, keepScroll: true);

    [RelayCommand]
    private Task Current() => LoadAsync(_main.CurrentFolder ?? Root);

    [RelayCommand]
    private async Task Choose()
    {
        var picked = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T("GalDlgChoose"), Folder ?? Root);
        if (picked is null)
        {
            return;
        }

        AppServices.Settings.GalleryFolder = picked;
        AppServices.SaveSettings();
        _main.SettingsPage.RefreshGallery();
        await LoadAsync(picked);
    }

    public void Dispose()
    {
        _scan?.Cancel();
        _watcher?.Dispose();
    }
}
