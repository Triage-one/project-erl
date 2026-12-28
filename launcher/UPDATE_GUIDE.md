# RF1 Launcher & Mod Update Publishing Guide (`Triage-one/project-erl`)

> **TR / EN Kısa Özet:** Bu rehber, kullanıcıların **`Config.ini`**, **`UserData/`** veya kayıt dosyalarını bozmadan **Launcher** ve **Oyun/Mod** güncellemelerini `Triage-one/project-erl` GitHub Releases üzerinden nasıl yayınlayacağınızı adım adım anlatır.

This guide explains step-by-step how to publish **Launcher-only** updates and **Game/Mod patch** updates to **`https://github.com/Triage-one/project-erl/releases`** using **`Rf1Launcher.ReleasePublisher`** without ever overwriting players' local `Config.ini`, profiles, or logs.

---

## 1. Golden Safety Rules (Files Never Touched by Updates)

`Rf1Launcher.ReleasePublisher` (when packaging) and `Rf1Launcher` (when updating) **automatically exclude and protect** all per-PC and runtime files:

| Protected Category | Exact Files / Folders Never Overwritten or Packaged |
| :--- | :--- |
| **Per-PC Display / Config** | `Config.ini`, `Config.ini.bak`, `F1CSpray.ini`, `F1CSpray.log` |
| **Logs, Caches, Temp & Replays** | `*.bak`, `*.log`, `*.dxvk-cache`, `*.tmp`, `*.Vcr` |
| **Player & Launcher Data** | `UserData/*`, `SavedLogs/*`, `LauncherData/*`, `ReplayFridge/Replays/*` |
| **Runtime Plugin Files** | `Plugins/RFE/Log/*`, `Plugins/RFE/Config/rfeweather.ini`, `Plugins/RFE/Scripts/Weather/realtime.ini` |
| **Secrets & Git Metadata (Hard Blocked)** | `*.key`, `*.pem`, `*.priv*`, `*private*.json`, `admin-keys/`, `*.pat`, `.env*`, `.git/` |

> [!IMPORTANT]
> Never upload individual loose game files if your patch has more than 10 files (GitHub caps releases at 1,000 assets). `ReleasePublisher` automatically packs >10 mod files into **`ModPatch-<tag>.zip`** and links every entry in `mod-update-manifest.json` to that `.zip` so players download **only the changed files**.

---

## 2. How to Update ONLY the Launcher

Use this workflow when you changed `Rf1Launcher.UI` / `Rf1Launcher.Core` and no game/mod files changed.

