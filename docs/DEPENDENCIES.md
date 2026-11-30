# Dependencies

| Package / library | Version | Used for | License |
| --- | --- | --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter | 11.3.14 | user interface, OpenGL control for the video | MIT |
| Avalonia.Diagnostics | 11.3.14 | Debug builds only (F12 dev tools) | MIT |
| CommunityToolkit.Mvvm | 8.4.0 | view models (source generators) | MIT |
| Microsoft.Data.Sqlite.Core + SQLitePCLRaw (e_sqlite3) | 10.0.15 / 2.1.13 | thumbnail cache of gallery and filmstrip (`thumbnails.db`, local) | MIT / Apache-2.0, SQLite public domain |
| **libmpv** (build by shinchiro/mpv-winbuild-cmake) | see `COMPONENTS.txt` / `build/deps/deps.lock.json` | playback engine – `libmpv-2.dll` next to the exe (FFmpeg and all codecs linked in) | GPL-3.0 |
| **FFmpeg** (build by BtbN/FFmpeg-Builds, `win64-gpl`, no non-free) | see `COMPONENTS.txt` / `build/deps/deps.lock.json` | `ffmpeg.exe`: trimming and export (x264, hardware encoders) | GPL-3.0 |
| x264, x265, dav1d, libass, libplacebo, FreeType, HarfBuzz, FriBidi … | see the build recipes | linked into the two engine files | GPL / LGPL / BSD / ISC / MIT / Apache-2.0 – [licenses/third-party/ENGINE-COMPONENTS.md](../licenses/third-party/ENGINE-COMPONENTS.md) |
| Microsoft.NET.Test.Sdk, xunit, xunit.runner.visualstudio | 17.12.0 / 2.9.3 / 3.0.2 | tests | MIT / Apache-2.0 |
| Avalonia.Headless, SkiaSharp.NativeAssets.Linux, HarfBuzzSharp.NativeAssets.Linux | 11.3.x / 2.88.9 / 8.3.1.1 | UI smoke test (Linux build agents) | MIT |

NuGet versions are managed centrally in `Directory.Packages.props`.

**No wrapper library for mpv.** `VIDEOit.Engine.Mpv` calls the libmpv C API directly (`client.h`, `render.h`, `render_gl.h`) with
`LibraryImport` – about 40 functions. Mpv.NET, LibMpv.Client and similar packages are not used.

**Why libmpv and not LibVLC / MPC-HC / LAV Filters:** LibVLC draws into a native child window – nothing can be drawn over the
video (control bar, messages) and the full-screen overlay would not work ("airspace"). DirectShow filters (LAV Filters, MPC-HC)
need a system-wide registration. libmpv renders into our own OpenGL surface or into a CPU buffer and is used by many players on
Windows.

**Why GPL builds (since 0.0.3):** the ready-made builds of shinchiro and BtbN are the libmpv/FFmpeg builds the upstream projects
link to, contain every codec incl. x264 and need no own toolchain. They are GPL, so VIDEOit is GPL-3.0-or-later. They are fetched
and verified by `build/deps/fetch-deps.ps1`; an LGPL self-build (`build/libmpv/build-libmpv.sh`) remains possible.

**Native files in the output:** `libmpv-2.dll`, `ffmpeg.exe`, `COMPONENTS.txt` (from `build/native/win-x64`), `libSkiaSharp`,
`libHarfBuzzSharp`, `av_libglesv2` (ANGLE, Avalonia).
