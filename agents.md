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

## UI Styles & Geometry Helpers

### `UIStyles`
- `GetModernFontFamily()` / `EnsureGoogleFontCachedAsync()` — Loads rounded Google Font `Plus Jakarta Sans` from OS or `%LOCALAPPDATA%\iMShare\fonts\PlusJakartaSans.ttf` (fallback: `Outfit, Segoe UI Variable Display, Segoe UI`).
- `CreateBrandMarkIcon`, `CreateCloseIcon`, `CreateChevronRightIcon`, `CreateUpdateRefreshIcon`, `CreateMaxIcon`, `CreateRestoreIcon`, `CreateMinIcon`, `CreateClearIcon`, `CreateSettingsIcon`, `CreateDownloadIcon`, `CreateUploadIcon`, `CreateUploadCloudHeroIcon`, `CreateCopyIcon`, `CreateGitHubIcon` — Pure WPF hairline SVG geometry icons.
- `CreateFadeCaptionButtonStyle`, `CreateModernScrollBarStyle`, `CreateModernScrollViewerStyle`, `CreateModernCheckBoxStyle`, `ApplyModernControlResources` — Top-edge colored caption bars with hover fade-in icons, 5px rounded pill scrollbars, and non-square Fluent pill toggle switches.
- `AttachHoverGlow(element, color, baseRadius, hoverRadius, baseOpacity, hoverOpacity)`: Reusable mouse enter/leave glow animation engine.

---

## UI System (Programmatic WPF)

### `MainWindow`
- Dimensions: `760x640` (Min: `640x550`), unified Win11 dark frame (`WindowStyle.None`, `AllowsTransparency = false`, `WindowChrome`, `NativeMethods.ConfigureUnifiedWin11Frame` locking focused & unfocused shade/border identically, `WM_GETMINMAXINFO` taskbar-safe maximize, uniform `#151822` base), `TextFormattingMode.Ideal`, `TaskbarItemInfo` progress & root `AllowDrop` auto-switch to Upload.
- **Minimal 3-Zone Header**:
  - Left: `CreateBrandMarkIcon(20)` + `iMShare` + quiet `beta-X` pill + icon-only GitHub button
  - Center: Full-pill grouped segmented navigation (`CornerRadius 18` capsule, `_tabDownload` | `_tabUpload` `CornerRadius 14`)
  - Right: Conditional circular green refresh `_btnAppUpdate` (`28x28`, icon-only `CreateUpdateRefreshIcon`), minimal status pill (`_statusDot` + `_lblTitleStatus`, `_lblStatusSignal` hidden when idle), `Settings` cog, top-edge blue/purple/red caption bars (`CreateFadeCaptionButtonStyle`, icon hidden at rest and fades in/out on hover)
- **Download View (Overlap-Free Orbit & Progressive Disclosure)**:
  - Top Utility Strip: Compact clickable `[📁 Target]` destination pill (Column 0), non-overlapping `_downloadSuccessCard` toast in Column 1 (`MaxWidth = 340`), and conditional live speed/ETA (Column 2)
  - Radial Orbit Ring: Compact `"Receive"` + `224x44` full-pill (`CornerRadius 22`) code input with `34x34` circular gradient download button inside dashed `_orbitCanvas` with `minCenterClearance` overlap-proof radial math, dynamic friend nodes (live sending dot + `Copy Code`), and `+` node
  - Progressive Footer: `_pbDownloadTrack` / `_pbDownloadFill` and `_recentSectionBorder` collapsed when idle / empty; Fluent Recent Transfers cards with Explorer open & context menu
- **Upload View (Progressive Queue Hub & Icon-Only Code Copy)**:
  - Top Action Strip: Compact `[code <copy-icon-only>]` pill (`CornerRadius 16`, no `"Code"` text; redundant bottom Secret Code card removed) + grouped utility capsule (`Zip: OFF/ON`, `Offline: OFF/ON`, conditional `Merge`, conditional `Trash` clear)
  - Progressive Offline Drop Bar (`_offlineOptionsBar`): Collapsed when `Offline: OFF`; reveals dark Fluent dropdown pills (`Expires: 30d ▾`, `Downloads: 1000 ▾`) when `Offline: ON`
  - Progressive Cards: `_activeUploadCard` and `_queueHeaderBar` collapsed when idle/empty
  - Single Drop Canvas (`_queueDropContainer`): Whisper gradient dashed outline (`_queueDashedRect` collapsed when queue non-empty) + clickable/droppable empty state (`CreateUploadCloudHeroIcon`, left-click browse files, right-click folder, `Ctrl+V` paste; no Upload button) and reorder/remove cards

---

## Dialogs & Modals

- **`SecretCodeDialog`**: Compact Win11 dark modal with `Plus Jakarta Sans` typography for initial transfer code configuration.
- `TransferSignalService` & `SessionTelemetry` — Peer signaling (`ntfy.sh`) + D1 telemetry
- `Program.Main` Single-Instance IPC — Per-user `Mutex` + `NamedPipeServerStream` forwarding (`HandleForwardedCliLaunch`)

---

## Key Components & QoL v2 Helpers
- `MainWindow.TryPasteFromClipboard` — Handles FileDrop, Clipboard screenshot PNG (`_tempFilesToDelete`), snippet `.txt`, and Download quick code paste
- `MainWindow.ShouldAutoZipBatch` — Fast recursive scan (`> 5` files threshold) for `auto_zip_large_batches`
- Inline transfer controls — `_btnCancelActiveUpload`, `_btnCancelDownload`, `_btnRetryUpload`, `_btnRetryDownload`, `_btnQuickSaveFriend`
- **`SettingsDialog`**: Minimalist grouped Win11 settings modal (`Secret Code` + `Auto-zip Multi-File Batches` in upload mode / `Custom Download Folder` + `--overwrite` vs `--rename` in download mode, `Custom Relay & Health` collapsed by default, `Core Engine Update`, `iMShare App Update`, `Toast Notifications`, `Notification Sounds`, `Auto-upload Diagnostics`, `Process Logs` viewer, dynamic work-area sizing, and slim rounded pill scrollbar).
- **`TransferToastWindow`**: Non-focus-stealing bottom-right desktop toast notification popup (slide/fade animation, Explorer reveal / app activate on click, hover-pause auto-dismiss, respects `show_toast_notifications`).
- **`DebugLogDialog`**: Live croc stdout/stderr viewer, real-time scroll, Copy Logs, Clear Logs, Close buttons.
- **`FriendDialog`**: Add / Edit contact modal with avatar preview picker and pill action buttons.
- **`OfflineDropsDialog` & `OfflinePickerDialog`**: Sender active offline drops manager (`croc --revoke` + D1 revoke) and receiver multi-file offline picker (`OfflineDropService`).

