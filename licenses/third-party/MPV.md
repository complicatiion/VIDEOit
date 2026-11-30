# libmpv (mpv)

| | |
| --- | --- |
| License | GNU GPL – mpv is GPL-2.0-or-later and this build links GPL libraries (FFmpeg with `--enable-gpl` and others); VIDEOit distributes `libmpv-2.dll` under **GPL-3.0** |
| Build | [shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake/releases) – package `mpv-dev-x86_64-<date>-git-<commit>.7z`, the libmpv build listed on [mpv.io/installation](https://mpv.io/installation/) |
| Exact version | `COMPONENTS.txt` next to `VIDEOit.exe` (mpv commit, download URL, SHA-256) |
| Source | [github.com/mpv-player/mpv](https://github.com/mpv-player/mpv) – the exact source and the build recipe: [../SOURCE-CODE.md](../SOURCE-CODE.md) |
| Use in VIDEOit | Playback engine: demuxing, decoding (FFmpeg inside the DLL), audio output, subtitles, video rendering (render API: OpenGL or software) |
| Shipped as | `libmpv-2.dll` – a separate, unmodified dynamic library next to `VIDEOit.exe` |

Copyright © the mpv developers and the MPlayer developers (see `Copyright` in the mpv source tree).

- VIDEOit calls the public C API of libmpv (`client.h`, `render.h`, `render_gl.h`); it contains no mpv source code.
- You may replace `libmpv-2.dll` with another build of the same API version (client API 2.x); VIDEOit loads it only from its own
  folder, never from `PATH`.
- libmpv runs with an empty configuration: no `mpv.conf`, no Lua/JavaScript scripts, no youtube-dl/yt-dlp, no input bindings.
  Network protocols are blocked (FFmpeg protocol whitelist `file,crypto,data`) and URLs are refused – VIDEOit plays local files
  and network shares only, although the build itself contains network support.

Full license text: [GNU GPL v3](../LICENSE.md).
