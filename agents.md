# iMShare — Master Blueprint

**Do NOT search or index secondary directory trees unless explicitly requested. Reference this file for architecture details.**

---

## Project Overview

**iMShare** is a single-file WPF application (`iMShare.cs`, ~6480 lines) for peer-to-peer file transfer using the **croc** CLI engine. It features an orbital circular UI layout, dynamic friends satellite ring, vector geometry icons (Upload, Download, Copy, Broom), live progress bar divider with inline transfer metrics, real-time WebSocket chat with 1-click peer discovery, custom relay servers, floating minimalist components, an animated drag-and-drop queue hub with live thumbnail previews, multi-item batch transfer ("Merge All"), interactive queue reordering (Move Up / Down), and a persistent logging engine (`log.txt`).

**Tech Stack:** C# 5 / .NET Framework 4.8 / WPF (programmatic UI, no XAML) / Win32 P/Invoke / WebSockets

---

## File Structure

```
dev/
  iMShare.cs        ← THE ONLY SOURCE FILE (everything is here)
  compile.bat       ← Standalone compilation script (.NET 4.8 / csc.exe)
  log.txt           ← Persistent diagnostics and crash log (appended across sessions)
  agents.md         ← This file (architecture reference)
  context.md        ← Current development state
```

---

## Namespace: `iMShare`

---

## Persistent Logging & Diagnostics

### `AppLogger` — line 31
- Thread-safe append mode to `log.txt` in executable base directory.
- `LogSessionStart(args)`: Logs OS, CLR, BaseDir, WorkingDir, and CLI arguments.
- `LogSessionExit(reason)`: Logs session exit timestamp and termination reason.
- `Log(message)`: Real-time timestamped diagnostic entry.
- `LogException(context, ex)`: Complete stack trace and inner exception formatting.
- `CrocProcessManager.AppendDebugLog(text)` forwards all croc output and debug events directly to `AppLogger.Log`.

---

## Entry Point

### `Program.Main()` — line 144
- Sets TLS protocols (TLS 1.2/1.3)
- Writes session start banner to `log.txt`
- Cleans up legacy temp update files via `CrocInstallerService.CleanupLegacyTempFiles()`
- Registers global exception handlers (`UnhandledException`, `UnobservedTaskException`, `DispatcherUnhandledException`, `ProcessExit`)
- Parses CLI args (`--upload`, `--download`, or file/folder paths)
- Launches WPF `Application.Run(new MainWindow(startMode, filesToUpload))`

---

## Data Models — line 280–383

| Class | Purpose | Key Fields |
|-------|---------|------------|
| **FriendItem** :281 | A saved friend/contact | `name`, `download_code`, `image` |
| **DownloadHistoryItem** :295 | Completed download record | `queue_id`, `filename`, `filesize`, `full_file_path`, `completion_time`, `not_found_since` |
| **ActiveTransferInfo** :315 | Currently active transfer state | `code`, `timestamp`, `queue_id`, `status`, `instance_id` |
| **AppSettings** :333 | Persisted JSON settings | `code`, `download_code`, `use_custom_download_dir`, `custom_download_dir`, `custom_relay_server`, `custom_relay_password`, `last_successful_relay`, `friends[]`, `download_history[]`, `active_transfer` |
| **QueueItemModel** :353 | Upload queue item (UI model) | `QueueId`, `FilePath`, `DisplayName`, `FileSizeText`, `IsDirectory`, `IconSource` |
| **RelayStrategy** :370 | Relay connection strategy | `Label`, `Flags` (dict of CLI flags) |
| **ChatMessage** :892 | Chat message payload | `id`, `clientId`, `sender`, `senderCode`, `machineName`, `text`, `time`, `isMe` |

---

## Settings & System Services — line 384–570

