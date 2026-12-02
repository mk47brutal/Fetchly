<p align="center"><img src="assets/logo.png" width="96" alt="Fetchly logo" /></p>

# Fetchly

A fast, private download manager for Windows. Multi-connection downloads, pause and resume, queues and a weekly
scheduler, automatic retries, and a browser extension for Chrome, Edge and Brave.

Built with .NET 10 and WPF. Everything stays on your PC: no accounts, no telemetry.

## Install
1. Run `Fetchly-Setup-<version>.exe`. The installer registers the Edge browser integration and native messaging host. It may request administrator permission so Edge can install the extension automatically.
   (Prefer no installer? Unzip `Fetchly-<version>-portable.zip` anywhere and run `Fetchly.exe`.)
2. For **Edge**, the installer registers Fetchly as an external Edge extension. Once the Fetchly extension is published in Microsoft Edge Add-ons, Edge installs it automatically on startup; no **Load unpacked** step is required. Native messaging is registered at the same time.
3. Windows may show a SmartScreen warning because the installer is not code-signed yet. Choose **More info > Run anyway**.
4. If you skipped browser setup during installation, use the Start menu shortcut **Fetchly browser extension folder** and load that folder from your browser's extension manager.

## Using it
- Paste a link and press Enter, or drag a link onto the window.
- **Change...** next to *Save to* picks the folder for new downloads. Partial files are kept in a hidden
  `.fetchly-partial` folder there, so big files never fill your system drive.
- **Options** has connections per download, speed limit, retries, theme (match Windows, light or dark) and accent color, tray, start-with-Windows and the YouTube tools. The left sidebar switches between All, Downloading, Queued, Paused, Completed and Failed.
- Ctrl+V adds links from the clipboard. **When all downloads finish** (bottom right) can close Fetchly, sleep or shut down.
- Closing the window keeps Fetchly running in the tray. Use **Exit** in the tray menu to quit.
- **YouTube:** paste a YouTube link and choose a quality (video up to the best available, or MP3/M4A audio). One video per link, or a whole playlist (up to 200 videos) when you paste a playlist link or tick the playlist box. The first time, Fetchly downloads yt-dlp, ffmpeg and deno (roughly 200 MB, about 500 MB on disk) into `%LocalAppData%\Fetchly\tools` after checking their published checksums, and it refreshes yt-dlp every few days because YouTube changes often. Use **Options > Update YouTube tools** if downloads start failing. Only download videos you have the right to save; this is your responsibility under YouTube's terms and local law. Age-restricted, private and members-only videos cannot be downloaded.
- Fetchly does not scan files for malware. Scan programs and scripts before running them.

## Your data
Settings, the download list, logs and the YouTube tools live in `%LocalAppData%\Fetchly`. Uninstalling keeps this folder; delete it for a clean slate.

## Edge Add-ons submission
The Edge extension package is built with `scripts\\package-edge-extension.ps1` and attached to releases as `Fetchly-<version>-edge-extension.zip`. Store submission notes and the prepared privacy policy are in `docs/EDGE-STORE.md` and `docs/PRIVACY.md`.

## Build from source (Windows, .NET 10 SDK)
    setup.bat          restore, build, test, publish artifacts\Fetchly.exe and register the browser host
    release.bat        build the installer and portable zip into artifacts\installer (installs Inno Setup via winget if needed)
    dotnet test Fetchly.slnx

JS tests for the extension: `node --test src/DownloadManager.Extension/test/*.test.mjs` (Node 20+).

## Layout
- `src/DownloadManager.Core`        models, manager, queues, scheduler, URL and file-name safety, IPC
- `src/DownloadManager.Networking`  HTTP client factory and the segmented, resumable download engine
- `src/DownloadManager.Storage`     SQLite repository and migrations
- `src/DownloadManager.App`         WPF app, tray, themes
- `src/DownloadManager.NativeHost`  browser native-messaging host
- `src/DownloadManager.Extension`   Chromium MV3 extension (see `docs/EXTENSION.md`)
- `installer`                       Inno Setup script
- `tests`                           unit and integration tests

See `docs/PROGRESS.md` for what is verified and `CHANGELOG.md` for release notes.
