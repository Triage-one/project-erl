# rFChallenge 99-02 — Project ERL (`v4.1.2`)

Monorepo containing the rFactor-based **rFChallenge 1999–2002** league pack and the **RF1 Launcher** source code (`Triage-one/project-erl`).

## Repository Structure

```text
project-erl/
├── launcher/        # RF1 Launcher source code (.NET 8 / WPF), tests, and release tools
└── oyun/            # Ready-to-play game folder (Rf1Launcher.exe + rFChallenge99-02_v2/rFactor + manifest)
```

- **`launcher/`**: `Rf1Launcher.sln`, `src/` (`Rf1Launcher.Core`, `Rf1Launcher.UI`, `Rf1Launcher.AdminCli`, `Rf1Launcher.ReleasePublisher`, `Rf1Launcher.CompanionApi`), `tests/`, `tools/`, and development/release guides.
- **`oyun/`**: Pre-built `Rf1Launcher.exe` for players, `rFChallenge99-02_v2/rFactor` game/mod files, bundled HUD, and Ed25519-signed `manifest.json` / `manifest.sig`.

---

## Player Installation (First Time)

### Option 1 — Zero-to-Play via Launcher (Recommended)
1. Download **`Rf1Launcher-v4.1.2-win-x64.zip`** from [GitHub Releases](https://github.com/Triage-one/project-erl/releases/latest) and extract `Rf1Launcher.exe` to a clean folder (e.g., `C:\Games\rFChallenge99-02`).
2. Run **`Rf1Launcher.exe`** (no `.NET` or `Python` installation required) and click **Install Game** in the Updates tab to automatically download, verify, and install the complete game and HUD bundle.

### Option 2 — Shallow Git Clone
```bash
git clone --depth 1 https://github.com/Triage-one/project-erl.git
```

> Note: `--depth 1` downloads only the latest revision for a faster initial clone.

1. Run `oyun/Rf1Launcher.exe` from the cloned directory (no `.NET` or `Python` installation required).
2. On startup, the launcher automatically checks `Triage-one/project-erl` GitHub Releases for updates and verifies local file integrity.
3. On first launch, open **Settings → Launch rF Config.exe** to choose your display resolution.
4. Click **Profile Settings** directly from the Main Menu (or **Settings → Driver Profile Creator**) to create a new driver profile or import an existing `.plr` profile.
5. To join a server, enter the server IP in **Quick-Connect** and click **JOIN**.

## Updating

When a new release is published, the launcher automatically detects it on startup and downloads **only changed delta files** (never re-downloading the full multi-GB base package). You can also pull source updates via git:

```bash
git pull
```

Your personal settings (`oyun/LauncherData`, `oyun/rFChallenge99-02_v2/rFactor/Config.ini`, `UserData/LOG`, `ReplayFridge/Replays`, `*.log`, `*.dxvk-cache`) are ignored via `.gitignore` and protected by the updater so updates never overwrite local configs.

---

## Development & Release Notes

- For launcher development and release publishing steps, see [launcher/UPDATE_GUIDE.md](launcher/UPDATE_GUIDE.md) and [launcher/RELEASE_GUIDE.md](launcher/RELEASE_GUIDE.md).
- For rain/spray development notes, see [RAIN_DEV_NOTES.md](RAIN_DEV_NOTES.md).
- **Security:** Ed25519 signing keys (`admin-keys/`, `*.key`, `*private*.json`) are blocked in `.gitignore`; never commit secrets to the repository.
- **GitHub File Size Limit:** Single tracked files in git must stay under **100 MB** (`oyun/Rf1Launcher.exe`, `.mas` archives, etc.).