### `SettingsService` :384
- **Storage path:** `%LOCALAPPDATA%\iMShare\`
- **Files:** `iMShare.json` (settings), `friend_icons/` (avatar images), `bin/` (croc binary in app root)
- `IsFirstRun` :396 — detects missing `iMShare.json` on startup
- **Key methods:**
  - `LoadSettings()` / `SaveSettings()` — JSON read/write with error logging
  - `GenerateDefaultCode()` — creates `{4chars}-imshare-{6chars}` format
  - `FormatFileSize(long bytes)` — human-readable size
  - `GetFolderSize(path)` — recursive folder size
  - `GetCurrentUnixTimestamp()` — epoch seconds

### `IconHelper` :510
- `GetFileIcon(path, isDirectory)` — Win32 shell icon extraction via P/Invoke (`SHGetFileInfo`), retrieves real Windows file and custom folder icons
- `LoadBitmapImage(filePath)` — safe WPF image loader with full bitmap stream initialization

---

## Croc Engine — line 570–904

### `CrocInstallerService`
- `FindCrocBinary()` — checks app base dir, falls back to writable `%LOCALAPPDATA%\iMShare\bin\croc.exe`
- `GetInstalledCrocVersion()` / `GetCrocVersionForBinary(path)` — runs `--version`, parses semver
- `AutoCheckAndUpdateOnLaunchSilentAsync()` / `CheckAndUpdateNowSync()` — checks GitHub `/releases/latest` every launch, atomically swaps `croc.exe` via NTFS rename without killing active transfers, and emits `CrocUpdated`
- `EnsureCrocReadySync()` / `EnsureSpecificVersionSync(tag)` — caches peer/legacy versions in `%LOCALAPPDATA%\iMShare\bin\versions\` for automatic mismatch fallback
- `CleanupLegacyTempFiles()` — purges temp zips, extract dirs, and `croc.exe.old.*` backups

### `AppUpdaterService`
- Checks `https://api.github.com/repos/iMAboud/iMShare-Beta/releases/latest` (with `/releases?per_page=1` fallback)
- Reads `AssemblyInformationalVersionAttribute` (injected via optional `BuildInfo.cs` in CI) or defaults to `beta-0`
- Downloads new `iMShare.exe`, validates `MZ` PE header, atomically swaps current exe via NTFS rename, relaunches, and exits cleanly

### `CrocProcessManager`
- `KillAllCrocProcesses()` — kills all active `croc.exe` instances cleanly
- `DiscoverPublicRelays()` / `ProbeReachableRelays()` — Cloudflare DoH `relays.getcroc.com` lookup + RTT-sorted 3m-cached parallel TCP 9009 probing (`GetRelayRttMs`)
- `ApplyProxyEnvironment()` — clears `HTTP_PROXY`/`HTTPS_PROXY`/`ALL_PROXY`/`SOCKS5_PROXY` by default, keeping proxy fallback strategy
- `BuildTransferStrategies()` — builds prioritized strategies (peer relay, optimal, `--internal-dns`/`--no-local`/`--no-multi`, proxy-preserved, and HTTPS port-443 `--store`)
- `AppendDebugLog(text)` — routes logs to `AppLogger.Log` and triggers `DebugLogAppended` event
- `GetDebugLogs()` / `ClearDebugLogs()` — buffer management for live UI logs

---

## Live Chat Service & Peer Signaling

### `TransferChatService`
- Uses WebSocket (`ClientWebSocket`) connected to `wss://ntfy.sh/imshare_{room}/ws`
- Outgoing messages POSTed via `HttpWebRequest` to `https://ntfy.sh/imshare_{room}`
- Auto-reconnection logic: If socket closes or drops unexpectedly, attempts auto-reconnect after 2.5 seconds
- Broadcasts `Environment.MachineName` and receiving secret code in JSON envelope
- Room naming: `imshare_{sanitized_code}`
- `MessageReceived` event → dispatches incoming chat messages
- `StatusChanged` event → reports Connected/Connecting/Reconnecting/Offline

### `TransferSignalService` & `SessionTelemetry`
- Dedicated silent signaling channel on `wss://ntfy.sh/imshare_sig_{room}/ws?since=60s` / `https://ntfy.sh/imshare_sig_{room}`
- Exchanges `hello`, `relay_update`, `need_https`, `store_token`, `compressing_reupload`, and `reupload_compressed` payloads (with 2s waiting heartbeats & 1.6s receiver pre-spawn relay lock) without polluting chat UI
- `SessionTelemetry` / `TransferSessionTrace`: uploads anonymized paired `sender`/`receiver` phase timings (`room_hash` SHA-256 prefix, UTC timestamps, milestone events, filtered `raw_log`) to Cloudflare D1 via Worker `imshare-telemetry.a-boby14.workers.dev/ingest`

