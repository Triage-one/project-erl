# `v4.0.2` GitHub Baseline vs. Local Workspace Diff Report

**Generated:** Phase 0 Baseline Sync & Comparison (`@worker-sync-updater`)  
**Source of Truth Repository:** `https://github.com/Triage-one/project-erl`  
**Target Baseline Release:** `rFChallenge 99-02 v4.0.2` (tag `v4.0.2`, commit `7e214859602494a73df9f8722620a2344b537b43`)  
**Local Workspace Inspected:** `C:\Games\AntiGravity\rFChallange99-02` (read-only audit; zero existing project/mod files modified)  
**Downloaded Baseline Assets Directory:** `%TEMP%\rf1_v402_baseline\` (`C:\Users\Alper\AppData\Local\Temp\rf1_v402_baseline\`, all 14 assets verified via size + SHA-256)

---

## 1. Git Release, Commit & Branch Relationship

### 1.1 Exact References

| Ref | Full SHA | Subject / Notes |
|---|---|---|
| `v4.0.2` (tag) | `7e214859602494a73df9f8722620a2344b537b43` | `chore: release rFChallenge 99-02 v4.0.2 (auto rfeweather.ini self-heal, auto HudBundle download, tiny 31KB delta)` |
| `origin/main` | `7e214859602494a73df9f8722620a2344b537b43` | Identical to `v4.0.2` (15 commits from root `d7328230d16a0ee0111d67cf5eef81ea05c4d92e`) |
| `v4.0.1` (tag) | `29d4cfd5fc8fc88ebec9afedf396c451a484ef5b` | `fix: include F1CSpray.ini in mod delta updates for v4.0.1` |
| `v4.0.0` (tag) | `3e1c5b6333ca64b72e8e166f64723dc4adade317` | `chore: restructure repo into launcher/ and oyun/ for v4.0.0` |
| Local `HEAD` (`main`) | `d8fcf541f667158b118bad51f6f1a8f6902c648b` | `Update 101-file rain/sky patch ZIP and add release/verify sky & wet-physics gates` (3 commits from root `e7adbe72eda370fc90b25c11a079dddb78770827`) |
| `v3.0.0`–`v3.0.3` (tags) | `d8fcf541f667158b118bad51f6f1a8f6902c648b` | Old pre-rewrite tags still pointing at local `HEAD` |

### 1.2 Critical Finding: Unrelated Git Histories & Repo Restructure

- `git merge-base HEAD v4.0.2` returns **empty** (no common ancestor). Local `main` (`ahead 3, behind 15` against `origin/main`) sits on an **old pre-rewrite root** (`e7adbe7` -> `b75ea75` -> `d8fcf54`), while `origin/main` was recreated from root `d732823` and restructured in `v4.0.0` (`3e1c5b6`) into a monorepo layout:
  - **GitHub `v4.0.2` layout:**
    - `launcher/` (135 tracked files: `Rf1Launcher.sln`, `src/`, `tests/`, `tools/`, `docs/`, markdown guides)
    - `oyun/` (4,108 tracked files: `BENI_OKU.txt`, `Rf1Launcher.exe`, `rFChallenge99-02_v2/{hud,rFactor,vault}`)
    - Root files: `.gitignore`, `RAIN_DEV_NOTES.md`, `README.md`
  - **Local workspace layout:**
    - Old root-level `Rf1Launcher.sln`, `src/`, `tests/`, `tools/`, `docs/` (representing an uncommitted **v3.0.2-era** working copy on top of `d8fcf54`)
    - Gitignored `rFChallenge99-02_v2/` (v3.0.2-era `rFactor`, `hud`, `vault`), plus local `_backup_*`, `_release/`, `dist/`, `admin-keys/` (kept strictly untouched), `DXVK (Vulkan Wrapper)/`, `omerlauncher.zip`, `Rf1Launcher-v3.0.3-win-x64.zip`.

### 1.3 Summary of Local Uncommitted & Untracked Files (`git status -sb`)

- **5 modified tracked files** (all `v3.0.0`–`v3.0.2`-era changes already superseded by `v4.0.2:launcher/`):
  - `Rf1Launcher.sln` (+7 lines: adds `Rf1Launcher.ReleasePublisher`)
  - `src/Rf1Launcher.Core/Companion/CompanionContracts.cs` (+144/-)
  - `src/Rf1Launcher.Core/Dedicated/DedicatedServerSupervisor.cs` (+105/-)
  - `src/Rf1Launcher.UI/Rf1Launcher.UI.csproj` (version bump to `3.0.2`)
  - `tests/Rf1Launcher.Tests/Rf1Launcher.Tests.csproj` (+4 lines)
- **Untracked source/test/doc files already present (and newer) in `v4.0.2:launcher/`:**
  - `src/Rf1Launcher.Core/{Graphics,Results,Updating}/`
  - `src/Rf1Launcher.ReleasePublisher/`
  - `src/Rf1Launcher.UI/ViewModels/{ResultsViewModel,UpdaterViewModel}.cs`
  - `src/Rf1Launcher.UI/Views/{ResultsView,UpdaterBannerControl,UpdatesView}.xaml(.cs)`
  - `tests/Rf1Launcher.Tests/{GraphicsPreset,RaceLogArchive,ReleasePublisher,SimplifiedAntiCheat,Updater}Tests.cs`
  - `FINAL_RELEASE_REPORT.md`, `RELEASE_GUIDE.md`, `RELEASE_NOTES.md`, `UPDATE_GUIDE.md`
- **Untracked local-only artifacts (not in `v4.0.2`):**
  - `GAME_BUG_HUNT_REPORT.md` (explicitly gitignored in `v4.0.2`'s `.gitignore` as `launcher/GAME_BUG_HUNT_REPORT.md`)
  - `DXVK (Vulkan Wrapper)/`, `dist/release_3.0.0/`, `omerlauncher.zip` (412 MB), `Rf1Launcher-v3.0.3-win-x64.zip` (82.5 MB)
  - Ignored directories: `admin-keys/`, `_backup_*` (13 dirs), `_disabled_plugins/`, `_removed_tracks/`, `_release/`, `.tools/`, `rFChallenge99-02_v2/`

---

## 2. Complete Inventory of GitHub `v4.0.2` Release Assets

**Release URL:** `https://github.com/Triage-one/project-erl/releases/tag/v4.0.2`  
**Published:** `2026-12-28T15:24:52Z` (`draft=false`, `prerelease=false`)  
**Release Body:**
> `rFChallenge 99-02 v4.0.2 — Gercek kucuk delta yama (31 KB), rfeweather.ini (UDP 1975 spray + RFE fizigi) otomatik onarimi ve eksik HudBundle (13 MB) otomatik indirme.`

