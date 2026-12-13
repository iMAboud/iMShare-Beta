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
| Live Screen Share & Watch (Streaming) | Done | Discord-style screen & window picker with live previews and app icons, dedicated title bar TV button (`_btnStream`), merged host codes and friends, unified simultaneous bi-directional streaming, 285px sidebar with quick-watch and live chat, fullscreen/popout player, and CLI flag `-stream` / `--stream` (`iMShare.nss`) |
| Stream Performance & Interactive Polish | Done | GDI persistent buffer reuse with `Format32bppRgb` hardware BitBlt copy, throttled 5 FPS thumbnail hardware-scaled decode (`DecodePixelWidth=96`) saving CPU/GPU, click preview thumbnail to watch own stream on main stage, borderless popout with hover auto-hide glow border & close bar, 5x2 friends grid in standby overlay, and signaling/chat topic separation |
| Hybrid P2P & Cloud Relay Video Streaming | Done | Two-tier streaming engine: Tier 1 Direct/Reverse TCP (`10000..10005`) with local UDP beacon (`239.255.42.99:9998`), Tier 2 Binary MQTT cloud frame relay (`broker.hivemq.com:1883`) with dedicated dual channels (`_videoMqtt` and `_ctrlMqtt`), optimized 720p relay compression (`WindowCaptureHelper.EncodeRelayFrame`, ~18KB/frame), and non-blocking frame dropping (`_isRelayPublishing`) for smooth 30–60 FPS with zero lag across any network |
| Remote Control, User Consent & Safe-Guard | Done | Full bi-directional Win32 remote control protocol (packet types `0x02` input, `0x03` permissions, `0x04` revoke, `0x05` request, `0x08` relay request/input). Fixed `StreamViewer.IsConnected` in relay mode, instant sub-10ms control request & consent prompt dispatch via isolated `_ctrlMqtt`, direct Win32 `SetCursorPos`, `mouse_event`, and `keybd_event` injection, dynamic host cursor suppression (`!AllowMouse`), host consent confirmation card (`[🖱️] [⌨️] [🎮]` + `[✕ Deny]`), floating bottom dock (`_borderHostRemoteDock`), emergency panic shortcut (`Ctrl+Shift+S`), and auto-reset on disconnect |
| Discord-Style True Fullscreen with Auto-Hide Bar | Done | `StreamFullscreenWindow` with full monitor coverage, pure black background, auto-hiding top floating dock (LIVE badge, stream title, live metrics, and `✕ Exit Fullscreen (Esc)` button), auto-fades on 2.5s idle mouse inactivity, and bidirectional input forwarding |
| Multi-Monitor Fullscreen & Window Management | Done | Fixed secondary monitor fullscreen jump via `MonitorFromWindow` / `GetMonitorInfo`; fixed borderless maximize/restore via Win32 `WM_GETMINMAXINFO` hook |
| Stream Freeze & Decoupled Non-Blocking Loop | Done | Decoupled `ViewerSession` background sender thread with atomic latest-frame slot and frame-dropping; throttled viewer mouse-move input to 60Hz |
| Balanced Stream Quality & Scaling Presets | Done | Resolution downscaling (720p/1080p/1440p) with high-quality bilinear interpolation and optimal JPEG compression (70–85%) preventing network choke |
| Stream Lifecycle & Concurrency Race Fixes | Done | Clean capture thread join (`500ms`) on stop, thread-safe viewer snapshots, exception guards on thread pool MQTT work items |
| Zero-Queue Render & Lean Relay Throttling | Done | Eliminated accumulated Dispatcher queue delay via atomic single-slot frame updates (`_latestViewerFrame`, `_renderDispatchPending`); dropped stale relay frames (`_latestRelayBytes`); restricted relay publishing to 0 direct viewers and 10 FPS |
| Windows Key Stuck State Prevention | Done | Filtered out `Key.LWin`/`Key.RWin` from remote forwarding, mapped hardware scan codes with Win32 `MapVirtualKey`, and ensured both normal and extended keyup flags (`0x0001 | 0x0002`) release any stuck modifier keys |
| Session-Based Remote Control & Always-Visible Dock | Done | Removed pre-defined access checkboxes from Settings; all permissions default to OFF; placed host control dock and consent card in Row 2 below stage with live toggle buttons (`🖱️ Mouse`, `⌨️ Keyboard`, `🎮 Controller`, `✓ Give All`, `✕ Revoke All`) |
| Persistent Control MQTT Channel & Keepalive | Done | Replaced 4.5s socket timeout with infinite wait, added 15s keepalive ping (`0xC0, 0x00`), subscription caching, and auto-reconnect in `FastMqttClient` |
| Zero-Overhead Direct Capture & Fast Bilinear Scaling | Done | Eliminated redundant relay frame encoding; replaced slow GDI+ `HighQualityBilinear` with fast `Bilinear` + `HighSpeed`; reused single-slot non-blocking local and relay frames to cut CPU/RAM/GPU usage |
| Public IP & UPnP Reverse P2P Connection | Done | Included public IP in viewer join signaling; enabled UPnP automatic port mapping on viewer reverse listen port to guarantee direct connection across Internet NATs |
| Dynamic Window Mouse Tracking & Crisp 85L Presets | Done | Live window bounds query via `GetWindowRect` in `ConvertNormToScreenCoords`; raised default streaming presets to 80L-90L JPEG quality for sharp text readability |
| Auto-Update, Cross-Version Matching & Universal Network Resilience | Done | True launch auto-update without early return, atomic exe swap while running, mid-transfer update & hot-restart, silent `TransferSignalService` (`imshare_sig_*`), cached peer/legacy version matching (`bin/versions/`), system proxy env clearing, DoH `relays.getcroc.com` discovery + parallel TCP 9009 probing, `--internal-dns`/`--no-local`/`--no-multi` fallbacks, and HTTPS port-443 `--store` fallback |
| In-App Self-Updater & Auto-Relaunch (Beta) | Done | `AppUpdaterService` checks `iMAboud/iMShare-Beta` releases on launch and in `SettingsDialog`, shows title-bar build badge + emerald update pill, validates PE `MZ` executable, performs atomic NTFS swap, and auto-relaunches |
| Speed, Port, Relay RTT, Multi-MQTT/WSS & Live Compression | Done | Added monotonic 5MB log rotation, atomic settings writes, RTT-sorted 3m-cached DoH relay probing, `--no-compress`/`--transfers 8`/conditional `--zip`, optional `Compress: ON/OFF` toggle (before or mid-upload with progress, auto-upload, and peer retry prompt), quick Code copy, `Ctrl+V` file paste, status pill RTT tooltip, `ViewerSession` keepalive + 512KB buffers, and multi-broker + WSS `FastMqttClient` failover |
| Fast Peer Handshake, Fluent Win11 Polish & Automated D1 Session Telemetry | Done | Fixed `_receiverNudgeRestart` dead-strategy loop bug, added `?since=60s` WebSocket replay + 1.6s pre-spawn wait + startup relay RTT pre-warm + 2s heartbeats, refined Windows 11 Fluent window/card/caption surfaces, and added automated paired `sender`/`receiver` session telemetry to Cloudflare D1 (`imshare-telemetry`) |

