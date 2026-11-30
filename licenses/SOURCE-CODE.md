# Source code

VIDEOit is licensed under the GNU GPL v3 ([LICENSE.md](LICENSE.md)). With every copy of VIDEOit you are entitled to the complete
corresponding source code – of VIDEOit itself and of the GPL components shipped with it.

## VIDEOit

- Repository: [github.com/complicatiion/VIDEOit](https://github.com/complicatiion/VIDEOit) – every release has a tag `v<version>`.
- The source of each release is also attached to its release page as *Source code (zip / tar.gz)*.

## Playback engine (libmpv-2.dll, ffmpeg.exe)

The exact builds are listed in `COMPONENTS.txt` next to `VIDEOit.exe` (download URL, SHA-256, mpv commit, FFmpeg version).
Each VIDEOit release page offers `videoit_v<version>_engine-sources.zip`, which contains for exactly these builds:

| Archive | Content |
| --- | --- |
| `mpv-<commit>.tar.gz` | mpv source at the commit of the shipped `libmpv-2.dll` |
| `mpv-winbuild-cmake-<tag>.tar.gz` | build recipe of the libmpv build (versions and options of all libraries linked into it) |
| `ffmpeg-<version>.tar.gz` | FFmpeg source at the commit of the shipped `ffmpeg.exe` |
| `FFmpeg-Builds-<tag>.tar.gz` | build recipe of the FFmpeg build (versions and options of all libraries linked into it) |
| `deps.lock.json`, `COMPONENTS.txt` | versions, download URLs and SHA-256 of the shipped files |

Upstream projects: [mpv](https://github.com/mpv-player/mpv) · [FFmpeg](https://ffmpeg.org/download.html) ·
[shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake) · [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds).

## Written offer

For at least three years after the release of a VIDEOit version, **sksdesign | complicatiion** will provide anyone who has
received this version with the complete corresponding source code of the shipped engine – including the sources of all
libraries linked into `libmpv-2.dll` and `ffmpeg.exe` – on a common data medium or as a download, for no more than the cost of
providing it. Contact: [sksdesign.de](https://sksdesign.de).

## Replacing the engine

`libmpv-2.dll` and `ffmpeg.exe` are separate files in the program folder. You may replace them with your own builds
(libmpv client API 2.x, a 64-bit FFmpeg) – VIDEOit loads them from its own folder.