All **14 assets** were downloaded to `%TEMP%\rf1_v402_baseline\` and verified (`SizeOK=True`, `HashOK=True` against GitHub API SHA-256 digests, `checksums.txt`, `release_hashes.json`, and individual `.sha256` files):

| # | Filename | Size (bytes) | SHA-256 (verified) | Archive Root Layout & Double-Nesting Check |
|---|---|---|---|---|
| 1 | `Rf1Launcher-v4.0.2-win-x64.zip` | 82,492,806 | `c45d9125384a89833eedcf17e19df0fe175d520ed9b4352eb0e569c39c960a60` | 1 entry directly at archive root: `Rf1Launcher.exe` (88,134,101 B, byte-identical to `v4.0.2:oyun/Rf1Launcher.exe`). **No double-nested folder.** |
| 2 | `Rf1Launcher-v4.0.2-win-x64.zip.sha256` | 97 | `cfaae2b8be262509fc4fa4c1e20cccfe2b3ec1f0f12b93f6723d0569b7855c60` | GNU sha256sum format (`<hex>  <filename>`) |
| 3 | `Rf1Launcher-v4.0.2-win-x64.zip.sig` | 88 | `e818b6019be3e3122fbae5411306d142232c98392e881500ea13961046e3a796` | Base64 Ed25519 signature (88 chars) |
| 4 | `ModPatch-v4.0.2.zip` | 31,673 | `0319217e601c7a76bdeb8a660085ff119d02b4c0a6337dd8ad57ef8217cce8a0` | 3 entries directly at archive root (relative to `rFactor/`): `F1CSpray.ini` (1,321 B), `manifest.json` (164,021 B), `manifest.sig` (88 B). **No double-nested folder.** |
| 5 | `ModPatch-v4.0.2.zip.sha256` | 86 | `d3e493c6392c694d2287f67df6c18c7d0b7498a086ec34434cd1c59fb8abf1c6` | GNU sha256sum format |
| 6 | `ModPatch-v4.0.2.zip.sig` | 88 | `d2f76b9802e2b1da160510eef849789989c598f80daeeda3a5eec826a8f3f45b` | Base64 Ed25519 signature (88 chars) |
| 7 | `HudBundle-v4.0.2.zip` | 13,768,540 | `17dc0fa6cf73274c288fe742457b71fb9dbce156f8086405747f199667da8468` | 1,578 entries under single top-level folder `hud/` (`hud/Baslat.cmd`, `hud/_python/...`, `hud/plugins/...`, etc.). **No double-nesting:** `UpdaterViewModel.DownloadAndInstallHudBundleAsync` explicitly strips leading `hud/` before extracting into `<parentDir>/hud`. |
| 8 | `HudBundle-v4.0.2.zip.sha256` | 87 | `efc911302df265f87f3cac8ed9c316f6a6990306e4ebba38ff6810f155c514c4` | GNU sha256sum format |
| 9 | `mod-update-manifest.json` | 1,101,235 | `1e1b5074d8a2846bf9d1a9e7ac4eb7b7ec9d0faeb3008432361ecc0640b40497` | 2,548 mod file entries (`schemaVersion: 1`) |
| 10 | `mod-update-manifest.json.sha256` | 91 | `0f5b414c6c817bab4d3579ce987a66a00cc9ac28866e1b50a672f0d90e9b9c79` | GNU sha256sum format |
| 11 | `mod-update-manifest.json.sig` | 88 | `d796106a94e9d05312fd21bdd6189d248c4d14c0991e5ff57b60bd554ef845b0` | Base64 Ed25519 signature (88 chars) |
| 12 | `release_hashes.json` | 1,319 | `9e868584a452c19d333a040077fe5f8cf1d96c571abe4fa8fc4c07923962f76` | Release asset hash index (`schemaVersion: 1`) |
| 13 | `release_hashes.json.sig` | 88 | `6db14d3e8b14eca57f308a8af576a931cb32145a31719249b00006a1d51c387e` | Base64 Ed25519 signature (88 chars) |
| 14 | `checksums.txt` | 361 | `78d6f252b2af145791731886c7230ff92e552db14d149591481203fb0dcc0892` | Combined SHA-256 list for the 4 primary assets |

> **Note on Full Game Pack / Cross-Release Delta Referencing:**  
> `v4.0.2` intentionally ships a **31 KB delta patch** (`ModPatch-v4.0.2.zip`) rather than a multi-GB full pack. In `v4.0.2`'s `mod-update-manifest.json`, **2,545 of 2,548 entries** reference `ModPatch-v4.0.1.zip` (`https://github.com/Triage-one/project-erl/releases/download/v4.0.1/ModPatch-v4.0.1.zip`, 1,170,712,672 B in release `v4.0.1`), and only the **3 changed files** (`F1CSpray.ini`, `manifest.json`, `manifest.sig`) point to `ModPatch-v4.0.2.zip`. The full friends pack ZIP (`rFChallenge99-02_Friends_v4.0.1.zip`, 1,272,709,504 B) lives on `v4.0.1`, while the full unpacked game tree is committed directly inside `v4.0.2:oyun/rFChallenge99-02_v2/`.

