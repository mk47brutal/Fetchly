# Changelog

## 0.9 — Release packaging version alignment
- Align the application and Edge extension package versions with the 0.9 release.
- Ensure generated installer, portable and Edge extension artifacts use the release version.

## 0.8 — Browser-session download reliability
- Preserve the browser's final download URL, referrer, MIME and transient session cookies when handing downloads to Fetchly.
- Do not cancel the browser's original download until the native host has accepted the Fetchly request.
- Detect HTML landing/login responses before writing them as completed files, while honoring explicit file attachments.
- Reuse browser-compatible headers for redirects, resume requests and segmented ranges.
- Added regression coverage for browser cookie/user-agent propagation and web-page responses.

## 0.7 — Browser integration fix
- Fixed the Edge extension manifest public key so the packaged extension keeps the existing stable ID.
- Release packaging now verifies that `manifest.json` produces the checked-in extension ID before creating the Edge ZIP.
- Release workflow hardened to build and publish the corrected extension package.
- 0.7 is built from this validated release branch.
- Improved browser download interception and redirect-aware download detection.
- Added intelligent page-wide download-link discovery.

## 1.2.0
- New interface: a left navigation sidebar (library views with live counts), a quieter table with file-type icons, a single add-link bar, slim progress bars and an empty state. Warm paper and graphite palettes, four accent colors (Options > Appearance), Inter typography and Fluent icons. The sidebar collapses to icons and the table drops columns on narrow windows. Every dialog uses the same design system.
- YouTube: fixed downloads that appeared to run forever when a tool download stalled. Transfers now time out after 30 seconds without data, retry, and report MB and percent; a log (Options > Open log) records what yt-dlp did.
- YouTube playlists: paste a playlist link, or tick "Download the whole playlist" for a video that came from one (up to 200 videos).
- YouTube files carry their title, chapters and cover art (switchable in Options).
- Ctrl+V anywhere adds the links on the clipboard. "When all downloads finish" can close Fetchly, sleep or shut down (with a 30-second cancel). Taskbar icon shows overall progress.
- The earlier Modern theme is replaced by Light, Dark and the accent choices.

## 1.1.0
- YouTube downloads built in: paste a YouTube link (or send it from the browser) and pick Best, 1080p, 720p, 480p, MP3 or M4A. Videos use the normal queue, pause/resume, speed limit, retries and folder sorting.
- Powered by yt-dlp, ffmpeg and deno, which Fetchly downloads once from their official releases (checksum-verified) and keeps up to date. Options has an "Update YouTube tools" button.
- Browser extension: right-click a YouTube page or link for a quality menu, a YouTube section in the toolbar popup, the video button on YouTube pages now saves the video properly, and a default-quality setting.
- Protocol: `add_download` accepts an optional `media` format for YouTube links. Database migration adds a media_format column (older databases upgrade automatically).

## 1.0.0
- New logo and app icon (window, taskbar, tray, extension).
- Installer (per-user, no admin) and portable zip via `release.bat`; uninstall removes browser registration and start-with-Windows.
- Modern theme; dark mode now covers text boxes, drop-downs, menus, check boxes and scroll bars.
- Redesigned toolbar with a Save to folder picker, search placeholder text and wrapping buttons.
- Partial files are stored next to the destination, fixing false "not enough disk space" errors on big files; the message now names the drive.
- Fixed: build script closes a running copy before publishing.
