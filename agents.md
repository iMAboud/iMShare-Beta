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
- Reads `AssemblyInformationalVersionAttribute` (injected via optional `BuildInfo.cs` in CI) or defaults to `beta-0`; falls back to `/releases/latest` redirect if `api.github.com` returns HTTP 403
- Downloads new `iMShare.exe`, validates `MZ` PE header, atomically swaps current exe via NTFS rename, preserves original CLI/WorkingDir across relaunch, and exits cleanly

### `CrocProcessManager`
- `KillAllCrocProcesses()` — kills all active `croc.exe` instances cleanly
- `DiscoverPublicRelays()` / `ProbeReachableRelays()` / `ReprobeRelaysNow()` / `GetFormattedRelayHealth()` — Cloudflare DoH `relays.getcroc.com` lookup + RTT-sorted 3m-cached parallel TCP 9009 probing (`GetRelayRttMs`)
- `ApplyProxyEnvironment()` — clears `HTTP_PROXY`/`HTTPS_PROXY`/`ALL_PROXY`/`SOCKS5_PROXY` by default, keeping proxy fallback strategy
- `BuildTransferStrategies()` — builds prioritized strategies (peer relay, optimal, `--internal-dns`/`--no-local`/`--no-multi`, proxy-preserved, and HTTPS port-443 `--store`)
- `AppendDebugLog(text)` — routes logs to `AppLogger.Log` and triggers `DebugLogAppended` event
- `GetDebugLogs()` / `ClearDebugLogs()` — buffer management for live UI logs

---

## Peer Signaling & Session Telemetry

### `TransferSignalService` & `SessionTelemetry`
- Dedicated silent signaling channel on `wss://ntfy.sh/imshare_sig_{room}/ws?since=60s` / `https://ntfy.sh/imshare_sig_{room}`
- Exchanges `hello`, `bye`, `relay_update`, `need_https`, `store_token`, `compressing_reupload`, and `reupload_compressed` payloads (with 2s waiting heartbeats, 1.6s receiver pre-spawn relay lock, and `IsSenderRecentlyActive` poll)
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

## UI System (Programmatic WPF)

### `MainWindow`
- Dimensions: `760x650` (Min: `660x560`), Borderless Windows 11 Fluent surface (`#111318`, `Segoe UI Variable Text`, `TextFormattingMode.Ideal`), `TaskbarItemInfo` progress & root `AllowDrop` auto-switch to Upload
- **Title Bar & Window Controls**:
  - Status Badge Pill: status dot (`_statusDot`), status text (`_lblTitleStatus`), live relay/RTT tooltip, and animated signal bars (`_lblStatusSignal`)
  - Mode switch button (`⇄ Upload` / `⇄ Download`), Settings button, Fluent Minimize / Maximize / Red Close caption buttons
  - Double-click title bar to toggle maximize/restore, drag-restore repositioning, and taskbar-aware work area constraints (`WM_GETMINMAXINFO`)
- **Download View (Orbital Wheel & Progress Divider Composition)**:
  - Central Hub: Title prompt, subtitle, 196px Fluent code input (`Enter code...` placeholder), `UIStyles.CreateDownloadIcon()` vector button, and animated `_downloadSuccessCard`
  - Radial Orbit Ring: Dashed circular orbit (`_orbitCanvas`) placing friend satellite nodes (live sending status dot + `Copy Code`) and "+ Add Friend" node with dynamic sizing (42–64px) and instant 1-click `StartDownload()`
  - Glowing Progress Bar Divider: Live dynamic progress bar (`_pbDownloadTrack` / `_pbDownloadFill`) directly above recent transfers
  - Floating Recent Transfers Bar with Inline Live Metrics (`_lblDownloadPercent`, `_lblDownloadSpeed`, `_lblDownloadETA`) and Fluent cards with single-click Open Folder & context menu
- **Upload View (Floating Queue Hub & Live Previews)**:
  - Top Action Bar: Toggleable `Compress: ON/OFF` zip pipeline (before or mid-upload with progress, auto-upload & peer retry prompt), quick `Copy Code` pill, `CreateClearIcon()` clear button, and `Ctrl+V` file/folder paste
  - Active Transfer Card: 28x28 rounded live thumbnail / shell icon preview, file name, size, animated progress track, and animated `_uploadSuccessCard`
  - Queue Header Bar: "Transfer Queue" header (`_lblQueueHeader`) with "⚡ Merge All" button (`_btnMergeUpload`) triggering `MergeAllQueueIntoOneTransfer()`
  - Queue Drop Zone: Gradient cyan-violet dashed container (`_queueDropContainer`) with centered clickable `CreateUploadCloudHeroIcon` empty state (opens multi-file browser on click, folder picker on right-click, `Ctrl+V`, or drag-and-drop; no bottom Upload button) and queue reorder (`▲` / `▼`) / remove (`✕`)
  - Bottom Secret Code Card: Display and 1-click copy for your transfer code

---

## Dialogs & Modals

- **`SecretCodeDialog`**: Fluent dark modal for initial transfer code configuration.
- **`SettingsDialog`**: Single-view File Sharing settings (`Secret Code` / `Download Directory`, existing file conflict policy `--overwrite` vs `--rename`, `Custom Relay`, live `Public Relay Health` RTT list + `Re-probe`, `Core Engine Update`, `App Beta Update`, `Diagnostics & View Logs`, and `Auto-upload session diagnostics`).
- **`DebugLogDialog`**: Live croc stdout/stderr viewer, real-time scroll, Copy Logs, Clear Logs, Close buttons.
- **`FriendDialog`**: Add / Edit contact modal with avatar preview picker and pill action buttons.