---

## 3. Manifest Schemas, Formats & Version Strings in `v4.0.2`

### 3.1 `mod-update-manifest.json` (Updater Delta Manifest)
- **Top-level fields:**
  - `"schemaVersion": 1`
  - `"modId": "F1_Challenge_1999_2002_v4"`
  - `"version": "4.0.2"`
  - `"publishedAtUtc": "2026-12-28T15:23:08.6161156+00:00"`
  - `"files": [...]` (**2,548** entries)
- **Entry schema:**
  ```json
  {
    "relativePath": "F1CSpray.ini",
    "sha256": "951db36d0c75b0e112e1f976333d35baec360fc5a6fc38956e8c494f494c20f5",
    "size": 1321,
    "assetName": "ModPatch-v4.0.2.zip",
    "downloadUrl": "https://github.com/Triage-one/project-erl/releases/download/v4.0.2/ModPatch-v4.0.2.zip",
    "optional": false,
    "deleted": false,
    "remove": false
  }
  ```
- **Path format:** Forward-slash (`/`), relative to `rFactor/` root, no leading slash.
- **Hash format:** 64-character lowercase hexadecimal SHA-256.
- **Signature:** Detached Base64 Ed25519 signature in `mod-update-manifest.json.sig` (88 bytes).

### 3.2 `rFactor/manifest.json` (Integrity / Anti-Cheat Gate Manifest)
- **Top-level fields:**
  - `"schemaVersion": 1`
  - `"modId": "F1_Challenge_1999_2002_v4-4.0.2"`
  - `"generatedUtc": "2026-12-28T15:21:50.0800169+00:00"`
  - `"signerKeyId": "09992f20149e94ca"` (same signing key ID as local v3 manifest)
  - `"policy"`: `requireX86: true`, `allowLargeAddressAware: false`, `rootDllAllowlist` (8 DLLs including `d3d9.dll`, `dxvk_d3d9.dll`), `ignoredPluginLogPrefixes: ["Plugins/RFE/Log/"]`, `ignoredPluginRuntimeFiles: ["Plugins/RFE/Config/rfeweather.ini", "Plugins/RFE/Scripts/Weather/realtime.ini"]`
  - `"entries"`: **597** entries (`relativePath`, `sha256` lowercase hex, `sizeBytes`, ...).

