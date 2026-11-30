# Components of the engine builds

`libmpv-2.dll` and `ffmpeg.exe` are ready-made, statically linked builds: the libraries below are **inside** these two files,
not separate DLLs. The authoritative list with exact versions is the build recipe of the shipped release (see
[../SOURCE-CODE.md](../SOURCE-CODE.md)); for `ffmpeg.exe` the configure line is also in `COMPONENTS.txt` (`ffmpeg -buildconf`).

| Component | License | Purpose | in |
| --- | --- | --- | --- |
| mpv / libmpv | GPL-2.0+ (here GPL-3.0) | playback engine – [MPV.md](MPV.md) | libmpv |
| FFmpeg (libavcodec, libavformat, libavfilter, libavutil, libswresample, libswscale) | GPL-3.0 (`--enable-gpl --enable-version3`) | demuxing, decoding, encoding – [FFMPEG.md](FFMPEG.md) | both |
| x264 | GPL-2.0+ | H.264 software encoder (frame exact export) | ffmpeg.exe |
| x265 | GPL-2.0+ | HEVC encoder | ffmpeg.exe |
| dav1d | BSD-2-Clause | AV1 decoding | both |
| libaom, SVT-AV1, rav1e | BSD-2-Clause · BSD-3-Clause-Clear · BSD-2-Clause | AV1 en-/decoding | ffmpeg.exe |
| libvpx | BSD-3-Clause | VP8/VP9 | both |
| Opus, Vorbis, Ogg, LAME, libsoxr | BSD-3-Clause · BSD-3-Clause · BSD-3-Clause · LGPL-2.0+ · LGPL-2.1+ | audio codecs, resampling | both |
| libplacebo | LGPL-2.1+ | video rendering inside libmpv | libmpv |
| shaderc, SPIRV-Cross, glslang, Vulkan loader | Apache-2.0 · Apache-2.0 / MIT · BSD-3-Clause / Apache-2.0 · Apache-2.0 | shader compilation for libplacebo | libmpv |
| libass | ISC | ASS/SSA subtitles | both |
| FreeType | FreeType License (FTL) or GPL-2.0+ | font rendering of subtitles | both |
| HarfBuzz | MIT (Old MIT) | text shaping of subtitles | both |
| FriBidi | LGPL-2.1+ | right-to-left subtitles | both |
| Little CMS (lcms2) | MIT | color management | libmpv |
| libjpeg-turbo, libpng, zlib | IJG / BSD-3-Clause / zlib · libpng · zlib | still frames, compression | both |
| uchardet | MPL-1.1 / GPL-2.0+ / LGPL-2.1+ | subtitle text encoding detection | libmpv |
| libbluray, libdvdnav, libdvdread | LGPL-2.1+ · GPL-2.0+ · GPL-2.0+ | disc playback (not used by VIDEOit) | libmpv |
| LuaJIT, mujs | MIT · ISC | scripting (switched off in VIDEOit: `load-scripts=no`) | libmpv |
| libxml2, zimg, rubberband, libbs2b, … | MIT · WTFPL · GPL-2.0+ · MIT | filters | depends on the recipe |
| MinGW-w64 runtime, LLVM/GCC runtime libraries | ZPL / MIT / BSD · Apache-2.0 with LLVM exception / GPL-3.0 with GCC Runtime Library Exception | C/C++ runtime | both |

The table shows the usual content of both recipes; single libraries are added or dropped between releases. **Not included:** any
non-free library (fdk-aac and similar) – `build/deps/fetch-deps.ps1` refuses an `ffmpeg.exe` built with `--enable-nonfree`.
