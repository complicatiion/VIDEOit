<p align="center"><img src="preview/favicon.png" width="96" alt="VIDEOit"></p>

# VIDEOit

**A fast, clean video player for Windows 10/11 and Windows Server – several videos side by side, made for terminal servers too. No telemetry, no ads, no cloud.**

![VIDEOit](/preview/preview-collage.png)

VIDEOit plays your videos **at once** – MP4, MKV, MOV, AVI, WebM, WMV, TS and many more, without installing any codec. Every video opens in **its own window**, so you can watch two or three videos next to each other, compare takes or keep a clip running while you work. On a terminal server (RDP, Citrix) it switches to a software output that needs no graphics card.

## What's inside

| Area | Features |
| --- | --- |
| **Playback** | All common formats and codecs (H.264, H.265/HEVC, AV1, VP9, MPEG-2/4, AAC, AC-3, Opus, FLAC …) · hardware decoding with automatic fallback · seek bar with time and frame preview, chapter marks · frame by frame · speed 0.25× – 4× · repeat the video, folder in order (endless) or random · continue where you stopped · **A-B repeat** · audio and subtitle delay in 50 ms steps |
| **Windows** | **Files open in the running window** by default (the video playing there is replaced) · optional: one window per video (own process – a broken file never takes the others with it), new windows open offset · *Same video in a second window* · optional: sound only in the active window · **picture in picture**: a small window always on top with mini controls · full screen over the taskbar or with the taskbar · taskbar jump list · start with Windows (optional) |
| **Tracks** | Audio track and subtitle menus with language names · subtitle files next to the video load automatically, or drop an .srt onto the window · preferred audio and subtitle languages · chapter menu |
| **Folder** | The folder of a video is the playlist: previous/next with PgUp/PgDn · **filmstrip** with thumbnails above the seek bar · at the end: stop, next video or close · audio files optional |
| **Gallery** | All videos of a folder as tiles with thumbnails · sub-folders as tiles with four previews · a fixed gallery folder or the folder of the current video · search, filter (watched / started / not watched), sort, tile size · progress bar and watched tick · **select several** (round check box, Ctrl/Shift+click, Ctrl+A) and play, mark, convert, move, copy or delete them together · rename (F2) · arrow keys · tile presets · right-click menu (play, new window, details, trim, edit, convert, Explorer, copy path, delete) · refreshes by itself · thumbnail cache (SQLite), fluid with thousands of videos |
| **Trimming** | Trim bar with a thumbnail timeline · scissors at the playhead or by right-click · start and end point · remove and restore parts · drag cuts · undo · preview without the removed parts · **save as copy** or **overwrite the original** · *Fast* (lossless, seconds) or *Frame exact* (H.264 – graphics card when available, otherwise x264) |
| **Editing** | Brightness, contrast, saturation, exposure, hue, **colour temperature**, sharpness · **19 looks** (warm, cool, vivid, matte, cinema, vintage, black & white, noir, sepia, summer, gold, pastel, autumn, dusk, lomo, film, polar, retro 70, rosé) with strength and a preview of the current frame · crop with a free frame or a fixed aspect (16:9, 9:16, 4:3, 1:1), black bars detected automatically · rotate and flip · live preview, saved frame exact together with the cuts |
| **Converting** | MP4 H.264 or HEVC with the graphics card (NVIDIA, AMD, Intel) or x264/x265 · web (up to 1080p) · e-mail (fits a size limit) · audio only: AAC, MP3, Opus, FLAC · GIF and animated WebP clips · several files in one job window · from the player (button in the title bar, with your edits), the gallery or Explorer |
| **Kiosk** | Full screen on top without controls, endless playback of a video or folder (in order or random), company logo in a corner, keys locked (Alt+F2 leaves, Alt+F4 closes), start with Windows |
| **Sound** | Volume up to 200 % with limiter · equalizer (bass/mids/treble or 10 bands, presets) · night mode for films |
| **Comfort** | Click = pause, double-click = full screen, wheel = volume (also over the volume slider) · **touchpad and touch**: two fingers sideways seek, pinch sizes the gallery tiles, swipe on the video · scrolling with the pressed mouse wheel · keyboard overview (F1) · hints after 0.75 s (switchable) · themes as Windows, dark, light, **Mica dark/light** (Windows 11; transparency effects switchable, off by default) · **interface elements**: hide buttons and menus you do not need · smooth animations (switchable) · full screen with a floating control bar that fades out after 5 s (adjustable) · on-screen messages · **media keys, Bluetooth remotes and the Windows media overlay** (also in the background) · remote control: OK = play/pause, Back, menu key · still frame as PNG/JPG · info panel (container, codec, resolution, frame rate, bit rate, decoder) |
| **Explorer** | Right-click a video → **VIDEOit ▸** *Play · Play in new window · Play in open window · Play muted · Play in full screen · Trim … · Show details · Convert … · Compress for the web … · Save still frame* (classic menu – Windows 11: *Show more options*). Several selected videos open several windows |
| **Terminal server** | RDP/ICA detection: software video output, limited picture size (less bandwidth), no animations · setup option *Optimize for terminal servers* (pre-checked on RDS/Citrix hosts) · per-user settings, machine defaults, group policies · install for all users or only for me |