### 3.3 `release_hashes.json` (Release Asset Integrity Index)
- `"schemaVersion": 1`, `"repository": "Triage-one/project-erl"`, `"tagName": "v4.0.2"`, `"manifestAssetName": "mod-update-manifest.json"`, `"manifestSha256": "..."`, `"assets"`: 4 entries (`Rf1Launcher-v4.0.2-win-x64.zip`, `ModPatch-v4.0.2.zip`, `HudBundle-v4.0.2.zip`, `mod-update-manifest.json`) with `assetName`, `relativePath`, `sha256` (lowercase hex), `sizeBytes`, `kind` (`"archive"` / `"manifest"`).

### 3.4 Version Strings Across `v4.0.2` Codebase
- `launcher/src/Rf1Launcher.UI/Rf1Launcher.UI.csproj`: `<Version>4.0.2</Version>` (local: `3.0.2`)
- `launcher/src/Rf1Launcher.ReleasePublisher/Rf1Launcher.ReleasePublisher.csproj`: `<Version>4.0.2</Version>` (local: `3.0.0`)
- `ReleasePublisherService.DefaultModId` & `AdminViewModel._modId` & `ModDeltaUpdateService` dry-run: `"F1_Challenge_1999_2002_v4"` (local: `"F1_Challenge_1999_2002_v3"`)
- `ReleasePublishInput.TagName`, `UpdaterConfig.LocalModVersion`, `MainViewModel` fallback, `LocalizationService` titles (`Window_Title`, `Home_HeroSubtitle`), `README.md`, `oyun/BENI_OKU.txt`: `v4.0.2` (local: `v3.0.0` / `v3.0.2`)

---

## 4. Component-Level & File-by-File Diff (`v4.0.2` vs. Local Workspace)

### 4.1 Launcher Code (`v4.0.2:launcher/` vs. Local Root)

Comparing all **135** files in `v4.0.2:launcher/` against local `src/`, `tests/`, `tools/`, `docs/`, and root docs (ignoring CRLF/LF line-ending-only diffs):
- **0 files exist only in local** `src/`, `tests/`, `tools/`, `docs/`. Every local code/test file is strictly **older** (v3.0.2-era) than `v4.0.2`.
- **4 brand-new files exist only in `v4.0.2:launcher/`:**
  1. `src/Rf1Launcher.Core/Graphics/DisplayGraphicsSettingsService.cs`
  2. `src/Rf1Launcher.Core/Profiles/ControllerBindingsService.cs`
  3. `src/Rf1Launcher.UI/Services/ControllerInputService.cs`
  4. `src/Rf1Launcher.UI/Services/LanServerDiscoveryService.cs`
- **20 files** exact byte-identical; **83 files** EOL-only difference (LF vs CRLF); **28 files** with real content differences (all representing `v3.0.3` -> `v4.0.2` advancements in `v4.0.2`):