---

## UI Styles & Geometry Helpers — line 1250–1650

### `UIStyles`
- `CreateCloseIcon(brush, size)`: High-precision SVG XState close vector path.
- `CreateMaxIcon(brush, size)`: High-precision SVG square maximize vector path.
- `CreateRestoreIcon(brush, size)`: SVG dual-layer window restore vector path.
- `CreateMinIcon(brush, size)`: SVG chevron minimize vector path.
- `CreateClearIcon(brush, size)`: SVG waste basket clear vector path.
- `CreateSettingsIcon(brush, size)`: SVG cog / gear settings vector path.
- `CreateDownloadIcon(brush, size)`: Clean downward arrow entering horizontal tray vector path.
- `CreateUploadIcon(brush, size)`: Upward arrow emerging from horizontal tray vector path.
- `CreateCopyIcon(brush, size)`: Modern dual overlapping rounded document sheets vector path.
- `AttachHoverGlow(element, color, baseRadius, hoverRadius, baseOpacity, hoverOpacity)`: Reusable mouse enter/leave glow animation engine with `DoubleAnimation` on blur and opacity.
- `CreateWavePatternBrush()`: Geometric harmonic sine-wave tile brush.

---

## UI System (Programmatic WPF) — line 1890–5660

### `MainWindow` :1890
- Dimensions: `980x640` (Min: `880x560`), Borderless with acrylic ambient glow layers
- **Whole-Window Atmosphere**: Subtle harmonic wave pattern texture (`CreateWavePatternBrush()`) at 16% opacity across the root window layer
- **Title Bar & Window Controls**:
  - Status Badge Pill: status dot (`_statusDot`), status text (`_lblTitleStatus`), and animated signal bars (`_lblStatusSignal`: `ılı` -> `ı|ı` -> `||ı` -> `|||`)
  - Mode switch button (`⇄ Upload` / `⇄ Download`), Settings button (SVG gear), Minimize (SVG chevron), Maximize / Restore (SVG square / restore), and Close (SVG XState) buttons with hover glow
  - Double-click title bar to toggle maximize/restore, drag-restore repositioning, and taskbar-aware work area constraints
- **Download View (Orbital Wheel & Progress Divider Composition)**:
  - Central Hub: Title prompt, description, 190px compact pill input with neon gradient border, text box, `UIStyles.CreateDownloadIcon()` vector button, and animated `_downloadSuccessCard` (pop-in green banner on complete)
  - Radial Orbit Ring: Dashed circular orbit (`_orbitCanvas`) placing friend satellite nodes and "+ Add Friend" node with dynamic sizing (42–64px based on count), true circular `Ellipse` + `ImageBrush` avatar rendering, unclipped bounds, friend-specific radiant 38px hover glow, z-index elevation, and instant 1-click `StartDownload()` execution
  - Glowing Progress Bar Divider: Live dynamic progress bar (`_pbDownloadTrack` / `_pbDownloadFill`) positioned directly between the orbital wheel and recent transfers
  - Floating Recent Transfers Bar with Inline Live Metrics: Header displaying "Recent Transfers" alongside live `_lblDownloadPercent`, `_lblDownloadSpeed`, and `_lblDownloadETA` without vertical layout shift
  - Live Chat Panel: Streamlined 285px dark glass right column with incoming peer identity recognition and inline "+ Add Friend" suggestion cards
- **Upload View (Floating Queue Hub & Live Previews)**:
  - Top Action Bar: Toggleable `Compress: ON/OFF` zip pipeline (before or mid-upload with progress, auto-upload & peer retry prompt), quick `Copy Code` pill, `CreateClearIcon()` clear button, and `Ctrl+V` file paste
  - Active Transfer Card: 28x28 rounded live thumbnail / shell icon preview, file name, size, animated progress track, and animated `_uploadSuccessCard` (pop-in green banner on complete)
  - Queue Header Bar: "Transfer Queue" header (`_lblQueueHeader`) with "⚡ Merge All" button (`_btnMergeUpload`) triggering `MergeAllQueueIntoOneTransfer()`
  - Queue Drop Zone: Dotted border container (`_queueDropContainer`) with smooth `ScaleTransform` zoom & neon glow on drag-over, queue items list with interactive Move Up (`▲`), Move Down (`▼`), and Remove (`✕`) buttons, empty state guide, and centered "Upload" button with upload vector icon and raised bottom margin
  - Streamlined 285px live chat panel