---

## Architecture Summary

Single file: `iMShare.cs` (~11920 lines)
- No XAML — all programmatic WPF UI
- Window Dimensions: `980x640` (Min: `880x560`)
- No external frameworks — pure .NET Framework 4.8 / WPF / C# 5 compiler compatible
- Croc CLI as subprocess — not a library, spawned per transfer
- ntfy.sh for chat — free WebSocket service, no server needed
- Build script: `compile.bat`
- Persistent Log: `log.txt` (in application root directory)

---

## Key Line References (Quick Lookup)

| What | Line |
|------|------|
| AppLogger | 31 |
| Entry point (Program.Main) | 144 |
| Data models (FriendItem, ChatMessage, QueueItemModel) | 280–375 |
| Settings service (IsFirstRun) | 384 |
| IconHelper (Shell icon & bitmap loading) | 510 |
| Croc installer | 570 |
| Croc process manager & GetRelayStrategies | 784 |
| TransferChatService (WebSocket + Peer ID Broadcast) | 904 |
| UI styles (`CreateCloseIcon`, `CreateMaxIcon`, `CreateRestoreIcon`, `CreateMinIcon`, `CreateClearIcon`, `CreateSettingsIcon`, `CreateDownloadIcon`, `CreateUploadIcon`, `CreateCopyIcon`, `AttachHoverGlow`, `CreateWavePatternBrush`) | 1250–1525 |
| MainWindow constructor, Title Bar Status Badge & Maximize/Restore | 1890–2260 |
| Whole-Window Subtle Wave Texture | 2020 |
| Upload view builder (Preview thumbnail, dotted drop zone, raised Upload button, Merge All bar, 285px chat) | 2250–2710 |
| Download view builder (Vector icon, progress bar divider & recent transfers) | 2715–3110 |
| SwitchMode (Auto-triggers pending uploads, dynamic styling) | 3190 |
| BtnSendFile_Click (File & Folder menu) | 3240 |
| Live Chat Handlers & `CreateChatMessageBubble` (+ Add Friend suggestion) | 3260–3500 |
| Upload Drag/Drop Handlers & `UpdateUploadPreview` | 3540–3660 |
| RefreshUploadQueueUI (Reordering ▲/▼ buttons) | 3660–3780 |
| MergeAllQueueIntoOneTransfer (Batch combination logic) | 3880–3980 |
| ProcessNextUpload & StartUploadWorker (Session-safe upload worker) | 3980–4230 |
| ParseUploadProgress (Live multi-file & progress parsing) | 4250 |
| ClearUpload (Queue preservation & Skip) | 4400 |
| TriggerSuccessAnimation (Smooth pop-in & auto-fade banner) | 4450 |
| SetUploadStatus & SetDownloadStatus | 4510, 5695 |
| StartDownload (Instant friend download & decoupled worker) | 4560 |
| ParseDownloadProgress (Live multi-file & index parsing) | 4820 |
| UpdateDownloadFillWidth & SetDownloadProgress | 5010 |
| LoadDownloadHistoryUI (Multi-file recognition & explorer launcher) | 5100 |
| UpdateOrbitLayout, CreateFriendSatelliteNode, CreateAddFriendSatelliteNode | 5300–5610 |
| ClearDownload (Download process reset) | 5660 |
| SecretCodeDialog (Wave-styled modal) | 5825 |
| SettingsDialog (Pill-shaped buttons & hover glow) | 6040 |
| DebugLogDialog (Pill-shaped buttons & hover glow) | 6440 |
| FriendDialog (Wave-styled modal matching SecretCodeDialog) | 6580 |