| Component / File | Key Differences (`v4.0.2` has, local v3.0.2 lacks) |
|---|---|
| `Rf1Launcher.Core/Dedicated/RfactorConfigManager.cs` | Adds `EnsureRfeWeatherConfig(string gameDir)` + embedded `DefaultRfeWeatherIniContent` to auto-create/self-heal `Plugins/RFE/Config/rfeweather.ini` with `BroadcastAddress = 127.0.0.1` and `BroadcastPort = 1975` (+82 lines). |
| `Rf1Launcher.Core/Dedicated/DedicatedServerSupervisor.cs` | Checks active local UDP listeners (`IPGlobalProperties.GetActiveUdpListeners()`) on `GamePort`/`QueryPort` before falling back to TCP probe. |
| `Rf1Launcher.Core/Monitoring/Win32ModuleEnumerator.cs` | Hardened WOW64 `Module32FirstW` retry loop (`MaxSnapshotAttempts=12`, `RetryDelayMs=80`, handles `ErrorNoMoreFiles=18` when PEB->Ldr not yet populated). |
| `Rf1Launcher.Core/Profiles/DriverProfilePreset.cs` | Renames `AlperenKisiDefaults` UI display label to `"Varsayılan (Default)"` / `"Default"` while preserving enum value and parameters. |
| `Rf1Launcher.Core/Updating/ModDeltaUpdateService.cs` | Zero-diff mod check treated strictly as `UpToDate` regardless of local tag string (`8727c1b`); dry-run `ModId` bumped to `F1_Challenge_1999_2002_v4`. |
| `Rf1Launcher.Core/Updating/UpdateManifestModels.cs` | Removes `F1CSpray.ini` from `UpdatePathGuard` protected files (`29d4cfd`), so delta updates deliver `F1CSpray.ini`. `Plugins/RFE/Config/rfeweather.ini` and `realtime.ini` remain protected. |
| `Rf1Launcher.AdminCli/Program.cs` | EOL-only diff (content identical to local). |
| `Rf1Launcher.ReleasePublisher/*` (`MainWindow.xaml`, `.csproj`, `ReleasePublisherService.cs`) | Bumped to `v4.0.2` / `F1_Challenge_1999_2002_v4`; removes `F1CSpray.ini` from publisher exclusion list (`29d4cfd`). |
| `tests/Rf1Launcher.Tests/ReleasePublisherTests.cs` | Updated exclusion assertion from `F1CSpray` to `F1CSpray.log` (`29d4cfd`). |
| `Rf1Launcher.UI/Services/LauncherSettings.cs` | `UseFullProc` default changed from `true` (local) to `false` (`v4.0.2`). |
| `Rf1Launcher.UI/Services/LauncherContext.cs` | Adds `SettingsCategoryRequested` event (direct profile nav in `v4.0.1`) + controller/LAN service wiring (+78 lines). |
| `Rf1Launcher.UI/ViewModels/MainViewModel.cs` | Calls `RfactorConfigManager.EnsureRfeWeatherConfig(Context.Settings.GameDir)` in `InitializeAsync()`, wires `SettingsCategoryRequested`, `v4.0.2` fallback. |
| `Rf1Launcher.UI/ViewModels/UpdaterViewModel.cs` | Major v4.0.2 upgrade (+304 lines vs local): `v4.0.2` defaults, calls `EnsureRfeWeatherConfig`, auto-detects missing `hud\_python\pythonw.exe` and downloads/extracts `HudBundle-v4.0.2.zip` (stripping `hud/` prefix). |
| `Rf1Launcher.UI/ViewModels/{Admin,DedicatedServer,Home,Multiplayer,Settings}ViewModel.cs` & `Views/*.xaml` & `LocalizationService.cs` | Full `v3.0.3` UI overhaul, LAN server scan, in-launcher Display/Graphics & Controller binding UI (`SettingsView.xaml` +1,569 lines, `SettingsViewModel.cs` +1,116 lines), `v4.0.2` localized titles/strings. |

### 4.2 Game / Mod Files (`v4.0.2:oyun/rFChallenge99-02_v2/` vs. Local `rFChallenge99-02_v2/`)

#### A. Mod Manifest SHA-256 Comparison (All 2,548 tracked mod files in `mod-update-manifest.json`)
- **Identical (byte-for-byte SHA-256 match):** **2,543 / 2,548**
- **Missing locally:** **0**
- **Different:** **ONLY 5 files** (all 5 are local being stuck on v3.0.2 while `v4.0.2` has v3.0.3–v4.0.2 updates):

