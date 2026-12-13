# `croc` 2026 Impactful Updates (`v10.4.0` → `v11.7.2`)

Ultra-short summary of **real, impactful** upgrades shipped in [schollz/croc](https://github.com/schollz/croc/releases) during **2026**.

---

## Speed & Network Connectivity

- **8-Stream Striped NAT Traversal (`v11.3.1`–`v11.3.3`)**: Uses **Tailcat** + **DERP** (`--transport auto|derp|relay`), bundling 8 streams over 4 raw-direct paths between `v11.3.2+` peers.
- **Multi-Relay & Best-Relay Memory (`v11.2.0`–`v11.2.1`)**: Tracks fastest working relay automatically instead of locking one fixed fallback.
- **New Public Relay Added (`v11.6.9`)**: Added `croc.fyrastack.com:9009` to public relay pool.
- **Full-Speed LAN Transfers (`v10.5.0`)**: Fixed LAN routing to prioritize full-speed local relay over remote relays.
- **Skip Startup Update Check (`v11.6.4`)**: Added `--no-update-check` / `CROC_NO_UPDATE_CHECK=1` to eliminate pre-transfer network delay. *(Auto-enabled in `iMShare`.)*
- **More Concurrent Streams (`v10.4.5`)**: Raised `--transfers` limit above 16 streams.
- **PC WakeLock (`v11.3.6`)**: Prevents OS sleep mid-transfer.

---

## Security & Encryption

- **Post-Quantum Key Exchange (`v11.7.0`)**: Added `--pake auto|pq|spake2`. Default `auto` negotiates **P-384 / ML-KEM-1024** with legacy `SPAKE2` fallback.
- **Session-Bound PAKE (`v11.0.0`)**: Binds handshakes strictly to session participants with `SHAKE` room scaling and room DoS caps.
- **Hardened Config & Symlinks (`v10.7.0`, `v11.6.8`)**: Locked `--remember` config permissions (`0600`) and hardened symlink receive validation on Windows.

---

## New Workflows & CLI Flags

- **Stored Encrypted Drops (`v11.0.0`–`v11.6.8`)**: `croc store` / `--store` uploads files when receiver is offline (`--downloads N`, `--expiration 90m|12h|3d|2w`, `--revoke`).
- **Multiple Recipients (`v11.1.0`)**: One sender can deliver to multiple simultaneous receivers (`#1130`).
- **Auto-Rename Conflicts (`v10.6.0`)**: Added `--rename` to save duplicate filenames without overwrite prompts. *(Integrated in `iMShare` Settings.)*
- **Clipboard Protection (`v11.1.3`)**: Fixed `--disable-clipboard` so `croc` won't overwrite your clipboard. *(Auto-enabled in `iMShare`.)*
- **Exact File Exclusions (`v10.5.0`, `v10.4.3`)**: Added `--exclude-file` and fixed `--exclude` + `--git` with `--zip`.
- **Collaborative SSH Sharing (`v11.4.0`)**: Added `croc ssh` to share a terminal session (CLI + browser).
- **Web Drops & QR (`v11.1.3`–`v11.7.1`)**: Browser client supports stored drops, text send/receive, SSH, custom `CROC_WEB_URL`, and `--qrcode`.

---

## Key Bug & Reliability Fixes

- **Standalone `croc-update` (`v11.6.1`, `v11.7.2`)**: Separated updater helper so Windows running binary updates cleanly.
- **Hard-Link & Throttle Fixes (`v11.6.6`–`v11.6.7`)**: Graceful single-transfer fallback when hard links fail; exact large `--throttleUpload` parsing.
- **Local Relay & Windows Text Fixes (`v10.4.8`, `v11.6.4`)**: Fixed local relay port corruption race and Windows `--text` receive prompts.
- **Chunk & Proxy Hardening (`v11.5.1`, `v11.5.4`–`v11.6.4`)**: Switched chunks to `int64` (`>4GB` safe), resolves relay hostnames via SOCKS5, and only bypasses proxies for real local IPs.

---

## Already Integrated Automatically in `iMShare`

- **Skip Croc Update Check**: Sets `CROC_NO_UPDATE_CHECK=1` + `--no-update-check` (`iMShare` handles updates itself).
- **Protect Your Clipboard**: Passes `--disable-clipboard` during transfers so pasted files/screenshots stay safe.
- **Modern Conflict Policy & Speed**: Supports `--rename` vs `--overwrite`, RTT-probed `v11.6.9+` public relay pool (including `croc.fyrastack.com:9009`), `--transfers 8`, and `--store` port-443 firewall fallback.
