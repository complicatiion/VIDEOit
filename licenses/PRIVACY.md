# Privacy

VIDEOit is **local-first**:

- **No telemetry, no account, no cloud.** VIDEOit does not send any usage data anywhere.
- **No automatic downloads or online look-ups.** The playback engine (libmpv/FFmpeg) is part of the program. VIDEOit opens **local files and network shares only**: URLs are refused, the network protocols of the engine are blocked (FFmpeg protocol whitelist `file`), and youtube-dl, scripts and configuration files of mpv are switched off.
- **Network connections** only occur when you click a link in the settings (GitHub project page, sksdesign.de) – it opens in your browser – or when you use the **update check**. Files on network shares are read like local files by Windows.
- **Update check (opt-in, off by default):** only after you switch it on in *Settings → Updates* and confirm the question about the connection to GitHub, and only when you click *Check for updates*, VIDEOit asks the GitHub API (`api.github.com`, a service of GitHub, Inc.) for the latest release of `complicatiion/VIDEOit`. GitHub sees your IP address and the user agent `VIDEOit/<version>` as with any web request. No usage data is sent, nothing is downloaded or installed. Switching it off withdraws the consent; administrators can lock it with the policy `UpdateCheck`.

## Data stored by VIDEOit

| Location | Content |
| --- | --- |
| `%AppData%\VIDEOit\settings.json` (portable: `data\settings.json`) | your settings (language, theme, playback options, window size, last folder) |
| `%AppData%\VIDEOit\positions.json` (portable: `data\positions.json`) | last playback position of up to 300 videos (full path, position, length, date) – only with "Continue where I stopped"; *Forget positions* in the settings deletes it |
| `%AppData%\VIDEOit\defaults.json` | initial settings chosen in the setup ("only for me" installations) |
| `%LocalAppData%\VIDEOit\Logs\` (portable: `data\logs`) | log for error analysis – **only when switched on** in *Settings → Error analysis* (no file contents; file names of videos that could not be played; verbose: also pause sources and engine warnings); crash reports (switch, on by default: last engine messages after a crash). Kept 14 days / 10 MB at most, *Delete logs* clears them |
| next to the video: `.~videoit-*` | temporary files while trimming/saving (result, parts) – removed afterwards (also on cancel or error) |
| `%ProgramData%\VIDEOit\defaults.json` | machine-wide defaults (setup / administrator, read only) |

Uninstalling offers to remove your settings and saved positions.