1. **Bump & Build the Launcher (Release):**
   - Update `<Version>` in `src/Rf1Launcher.UI/Rf1Launcher.UI.csproj` (e.g., `3.1.0`).
   - Publish a clean self-contained/framework-dependent output folder (outside the repo, e.g., `_release\launcher_v3.1.0\`):
     ```powershell
     dotnet publish src/Rf1Launcher.UI/Rf1Launcher.UI.csproj -c Release -r win-x64 --self-contained false -o _release\launcher_v3.1.0
     ```
2. **Open `Rf1Launcher.ReleasePublisher`:**
   ```powershell
   dotnet run --project src/Rf1Launcher.ReleasePublisher/Rf1Launcher.ReleasePublisher.csproj -c Release
   ```
3. **Fill Metadata & Select Launcher Folder:**
   - **Target GitHub Repository:** `Triage-one/project-erl`
   - **Version / Tag:** `v3.1.0` (must be higher than the previous tag)
   - **Release Title & Notes:** e.g. `RF1 Launcher v3.1.0`
   - **Draft:** Keep **checked** (safe default!)
   - **Launcher Build Output:** Click **Folder...** and pick `_release\launcher_v3.1.0` (leave Game/Mod Patch Folder empty).
4. **Run the 3 Buttons in Order:**
   - Click **1. Generate SHA-256 & Delta Manifest** -> creates `Rf1Launcher-v3.1.0-win-x64.zip`, `.sha256`, `checksums.txt`, `release_hashes.json`, and `mod-update-manifest.json`.
   - Pick your offline Ed25519 key JSON (`AdminKeyFile`) -> click **2. Sign Manifest with Ed25519 (+ Verify)** -> creates & verifies `.sig` files (including `Rf1Launcher-v3.1.0-win-x64.zip.sig` and `mod-update-manifest.json.sig`).
   - Paste your GitHub PAT (in-memory only, or saved via **Save CredMgr**) -> click **3. Publish / Upload to GitHub Releases**.
5. **Test Draft & Publish Live** (see Section 4).

---

## 3. How to Update ONLY Game / Mod Files (Delta Patch)

Use this workflow when you updated tracks, cars, `.mas`, `.gdb`, `.hdv`, or plugins.

1. **Create a Clean Patch Folder (Changed Files Only):**
   - Create a temporary folder anywhere on your PC, e.g. `C:\Temp\ModPatch_v3.1.0\`.
   - Copy **ONLY** the changed/new mod files into it using the exact rFactor folder layout:
     ```text
     C:\Temp\ModPatch_v3.1.0\
       GameData\
         Vehicles\...\updated_car.mas
         Locations\Monza\track_fix.gdb
       rFm\
         F1_Challenge.rfm
     ```
   - **NEVER** put `Config.ini`, `UserData/`, or logs in this folder (even if accidentally present, `ReleasePublisher` auto-excludes them).
2. **Open `Rf1Launcher.ReleasePublisher`:**
   - **Target GitHub Repository:** `Triage-one/project-erl`
   - **Version / Tag:** `v3.1.0`
   - **Draft:** Keep **checked**.
   - **Game / Mod Patch Folder:** Click **Folder...** and select `C:\Temp\ModPatch_v3.1.0\`.
   - *(Optional)* If you are updating both Launcher and Mod together, also select the Launcher Build Output folder.
3. **Run the 3 Buttons in Order:**
   - **1. Generate SHA-256 & Delta Manifest**:
     - `<= 10` files: stages individual hashed assets and sets `mod-update-manifest.json` entries to each asset.
     - `> 10` files (or if *Always bundle as `ModPatch-<tag>.zip`* is checked): creates **`ModPatch-v3.1.0.zip`** (excluding `Config.ini`/runtime files) and sets every `mod-update-manifest.json` entry's `assetName` & `downloadUrl` to `ModPatch-v3.1.0.zip`.
   - **2. Sign Manifest with Ed25519 (+ Verify)**:
     - Signs the frozen UTF-8 bytes of `mod-update-manifest.json` -> `mod-update-manifest.json.sig` (and `ModPatch-v3.1.0.zip.sig` / `release_hashes.json.sig`) and verifies every signature immediately.
   - **3. Publish / Upload to GitHub Releases**:
     - Creates the **Draft** release on `Triage-one/project-erl` and uploads all staged assets with live progress.

---

## 4. Safe Draft Testing Before Going Live

1. Open `https://github.com/Triage-one/project-erl/releases` and inspect your **Draft** release:
   - Confirm `mod-update-manifest.json`, `mod-update-manifest.json.sig`, `checksums.txt`, `release_hashes.json`, and your `.zip` package(s) are all attached.
   - Confirm no asset exceeds **2 GiB** and no `Config.ini`, private keys, or `UserData/` files are present.
2. **Test in a Clean Second Folder:**
   - Copy an existing test installation (with a dummy `Config.ini` and `UserData/`) to a second folder such as `C:\Temp\LauncherUpdateTest\`.
   - Extract or download the Draft assets into a local test or pre-release check and verify:
     - Your existing `Config.ini` and `UserData/` remain **100% untouched**.
     - Only the changed mod files (or launcher binaries) are updated.
3. **Publish Live:**
   - Edit the Draft release on GitHub, ensure **Set as the latest release** is checked, and click **Publish release**.
   - Players' launchers will automatically detect the new release from `https://api.github.com/repos/Triage-one/project-erl/releases/latest`.

---

## 5. Pushing Source Code Safely via GitHub Desktop

Before committing or pushing code changes in **GitHub Desktop** (`Triage-one/project-erl`):
1. Check the **Changes** list in GitHub Desktop:
   - Only source code, docs, and project files should appear.
   - Verify **zero** private keys (`*.key`, `*.pem`, `*.priv*`, `*private*.json`, `admin-keys/`), **zero** tokens (`*.pat`, `.env*`), and **zero** staging/game artifacts (`_release/`, `*.zip`, `bin/`, `obj/`, `rFactor/`, `SavedLogs/`, `LauncherData/`) are shown (`.gitignore` excludes these automatically).
2. Commit to `main` and click **Push origin**.
