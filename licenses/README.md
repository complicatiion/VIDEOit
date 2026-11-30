# Licenses

## VIDEOit

VIDEOit is free software under the **GNU General Public License, version 3 or (at your option) any later version**
(GPL-3.0-or-later) – see [LICENSE.md](LICENSE.md). Copyright © 2026 **sksdesign | complicatiion**.

You may use VIDEOit for any purpose (also commercially, at home, at work and on terminal servers), study and change it, and
pass it on – changed or unchanged – as long as you pass it on under the same license and with its source code.

| Document | Content |
| --- | --- |
| [LICENSE.md](LICENSE.md) | GNU General Public License v3.0 |
| [SOURCE-CODE.md](SOURCE-CODE.md) | Where to get the source code of VIDEOit and of the shipped engine (written offer) |
| [COPYRIGHT.md](COPYRIGHT.md) | Copyright and trademark notes |
| [LEGAL-NOTICE.md](LEGAL-NOTICE.md) | Disclaimer, limitation of liability, notes on overwriting and deleting |
| [PRIVACY.md](PRIVACY.md) | Privacy notes (local-first, no telemetry) |

## Why GPL

The playback engine shipped with VIDEOit – libmpv and FFmpeg as ready-made builds with all codecs, including the x264 encoder –
is licensed under the GPL. A program shipped together with GPL libraries in one package is distributed under the GPL as a whole;
VIDEOit therefore uses the GPL itself.

## Third-party components

Components shipped with VIDEOit keep their own copyrights and licenses. Full license texts are in [third-party/](third-party/).
The exact versions of the engine are listed in `COMPONENTS.txt` next to `VIDEOit.exe`.

| Component | Version | License | Shipped as | File |
| --- | --- | --- | --- | --- |
| .NET Runtime | 10.0 | MIT | self-contained runtime | [third-party/DOTNET.md](third-party/DOTNET.md) |
| Avalonia UI (incl. Fluent theme, Inter font package) | 11.3.14 | MIT | library | [third-party/AVALONIA.md](third-party/AVALONIA.md) |
| SkiaSharp / HarfBuzzSharp | 2.88.9 / 8.3.1.1 | MIT (+ Skia BSD-3-Clause, HarfBuzz MIT-style) | library and native libraries | [third-party/SKIASHARP.md](third-party/SKIASHARP.md) |
| CommunityToolkit.Mvvm | 8.4.0 | MIT | library | [third-party/COMMUNITYTOOLKIT-MVVM.md](third-party/COMMUNITYTOOLKIT-MVVM.md) |
| SQLite · Microsoft.Data.Sqlite · SQLitePCLRaw | 3.x · 10.0.15 · 2.1.13 | Public domain · MIT · Apache-2.0 | thumbnail cache (library, native `e_sqlite3.dll`) | [third-party/SQLITE.md](third-party/SQLITE.md) |
| Material Design Icons (Pictogrammers) | 7.4.47 | Apache-2.0 | vector icons in the UI | [third-party/MATERIAL-DESIGN-ICONS.md](third-party/MATERIAL-DESIGN-ICONS.md) |
| Inter (font) | 4.x | SIL OFL 1.1 | embedded font | [third-party/INTER-FONT.md](third-party/INTER-FONT.md) |
| libmpv (mpv) – build by shinchiro/mpv-winbuild-cmake | see COMPONENTS.txt | GPL-3.0 (mpv GPL-2.0+, linked with GPL FFmpeg) | separate, replaceable DLL `libmpv-2.dll` | [third-party/MPV.md](third-party/MPV.md) |
| FFmpeg – build by BtbN/FFmpeg-Builds (`gpl` variant) | see COMPONENTS.txt | GPL-3.0 | separate program `ffmpeg.exe` (trimming/export) | [third-party/FFMPEG.md](third-party/FFMPEG.md) |
| Libraries inside both builds (x264, x265, dav1d, libass, libplacebo, FreeType, HarfBuzz …) | see the build recipes | GPL · LGPL · BSD · ISC · MIT · Apache-2.0 · zlib · FTL | linked into `libmpv-2.dll` / `ffmpeg.exe` | [third-party/ENGINE-COMPONENTS.md](third-party/ENGINE-COMPONENTS.md) |

Shared license texts: [GNU GPL 3.0](LICENSE.md) · [GNU LGPL 2.1](third-party/LICENSE-LGPL-2.1.md) ·
[Apache License 2.0](third-party/LICENSE-APACHE-2.0.md) · [SIL Open Font License 1.1](third-party/LICENSE-OFL-1.1.md) ·
[MIT](third-party/LICENSE-MIT.md) · [BSD 3-Clause](third-party/LICENSE-BSD-3-CLAUSE.md).
License files that come with the engine builds are copied to [third-party/engine/](third-party/engine/) when they are fetched.

**Not used:** non-free code (e.g. fdk-aac) – builds with `--enable-nonfree` may not be distributed and are refused by the fetch
script. No MPC-HC, LAV Filters or VLC code.

Build-time only (not shipped): xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), Inno Setup (own license, installer only),
Pillow (image generation script, HPND), 7-Zip (unpacking the libmpv archive, LGPL), optional MSYS2 / GCC / Meson (own engine build).