| Relative Path (`rFactor/...`) | Local Size / SHA-256 (prefix) | `v4.0.2` Size / SHA-256 (prefix) | Meaning |
|---|---|---|---|
| `d3d9.dll` | 209,920 B / `3ee9ba012457` | 210,432 B / `03833f5808ff` | `v3.0.3` replay spray fix (`a0c6aa7`) |
| `manifest.json` | 164,253 B / `76d51d49539d` (`v3`, 598 entries, includes `rFm/ANY_DEV_ONLY.rfm`, older `F1_Challenge.rfm` hash) | 164,021 B / `d35650b19e05` (`v4-4.0.2`, 597 entries) | Signed integrity manifest updated for `v4.0.2` |
| `manifest.sig` | 88 B / `b28184b02107` | 88 B / `256d891ca03f` | Ed25519 signature for `v4.0.2` `manifest.json` |
| `ModData/F1_Challenge/Vehicles/RAINGLOW00.TGA` | 65,554 B / `7cb27215cff7` | 65,554 B / `938c61e61a48` | Swapped with `RAINGLOW01.TGA` in `v3.0.3` |
| `ModData/F1_Challenge/Vehicles/RAINGLOW01.TGA` | 65,554 B / `938c61e61a48` | 65,554 B / `7cb27215cff7` | Swapped with `RAINGLOW00.TGA` in `v3.0.3` |

#### B. Specific Mod Configs & Assets Requested
- **RFE Configs (`Plugins/RFE/Config/rfeweather.ini` & `F1CSpray.ini`):**
  - `F1CSpray.ini`: **Byte-for-byte identical** between `v4.0.2` (`ModPatch-v4.0.2.zip` + repo) and local (`1,321 B`, SHA-256 `951db36d0c75...`, `RfeUdpPort=1975`, `WetnessOverride=-1.0`, `BlendMode=1`, `RainLightPreserve=0.95`).
  - `Plugins/RFE/Config/rfeweather.ini`: Both local and `v4.0.2` have `EnablePlugin = true`, `BroadcastAddress = 127.0.0.1`, `BroadcastPort = 1975`. Only content diff: `v4.0.2` repo has `quick weather=3` and `gprix weather=3` (plus UTF-8 BOM), whereas local has `quick weather=0` and `gprix weather=0`. Note: `rfeweather.ini` is intentionally excluded from `mod-update-manifest.json` (`UpdatePathGuard`) and self-healed by `RfactorConfigManager.EnsureRfeWeatherConfig`.
- **`Terrain.tdf` & All Track `.tdf` / Kerb Files:**
  - All **43** `.tdf` files (`GameData/Locations/terrain.tdf` + 42 track `.tdf` files) have **0 SHA-256 differences** between `v4.0.2` and local.
  - Current `v4.0.2` `terrain.tdf` kerb/rumble baseline values: `RumbleDryGrip=0.95`, `RumbleWetGrip=0.52`, `RumbleBumpAmp=0.015`, `RumbleBumpLen=8.0`, with `[FEEDBACK]` sections `Dry=RumbleDryGrip Wet=RoadWetGrip ... Sink=-0.014` and `// Rumblestrips` `Dry=RoadDryGrip Wet=RumbleWetGrip BumpAmp=RumbleBumpAmp BumpWavelen=RumbleBumpLen ... Sound=rumble`.
- **`Multiplayer.ini`:**
  - Not tracked as a static file in `v4.0.2:oyun/` (personal `UserData/*` is gitignored). Local has personal `rFChallenge99-02_v2\rFactor\UserData\Alperen KISI\Multiplayer.ini`.
  - Authoritative sanitized `Multiplayer.ini` template lives in `launcher/src/Rf1Launcher.Core/Profiles/DriverProfileTemplates.cs` (`BaseMultiplayerIniTemplate`, line 816+) and is identical in content between `v4.0.2` and local (`Net Connection Type="5"`, `Upstream/Downstream Rated KBPS="5000"`, `Query Port Start="34297"`, `Port Start="34397"`, `Net Join Timeout="150.00000"`, etc.).
- **HUD Bundle (`HudBundle-v4.0.2.zip` vs. local `rFChallenge99-02_v2/hud/`):**
  - All **1,578** files match size (`sameSize=1578, diffSize=0, missing=0`). Local has extra runtime `__pycache__/*.pyc` and `hud/runtime/` / `hud/profiles/hud_layout.json` files.
- **Vault (`vault/vault-metadata.json` & baseline binaries):**
  - `rFactor.exe` (`90ddaef10084...`, 4,838,112 B) and `rFactor Dedicated.exe` (`57832a1cbc7a...`, 4,116,480 B) are identical. Only `createdUtc` and `sourceGameDir` metadata strings differ.
