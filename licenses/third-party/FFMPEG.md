# FFmpeg

| | |
| --- | --- |
| License | GNU **GPL-3.0** – configured with `--enable-gpl --enable-version3`, **without** `--enable-nonfree` (checked by `build/deps/fetch-deps.ps1`) |
| Build | [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds/releases), variant `win64-gpl` (static) of the newest release branch – the Windows build linked from [ffmpeg.org/download.html](https://ffmpeg.org/download.html) |
| Exact version | `COMPONENTS.txt` next to `VIDEOit.exe` (version, commit, download URL, SHA-256 and the full configure line) |
| Source | [ffmpeg.org](https://ffmpeg.org/download.html) – the exact source and the build recipe: [../SOURCE-CODE.md](../SOURCE-CODE.md) |
| Use in VIDEOit | `ffmpeg.exe`: trimming and export (separate process). The decoders used for playback are linked into `libmpv-2.dll` ([MPV.md](MPV.md)) |
| Shipped as | `ffmpeg.exe` – unmodified program next to `VIDEOit.exe` |

FFmpeg is a trademark of Fabrice Bellard, originator of the FFmpeg project. Copyright © the FFmpeg developers.

- *Fast* trimming copies the streams (`-c copy`). *Frame exact* trimming encodes H.264 with the first encoder that works on the
  computer: NVENC, AMF, Quick Sync (graphics card), then **x264** (software, GPL), then Media Foundation; audio as AAC.
- VIDEOit only passes local files to `ffmpeg.exe`.
- You may replace `ffmpeg.exe` with another 64-bit build.

Full license text: [GNU GPL v3](../LICENSE.md) (the license file of the build is copied to [engine/](engine/) when it is fetched).

Patent note: some codecs (e.g. H.264, HEVC, AAC) may be subject to patents in some countries; the operator is responsible for
their lawful use.
