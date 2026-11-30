using System.Collections.ObjectModel;
using VIDEOit.Core.Diagnostics;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Cli;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Files;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;
using VIDEOit.Platform.Windows.Shell;

namespace VIDEOit.App.ViewModels;

public sealed partial class MainViewModel
{
    // ------------------------------------------------------------------------------------------------ open

    /// <summary>Command line or forwarded start: first file plays, the others become the playlist.</summary>
    public async Task OpenRequestAsync(CommandLine request)
    {
        var files = request.Files.Where(f => File.Exists(f) || Directory.Exists(f)).ToList();
        if (files.Count == 0)
        {
            if (request.Files.Count > 0)
            {
                ShowToast(Loc.F("ErrNotFoundFile", Path.GetFileName(request.Files[0])), true);
            }

            return;
        }

        if (files.Count > 1 && files.All(File.Exists))
        {
            // Several files handed over: they are the playlist (in the given order).
            SetPlaylist(files);
            await PlayIndexAsync(0, request.Start, request.Paused);
            return;
        }

        await OpenPathAsync(files[0], request.Start, request.Paused || request.Trim);
        if (request.Mute)
        {
            SetUserMute(true);
        }

        if (request.Info)
        {
            ShowEdit = false;
            ShowInfo = true;
        }

        if (request.Trim)
        {
            // Explorer "Trim": open the trim bar as soon as the length is known.
            for (var i = 0; i < 100 && !CanTrim; i++)
            {
                await Task.Delay(50);
            }

            if (CanTrim && Trim is null)
            {
                await ToggleTrimCommand.ExecuteAsync(null);
            }
        }
    }

