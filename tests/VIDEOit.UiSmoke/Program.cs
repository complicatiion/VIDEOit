using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VIDEOit.App.Controls;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.App.ViewModels;
using VIDEOit.App.Views;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.UiSmoke;

/// <summary>
/// Headless smoke test of the whole app with real playback. Exit code 0 = passed, 1 = failed (the reasons are printed).
/// Checks: no unhandled exception (UI thread, tasks), no error toast, nothing hangs, every step reaches its state.
/// </summary>
internal static class Program
{
    private static readonly List<string> Failures = [];
    private static int _unhandled;
    private static string? _shots;

    private static int Main()
    {
        _shots = Environment.GetEnvironmentVariable("VIDEOIT_SHOTS");
        var folder = Path.Combine(Path.GetTempPath(), "videoit-uismoke-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        // No sound device on build agents; isolated settings (portable layout in the temp folder).
        Environment.SetEnvironmentVariable("VIDEOIT_AUDIO_OUTPUT", "null");
        try
        {
            Run(folder);
        }
        catch (Exception e)
        {
            Fail("crashed: " + e);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
            }
        }

        if (_unhandled > 0)
        {
            Fail($"{_unhandled} unhandled exception(s)");
        }

        Console.WriteLine(Failures.Count == 0 ? "PASSED" : "FAILED:\n  " + string.Join("\n  ", Failures));
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Run(string folder)
    {
        if (!MpvPlayer.TryLoad(out var version, out var error))
        {
            Fail("libmpv not available: " + error);
            return;
        }

        Console.WriteLine($"libmpv {version} from {MpvPlayer.LibraryPath}");
        var videos = CopySeeds(folder);

        // Same order as Program.Main: nothing before the Avalonia setup may create the UI dispatcher.
        AppServices.Initialize();
        CrashGuard.Install();
        Step("no UI dispatcher before the platform starts", () => !DispatcherCreated());
        var s = AppServices.Settings;
        s.AdvancedTools = true;
        s.WindowMaximized = false;
        s.ResumePlayback = false;
        s.AutoPlay = true;
        s.EndAction = EndActions.Stop;
        AppBuilder.Configure<App.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Interlocked.Increment(ref _unhandled);
            Console.WriteLine("UI exception: " + e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Interlocked.Increment(ref _unhandled);
            Console.WriteLine("Task exception: " + e.Exception);
            e.SetObserved();
        };
        Step("all texts exist in English and German", () =>
        {
            var missing = Strings.En.Keys.Except(Strings.De.Keys).Concat(Strings.De.Keys.Except(Strings.En.Keys)).ToList();
            foreach (var m in missing)
            {
                Console.WriteLine("  missing translation: " + m);
            }

            return missing.Count == 0;
        });
        Loc.Apply("de");
        ThemeService.Apply();
        ThemeService.ApplyMotion();

        var vm = new MainViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
        window.Show();
        Pump(400);
        Shot(window, "01-empty");
        Step("empty state", () => vm.IsEmpty && vm.LibraryAvailable && !vm.ShowLibraryError);

        // ---- open: GPU output is not available headless → automatic fallback to software, frames arrive
        Step("open clip.mp4", () =>
        {
            _ = vm.OpenPathAsync(videos[0]);
            return Wait(() => vm.HasFile && vm.Duration > 3.5 && vm.VideoWidth == 320 && !vm.IsLoading);
        });
        var video = window.GetVisualDescendants().OfType<VideoSurface>().Single();
        Step("software fallback after the OpenGL attempt", () => Wait(() => video.Mode == VideoOutputMode.Software, 6000));
        Step("frames reach the window", () => Wait(() => FramesShown(window) > 5, 8000));
        Step("folder became the playlist", () => Wait(() => vm.Files.Count == 3 && vm.CurrentIndex == 0 && vm.HasNext && vm.HasPlaylist));
        CheckToast(vm);

        // ---- transport
        Step("pause / play", () =>
        {
            Wait(() => vm.IsPlaying, 3000);
            vm.TogglePlayCommand.Execute(null);
            if (!Wait(() => vm.IsPaused))
            {
                return false;
            }

            vm.TogglePlayCommand.Execute(null);
            return Wait(() => vm.IsPlaying);
        });
        Step("seek bar (drag + release)", () =>
        {
            vm.TogglePlayCommand.Execute(null);
            Wait(() => vm.IsPaused);
            vm.SeekTo(1.0, false);
            vm.SeekTo(2.0, true);
            return Wait(() => Math.Abs(vm.Position - 2.0) < 0.1) && vm.PositionText == "0:02";
        });
        Step("seek by step with OSD", () =>
        {
            vm.SeekBy(-1);
            return Wait(() => Math.Abs(vm.Position - 1.0) < 0.1) && vm.HasOsd;
        });
        Step("frame step", () =>
        {
            var before = vm.Position;
            vm.FrameStepCommand.Execute(null);
            var ok = Wait(() => vm.Position > before + 0.02);
            if (!ok)
            {
                Console.WriteLine($"  frame step: {before} → vm {vm.Position}, player {vm.Player!.Position}, paused {vm.Player.IsPaused}, seeking {vm.Player.IsSeeking}");
            }

            return ok;
        });
        Step("percent jump (key 5)", () =>
        {
            vm.SeekToPercent(5);
            return Wait(() => Math.Abs(vm.Position - vm.Duration / 2) < 0.2);
        });

        // ---- keyboard on the window
        Step("keyboard: space toggles", () =>
        {
            var was = vm.IsPaused;
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            var ok = Wait(() => vm.IsPaused != was);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            return ok && Wait(() => vm.IsPaused == was);
        });
        Step("keyboard: arrows, M, ]", () =>
        {
            var volume = vm.Volume;
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            var down = Wait(() => vm.Volume < volume - 4);
            window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.M, RawInputModifiers.None);
            var muted = Wait(() => vm.IsMuted && vm.VolumeIcon == "IconVolumeOff");
            window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.M, RawInputModifiers.None);
            var unmuted = Wait(() => !vm.IsMuted);
            window.KeyPressQwerty(PhysicalKey.BracketRight, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.BracketRight, RawInputModifiers.None);
            var faster = Wait(() => Math.Abs(vm.Speed - 1.25) < 0.001 && vm.IsSpeedChanged);
            window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.Shift);
            var normal = Wait(() => Math.Abs(vm.Speed - 1) < 0.001);
            return down && muted && unmuted && faster && normal;
        });

        // ---- mouse: single click pauses (after the double-click time), double click = full screen
        Step("click on the video pauses", () =>
        {
            var was = vm.IsPaused;
            var center = new Point(640, 330);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            return Wait(() => vm.IsPaused != was, 2000);
        });
        Step("wheel changes the volume", () =>
        {
            var before = vm.Volume;
            window.MouseWheel(new Point(640, 330), new Vector(0, 1));
            return Wait(() => vm.Volume > before + 4);
        });

        // ---- speed menu, loop
        Step("speed menu", () =>
        {
            var item = vm.SpeedItems.Single(i => Math.Abs(i.Speed - 1.5) < 0.001);
            item.Command!.Execute(item.Speed);
            return Wait(() => item.IsSelected && vm.SpeedText == "1.5×");
        });
        vm.SetSpeedCommand.Execute(1.0);
        Step("loop toggle", () =>
        {
            vm.ToggleLoopCommand.Execute(null);
            var on = Wait(() => vm.IsLooping);
            vm.ToggleLoopCommand.Execute(null);
            return on && Wait(() => !vm.IsLooping);
        });
        Step("repeat button cycles off, all, this video, off", () =>
        {
            vm.CycleRepeatCommand.Execute(null);
            var all = Wait(() => vm.IsLinear && !vm.IsLooping && vm.RepeatActive && vm.RepeatIcon == "IconRepeat");
            vm.CycleRepeatCommand.Execute(null);
            var one = Wait(() => vm.IsLooping && vm.RepeatIcon == "IconRepeatOnce");
            vm.CycleRepeatCommand.Execute(null);
            var off = Wait(() => !vm.IsLooping && !vm.IsLinear && !vm.RepeatActive);
            Console.WriteLine($"  all {all} one {one} off {off}");
            return all && one && off;
        });

        // ---- next file: tracks and chapters
        Step("next file (tracks.mkv)", () =>
        {
            _ = vm.NextCommand.ExecuteAsync(null);
            return Wait(() => vm.FileName == "tracks.mkv" && vm.VideoHeight == 240 && vm.CurrentIndex == 1);
        });
        Step("audio tracks and subtitles in the menus", () => Wait(() => vm.AudioTracks.Count == 3 && vm.SubtitleTracks.Count == 2 && vm.HasAudioTracks));
        Step("select the second audio track", () =>
        {
            var second = vm.AudioTracks[1];
            second.Command!.Execute(second);
            return Wait(() => vm.AudioTracks.Count == 3 && vm.AudioTracks[1].IsSelected && !vm.AudioTracks[0].IsSelected);
        });
        Step("subtitles off and on (V)", () =>
        {
            vm.CycleSubtitleCommand.Execute(null);
            var changed = Wait(() => vm.SubtitleTracks.Count == 2 && vm.SubtitleTracks.Count(t => t.IsSelected) == 1);
            return changed;
        });
        Step("chapters", () =>
        {
            if (!Wait(() => vm.Chapters.Count == 2 && vm.ChapterMarks.Count == 2))
            {
                return false;
            }

            vm.GoToChapterCommand.Execute(vm.Chapters[1]);
            return Wait(() => Math.Abs(vm.Position - 2) < 0.15);
        });
        Pump(500);
        Step("toast and OSD disappear by themselves", () => Wait(() => vm.Toast is null && !vm.HasOsd, 6000));
        Shot(window, "02-player");

        // ---- 0.0.9: convert button in the top bar (between trim and edit), interface elements can be hidden
        Step("top bar: convert between trim and edit, interface switches hide buttons", () =>
        {
            Button? Named(string name) => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == name);
            var convert = Named("ConvertButton");
            if (convert is null || !convert.IsEffectivelyVisible || !convert.IsEnabled || convert.Parent is not Panel bar)
            {
                return false;
            }

            var i = bar.Children.IndexOf(convert);
            var order = i > 0 && i < bar.Children.Count - 1 &&
                        bar.Children[i - 1] is Button { Command: var trim } && trim == vm.ToggleTrimCommand &&
                        bar.Children[i + 1] is Button { Command: var edit } && edit == vm.ToggleEditCommand;
            var page = vm.SettingsPage;
            page.ShowConvertButton = false;
            page.ShowEditButton = false;
            page.ShowSpeedButton = false;
            Pump(200);
            var hidden = !convert.IsVisible && !vm.ShowEditButton && !vm.ShowSpeedButton && !AppServices.Settings.ShowConvertButton;
            page.ShowConvertButton = true;
            page.ShowEditButton = true;
            page.ShowSpeedButton = true;
            Pump(200);
            return order && hidden && convert.IsVisible && vm.ShowEditButton;
        });
        Step("transparency effects off by default, Mica only with the switch", () =>
        {
            // Defaults of a fresh install; the shared settings file of earlier runs may differ.
            var fresh = new AppSettings();
            var page = vm.SettingsPage;
            var before = page.TransparencyEffects;
            page.TransparencyEffects = false;
            var off = !ThemeService.IsMica;
            page.TransparencyEffects = before;
            return !fresh.TransparencyEffects && fresh.ReuseWindow && off;
        });

        // ---- info panel
        Step("info panel", () =>
        {
            vm.ShowInfo = true;
            Pump(300);
            return Wait(() => vm.InfoRows.Any(r => r.Value == "320 × 240") && vm.InfoRows.Any(r => r.Value.Contains("Software")));
        });
        Pump(300);
        Shot(window, "03-info");
        vm.ShowInfo = false;

        // ---- full screen: control bar floats over the video and hides
        Step("full screen", () =>
        {
            window.ToggleFullScreen();
            Pump(300);
            Shot(window, "05-fullscreen");
            var full = window.IsFullScreen && Grid.GetRow(window.FindControl<Border>("ControlBar")!) == 1;
            window.ToggleFullScreen();
            Pump(300);
            return full && !window.IsFullScreen && Grid.GetRow(window.FindControl<Border>("ControlBar")!) == 2;
        });
        Step("seek bar: the whole height and a few pixels around it can be grabbed", () =>
        {
            var seek = window.GetVisualDescendants().OfType<SeekBar>().First(s => s.Name == "Seek");
            var top = seek.TranslatePoint(new Point(seek.Bounds.Width / 2, 0), window)!.Value;
            window.MouseMove(new Point(top.X, top.Y - 200));
            Pump(50);
            // 1 px inside the top edge (the drawn bar is in the middle, 10 px further down) and 4 px above the control.
            window.MouseMove(new Point(top.X, top.Y + 1));
            var edge = Wait(() => seek.IsPointerOver, 1000);
            window.MouseMove(new Point(top.X, top.Y - 200));
            Pump(50);
            window.MouseMove(new Point(top.X, top.Y - 4));
            var above = Wait(() => seek.IsPointerOver, 1000);
            window.MouseMove(new Point(top.X, top.Y - 200));
            Pump(50);
            Console.WriteLine($"  edge {edge} above {above} height {seek.Bounds.Height}");
            return edge && above;
        });
        Step("full screen controls hide by themselves, mouse and click bring them back", () =>
        {
            var bar = window.FindControl<Border>("ControlBar")!;
            AppServices.Settings.HideControlsAfter = 1;
            window.ToggleFullScreen();
            var hidden = Wait(() => bar.Opacity == 0, 4000);
            window.MouseMove(new Point(300, 200));
            window.MouseMove(new Point(340, 240));
            var moved = Wait(() => bar.Opacity == 1, 2000);
            var again = Wait(() => bar.Opacity == 0, 4000);
            window.MouseDown(new Point(340, 240), MouseButton.Left);
            window.MouseUp(new Point(340, 240), MouseButton.Left);
            var clicked = Wait(() => bar.Opacity == 1, 2000);
            Pump(400);
            window.ToggleFullScreen();
            AppServices.Settings.HideControlsAfter = 5;
            if (vm.IsPaused)
            {
                vm.TogglePlayCommand.Execute(null);
            }

            Console.WriteLine($"  hidden {hidden} moved {moved} again {again} clicked {clicked}");
            return hidden && moved && again && clicked && bar.Opacity == 1;
        });

        Step("full screen with taskbar", () =>
        {
            window.ToggleFullScreen(keepTaskbar: true);
            Pump(300);
            var on = window.IsFullScreen && window.WindowState != WindowState.FullScreen && Grid.GetRow(window.FindControl<Border>("ControlBar")!) == 1;
            window.ToggleFullScreen();
            Pump(300);
            return on && !window.IsFullScreen;
        });
        Step("kiosk: no chrome, keys locked, Alt+F2 leaves", () =>
        {
            window.EnterKiosk();
            Pump(300);
            var on = window.IsKiosk && vm.IsKiosk && window.Topmost && window.IsFullScreen && !vm.ShowPlayerChrome;
            var paused = vm.IsPaused;
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            var locked = vm.IsPaused == paused;
            Shot(window, "22-kiosk");
            window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.F2, RawInputModifiers.Alt);
            return on && locked && Wait(() => !window.IsKiosk && !vm.IsKiosk && !window.IsFullScreen && !window.Topmost);
        });
        Step("media keys act once (key + media session within 300 ms)", () =>
        {
            var paused = vm.IsPaused;
            window.MediaActionAsync(MediaAction.PlayPause).GetAwaiter().GetResult();
            window.MediaActionAsync(MediaAction.PlayPause).GetAwaiter().GetResult();
            var once = Wait(() => vm.IsPaused != paused, 3000);
            Pump(400);
            var stays = vm.IsPaused != paused;
            window.MediaActionAsync(MediaAction.PlayPause).GetAwaiter().GetResult();
            return once && stays && Wait(() => vm.IsPaused == paused, 3000);
        });

        // ---- end action "next": the last frame of tracks.mkv moves on to the third file
        Step("end action: next video", () =>
        {
            AppServices.Settings.EndAction = EndActions.Next;
            vm.SeekTo(vm.Duration - 0.3, true);
            vm.Player!.Play();
            return Wait(() => vm.CurrentIndex == 2 && vm.FileName == "zclip.mp4", 8000);
        });
        AppServices.Settings.EndAction = EndActions.Stop;
        Step("previous goes back to the start first", () =>
        {
            vm.SeekTo(3.6, true);
            Wait(() => vm.Position > 3.4);
            _ = vm.PreviousCommand.ExecuteAsync(null);
            return Wait(() => vm.Position < 0.3 && vm.CurrentIndex == 2);
        });

        // ---- broken file: message, no crash; the player still works afterwards
        Step("broken file shows a message", () =>
        {
            var broken = Path.Combine(folder, "broken.mp4");
            File.WriteAllBytes(broken, [.. Enumerable.Range(0, 2048).Select(i => (byte)(i * 13))]);
            _ = vm.OpenPathAsync(broken);
            return Wait(() => vm.ErrorText is not null && !vm.IsLoading);
        });
        Step("recovers with the next file", () =>
        {
            _ = vm.OpenPathAsync(videos[0]);
            return Wait(() => vm.ErrorText is null && vm.Duration > 3.5 && vm.FileName == "clip.mp4");
        });


        // ---- trimming: scissors, remove a part, preview skip, save as copy, overwrite the original
        var ffmpeg = new[] { "/usr/bin/ffmpeg", "/usr/local/bin/ffmpeg" }.FirstOrDefault(File.Exists) ?? Environment.GetEnvironmentVariable("VIDEOIT_FFMPEG");
        if (ffmpeg is not null)
        {
            FfmpegTool.Override = ffmpeg;
        }

        Step("trim bar opens (T)", () =>
        {
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.T, RawInputModifiers.None);
            return Wait(() => vm.Trim is not null && vm.ShowTrimBar);
        });
        var trim = vm.Trim!;
        Step("timeline thumbnails", () => Wait(() => trim.Thumbnails.Count >= 2, 15000));
        Step("cut with S, remove the part with Del", () =>
        {
            vm.SeekTo(1.0, true);
            Wait(() => Math.Abs(vm.Position - 1.0) < 0.06);
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.S, RawInputModifiers.None);
            vm.SeekTo(2.0, true);
            Wait(() => Math.Abs(vm.Position - 2.0) < 0.06);
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.S, RawInputModifiers.None);
            vm.SeekTo(1.5, true);
            Wait(() => Math.Abs(vm.Position - 1.5) < 0.06);
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            return Wait(() => trim.Document.KeptRanges.Count == 2 && Math.Abs(trim.Document.KeptDuration - 3) < 0.1) && trim.CanExport;
        });
        Step("undo / redo (Ctrl+Z / Ctrl+Y)", () =>
        {
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            var undone = Wait(() => trim.Document.IsUnchanged);
            window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.Y, RawInputModifiers.Control);
            return undone && Wait(() => !trim.Document.IsUnchanged);
        });
        Step("preview jumps over the removed part", () =>
        {
            trim.PreviewSkip = true;
            vm.SeekTo(0.7, true);
            Wait(() => Math.Abs(vm.Position - 0.7) < 0.06);
            vm.Player!.Play();
            var started = Environment.TickCount64;
            var jumped = Wait(() => vm.Position > 2.05, 4000);
            var took = Environment.TickCount64 - started;
            vm.Player.Pause();
            Console.WriteLine($"  reached 2.05 s after {took} ms");
            return jumped && took < 1500; // without the jump it would take 1.35 s of real playback
        });
        Pump(300);
        Shot(window, "09-trim");
        if (ffmpeg is null)
        {
            Console.WriteLine("ffmpeg not found – export steps skipped");
        }
        else
        {
            Step("save as copy (fast)", () =>
            {
                trim.Mode = trim.ModeChoices[0];
                var task = trim.ExportAsync(SaveTarget.Copy);
                return Wait(() => task.IsCompleted, 20000) && task.Result is { } copy && File.Exists(copy) &&
                       Path.GetFileName(copy) == "clip_copy.mp4" && vm.Toast?.Contains("clip_copy.mp4") == true;
            });
            Step("save as copy (frame exact)", () =>
            {
                trim.Mode = trim.ModeChoices[1];
                var task = trim.ExportAsync(SaveTarget.Copy);
                return Wait(() => task.IsCompleted, 60000) && task.Result is { } copy && File.Exists(copy) && Path.GetFileName(copy) == "clip_copy (2).mp4";
            });
            Step("overwrite the original (reopens the trimmed file)", () =>
            {
                AppServices.Settings.ConfirmOverwrite = false;
                trim.Mode = trim.ModeChoices[1];
                var before = new FileInfo(videos[0]).Length;
                var task = trim.ExportAsync(SaveTarget.Overwrite);
                var ok = Wait(() => task.IsCompleted, 60000) && task.Result == videos[0];
                ok &= Wait(() => vm.Trim is null && vm.FileName == "clip.mp4" && vm.Duration is > 2.9 and < 3.15, 10000);
                Console.WriteLine($"  size {before} → {new FileInfo(videos[0]).Length}, duration {vm.Duration:0.000}, result {(task.IsCompleted ? task.Result : "running")}, trim {vm.Trim is not null}, file {vm.FileName}, toast {vm.Toast}");
                return ok;
            });
            Step("no temporary files left", () => !Directory.EnumerateFiles(folder, ".~videoit-*").Any());
        }

        Step("Explorer \"Trim\" opens the trim bar", () =>
        {
            _ = vm.OpenRequestAsync(new Core.Cli.CommandLine(Core.Cli.CliAction.Open, [videos[1]]) { Trim = true });
            return Wait(() => vm.Trim is { } t && t.Path == videos[1], 10000);
        });
        Step("Esc closes the unchanged trim bar", () =>
        {
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            return Wait(() => vm.Trim is null);
        });

        // ---- 0.0.4: held keys, filmstrip, gallery, edit panel, sound, play order, Backspace
        Step("held space toggles only once", () =>
        {
            var was = vm.IsPaused;
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(300);
            var once = vm.IsPaused != was;
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            return once && Wait(() => vm.IsPaused == was);
        });
        Step("keyboard shortcuts can be switched off", () =>
        {
            AppServices.Settings.KeyboardShortcuts = false;
            var muted = vm.IsMuted;
            window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.M, RawInputModifiers.None);
            Pump(200);
            var ignored = vm.IsMuted == muted;
            AppServices.Settings.KeyboardShortcuts = true;
            return ignored;
        });
        Step("filmstrip (B) lists the folder and switches videos", () =>
        {
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.B, RawInputModifiers.None);
            if (!Wait(() => vm.ShowFilmstripBar))
            {
                return false;
            }

            var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FilmList");
            var shown = Wait(() => list.ItemCount == vm.Files.Count && list.SelectedIndex == vm.CurrentIndex);
            list.SelectedIndex = 1;
            return shown && Wait(() => vm.CurrentIndex == 1 && vm.HasFile && !vm.IsLoading);
        });
        Step("filmstrip thumbnails load", () => Wait(() => window.GetVisualDescendants().OfType<ThumbImage>().Count(t => t.Source is not null) >= 2, 20000));
        Pump(300);
        Shot(window, "10-filmstrip");
        Step("filmstrip scrolls sideways with the wheel and the touchpad", () =>
        {
            var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FilmList");
            // Narrower than the thumbnails of the folder, so there is something to scroll.
            list.MaxWidth = 200;
            Pump(300);
            var sv = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            sv.Offset = default;
            var at = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height / 2), window)!.Value;
            window.MouseWheel(at, new Vector(0, -1));
            Pump(100);
            var wheel = sv.Offset.X;
            window.MouseWheel(at, new Vector(0.5, 0));
            Pump(100);
            var touchpad = sv.Offset.X;
            Console.WriteLine($"  extent {sv.Extent.Width:0} viewport {sv.Viewport.Width:0} wheel {wheel:0} touchpad {touchpad:0}");
            list.MaxWidth = double.PositiveInfinity;
            Pump(200);
            return wheel > 100 && touchpad < wheel && touchpad >= 0;
        });
        vm.ToggleFilmstripCommand.Execute(null);

        Step("gallery (G) shows the folder with thumbnails", () =>
        {
            window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.G, RawInputModifiers.None);
            return Wait(() => vm.IsGallery && vm.Gallery.Rows.SelectMany(r => r.Items).Count() >= 3) &&
                   Wait(() => window.GetVisualDescendants().OfType<ThumbImage>().Count(t => t.IsEffectivelyVisible && t.Source is not null) >= 3, 20000);
        });
        Pump(300);
        Shot(window, "11-gallery");
        // ---- 0.0.5: gallery search, filter, sort, tile size, context menu, watched
        Step("gallery search and filter", () =>
        {
            var g = vm.Gallery;
            var all = g.Rows.SelectMany(r => r.Items).Count(i => i.IsVideo);
            g.Search = "clip";
            var found = Wait(() => g.Rows.SelectMany(r => r.Items).Count(i => i.IsVideo) is > 0 and var n && n < all + 1 &&
                                   g.Rows.SelectMany(r => r.Items).All(i => i.Name.Contains("clip", StringComparison.OrdinalIgnoreCase)));
            g.Search = "";
            var back = Wait(() => g.Rows.SelectMany(r => r.Items).Count(i => i.IsVideo) == all);
            g.Filter = g.FilterChoices.Single(c => c.Value == "Watched");
            var none = Wait(() => !g.Rows.SelectMany(r => r.Items).Any(i => i.IsVideo && !i.IsWatched));
            g.Filter = g.FilterChoices[0];
            return found && back && none && Wait(() => g.Rows.SelectMany(r => r.Items).Count(i => i.IsVideo) == all);
        });
        Step("gallery sort descending", () =>
        {
            var g = vm.Gallery;
            g.Sort = g.SortChoices.Single(c => c.Value == SortModes.Name);
            g.SortDescending = true;
            var names = g.Rows.SelectMany(r => r.Items).Where(i => i.IsVideo).Select(i => i.Name).ToList();
            var desc = names.SequenceEqual(names.OrderByDescending(n => n, Core.Files.NaturalComparer.Instance));
            g.SortDescending = false;
            return desc && AppServices.Settings.GallerySort == SortModes.Name;
        });
        Step("gallery back / forward: history, two-finger swipe, mouse buttons, Alt+arrows", () =>
        {
            var g = vm.Gallery;
            var start = g.Folder!;
            var parent = Path.GetDirectoryName(start)!;
            g.UpCommand.Execute(null);
            var up = Wait(() => g.Folder == parent);
            _ = g.BackCommand.ExecuteAsync(null);
            var back = Wait(() => g.Folder == start);
            _ = g.ForwardCommand.ExecuteAsync(null);
            var forward = Wait(() => g.Folder == parent);
            // Fingers to the right: back (several small touchpad steps, one gesture = one step).
            for (var i = 0; i < 8; i++)
            {
                window.MouseWheel(new Point(640, 400), new Vector(0.5, 0));
            }

            var swipe = Wait(() => g.Folder == start && !g.IsScanning);
            Pump(500);
            window.MouseDown(new Point(640, 400), MouseButton.XButton2);
            window.MouseUp(new Point(640, 400), MouseButton.XButton2);
            var mouse = Wait(() => g.Folder == parent);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            var alt = Wait(() => g.Folder == start && !g.IsScanning);
            Pump(300);
            Console.WriteLine($"  up {up} back {back} forward {forward} swipe {swipe} mouse {mouse} alt {alt}");
            return up && back && forward && swipe && mouse && alt && Wait(() => g.Rows.SelectMany(r => r.Items).Any(i => i.Name == "clip.mp4"));
        });
        Step("gallery tile size changes the columns", () =>
        {
            var g = vm.Gallery;
            var view = window.GetVisualDescendants().OfType<GalleryView>().Single();
            var before = view.TileWidth;
            g.TileSize = 400;
            var larger = Wait(() => view.TileWidth >= 400 && AppServices.Settings.GalleryTileSize == 400);
            g.TileSize = 210;
            return larger && Wait(() => Math.Abs(view.TileWidth - before) < 1);
        });
        Step("gallery tiles have a context menu", () =>
            window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("gallerytile")).All(b => b.ContextMenu is { ItemCount: >= 10 }));
        Step("gallery marks a video as watched", () =>
        {
            var item = vm.Gallery.Rows.SelectMany(r => r.Items).First(i => i.IsVideo && !i.IsWatched);
            AppServices.Settings.ShowWatchedMarker = true;
            vm.Gallery.MarkWatchedCommand.Execute(item);
            var marked = Wait(() => vm.Gallery.Rows.SelectMany(r => r.Items).Any(i => i.Path == item.Path && i.IsWatched && i.ShowWatchedMarker));
            Pump(200);
            Shot(window, "16-gallery-watched");
            AppServices.Settings.ShowWatchedMarker = false;
            marked &= !vm.Gallery.Rows.SelectMany(r => r.Items).First(i => i.Path == item.Path).ShowWatchedMarker;
            var again = vm.Gallery.Rows.SelectMany(r => r.Items).First(i => i.Path == item.Path);
            vm.Gallery.MarkWatchedCommand.Execute(again);
            return marked && Wait(() => vm.Gallery.Rows.SelectMany(r => r.Items).Any(i => i.Path == item.Path && !i.IsWatched));
        });
        Step("gallery refreshes when a file appears", () =>
        {
            var folder = vm.Gallery.Folder!;
            var count = vm.Gallery.Rows.SelectMany(r => r.Items).Count();
            var copy = Path.Combine(folder, "zz-new.mp4");
            File.Copy(videos[0], copy, true);
            var seen = Wait(() => vm.Gallery.Rows.SelectMany(r => r.Items).Count() == count + 1, 8000);
            File.Delete(copy);
            return seen && Wait(() => vm.Gallery.Rows.SelectMany(r => r.Items).Count() == count, 8000);
        });

        // ---- 0.0.6: selection, presets
        Step("gallery selection: check box, Ctrl+A, Esc", () =>
        {
            var g = vm.Gallery;
            var tiles = g.Rows.SelectMany(r => r.Items).Where(i => i.IsVideo).ToList();
            g.ToggleSelectCommand.Execute(tiles[0]);
            var one = g.SelectionCount == 1 && g.HasSelection;
            g.SelectRange(tiles[2], add: true);
            var range = g.SelectionCount == 3;
            g.ToggleSelectAllCommand.Execute(null);
            var cleared = !g.HasSelection;
            g.ToggleSelectAllCommand.Execute(null);
            var all = g.SelectionCount == tiles.Count;
            Pump(300);
            Shot(window, "20-gallery-selection");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            return one && range && cleared && all && Wait(() => !g.HasSelection) && vm.IsGallery;
        });
        Step("click selects while selecting, opens otherwise", () =>
        {
            var g = vm.Gallery;
            var video = g.Rows.SelectMany(r => r.Items).First(i => i.IsVideo);
            g.ClickAsync(video, ctrl: true, shift: false).GetAwaiter().GetResult();
            var selected = video.IsSelected && vm.IsGallery;
            g.ClearSelection();
            return selected && !g.HasSelection;
        });
        Step("tile size presets cycle", () =>
        {
            var g = vm.Gallery;
            g.TileSize = 210;
            g.CycleTileSizeCommand.Execute(null);
            var l = g.TileSize == 280;
            g.CycleTileSizeCommand.Execute(null);
            g.CycleTileSizeCommand.Execute(null);
            var s0 = g.TileSize == 160;
            g.TileSize = 210;
            return l && s0;
        });

        Step("gallery opens a video", () =>
        {
            var item = vm.Gallery.Rows.SelectMany(r => r.Items).First(i => i.Name == "clip.mp4");
            vm.Gallery.OpenCommand.Execute(item);
            var ok = Wait(() => vm.IsPlayerMode && vm.FileName == "clip.mp4" && vm.Duration > 2 && !vm.IsLoading);
            Console.WriteLine($"  player {vm.IsPlayerMode} file {vm.FileName} duration {vm.Duration:0.000} loading {vm.IsLoading} error '{vm.ErrorText}'");
            return ok;
        });

        Step("edit panel (E): picture filters in the preview", () =>
        {
            window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.E, RawInputModifiers.None);
            if (!Wait(() => vm.ShowEditPanel))
            {
                return false;
            }

            vm.Edit.Brightness = 30;
            vm.Edit.Saturation = -40;
            return Wait(() => (vm.Player!.GetString("vf") ?? "").Contains("eq"));
        });
        Step("temperature and looks reach the preview", () =>
        {
            vm.Edit.Temperature = 40;
            var temp = Wait(() => (vm.Player!.GetString("vf") ?? "").Contains("colortemperature"));
            vm.Edit.IsLooksTab = true;
            vm.Edit.SelectedLook = vm.Edit.LookItems.Single(l => l.Id == "cinema");
            vm.Edit.LookStrength = 80;
            var look = Wait(() => (vm.Player!.GetString("vf") ?? "").Contains("colorbalance"));
            var thumbs = Wait(() => vm.Edit.LookItems.All(l => l.HasThumb), 30000);
            Console.WriteLine($"  look previews {vm.Edit.LookItems.Count(l => l.HasThumb)}/{vm.Edit.LookItems.Count}");
            look &= thumbs;
            Pump(400);
            Shot(window, "21-edit-looks");
            vm.Edit.SelectedLook = vm.Edit.LookItems[0];
            vm.Edit.Temperature = 0;
            vm.Edit.IsPictureTab = true;
            return temp && look && Wait(() => !(vm.Player!.GetString("vf") ?? "").Contains("colorbalance"));
        });
        Step("crop frame and rotation", () =>
        {
            vm.Edit.IsCropTab = true;
            if (!Wait(() => window.GetVisualDescendants().OfType<CropOverlay>().Any(o => o.IsEffectivelyVisible)))
            {
                return false;
            }

            vm.Edit.CropFrame = new Core.Editing.NormRect(0.25, 0, 0.5, 1);
            Pump(200);
            Shot(window, "12-edit-crop");
            vm.Edit.IsRotateTab = true;
            vm.Edit.RotateRightCommand.Execute(null);
            return Wait(() => vm.Edit.Adjust.HasCrop && (vm.Player!.GetString("vf") ?? "").Contains("crop=160:180:80:0") &&
                              (vm.Player.GetString("vf") ?? "").Contains("transpose=1"));
        });
        Pump(300);
        Shot(window, "13-edit-rotated");
        if (FfmpegTool.IsAvailable)
        {
            Step("save the edited video as copy", () =>
            {
                var before = Directory.GetFiles(folder, "*.mp4").Length;
                _ = vm.Edit.SaveCopyCommand.ExecuteAsync(null);
                return Wait(() => !vm.IsExporting && Directory.GetFiles(folder, "*.mp4").Length == before + 1, 30000);
            });
        }

        vm.Edit.ResetAllCommand.Execute(null);
        Step("reset removes the filters", () => Wait(() => (vm.Player!.GetString("vf") ?? "") == ""));
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Step("Esc closes the edit panel", () => Wait(() => !vm.ShowEditPanel));

        Step("equalizer and volume above 100 %", () =>
        {
            vm.Equalizer.IsOn = true;
            vm.Equalizer.Preset = vm.Equalizer.Presets.First(p => p.Value == Core.Audio.EqualizerPresets.Bass);
            var eq = Wait(() => (vm.Player!.GetString("af") ?? "").Contains("vieq0") && vm.Equalizer.IsActive);
            vm.Equalizer.Low = 9;
            vm.SetVolume(140);
            var boost = Wait(() => (vm.Player!.GetString("af") ?? "").Contains("viboost") && Math.Abs(vm.Player.Volume - 100) < 0.5 && vm.IsBoosted);
            Console.WriteLine($"  boost: af '{vm.Player!.GetString("af")}' mpv vol {vm.Player.Volume} vm vol {vm.Volume} max {vm.MaxVolume} boosted {vm.IsBoosted}");
            var eqButton = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EqButton");
            eqButton.Flyout?.ShowAt(eqButton);
            Pump(300);
            Shot(window, "14-equalizer");
            eqButton.Flyout?.Hide();
            vm.SetVolume(80);
            vm.Equalizer.IsOn = false;
            var off = Wait(() => (vm.Player!.GetString("af") ?? "") == "");
            Console.WriteLine($"  eq {eq} boost {boost} off {off} af '{vm.Player!.GetString("af")}' vol {vm.Player.Volume} active {vm.Equalizer.IsActive}");
            return eq && boost && off;
        });
        Step("linear order wraps around at the end", () =>
        {
            vm.ToggleLinearCommand.Execute(null);
            _ = vm.GoToAsync(vm.Files.Count - 1);
            if (!Wait(() => vm.CurrentIndex == vm.Files.Count - 1 && !vm.IsLoading))
            {
                return false;
            }

            _ = vm.NextCommand.ExecuteAsync(null);
            return Wait(() => vm.CurrentIndex == 0 && vm.IsLinear);
        });
        Step("shuffle picks another video", () =>
        {
            vm.ToggleShuffleCommand.Execute(null);
            var current = vm.CurrentIndex;
            _ = vm.NextCommand.ExecuteAsync(null);
            var ok = Wait(() => vm.CurrentIndex != current && vm.IsShuffle && !vm.IsLinear);
            vm.ToggleShuffleCommand.Execute(null);
            return ok && vm.PlayOrder == Core.Media.PlayOrders.Off;
        });
        Step("Backspace closes the video", () =>
        {
            window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
            return Wait(() => vm.IsEmpty && !vm.HasFile);
        });
        Step("reopen after closing", () =>
        {
            _ = vm.OpenPathAsync(videos[0]);
            var ok = Wait(() => vm.HasFile && vm.Duration > 2.5 && !vm.IsLoading);
            Console.WriteLine($"  reopen: file {vm.HasFile} dur {vm.Duration} loading {vm.IsLoading} err {vm.ErrorText} path {vm.CurrentPath}");
            return ok;
        });

        // ---- 0.0.5: delays, A-B repeat, keyboard overlay, picture in picture
        Step("audio and subtitle delay (Ctrl/Ctrl+Shift +/−)", () =>
        {
            window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
            window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
            window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control | RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.Minus, RawInputModifiers.Control | RawInputModifiers.Shift);
            var ok = Wait(() => vm.AudioDelay == 100 && vm.SubtitleDelay == -50) &&
                     Wait(() => Math.Abs((vm.Player!.GetDouble("audio-delay") ?? 0) - 0.1) < 0.001);
            window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.Control);
            return ok && Wait(() => vm.AudioDelay == 0 && vm.SubtitleDelay == 0);
        });
        Step("A-B repeat (Shift+L)", () =>
        {
            vm.SeekTo(0.5, true);
            Wait(() => Math.Abs(vm.Position - 0.5) < 0.2);
            window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.L, RawInputModifiers.Shift);
            var a = Wait(() => vm.AbA is not null && vm.HasAb);
            vm.SeekTo(1.5, true);
            Wait(() => Math.Abs(vm.Position - 1.5) < 0.2);
            window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.L, RawInputModifiers.Shift);
            var b = Wait(() => vm.AbB is not null && vm.Player!.AbLoopB is not null);
            Pump(200);
            Shot(window, "17-ab-repeat");
            window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.L, RawInputModifiers.Shift);
            return a && b && Wait(() => vm.AbA is null && vm.Player!.AbLoopA is null);
        });
        Step("keyboard overlay (F1)", () =>
        {
            window.KeyPressQwerty(PhysicalKey.F1, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.F1, RawInputModifiers.None);
            var shown = Wait(() => vm.ShowShortcuts && vm.ShortcutGroups.Count == 6);
            Pump(300);
            Shot(window, "18-shortcuts");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            return shown && Wait(() => !vm.ShowShortcuts);
        });
        Step("picture in picture (Ctrl+P) and back (Esc)", () =>
        {
            var width = window.Width;
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.P, RawInputModifiers.Control);
            var small = Wait(() => window.IsPip && vm.IsPip && window.Topmost && window.Width < 600 && !vm.ShowPlayerChrome);
            Pump(300);
            Shot(window, "19-pip");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            return small && Wait(() => !window.IsPip && !vm.IsPip && Math.Abs(window.Width - width) < 2 && vm.ShowPlayerChrome);
        });
        Step("video context menu with save as and save copy as", () =>
        {
            var stage = window.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "Stage");
            if (stage.ContextMenu is not { ItemCount: > 10 } menu)
            {
                return false;
            }

            menu.Open(stage);
            Pump(300);
            var items = menu.Items.OfType<MenuItem>().ToList();
            var save = items.Count(i => ReferenceEquals(i.Command, vm.SaveVideoAsCommand) || ReferenceEquals(i.Command, vm.SaveVideoCopyAsCommand));
            Shot(window, "26-context-menu");
            menu.Close();
            Pump(200);
            Console.WriteLine($"  {items.Count} entries, save entries {save}");
            return save == 2 && vm.SaveVideoAsCommand.CanExecute(null);
        });
        Step("50 switches between full screen, picture in picture and normal", () =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var before = GC.GetTotalMemory(true);
            for (var i = 0; i < 50; i++)
            {
                switch (i % 3)
                {
                    case 0:
                        window.ToggleFullScreen();
                        Pump(20);
                        window.ToggleFullScreen();
                        break;
                    case 1:
                        vm.TogglePipCommand.Execute(null);
                        Pump(20);
                        vm.TogglePipCommand.Execute(null);
                        break;
                    default:
                        Pump(20);
                        break;
                }
            }

            var back = Wait(() => !window.IsFullScreen && !window.IsPip && vm.ShowPlayerChrome);
            Pump(500);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var after = GC.GetTotalMemory(true);
            Console.WriteLine($"  managed memory {before / 1048576.0:0.0} → {after / 1048576.0:0.0} MB, player loaded {vm.HasFile}");
            return back && vm.HasFile && after - before < 64L * 1024 * 1024;
        });

        // ---- settings page
        Step("settings page", () =>
        {
            vm.OpenSettingsCommand.Execute(null);
            Pump(300);
            var page = vm.SettingsPage;
            page.SeekStep = 7;
            page.EndAction = page.EndChoices.Single(c => c.Value == EndActions.Next);
            var ok = AppServices.Settings.SeekStep == 7 && AppServices.Settings.EndAction == EndActions.Next;
            page.EndAction = page.EndChoices.Single(c => c.Value == EndActions.Stop);
            return ok && AppServices.Settings.EndAction == EndActions.Stop && vm.IsSettings;
        });
        Pump(300);
        Shot(window, "04-settings");
        if (window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroller)
        {
            scroller.Offset = new Vector(0, 380);
            Pump(300);
            Shot(window, "04b-settings-interface");
            scroller.Offset = new Vector(0, 700);
            Pump(300);
            Shot(window, "06a-settings-resume");
            scroller.Offset = new Vector(0, 1700);
            Pump(300);
            Shot(window, "06b-settings-trim");
            scroller.Offset = new Vector(0, 2350);
            Pump(300);
            Shot(window, "06c-settings-formats");
            scroller.Offset = new Vector(0, scroller.Extent.Height);
            Pump(300);
            Shot(window, "07-settings-performance");
            scroller.Offset = default;
        }
        Step("settings: kiosk, PiP, windows, help and cache viewer cards", () =>
        {
            var page = vm.SettingsPage;
            page.KioskLogoSize = 20;
            page.PipCorner = page.CornerChoices.Single(c => c.Value == Corners.TopLeft);
            page.FullScreenMode = page.FullScreenChoices.Single(c => c.Value == FullScreenModes.KeepTaskbar);
            page.ShowFolderPosition = false;
            var pill = !vm.ShowPlaylistPill;
            page.ShowFolderPosition = true;
            page.CacheViewerOpen = true;
            var viewer = Wait(() => page.HasCacheFolders);
            var ok = AppServices.Settings.KioskLogoSize == 20 && AppServices.Settings.PipCorner == Corners.TopLeft &&
                     AppServices.Settings.FullScreenMode == FullScreenModes.KeepTaskbar && page.ShortcutGroups.Count == 6;
            page.FullScreenMode = page.FullScreenChoices[0];
            page.PipCorner = page.CornerChoices.Single(c => c.Value == Corners.BottomRight);
            if (window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } sv)
            {
                var kiosk = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Loc.T("SetKioskTitle"));
                if (kiosk is not null && kiosk.TranslatePoint(default, sv.Content as Visual ?? sv) is { } at)
                {
                    sv.Offset = new Vector(0, Math.Max(0, at.Y - 20));
                    Pump(300);
                    Shot(window, "23-settings-kiosk");
                }

                var help = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Loc.T("SetHelpTitle"));
                if (help is not null && help.TranslatePoint(default, sv.Content as Visual ?? sv) is { } h)
                {
                    sv.Offset = new Vector(0, Math.Max(0, h.Y - 20));
                    Pump(300);
                    Shot(window, "24-settings-help");
                }

                sv.Offset = default;
            }

            page.CacheViewerOpen = false;
            return ok && pill && viewer;
        });
        Step("file types: More adds the uncommon formats", () =>
        {
            var page = vm.SettingsPage;
            page.SelectFormatsCommand.Execute("recommended");
            var common = page.Formats.Count(f => f.IsSelected);
            page.SelectFormatsCommand.Execute("more");
            return common > 0 && page.Formats.All(f => f.IsSelected);
        });
        Step("tooltips switch and delay", () =>
        {
            var page = vm.SettingsPage;
            page.ShowTooltips = false;
            var off = !ToolTip.GetServiceEnabled(window);
            page.ShowTooltips = true;
            return off && ToolTip.GetServiceEnabled(window) && AppServices.Settings.TooltipDelay == 750;
        });
        Step("error analysis: log off by default, switch writes, verbose, delete", () =>
        {
            var page = vm.SettingsPage;
            var folder = AppServices.Paths.Logs;
            VIDEOit.Core.Diagnostics.Log.DeleteAll(folder);
            var offByDefault = !page.LogEnabled && !page.LogVerbose && page.CrashReports && !page.LogVerboseEnabled;
            VIDEOit.Core.Diagnostics.Log.Warn("smoke: not written");
            var nothing = !File.Exists(VIDEOit.Core.Diagnostics.Log.CurrentFile);
            page.LogEnabled = true;
            var verboseUsable = page.LogVerboseEnabled;
            VIDEOit.Core.Diagnostics.Log.Warn("smoke: written");
            page.LogVerbose = true;
            vm.TogglePlayCommand.Execute("smoke");
            vm.TogglePlayCommand.Execute("smoke");
            var text = File.Exists(VIDEOit.Core.Diagnostics.Log.CurrentFile) ? File.ReadAllText(VIDEOit.Core.Diagnostics.Log.CurrentFile!) : "";
            var written = text.Contains("smoke: written") && !text.Contains("smoke: not written") && text.Contains("Play/pause by smoke");
            if (window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } sv &&
                window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Loc.T("SetDiagnostics")) is { } title &&
                title.TranslatePoint(default, sv.Content as Visual ?? sv) is { } at)
            {
                sv.Offset = new Vector(0, Math.Max(0, at.Y - 20));
                Pump(300);
                // The title's position is measured before the page has its final layout: measure again after scrolling.
                if (title.TranslatePoint(default, sv) is { } inView)
                {
                    sv.Offset = new Vector(0, Math.Max(0, sv.Offset.Y + inView.Y - 60));
                    Pump(300);
                }

                Shot(window, "25-settings-diagnostics");
                sv.Offset = default;
            }

            page.LogVerbose = false;
            page.LogEnabled = false;
            page.DeleteLogsCommand.Execute(null);
            var deleted = !File.Exists(VIDEOit.Core.Diagnostics.Log.CurrentFile) && page.LogDeleteText.Length > 0;
            var updatesOff = !page.UpdateCheck && !page.CheckUpdatesCommand.CanExecute(null);
            Console.WriteLine($"  default {offByDefault} nothing {nothing} verbose {verboseUsable} written {written} deleted {deleted} updates off {updatesOff}");
            return offByDefault && nothing && verboseUsable && written && deleted && updatesOff;
        });
        Step("Mica theme falls back without Windows 11", () =>
        {
            var page = vm.SettingsPage;
            page.Theme = page.ThemeChoices.Single(c => c.Value == ThemeModes.MicaDark);
            Pump(200);
            var fallback = ThemeService.MicaAvailable ? ThemeService.IsMica : !ThemeService.IsMica && window.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
            Console.WriteLine($"  mica available {ThemeService.MicaAvailable}, on {ThemeService.IsMica}, variant {window.ActualThemeVariant}");
            page.Theme = page.ThemeChoices.Single(c => c.Value == ThemeModes.Dark);
            return fallback;
        });
        Step("back to the player", () =>
        {
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            return Wait(() => vm.IsPlayerMode);
        });
        Step("converter window converts to web", () =>
        {
            if (!FfmpegTool.IsAvailable)
            {
                Console.WriteLine("  (ffmpeg missing – converter run skipped)");
                return true;
            }

            var job = new ConvertViewModel([videos[0]], "colortemperature=temperature=5000", 1);
            var cw = new ConvertWindow(job);
            cw.Show();
            job.Format = job.Formats.Single(f => f.Value == VIDEOit.Core.Editing.ConvertFormat.Web);
            job.UseHardware = false;
            job.OutputFolder = Path.GetTempPath();
            Wait(() => job.EncoderText.Contains("x264"), 15000);
            Pump(300);
            Shot(cw, "25-converter");
            job.StartCommand.Execute(null);
            var done = Wait(() => !job.IsRunning && job.Items[0].IsDone, 60000);
            Pump(200);
            Shot(cw, "26-converter-done");
            var output = job.Items[0].Output;
            cw.Close();
            if (output is not null)
            {
                File.Delete(output);
            }

            return done && output is not null;
        });
        Step("english texts", () =>
        {
            Loc.Apply("en");
            Pump(200);
            return vm.SettingsPage.ResumeCountText.Contains("positions") && vm.PlayPauseTip.Contains("(Space)");
        });

        // ---- second player in the same process (like a second window): both play independently
        Step("second window plays independently", () =>
        {
            var vm2 = new MainViewModel();
            var w2 = new MainWindow { DataContext = vm2, Width = 800, Height = 500 };
            w2.Show();
            _ = vm2.OpenPathAsync(videos[1]);
            var ok = Wait(() => vm2.VideoHeight == 240 && vm2.Duration > 3.5, 8000) && vm.VideoHeight > 0;
            vm2.ToggleMuteCommand.Execute(null);
            ok &= Wait(() => vm2.IsMuted) && !vm.IsMuted;
            w2.Close();
            Pump(300);
            return ok && vm2.Player!.IsDisposed;
        });

        CheckToast(vm);
        Step("light theme", () =>
        {
            AppServices.Settings.Theme = ThemeModes.Light;
            ThemeService.Apply();
            vm.ShowInfo = true;
            Pump(600);
            Shot(window, "08-light");
            vm.ShowInfo = false;
            AppServices.Settings.Theme = ThemeModes.Dark;
            ThemeService.Apply();
            return true;
        });
        Step("close disposes the player", () =>
        {
            var player = vm.Player!;
            window.Close();
            Pump(300);
            return player.IsDisposed;
        });
    }

    private static List<string> CopySeeds(string folder)
    {
        var seeds = Path.Combine(AppContext.BaseDirectory, "Seeds");
        var clip = Path.Combine(folder, "clip.mp4");
        var tracks = Path.Combine(folder, "tracks.mkv");
        var z = Path.Combine(folder, "zclip.mp4");
        File.Copy(Path.Combine(seeds, "clip.mp4"), clip);
        File.Copy(Path.Combine(seeds, "tracks.mkv"), tracks);
        File.Copy(Path.Combine(seeds, "clip.mp4"), z);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a video");
        return [clip, tracks, z];
    }

    private static long FramesShown(Window window) =>
        window.GetVisualDescendants().Where(v => v.GetType().Name == "SoftwareVideoView")
            .Select(v => (long)(v.GetType().GetProperty("FramesShown")!.GetValue(v) ?? 0L)).FirstOrDefault();

    private static void Shot(Window window, string name)
    {
        if (_shots is null)
        {
            return;
        }

        Directory.CreateDirectory(_shots);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.SystemIdle);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(_shots, name + ".png"));
    }

    private static readonly System.Reflection.MethodInfo? TimerPump =
        typeof(Dispatcher).GetMethod("OnOSTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) ??
        typeof(Dispatcher).GetMethod("PromoteTimers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>
    /// Manual pumping (RunJobs) does not look at due DispatcherTimers – the headless dispatcher only does that from its own loop.
    /// Promote them here so click delays, OSD timeouts and the OpenGL watchdog behave as in the real app.
    /// </summary>
    private static void TickTimers()
    {
        try
        {
            TimerPump?.Invoke(Dispatcher.UIThread, TimerPump.GetParameters().Length == 0 ? null : [null]);
        }
        catch (System.Reflection.TargetInvocationException)
        {
        }
    }

    private static bool DispatcherCreated() =>
        typeof(Dispatcher).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Dispatcher))
            .Any(f => f.GetValue(null) is not null);

    private static void Step(string name, Func<bool> action)
    {
        var started = DateTime.UtcNow;
        bool ok;
        try
        {
            ok = action();
        }
        catch (Exception e)
        {
            Console.WriteLine($"  {name}: {e}");
            ok = false;
        }

        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} ({(DateTime.UtcNow - started).TotalMilliseconds:0} ms)");
        if (!ok)
        {
            Fail(name);
        }
    }

    private static void CheckToast(MainViewModel vm)
    {
        if (vm.ToastIsError && vm.Toast is { } text)
        {
            Fail("error toast: " + text);
        }
    }

    private static void Fail(string message) => Failures.Add(message);

    private static void Pump(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            TickTimers();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.SystemIdle);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(5);
        }
    }

    private static bool Wait(Func<bool> condition, int ms = 10000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            TickTimers();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.SystemIdle);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (condition())
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }
}