## Requirements

- Windows 10 / 11 or Windows Server 2016 – 2025, 64-bit. **Nothing to install** – the .NET runtime and the playback engine are included.
- A graphics card is optional: without one (terminal servers) VIDEOit draws the video in software.

## Quick start

1. Download `videoit_vX.Y.Z_setup.exe` (or the portable ZIP) from the [releases](https://github.com/complicatiion/VIDEOit/releases) and start it.
2. Setup: **For all users** (default, needs administrator rights) or **only for me**. Choose the video types, tick **Make VIDEOit my default player** (Windows then shows *Default apps* with VIDEOit selected) – or, as administrator, **Default player for all users**. Design (as Windows, dark, light), accent colour, hints and language are set right there too.
3. Later: **Settings (gear) → File types → Default apps** or **Default for all**.
4. Double-click a video. **Space** pauses, **←/→** jump, **↑/↓** volume, **F** full screen, **PgUp/PgDn** previous/next video. The **logo** top left opens the menu.

## Several videos at once

- Double-click another video in Explorer – by default it **replaces the video in the running window**.
- **Ctrl+N** opens an empty window, **Ctrl+Shift+N** the same video in a second window (muted, at the same position).
- Select several videos in Explorer → right-click → **VIDEOit ▸ Play**: one window each.
- Settings → *Windows*: **Sound only in the active window** mutes the windows in the background (pill *Background* in the title bar).
- One window per video? Switch off **Open files in the running window** (Settings → *Windows*) – or use *Play in new window* from the context menu.
- **Settings → Interface elements** hides buttons you do not need (edit, trim, convert, still frame, new window, picture in picture, position in folder, equalizer, speed, audio track, subtitles); the functions stay in the menus and on the keys.
- **Picture in picture** (**Ctrl+P**, button in the title bar or right-click the video): the window becomes small, stays on top and sits bottom right. Hover shows play/pause, ±10 s, a thin seek bar and the way back; drag to move (corners snap), drag the edges to resize, double-click or **Esc** returns. Settings: start size, remember position, picture in picture when minimizing, see-through on hover.

## Trimming in short

1. Press **T** (or the scissors in the title bar). The trim bar with the timeline opens above the seek bar.
2. Go to a place and press **S** – a cut. Or right-click the timeline: *Cut here*, *Start point here*, *End point here*.
3. **I** / **O** set the start and end point at the playhead – everything before/after is removed.
4. **Del** removes the part at the playhead (hatched in the timeline) – press again to restore it. Drag a cut marker to move it.
5. Choose **Fast** (lossless, done in seconds – parts start at the keyframe before the cut) or **Frame exact** (re-encoded, exact).
6. **Save copy** (Ctrl+S) writes `name_copy.mp4` next to the original. The arrow offers **Overwrite original** and **Save as …**.

Ctrl+Z / Ctrl+Y undo and redo, *Preview* jumps over the removed parts while playing, **Esc** closes the trim bar.

## Gallery, filmstrip and editing in short

- **Gallery** (grid button next to the menu, **G**): the videos of the folder as tiles, sub-folders with four previews. *Choose folder* fixes a gallery folder (settings: with or without sub-folders), *Current folder* shows the folder of the playing video. A click plays; **right-click** offers play, play in new window, details, trim, edit, watched/not watched, show in Explorer, copy path and delete (recycle bin, with a question). Search, filter, sort and the size slider (also **Ctrl+wheel** or pinch) sit above the tiles; started videos show a progress bar; watched ones can show an eye (settings → *Gallery*). Every search field has an × to clear it. New or deleted files appear by themselves.
- **Filmstrip** (button bottom left, **B**): thumbnails of the folder above the seek bar – click to jump to any video; the wheel and two fingers on the touchpad scroll it sideways.
- **Repeat** (right of the speed, **R**): one click cycles *off* → *all* (folder in order, starts again after the last video) → *this video* (icon with 1) → *off*. **Random** is a button of its own. The last choice is remembered.
- **Edit** (sliders button in the title bar, **E**): *Picture* sliders, *Crop* – drag the frame on the video or pick 16:9, 9:16, 4:3, 1:1, *Detect black bars* – and *Rotate*. Everything is a live preview; **Save copy** writes a new file (re-encoded, frame exact, together with the cuts of the trim bar).
- **Gallery selection**: the round check box top left of a tile (or **Ctrl+click**, **Shift+click** for a range, **Ctrl+A** for all) selects videos; while something is selected a click selects too. *Select all / Clear selection* sits next to the count, **Esc** clears. Right-click the selection: play as playlist, watched, convert, move to, copy to, copy paths, delete (one question). **F2** renames, the arrow keys move between tiles, **Enter** opens, **Del** deletes. The grid button left of the size slider switches between four tile sizes.
- **Looks** (edit panel, tab *Looks*): every tile shows the current frame with that look; pick one and its strength; *Picture* has the colour temperature (blue ↔ orange). The export looks exactly like the preview.
- **Convert** (button in the title bar, menu, **Ctrl+Shift+E**, gallery or Explorer *Convert …*): pick a format – MP4 (H.264/HEVC), web, e-mail with size limit, audio only, GIF/WebP clip – quality, picture size and the target folder, then *Start*. From the player your edits (crop, looks, rotation) can be taken along. Several files run one after the other; results are never overwritten (`name_web.mp4`, `name_web (2).mp4` …).
- **Sound** (button left of the volume, **Q**): equalizer with presets, bass/mids/treble or 10 bands, night mode. The volume goes up to 200 % (settings) – a limiter prevents distortion.

## Kiosk and remote control

- **Settings → Kiosk**: choose a video or a folder, endless, random order, without sound, hide the mouse pointer, lock the keys, a logo (PNG) in a corner with size and opacity. *Start kiosk* switches the window right away; *Start in kiosk mode* together with *Start with Windows* makes a signage player that starts by itself at sign-in.
- In the kiosk only **Alt+F2** (back to the normal window) and **Alt+F4** (close) work while the keys are locked. The taskbar jump list (right-click the VIDEOit button) has *Kiosk mode*, *Full screen* and *Full screen with taskbar*.
- **Remote control**: OK/Enter = play/pause, arrows = jump and volume, Back = back, menu key = video menu. Media keys (keyboard, Bluetooth remote, headset) work also when VIDEOit is in the background, and the Windows media overlay shows the title.
- **Full screen with taskbar** (settings → *Windows*): the video fills the screen above the taskbar, which stays usable.

## Keyboard

| Key | Action | Key | Action |
| --- | --- | --- | --- |
| Space / K / Enter | Play / pause (tap) | F / F11 | Full screen |
| ← → / A D / J L | Back / forward (5 s) | Esc | Leave full screen, close panel / trim bar / settings |
| Shift+← → | 1 second | Ctrl+← → | 30 seconds |
| , / . | Previous / next frame | 0 – 9 | Jump to 0 – 90 % |
| ↑ ↓ / W S | Volume | M | Mute |
| [ ] / Shift+Backspace | Slower / faster / 1× | R | Repeat: off / all / this video |
| PgUp / PgDn / P N | Previous / next video | Home / End | Start / end |
| V / U | Next subtitle / audio track | I | Info panel |
| Backspace | Close the video (start screen) | B | Filmstrip |
| G | Gallery | E | Edit panel |
| Q | Sound and equalizer | Shift+L | A-B repeat (A, B, off) |
| Ctrl+ + / − | Audio delay ±50 ms | Ctrl+Shift+ + / − | Subtitle delay ±50 ms |
| Ctrl+Backspace | Reset the delays | Ctrl+P | Picture in picture |
| F1 / ? | Keyboard overview | Ctrl+Shift+E | Convert … |
| Menu key | Video menu | Alt+F2 | Leave the kiosk |
| Ctrl+O / Ctrl+Shift+O | Open video / folder | Ctrl+S | Save still frame |
| Ctrl+Shift+S | Save video as … | Ctrl+Alt+S | Save copy as … |
| Ctrl+N / Ctrl+Shift+N | New window / same video again | Ctrl+W | Close window |
| Ctrl+, | Settings | Ctrl+Shift+C | Copy path |
| T | Trim bar | S / C / X (trim bar) | Cut at the playhead |
| I / O (trim bar) | Start / end point | Del (trim bar) | Remove / restore part |
| Ctrl+Z / Ctrl+Y (trim bar) | Undo / redo | Ctrl+S / Ctrl+Shift+S (trim bar) | Save copy / save as |
| Ctrl+A / Esc (gallery) | Select all / clear | Del / F2 (gallery) | Delete / rename |

Mouse: **click** pauses, **double-click** toggles full screen, **wheel** changes the volume (or jumps – settings) – also over the volume slider and all sliders, **click on the time** right of the seek bar shows the remaining time, **pressed wheel** scrolls lists and settings like in a browser, **right-click** the video for a menu (picture in picture, A-B repeat, delays, details, edit, trim, **save as …** / **save copy as …** – also without changes, then copied as it is), **back/forward buttons** of the mouse: previous/next video (gallery: folder back/forward). In full screen the controls fade out after 5 s (settings → *Playback*); moving the mouse or a click brings them back.

Touchpad and touch: **two fingers sideways** over the video seek, up/down change the volume · the filmstrip scrolls sideways · in the gallery two fingers sideways go a folder back/forward (also **Alt+←/→**) · **pinch** or **Ctrl+wheel** sizes the gallery tiles · on a touch screen **swipe** sideways to seek and up/down for the volume, tap = click.

All player shortcuts can be switched off in the settings (*Keyboard shortcuts*); Esc and the usual Windows shortcuts keep working. *Settings → Operation and shortcuts* shows everything at a glance.

## Important notes

- **Overwrite original replaces the file** with the trimmed version – there is no backup. *Save copy* (default) never touches the original.
- *Fast* trimming cannot cut between keyframes: a part may start up to a few seconds before your cut. Use *Frame exact* when it must be exact.
- Embedded subtitles are not taken over when trimming; subtitle files next to the video stay as they are.
- *Continue where I stopped* remembers the position of videos longer than one minute (up to 300). Home starts from the beginning; *Settings → Forget positions* clears the list.
- If a video does not play, VIDEOit shows the reason and keeps running. To report a problem switch on **Settings → Error analysis → Write log** (and *Verbose log* for details such as who paused a video), reproduce it and attach the log from `%LocalAppData%\VIDEOit\Logs`. The log is **off by default**; *Delete logs* clears the folder.
- If VIDEOit was closed unexpectedly, the next start says so: a **crash report** (`crash-….log`, with the last messages of the playback engine) is in the log folder.
- **Safe mode** for broken graphics drivers: hold **Shift** while starting VIDEOit, use the start menu entry *VIDEOit (safe mode)* or start `VIDEOit.exe --safe` – software output, no hardware decoding, no animations. Your settings stay as they are.
- On a terminal server the video is drawn by the CPU. *Settings → Performance → Software output: largest picture* (720p/1080p) keeps CPU load and bandwidth low.

## Privacy

Everything runs locally: no account, no telemetry, no online services. VIDEOit plays local files and network shares, never URLs – the network functions of the playback engine are blocked. A connection is only made when you click a link in the settings, or – opt-in, off by default – when you check for updates (*Settings → Updates*: asks GitHub for the latest release after you agreed to the connection; nothing is downloaded). Settings and positions: `%AppData%\VIDEOit`, logs: `%LocalAppData%\VIDEOit\Logs` (portable: `data` next to the app). Details: [licenses/PRIVACY.md](licenses/PRIVACY.md).

## Uninstall

*Windows Settings → Apps → VIDEOit.* The uninstaller asks whether your own settings and saved positions should be deleted too. Portable: delete the folder.

## Credits

Playback by **[mpv](https://mpv.io/)** (libmpv, build by [shinchiro](https://github.com/shinchiro/mpv-winbuild-cmake)) and **[FFmpeg](https://ffmpeg.org/)** (build by [BtbN](https://github.com/BtbN/FFmpeg-Builds)), both under the GPL. The interface is made with **[Avalonia UI](https://avaloniaui.net/)** and **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)** on **[.NET](https://dotnet.microsoft.com/)**. Icons: **[Material Design Icons](https://pictogrammers.com/library/mdi/)**, font: **[Inter](https://rsms.me/inter/)**. Licenses: [licenses/README.md](licenses/README.md).

## Project & Copyright

VIDEOit is a personal software project by **sksdesign | complicatiion** – the sibling of PICTUREit.

**Project repository:** [github.com/complicatiion/VIDEOit](https://github.com/complicatiion/VIDEOit)
**Website:** [sksdesign.de](https://sksdesign.de)

VIDEOit is free software under the **GNU General Public License v3.0 or later** ([LICENSE.md](LICENSE.md), copy in [licenses/LICENSE.md](licenses/LICENSE.md)): use it for any purpose, change it and pass it on – under the same license and with the source code. The shipped playback engine (libmpv, FFmpeg) is GPL as well; its exact versions are in `COMPONENTS.txt` next to `VIDEOit.exe`, and the source code is on every release page – see [licenses/SOURCE-CODE.md](licenses/SOURCE-CODE.md) and [licenses/README.md](licenses/README.md). It is provided without warranty; liability is limited to the extent permitted by law – see [licenses/LEGAL-NOTICE.md](licenses/LEGAL-NOTICE.md) and [licenses/COPYRIGHT.md](licenses/COPYRIGHT.md).

Windows, Windows Server, FFmpeg, Citrix and all other names are trademarks of their respective owners. VIDEOit is not affiliated with or endorsed by them.