    /// <summary>Opens a file (its folder becomes the playlist) or a folder (first video).</summary>
    public async Task OpenPathAsync(string path, double? start = null, bool paused = false)
    {
        if (Player is null)
        {
            return;
        }

        if (Mode != AppMode.Player)
        {
            Mode = AppMode.Player;
        }

        if (Directory.Exists(path))
        {
            var list = await Task.Run(() => FolderScanner.Scan(path, AppServices.Settings.SortMode, AppServices.Settings.SortDescending,
                AppServices.Settings.IncludeAudioFiles));
            if (list.Count == 0)
            {
                ShowToast(Loc.T("ErrNoVideos"), true);
                return;
            }

            _folder = path;
            ReplaceFiles(list);
            await PlayIndexAsync(0, start, paused);
            return;
        }

        if (!File.Exists(path))
        {
            ShowToast(Loc.F("ErrNotFoundFile", Path.GetFileName(path)), true);
            return;
        }

        if (SupportedFormats.IsSubtitle(path) && HasFile)
        {
            LoadSubtitle(path);
            return;
        }

        // The folder is the playlist (previous/next); the scan runs in the background, the file starts at once.
        Play(path, start, paused);
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null && !string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase))
        {
            _folder = folder;
            var s = AppServices.Settings;
            var list = await Task.Run(() => FolderScanner.Scan(folder, s.SortMode, s.SortDescending, s.IncludeAudioFiles || SupportedFormats.IsAudio(path)));
            ReplaceFiles(list);
        }

        CurrentIndex = IndexOf(path);
    }

    private void SetPlaylist(IReadOnlyList<string> paths)
    {
        _folder = null;
        ReplaceFiles(paths.Select(p =>
        {
            var info = new FileInfo(p);
            return new MediaFileInfo(info.FullName, info.Name, info.Exists ? info.Length : 0, info.Exists ? info.LastWriteTime : default);
        }).ToList());
    }

    private void ReplaceFiles(List<MediaFileInfo> list)
    {
        Files.Clear();
        foreach (var f in list)
        {
            Files.Add(f);
        }

        OnPropertyChanged(nameof(HasPlaylist));
        OnPropertyChanged(nameof(ShowPlaylistPill));
        OnPropertyChanged(nameof(ShowFilmstripBar));
        _shuffle.Reset(Files.Count);
        CurrentIndex = CurrentPath is null ? -1 : IndexOf(CurrentPath);
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(HasPrevious));
    }

    private int IndexOf(string path)
    {
        for (var i = 0; i < Files.Count; i++)
        {
            if (string.Equals(Files[i].Path, path, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private Task PlayIndexAsync(int index, double? start = null, bool paused = false)
    {
        if (index < 0 || index >= Files.Count)
        {
            return Task.CompletedTask;
        }

        Play(Files[index].Path, start, paused);
        CurrentIndex = index;
        return Task.CompletedTask;
    }

    private void Play(string path, double? start, bool paused)
    {
        if (Player is null)
        {
            return;
        }

        StoreResume();
        if (Trim is { } openTrim && !string.Equals(openTrim.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            Trim = null;
            openTrim.Dispose();
        }

        ErrorText = null;
        IsLoading = true;
        _endHandled = false;
        Position = 0;
        Duration = 0;
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        Chapters.Clear();
        ChapterMarks = [];
        var full = Path.GetFullPath(path);
        if (!string.Equals(full, CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            Edit.Clear();
            ResetSyncAndAb();
            _hardwareFallback = false;
        }

        CurrentPath = full;

        // Continue where it stopped last time – unless the caller asked for a position.
        _pendingResumeNotice = null;
        if (start is null && AppServices.Settings.ResumePlayback && AppServices.Resume.Get(CurrentPath) is { } resume)
        {
            start = resume;
            _pendingResumeNotice = resume;
        }

        var autoPlay = AppServices.Settings.AutoPlay && !paused;
        OpenedAt = Environment.TickCount64;
        VIDEOit.Core.Diagnostics.Log.Debug($"Open {System.IO.Path.GetFileName(CurrentPath)}: autoplay {autoPlay} (setting {AppServices.Settings.AutoPlay}, paused requested {paused})");
        Player.Open(CurrentPath, start, paused: !autoPlay);
        Host?.FocusVideo();
    }

    /// <summary>Remembers the position of the current file (resume), or forgets it when the file was watched to the end.</summary>
    public void StoreResume()
    {
        if (Player is null || CurrentPath is null || !Player.IsLoaded)
        {
            return;
        }

        var path = CurrentPath;
        var pos = Player.EndReached ? Player.Duration : Player.Position;
        var dur = Player.Duration;
        var resume = AppServices.Settings.ResumePlayback;
        Task.Run(() =>
        {
            if (resume)
            {
                AppServices.Resume.Set(path, pos, dur);
            }

            // Gallery: watched to the end → tick (also without resume).
            if (Core.Media.WatchedStore.IsWatched(pos, dur))
            {
                AppServices.Watched.Mark(path);
            }
        }).Forget("store resume");
    }

    [RelayCommand]
    private async Task Open()
    {
        var files = await Dialogs.OpenFilesAsync(Host.Window, Loc.T("DlgOpenTitle"), [Dialogs.VideoTypes(), Dialogs.AllFiles()], CurrentPath);
        if (files.Count == 1)
        {
            RememberFolder(files[0]);
            await OpenPathAsync(files[0]);
        }
        else if (files.Count > 1)
        {
            RememberFolder(files[0]);
            SetPlaylist(files);
            await PlayIndexAsync(0);
        }
    }

    [RelayCommand]
    private async Task OpenFolder()
    {
        var folder = await Dialogs.OpenFolderAsync(Host.Window, Loc.T("DlgOpenFolderTitle"), CurrentPath);
        if (folder is not null)
        {
            RememberFolder(folder);
            await OpenPathAsync(folder);
        }
    }

    /// <summary>Opens files in new windows (each its own process) – videos side by side.</summary>
    [RelayCommand]
    private async Task OpenInNewWindow()
    {
        var files = await Dialogs.OpenFilesAsync(Host.Window, Loc.T("DlgOpenNewWindowTitle"), [Dialogs.VideoTypes(), Dialogs.AllFiles()], CurrentPath);
        foreach (var f in files)
        {
            StartWindow(f);
        }
    }

    /// <summary>Empty new player window (Ctrl+N).</summary>
    [RelayCommand]
    private void NewWindow() => StartWindow(null);

    /// <summary>The current file in a second window, at the same position (compare two parts, watch side by side).</summary>
    [RelayCommand]
    private void DuplicateWindow()
    {
        if (CurrentPath is not null)
        {
            StartWindow(CurrentPath, Position, mute: true);
        }
    }

    private void StartWindow(string? file, double? start = null, bool mute = false)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null || !File.Exists(exe))
            {
                return;
            }

            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            psi.ArgumentList.Add("--new-window");
            if (start is > 0)
            {
                psi.ArgumentList.Add("--start");
                psi.ArgumentList.Add(start.Value.ToString("0.###", CultureInfo.InvariantCulture));
            }

            if (mute)
            {
                psi.ArgumentList.Add("--mute");
            }

            if (file is not null)
            {
                psi.ArgumentList.Add(file);
            }

            Process.Start(psi)?.Dispose();
        }
        catch (Exception e)
        {
            ShowToast(Loc.F("ErrNewWindow", e.Message), true);
        }
    }

    private static void RememberFolder(string path)
    {
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (folder is not null && !string.Equals(folder, AppServices.Settings.LastFolder, StringComparison.OrdinalIgnoreCase))
        {
            AppServices.Settings.LastFolder = folder;
        }
    }

    [RelayCommand]
    private async Task LoadSubtitleFile()
    {
        if (!HasFile)
        {
            return;
        }

        var file = await Dialogs.OpenFileAsync(Host.Window, Loc.T("DlgSubtitleTitle"), [Dialogs.SubtitleTypes(), Dialogs.AllFiles()], CurrentPath);
        if (file is not null)
        {
            LoadSubtitle(file);
        }
    }

    public void LoadSubtitle(string path)
    {
        Player?.AddSubtitle(path);
        ShowOsd(Loc.F("OsdSubtitleLoaded", Path.GetFileName(path)), "IconSubtitlesOutline");
    }

    // ------------------------------------------------------------------------------------------------ file actions

    /// <summary>Context menu "Save as…": the video under a new name – with cuts and edits re-encoded, without changes copied as it is.</summary>
    [RelayCommand]
    private Task SaveVideoAs() => SaveVideoAsync(copyName: false);

    /// <summary>Context menu "Save copy as…": like "Save as…", the suggested name carries the copy suffix.</summary>
    [RelayCommand]
    private Task SaveVideoCopyAs() => SaveVideoAsync(copyName: true);

    private async Task SaveVideoAsync(bool copyName)
    {
        if (CurrentPath is not { } path || Host is null || IsExporting)
        {
            return;
        }

        // Cuts in the open trim bar or edits/sound effects: the export (re-encoded where needed).
        if (Trim is { CanExport: true } trim)
        {
            await trim.ExportAsync(SaveTarget.SaveAs, suggestOriginalName: !copyName);
            return;
        }

        if (CurrentExportEffects() is not null)
        {
            await SaveEditsAsync(SaveTarget.SaveAs, suggestOriginalName: !copyName);
            return;
        }

        // Nothing changed: the file is copied as it is (no re-encoding, same quality, fast).
        var ext = Path.GetExtension(path);
        var name = copyName
            ? Path.GetFileName(CopyNaming.CopyPath(path, AppServices.Settings.CopySuffix, DateTime.Now, ext))
            : Path.GetFileName(path);
        var target = await Dialogs.SaveFileAsync(Host.Window, Loc.T(copyName ? "DlgSaveCopyAs" : "DlgSaveVideoAs"), name,
            [new Avalonia.Platform.Storage.FilePickerFileType(ext.TrimStart('.').ToUpperInvariant()) { Patterns = ["*" + ext] }],
            path, ext.TrimStart('.'));
        if (string.IsNullOrEmpty(target))
        {
            return;
        }

        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            ShowToast(Loc.T("ToastSameFile"));
            return;
        }

        ShowToast(Loc.F("ToastCopying", Path.GetFileName(target)));
        var temp = AtomicFile.TempNextTo(target, ext);
        try
        {
            // Copied next to the target first: a cancelled or failed copy never leaves half a file under the final name.
            await Task.Run(async () =>
            {
                await using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, true))
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, true))
                {
                    await input.CopyToAsync(output);
                }

                File.SetLastWriteTimeUtc(temp, File.GetLastWriteTimeUtc(path));
                File.Move(temp, target, overwrite: true);
            });
            ShowToast(Loc.F("ToastVideoSaved", Path.GetFileName(target)));
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Warn("Save as failed: " + target, e);
            try
            {
                File.Delete(temp);
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("SaveVideoAsync temp", caught);
            }

            ShowToast(Loc.F("ErrSaveVideo", e.Message), true);
        }
    }

    /// <summary>Saves the current frame next to the video (or where the user picks with Shift).</summary>
    [RelayCommand]
    private async Task SaveStill()
    {
        if (Player is null || CurrentPath is null || !Player.HasVideo)
        {
            return;
        }

        var ext = AppServices.Settings.StillFormat == "jpg" ? ".jpg" : ".png";
        var stamp = TimeFormat.FormatPrecise(Player.Position).Replace(':', '-').Replace('.', '_');
        var name = Path.GetFileNameWithoutExtension(CurrentPath) + "_" + stamp + ext;
        var target = await Dialogs.SaveFileAsync(Host.Window, Loc.T("DlgStillTitle"), name, Dialogs.StillTypes(AppServices.Settings.StillFormat),
            CurrentPath, ext.TrimStart('.'));
        if (target is null)
        {
            return;
        }

        var ok = await Task.Run(() => Player.Screenshot(target));
        ShowToast(ok ? Loc.F("ToastStillSaved", Path.GetFileName(target)) : Loc.T("ErrStill"), !ok);
    }

    [RelayCommand]
    private async Task CopyPath()
    {
        if (CurrentPath is null || Host.Window.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(CurrentPath);
        ShowToast(Loc.T("ToastPathCopied"));
    }

    [RelayCommand]
    private void ShowInExplorer()
    {
        if (CurrentPath is not null)
        {
            ShellActions.ShowInExplorer(CurrentPath);
        }
    }

    [RelayCommand]
    private void OpenWith()
    {
        if (CurrentPath is not null)
        {
            ShellActions.OpenWith(Host.Handle, CurrentPath);
        }
    }
}
