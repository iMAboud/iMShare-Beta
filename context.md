# iMShare — Development State

**Do NOT search or index secondary directory trees unless explicitly requested. Reference this file for current state.**

---

## Status: Active Development

**Last Updated:** 2026-12-13

---

## Completed Features

| Feature | Status | Notes |
|---------|--------|-------|
| Full SVG Vector Icon Suite (Close, Max, Min, Clear, Settings, etc.) | Done | Converted Close (XState), Max (Square), Restore, Min (Chevron), Clear (Trash bin), and Settings (Cog) to pure high-precision WPF SVG vector paths with crisp rendering and hover glow |
| Title Bar Maximize / Restore Button | Done | Added `_btnMax` button between Minimize (`_btnMin`) and Close (`_btnClose`) with hover glow, dynamic `CreateMaxIcon` / `CreateRestoreIcon` SVG toggling, double-click title bar maximize/restore, taskbar work-area constraint, and smooth border margin adjustments |
| Live File / Image Thumbnail Preview | Done | Displays 28x28 rounded image thumbnail with high-quality loading or Win32 shell icon preview directly left of active file name |
| Animated Drag & Drop Queue Container | Done | Queue drop zone features dotted neon border, auto-expands and glows on file drag-over via smooth WPF animations, with empty state guide |
| Centered "Upload" Action Hub (Raised) | Done | Renamed Send button to "Upload" with vector upload icon, bold outlined label, and bottom margin so it does not touch the drop container border |
| Modern Vector Icons (Upload, Download, Copy, Clear) | Done | Crisp SVG vector paths for Upload (tray arrow up), Download (tray arrow down), Copy (dual overlapping sheets), and Clear (waste basket) |
| Universal Interactive Hover Glow | Done | Reusable `UIStyles.AttachHoverGlow` animating blur radius (up to 28px) and opacity (1.0) on all buttons (download, upload send, chat send, mode switch, settings, clear, copy) |
| Interactive Friend Satellite Scale & Radiant Glow | Done | Hovering friends and "+ Add Friend" nodes scales them up smoothly to 1.12x with friend-specific radiant 38px neon glow, z-index elevation, and bold white labels |
| Unclipped Orbital Wheel & Dynamic Node Sizing | Done | Friend nodes dynamically scale from 42px to 64px depending on count; avatars rendered via true circular `Ellipse` + `ImageBrush` with `ClipToBounds = false` on container |
| Instant 1-Click Friend Auto-Download | Done | Clicking a friend node instantly triggers `StartDownload()` without debounce delay or blocking states |
| Non-Intrusive Animated Transfer Success Cards | Done | Prominent glowing emerald checkmark banner (`✓ Transfer Complete!`) with pop-in scale and auto-fade out after 3.5s in both Upload and Download views (no popups) |
| Decoupled Upload & Download Concurrency | Done | Separated `_isUploadWorking` and `_isDownloadWorking` with dedicated croc processes (`_activeUploadProcess` and `_activeDownloadProcess`), preventing download from blocking upload queue |
| Queue Header Bar & "Merge All" Action | Done | Added `_lblQueueHeader` ("Transfer Queue") and `_btnMergeUpload` ("⚡ Merge All") with `MergeAllQueueIntoOneTransfer()` logic to combine active and queued items into a single instant multi-file batch |
| Queue Reordering (Move Up / Move Down) | Done | Added `▲` and `▼` interactive reorder buttons with neon hover glow and disabled opacity states to queue cards when 2+ items are queued |
| High-DPI Pixel Snapping & ClearType Rendering | Done | Added `SnapsToDevicePixels`, `UseLayoutRounding`, `TextFormattingMode.Display`, `TextRenderingMode.ClearType`, `ClearTypeHint.Enabled`, and `BitmapScalingMode.HighQuality` to all windows and controls |
| Inky High-Contrast Visual Palette | Done | Upgraded background to deep inky canvas (`#07090E`), crisp gradient window borders, defined container borders, bold white text labels, high-contrast subtitles, and vivid status indicators |
| Status Auto-Reset Timer | Done | Transient statuses revert back to "Ready" after 3 seconds via `_statusClearTimer` |
| Accurate Multi-File Transfer & History Names | Done | Correctly displays "46 files" on sender/receiver cards, live "Uploading/Downloading file 13/46", and recent transfer cards instead of generic "received folder" |
| Dynamic Contextual Download Target Directory | Done | Accepts `--download "<target_dir>"` CLI argument (e.g. `@sel.dir` in `iMShare.nss`) or resolves working directory if launched outside base directory; saves files directly into the right-clicked directory |
| Auto-Update, Cross-Version Matching & Universal Network Resilience | Done | True launch auto-update without early return, atomic exe swap while running, mid-transfer update & hot-restart, silent `TransferSignalService` (`imshare_sig_*`), cached peer/legacy version matching (`bin/versions/`), system proxy env clearing, DoH `relays.getcroc.com` discovery + parallel TCP 9009 probing, `--internal-dns`/`--no-local`/`--no-multi` fallbacks, and HTTPS port-443 `--store` fallback |
| In-App Self-Updater & Auto-Relaunch (Beta) | Done | `AppUpdaterService` checks `iMAboud/iMShare-Beta` releases on launch and in `SettingsDialog`, shows title-bar build badge + emerald update pill, validates PE `MZ` executable, performs atomic NTFS swap, and auto-relaunches |
| Speed, Port, Relay RTT & Live Compression | Done | Added monotonic 5MB log rotation, atomic settings writes, RTT-sorted 3m-cached DoH relay probing, `--no-compress`/`--transfers 8`/conditional `--zip`, optional `Compress: ON/OFF` toggle (before or mid-upload with progress, auto-upload, and peer retry prompt), quick Code copy, `Ctrl+V` file paste, status pill RTT tooltip |
| Fast Peer Handshake, Fluent Win11 Polish & Automated D1 Session Telemetry | Done | Fixed `_receiverNudgeRestart` dead-strategy loop bug, added `?since=60s` WebSocket replay + 1.6s pre-spawn wait + startup relay RTT pre-warm + 2s heartbeats, refined Windows 11 Fluent window/card/caption surfaces, removed Screen Share/Remote Control/Chat to focus cleanly on single-column file sharing (`720x620`), and added automated paired `sender`/`receiver` session telemetry to Cloudflare D1 (`imshare-telemetry`) |
| File-Sharing QoL Pack | Done | Added drop-anywhere auto-switch (`_rootBorder.AllowDrop`), Windows taskbar progress (`TaskbarItemInfo`), compression before/after savings delta, elapsed transfer duration + clickable `Open Folder` banner, Fluent Recent Transfers cards with single-click Open Folder & context menu, live friend orbit sending indicator (`ntfy` signal poll) & `Copy Code`, download conflict policy (`--overwrite` vs `--rename`), and `SettingsDialog` Public Relay Health + `Re-probe` |
| Right-Click Path Fix, Clickable Drop Zone & UI Polish | Done | Fixed `_explicitDownloadDir` priority over Settings custom dir and preserved launch path across `AppUpdaterService` relaunches; added web-redirect updater fallback on GitHub 403 rate limits; removed Upload button and made gradient dashed Transfer Queue box a clickable hero browse/drop target (`CreateUploadCloudHeroIcon`); upgraded typography to `TextFormattingMode.Ideal` (`760x650`) and modernized Fluent SVG caption/action icons |
| 2027 Windows 11 Native Minimalist UI Overhaul | Done | Switched to unified non-flicker dark frame (`WindowChrome` + `ConfigureUnifiedWin11Frame` locked focus/unfocus shade + `HasWS_CAPTION=False`), top-edge blue/purple/red fading caption bars (`CreateFadeCaptionButtonStyle`), `Plus Jakarta Sans` font, minimal 3-zone header with full-pill segmented `_tabDownload` / `_tabUpload` (`CornerRadius 18/14`), circular green refresh `_btnAppUpdate` (`28x28` icon-only so zero nav underlap), full-pill code inputs (`CornerRadius 22` download bar & `CornerRadius 16` share capsule), progressive disclosure, overlap-safe orbit clearance (`minCenterClearance`), Column-1 `_downloadSuccessCard` toast, floating desktop `TransferToastWindow` popups, modernized `SettingsDialog` (collapsed Custom Relay & Health, Fluent pill toggles including `show_toast_notifications`, slim 5px rounded pill scrollbars), and updated `iMShare.nss` |
| QoL v2 & 2026 Croc Engine Pack | Done | Added per-user single-instance `Mutex` + `NamedPipeServerStream` CLI forwarding into active window queue; supercharged `Ctrl+V` (`Clipboard.ContainsImage()` screenshot PNG auto-upload, text snippet `.txt` upload, Download code paste + `Ctrl+Enter` download); one-click inline Cancel (`✕`, preserving entered code) & conditional Retry (`↻`) pills; Smart Auto-Zip for batches `> 5` files (`auto_zip_large_batches`); aggregate queue size header (`Queued • N • Size`); quick `"+ Friend"` pill + Recent context actions (`Forward / Send Again`, `Copy Path`, `Save Sender as Friend`); soft notification sound cue (`play_notification_sound`) when friend goes live or transfer finishes; `CROC_NO_UPDATE_CHECK=1` + `--disable-clipboard`; and concise [CROC_2026_UPDATES.md](file:///d:/Playground/iMA-Menu-Plugins/iMShare/CROC_2026_UPDATES.md) guide |
| Offline Drop (`croc store`) Mode | Done | Added `Offline: OFF/ON` pill toggle in Upload utility capsule (`offline_store_enabled` default `false`), progressive collapsible `_offlineOptionsBar` (hidden when OFF) with dark Fluent dropdown menus for expiration (`30d` default, `7d`/`3d`/`1d`/`12h`/`1h`) and download limit (`1000` default, `100`/`10`/`5`/`1`), auto-zip for folders/100+ items, automatic clipboard copy of shareable `https://getcroc.com/s/...` / `croc-store-v1...` link, and direct paste-to-download support in Download view |
| Lingering Offline Drops via Code (D1 + Revoke + Multi-Picker) | Done | Added `offline_drops` D1 table & `/offline/*` routes on `imshare-telemetry` Worker; auto-publishes offline drops under sender's `room_hash`, prioritizes live online transfers when sender is online while showing `📦 N offline` pill, auto-downloads single offline drops or opens `OfflinePickerDialog` for multi-file selection, and adds `Drops (N)` + `OfflineDropsDialog` with `croc --revoke` & D1 revocation |
| Stable Branch Release Build (`stable`) | Done | Removed beta version badge, GitHub repo link, and `iMShare-Beta` app updater; defaulted `auto_upload_diagnostics` to `false`; collapsed all technical settings (`Custom Relay & Health`, `Advanced & Diagnostics`) by default |

---

## Architecture Summary

Single file: `iMShare.cs`
- No XAML — all programmatic WPF UI
- Backdrop & Chrome: Unified Win11 dark frame (`WindowStyle.None`, `AllowsTransparency = false`, `WindowChrome`, `ConfigureUnifiedWin11Frame`, `WM_GETMINMAXINFO` taskbar-safe maximize)
- Typography: `Plus Jakarta Sans` (cached to `%LOCALAPPDATA%\iMShare\fonts\PlusJakartaSans.ttf`, fallback `Outfit, Segoe UI Variable Display, Segoe UI`) with `TextFormattingMode.Ideal`
- Window Dimensions: `760x640` (Min: `640x550`)
- No external frameworks — pure .NET Framework 4.8 / WPF / C# 5 compiler compatible
- Croc CLI as subprocess — not a library, spawned per transfer
- ntfy.sh for silent peer signaling (`imshare_sig_*`) — zero chat UI overhead
- Cloudflare Worker + D1 (`imshare-telemetry`) for automated paired transfer diagnostics
- Build script: `compile.bat`
- Shell extension config: `iMShare.nss`
- Persistent Log: `log.txt` (in application root directory)

---

## Key Components

- `AppLogger` — Monotonic 5MB rotating file logger (`log.txt`)
- `Program.Main` — CLI parsing (`--upload`, `--download`), path sanitization, exception handlers
- Data models — `FriendItem`, `DownloadHistoryItem`, `QueueItemModel`
- `SettingsService` — Atomic JSON persistence (`%LOCALAPPDATA%\iMShare\iMShare.json`)
- `IconHelper` — Win32 shell icon extraction & bitmap thumbnails
- `CrocInstallerService` & `AppUpdaterService` — Core `croc` updates + `iMShare-Beta` self-updater with 403 web-redirect fallback
- `CrocProcessManager` — Relay discovery/RTT probing & `BuildTransferStrategies`
- `TransferSignalService` & `SessionTelemetry` — Peer signaling (`ntfy.sh`) + D1 telemetry
- `NativeMethods` & `UIStyles` — DWM Mica Alt interop, `Plus Jakarta Sans` loader, hairline SVG icons
- `MainWindow` — Minimal 3-zone Win11 chrome, segmented nav tabs, progressive Upload & Download views
- Modals — `SettingsDialog`, `DebugLogDialog`, `SecretCodeDialog`, `FriendDialog`


