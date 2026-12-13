# iMShare Beta

Beta testing repository for **iMShare** with automated CI builds and in-app self-updates.

## Testing With a Friend
1. Download the latest `iMShare.exe` from [Releases](https://github.com/iMAboud/iMShare-Beta/releases/latest).
2. Run `iMShare.exe` — it automatically installs/updates `croc.exe` and checks `iMAboud/iMShare-Beta` for app updates.
3. When a new beta release is published, click **Update** in the title bar or **Update App** in **Settings** to auto-update and relaunch.

## Auto-Build & Release
Every push to `main` triggers `.github/workflows/release.yml` on `windows-latest` to compile `iMShare.exe`, stamp `beta-<run_number>`, and publish a new GitHub Release.