- **Local-only non-runtime junk in local `rFChallenge99-02_v2/rFactor/` (absent in `v4.0.2`):**
  - `rFm/ANY_DEV_ONLY.{rfm,tga,_logo.tga}`, `UIData/ANY_DEV_ONLYCREDITS.txt`
  - `ModData/F1_Challenge/Music/y2mate.com - Thomas Baertschi  Menu1.mp3` (5.36 MB)
  - 8x Windows `Thumbs.db` under `GameData/Locations/`
  - Expected runtime/personal files: `Config.ini`, `UserData/Alperen KISI/`, `UserData/LOG/`, `Plugins/RFE/Log/` (114 logs), `ReplayFridge/Replays/` (51 replays), `F1CSpray.log`, `rFactor.dxvk-cache`.

---

## 5. Recommended Alignment Plan Before Phase 1 Starts

Because local `main` (`d8fcf54`) and `origin/main` (`v4.0.2`, `7e21485`) have **unrelated histories** AND **different top-level directory structures** (old root vs. `launcher/` + `oyun/`), a normal `git merge` or `git rebase` will fail with massive tree conflicts. Every uncommitted local code edit in `src/`/`tests/` is strictly **older** (`v3.0.0`–`v3.0.2`) than `v4.0.2` — nothing unique is lost by switching onto `v4.0.2`.

### Safe Step-by-Step Alignment Procedure (Zero Data Loss, Keys Protected)

1. **Preserve local state safely before touching HEAD:**
   - Create a local backup branch pointing at old `HEAD`:  
     `git branch backup/pre-v402-local-main HEAD`
   - Save a patch of the 5 modified tracked files + list of untracked files into `_backup_pre_v402_sync/` (or outside repo):  
     `git diff > _backup_pre_v402_sync/local_v302_tracked.patch`
   - Move/archive untracked root-level v3.0.2 leftovers (`src/`, `tests/`, `tools/`, `docs/`, `Rf1Launcher.sln`, `dist/`, `omerlauncher.zip`, `Rf1Launcher-v3.0.3-win-x64.zip`, `FINAL_RELEASE_REPORT.md`, `RELEASE_GUIDE.md`, `RELEASE_NOTES.md`, `UPDATE_GUIDE.md`, `GAME_BUG_HUNT_REPORT.md`, `DXVK (Vulkan Wrapper)/`) out of the way (e.g., into `_backup_pre_v402_sync/` or a sibling backup folder) **WITHOUT touching `admin-keys/`** (note `admin-keys/` is gitignored in both local and `v4.0.2`).
2. **Preserve personal rFactor user data & local backups if needed:**
   - `rFChallenge99-02_v2/` is at the workspace root, whereas `v4.0.2` checks out the game tree under `oyun/rFChallenge99-02_v2/`. So checking out `v4.0.2` will **NOT** clobber root `rFChallenge99-02_v2/` or `admin-keys/` or `_backup_*`!
   - If you want personal driver profiles/replays inside the new `oyun/rFChallenge99-02_v2/rFactor/UserData/Alperen KISI` (gitignored by `v4.0.2`), copy only `UserData/Alperen KISI` and `Config.ini` after checkout.
3. **Create a clean Phase 1 working branch directly from `v4.0.2` (`7e21485`):**
   - `git checkout -b work/v4.0.3-phase1 v4.0.2` (or reset local `main` to `origin/main` only if Coordinator approves resetting `main`; creating a new branch from `v4.0.2` is non-destructive and safest).
4. **Verify clean `v4.0.2` baseline immediately after checkout:**
   - Confirm `git rev-parse HEAD` == `7e214859602494a73df9f8722620a2344b537b43`.
   - Confirm `launcher/Rf1Launcher.sln` builds and passes `dotnet test launcher/Rf1Launcher.sln`.
   - Confirm `oyun/rFChallenge99-02_v2/rFactor/` matches all 2,548 SHA-256 hashes in `%TEMP%\rf1_v402_baseline\mod-update-manifest.json` (100% match out of the box because `oyun/` is tracked in `v4.0.2`), and `oyun/Rf1Launcher.exe` matches `Rf1Launcher-v4.0.2-win-x64.zip` (`88,134,101 B`).
   - Optionally sync or retire the legacy root `rFChallenge99-02_v2/` folder so all Phase 1–N workers target the single canonical `oyun/rFChallenge99-02_v2/` and `launcher/` trees.