- **Mode Switch Button**: Dynamic neon `DropShadowEffect` with attached hover glow engine, automatically dispatching queued uploads on switch

---

## Dialogs & Modals — line 5670–6600

- **`SecretCodeDialog` :5670**: Wave background texture, dual-color gradient border, acrylic glass background, ambient radial glow spots, pill buttons.
- **`SettingsDialog` :5890**: Upload / Download settings, custom download directory, custom relay host/port, core croc engine update manager, diagnostics log launcher with pill buttons and hover glow.
- **`DebugLogDialog` :6285**: Live croc stdout/stderr viewer, real-time scroll, Copy Logs, Clear Logs, Close buttons with pill styling and hover glow.
- **`FriendDialog` :6425**: Add / Edit contact modal matching `SecretCodeDialog` visual language with avatar preview picker, wave background texture, dual border gradient, and pill-shaped action buttons with hover glow.
- **`ScreenPickerModal`**: Discord-style modal with live thumbnail previews, application process icons, display/window switcher, quality selector (720p/1080p, 30/60 FPS), glowing selection card, and Go Live button.

---

## Live Screen Streaming, Remote Control & Watching Engine

- **`StreamHost`**: High-performance Win32 screen and window capture loop (`BitBlt` with `CAPTUREBLT` `0x40CC0020`, `PrintWindow` fallback, client-rect DPI coordinate mapping, static-screen hash skip, portrait scaling, adaptive 180KB cloud relay frames, 10m public IP / 30s virtual-filtered local IP caches), UPnP automatic port forwarding, multi-broker + WSS `FastMqttClient` failover (`broker.hivemq.com`/`broker.emqx.io` TCP 1883 & WSS 8884/8084, exponential backoff), decoupled non-blocking `ViewerSession` with 512KB TCP buffers & 5s keepalive pings, and `StreamViewer` reusable frame buffer + non-blocking coalesced background input queue thread.
- **`StreamViewer`**: Multi-tier hybrid socket & relay client with public IP and UPnP reverse listen port hole punching, strict self-loopback filtering, 60Hz throttled mouse input dispatch, single-slot non-blocking relay decode (`_latestRelayBytes`), lean 64KB TCP socket buffers, Windows key local interception guard, packet deserialization loop, WPF `BitmapSource` frame renderer, normalized coordinate mapper with uniform aspect scaling, input event dispatcher, and control request manager.
- **`Stream & Watch View`**: Uncluttered top bar with code and PiP thumbnail, Row 2 host permission dock below stage with live toggle buttons (`🖱️ Mouse`, `⌨️ Keyboard`, `🎮 Controller`, `✓ Give All`, `✕ Revoke All`) always visible while streaming, host consent confirmation card, single-slot zero-lag WPF Dispatcher render queues (`_latestViewerFrame`, `_latestLocalFrame`), viewer control badge & request button, video stage with transparent hit-testing for input capture, standby 5x2 friend quick-watch grid, overlay player bar, global panic shortcut (`Ctrl+Shift+S`), and 285px live stream chat & friends sidebar.
- **`StreamFullscreenWindow`**: Discord-style borderless fullscreen positioned dynamically on the active monitor via Win32 `MonitorFromWindow` and `GetMonitorInfo` to prevent monitor jumping, pure black background, auto-hiding top floating dock (LIVE badge, stream title, live metrics, and `✕ Exit Fullscreen (Esc)` button), fading after 2.5s idle mouse inactivity, and seamless remote input capture forwarding.
- **`Window Management`**: Borderless WPF window with Win32 `WM_GETMINMAXINFO` hook preserving taskbars across multiple monitors, dynamic seamless maximize/restore margins, and DragMove support.
- **`SettingsDialog & ScreenPickerModal`**: Tabbed `SettingsDialog` with dedicated "⚡ Transfers & Relay" and "📡 Stream & Remote" tabs (security notice policy replacing pre-defined access checkboxes, customizable panic shortcut, default quality) and modern pill-shaped ComboBox dropdown (`UIStyles.CreatePillComboBoxStyle`).

