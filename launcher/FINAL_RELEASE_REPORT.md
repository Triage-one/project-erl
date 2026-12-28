# Final Release Gate Report — rFChallenge 99-02 (`v3.0.0`)

**Target Release:** `v3.0.0` (`AssemblyVersion` / `FileVersion`: `3.0.0.0`, `ProductVersion`: `3.0.0`)  
**Repository:** `https://github.com/Triage-one/project-erl` (`Triage-one/project-erl`)  
**Gate Auditor:** `@verifier` (Read-Only Final Release Gate)  
**Date:** 2026-12-26  

---

## Final Verdict

> ### **GO FOR OFFLINE SIGNING & RELEASE**
>
> **All 10 Release Gate checks PASS (`0` code/mod/validator blockers remaining):**
> - `dotnet build Rf1Launcher.sln -c Release` -> **exit `0`** (`0` warnings, `0` errors across all 6 projects); `dotnet test` -> **`187/187` passed**; `Rf1Launcher.UI.exe --smoke-test` -> **exit `0`**.
> - `python tools/verify_mod.py --skip-backups` -> **exit `0`** (**`RESULT: PASS (0 errors)`**): `F1_Challenge.rfm` updated to `Mod Name = F1 Challenge v3.0`, `Plugins\RFE\Config\rfeweather.ini` set to Sunny (`0`) across all 5 modes, and `tools/verify_mod.py` updated to accept `//F1CSPRAY_OFF Reaction=spray`.
> - `rFChallenge99-02_v2\admin-keys\league.private.json` confirmed moved offline (`Test-Path = False`).
> - `dist/release_3.0.0/` rebuilt cleanly with `tools/build_friends_release.ps1 -Version 3.0.0` (`exit 0`), including `8,993` B `F1_Challenge.rfm` (`Mod Name = F1 Challenge v3.0` + `6x FormationAndStart = 0`) and Sunny `rfeweather.ini`, and verified with throwaway Ed25519 `sign-manifest` + `verify-sig` (`SignatureValid: True`, temp key deleted).
>
> **Only user-owned offline/external release actions remain:** run `build_friends_release.ps1 -Version 3.0.0 -SigningKeyPath "<offline key>"` to stamp the final real Ed25519 signatures (including the bundled league `rFactor\manifest.json`/`manifest.sig`), commit/push source via GitHub Desktop, upload the Draft release on `Triage-one/project-erl`, run the clean-folder smoke test, and promote to Latest.

---

## 1. Release Gate Pass/Fail Matrix

| Gate Area | Status | Verified Evidence |
| :--- | :---: | :--- |
| **Conflict, Ownership & Version Hygiene** | **PASS** | Clean `git diff` across owned areas; `0` unauthorized physics/geometry edits; `0` literal `{owner}/{repo}` config placeholders; `0` stale `2.1.0.2`/`2.1.0.3` strings outside tests; all Release assemblies (`UI`, `Core`, `AdminCli`, `ReleasePublisher`, `CompanionApi`) stamp `FileVersion=3.0.0.0` / `ProductVersion=3.0.0`. |
| **Clean Full Solution Build & Tests** | **PASS** | `dotnet build Rf1Launcher.sln -c Release` -> **exit code `0`** (`0 Warning(s)`, `0 Error(s)` across all 6 projects). `dotnet test Rf1Launcher.sln -c Release --no-restore` -> **exit code `0`** (`Passed: 187, Failed: 0, Skipped: 0`). `Rf1Launcher.UI.exe --smoke-test` (Release) -> **exit code `0`**. |
| **Launcher — Update Test UI Removed** | **PASS** | `Upd_DryRunToggle`, `Upd_DryRunActive`, `DryRunMode` UI bindings/commands removed from `UpdatesView.xaml`, `UpdaterBannerControl.xaml`, and `UpdaterViewModel.cs`. UI grep confirms `0` update-test/trial/deneme/sandbox/mock controls (`GitHubReleaseClient(isDryRun: false)` hardcoded in Release UI). |
| **Launcher — Graphics DX8+ / RFE / Profile** | **PASS** | `InPlaceGraphicsPresetService` hard-blocks `ShaderLevel` `0` (Auto) and `1` (DX7) across Low/Med/High/Ultra (`MinShaderLevel = 2`: Low=`2`/DX8, Med/High/Ultra=`3`/DX9), clears ReadOnly, deduplicates `ShaderLevel=`, writes ASCII/CRLF (no BOM), performs post-write read-back assertion, creates one-time `.bak`, enforces RFE minimums + `Auto Detail Framerate="0"` + `Headlights On Cars="1"` + `Extra Stats="1"`, edits active `.PLR` in-place without overwriting audio/FFB/steering/seat settings. |
| **Launcher — SimResults XML & Anti-Cheat** | **PASS** | `RaceLogParser` & `ResultsViewModel` handle empty/truncated/malformed XML gracefully (`RaceLogArchiveTests` pass) and auto-create `UserData\LOG\Results` for fresh installs. `DedicatedServerSupervisor` clears `Join Password` when blank (no forced password). `BuiltInCompanionService` (`ActiveDriverTracker`) is non-blocking (`Continue=true`, manual admin controls only) with instant driver disconnect cleanup via `POST /api/v1/leave`. |
| **Launcher — GitHub Auto-Updater** | **PASS** | Points to `Triage-one/project-erl` (`https://api.github.com/repos/Triage-one/project-erl/releases/latest`, `User-Agent: Rf1Launcher/3.0`). ETag (`If-None-Match` / 304) caching, offline & HTTP 403/429 graceful fallback, `2.1.0.2 -> 3.0.0` & `v3.0.0 == 3.0.0 == 3.0.0.0` semver comparison, and `ModDeltaManifest` v1 schema parity (forward slashes, `0` backslashes) all verified. |
| **Standing Start (ALL 42 Tracks + Launcher)** | **PASS** | `rFm\F1_Challenge.rfm` sets `FormationAndStart = 0` in all 5 `Season` blocks + `DefaultScoring` (6 blocks). All `42` track `.gdb` files verified to have `0` rolling/formation/pace-car start overrides. All `42` `.aiw` files have `24–102` valid standing `[GRID]` slots, `12–40` `[PITS]` spots, and pitlane waypoints (`16` tracks have `0` `[TELEPORT]` rolling slots, proving standing start is mandatory). Launcher/Dedicated Server defaults enforce `MULTI Formation Lap="0"`, `QUICK Formation Lap="0"`, `MULTI Reconnaissance="0"`, `Force Formation="10"`. |
| **Game Files (`verify_mod.py` & `GAME_BUG_HUNT_REPORT.md`)** | **PASS** | `python tools/verify_mod.py --skip-backups` -> **exit code `0`** (**`RESULT: PASS (0 errors)`**). Physics parity (`AutoDownshiftGripThresh=0.82` in all 4 F1 HDVs, unified Bridgestone/Michelin `.tbc`s, `LifetimeVar=0`, `88` F1 + `22` Academy `.veh`, `.gen`/`.gmt`/`.sfx`/`.scn`/`.aiw`), `Mod Name = F1 Challenge v3.0`, Sunny `rfeweather.ini` (`quick/multi/pract/gprix/champ = 0`), and `//F1CSPRAY_OFF` validator rule all pass with `0` errors. |
| **Packaging & Ed25519 Pipeline** | **PASS (Dry-Run) / READY FOR OFFLINE SIGN** | `dist/release_3.0.0/` rebuilt cleanly (`exit 0`, `0` double-nested dirs, `0` stray/dev/key/`.bak`/`.tmp`/`.pdb`/`.plr` entries, includes `8,993` B `F1_Challenge.rfm` and Sunny `rfeweather.ini`, all assets well under 2 GiB GitHub limit). Throwaway Ed25519 `keygen` -> `sign-manifest` -> `verify-sig` passed (`SignatureValid: True`, `exit 0`, temp key deleted). Ready for user's offline `-SigningKeyPath` pass. |
| **Git Hygiene & Docs** | **PASS** | `249` tracked files scanned: `0` private keys/PATs/secrets, `0` hardcoded personal paths, `0` files `> 100 MB` (largest `13.13 MB`). `admin-keys\league.private.json` moved offline. `.gitignore` verified via `git check-ignore`. `RELEASE_NOTES.md` and `RELEASE_GUIDE.md` aligned to exact `dist/release_3.0.0/` asset names and SHA-256s. `0` git commits/pushes executed. |

---

## 2. Exact Launcher Bugs Fixed (`@worker-qa-launcher`)

1. **Update Test / Trial UI Removed:**
   - Removed `Upd_DryRunToggle` checkbox and `Upd_DryRunActive` badge from `src/Rf1Launcher.UI/Views/UpdatesView.xaml` and `src/Rf1Launcher.UI/Views/UpdaterBannerControl.xaml`.
   - Removed `DryRunMode`, `OnDryRunModeChanged`, `ToggleDryRunModeCommand`, and dry-run UI localization/branches from `src/Rf1Launcher.UI/ViewModels/UpdaterViewModel.cs` (`GitHubReleaseClient(isDryRun: false)` only in Release UI).
2. **Standing Start Config Write Bugs Fixed:**
   - `src/Rf1Launcher.Core/Dedicated/RfactorConfigManager.cs`: Fixed bug where `multiFormationLap` wrote `"MULTI Reconnaissance"` instead of `"MULTI Formation Lap"`; added `quickFormationLap`, `multiReconnaissance`, and `forceFormation`.
   - `src/Rf1Launcher.Core/Dedicated/DedicatedServerSupervisor.cs`, `src/Rf1Launcher.UI/ViewModels/DedicatedServerViewModel.cs`, and `src/Rf1Launcher.Core/Profiles/DriverProfileTemplates.cs`: Enforced direct standing-start defaults (`MULTI Formation Lap="0"`, `QUICK Formation Lap="0"`, `MULTI Reconnaissance="0"`, `Force Formation="10"`) and fixed rolling-start enum mapping (`1` -> `2`).
3. **Graphics / RFE Compliance & Audio Preservation Fixed:**
   - `src/Rf1Launcher.Core/Graphics/InPlaceGraphicsPresetService.cs`: Fixed Low preset `Auto Detail Framerate="60"` -> `"0"` and `Headlights On Cars="0"` -> `"1"`, enforced both in `ValidatePreset`, and stopped `ApplyPreset` from overwriting `[ Sound Options ]`.
   - `src/Rf1Launcher.Core/Profiles/DriverProfilePreset.cs`: Enforced RFE minimums across all profile presets (`ObjDetail >= 1`, `TexDetail >= 1`, `Special FX >= 2`, `Cloud Blend="1"`, `Raindrop Flow >= 1`, `Rainspray Flow >= 1`, `Auto Detail Framerate="0"`, `Headlights On Cars="1"`).
4. **Fresh-Install Race Log Watcher Fixed:**
   - `src/Rf1Launcher.UI/ViewModels/ResultsViewModel.cs`: Auto-ensures `UserData\LOG\Results` exists and refreshes `FileSystemWatcher` on `SettingsChanged`.
5. **Anti-Cheat Disconnect Cleanup Added:**
   - `CompanionContracts.cs`, `CompanionClient.cs`, `BuiltInCompanionService.cs`, `GameProcessLauncher.cs`: Added non-blocking `POST /api/v1/leave` on `rFactor.exe` exit so disconnected drivers clear immediately from `JoinedDrivers`.
6. **Updater 4-Segment Semver & HTTP 403 Rate-Limit Handling Fixed:**
   - `src/Rf1Launcher.Core/Updating/UpdateModels.cs`: Added 4th `Revision` segment so `2.1.0.2 < 2.1.0.3 < 3.0.0` and `v3.0.0 == 3.0.0 == 3.0.0.0`.
   - `src/Rf1Launcher.Core/Updating/GitHubReleaseClient.cs`: Treats HTTP 403 without `X-RateLimit-Remaining` / `Retry-After` as `RateLimited`.
7. **Global Unhandled Exception Handling Added:**
   - `src/Rf1Launcher.UI/App.xaml.cs`: Added `DispatcherUnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, and `TaskScheduler.UnobservedTaskException` handlers writing crash logs to `LauncherData\CrashLogs\crash_*.log` with a friendly error dialog.

---

## 3. Standing-Start Edits Applied (`@worker-game-bughunt`)

Pre-edit backups saved in `%TEMP%\rf1_standing_start_backups\` preserving relative paths (`0` `.bak` files left inside mod folder):

| File (relative to `rFChallenge99-02_v2\rFactor`) | Key / Scope | Before | After |
| :--- | :--- | :--- | :--- |
| `rFm\F1_Challenge.rfm` | `FormationAndStart` in all 5 `Season` blocks + `DefaultScoring` (6 blocks) | *(absent)* | `FormationAndStart = 0` |
| `UserData\Alperen KISI\Alperen KISI.plr` | `QUICK Formation Lap` / `MULTI Formation Lap` | `"0"` / `"0"` | `"0"` / `"0"` *(verified)* |
| `UserData\Alperen KISI\Alperen KISI.plr` | `Force Formation` | `"1"` | `"10"` (`2` standing off + `8` rolling off) |
| `GameData\Locations\**\*.gdb` (42 tracks) | Rolling/formation/pace-car start overrides | `0` overrides | Unchanged (all 42 inherit `FormationAndStart = 0`) |

**`.aiw` Grid Warning Noted:** `16` of the `42` curated track layouts (`2001_Imola*`, `MagnyCours98*`, `Hungaroring98*`, `Hockenheim_RFE*`, `Interlagos2006*`, `Melbourne2006*`, `2001_Montreal*`, `Sepang2006*`) have `0` `[TELEPORT]` rolling-start positions (`MonteCarlo98*` has `1`, `Suzuka98*` has `2`), while **all 42 tracks** have `24–102` valid standing `[GRID]` slots and `12–40` `[PITS]` spots — confirming direct standing start (`FormationAndStart = 0`) is required across the entire calendar.

---

## 4. Resolution Status of `GAME_BUG_HUNT_REPORT.md` Findings

All previously flagged `BLOCKER` and `HIGH` findings are now **RESOLVED**:
1. **[RESOLVED — BLOCKER-1] `rFChallenge99-02_v2\rFactor\rFm\F1_Challenge.rfm:2`:** Updated to `Mod Name = F1 Challenge v3.0`.
2. **[RESOLVED — HIGH] `tools\verify_mod.py:725-734`:** Updated to accept intentional `//F1CSPRAY_OFF Reaction=spray` for `d3d9.dll` F1CSpray across all 42 `.tdf` files.
3. **[RESOLVED — HIGH] `rFChallenge99-02_v2\rFactor\Plugins\RFE\Config\rfeweather.ini:42,50,53`:** Set `quick weather=0`, `pract weather=0`, `gprix weather=0` (`multi=0`, `champ=0`; pre-edit backup saved in `%TEMP%\rf1_standing_start_backups\`).
4. **[RESOLVED — HIGH] `rFChallenge99-02_v2\admin-keys\league.private.json`:** Confirmed moved offline outside the workspace (`Test-Path = False`).
5. **`python tools/verify_mod.py --skip-backups`:** **Exit code `0` (`RESULT: PASS (0 errors)`).**

*(Remaining offline step: run `tools\build_friends_release.ps1 -Version 3.0.0 -SigningKeyPath "<offline key>"` so the bundled league `rFactor\manifest.json` / `manifest.sig` and `dist/release_3.0.0/*.sig` are stamped with your real offline Ed25519 private key. Additional non-blocking MEDIUM/LOW items remain documented in `GAME_BUG_HUNT_REPORT.md`.)*

---

## 5. Generated Release Artifacts (`dist\release_3.0.0\`)

All staged assets are **well below GitHub Releases' 2 GiB per-asset hard limit** (no archive splitting required):

| Artifact Path | Exact Bytes | Size | SHA-256 (Frozen Pre-Offline-Sign) | Notes |
| :--- | ---: | ---: | :--- | :--- |
| `dist\release_3.0.0\Rf1Launcher-v3.0.0-win-x64.zip` | `82,433,319` | `78.61 MiB` (`0.077 GiB`) | `26c093090fe76ba9d14601cf1ce47ff861006cf51fd6526bdef733402e6e3f0d` | 1 entry: `Rf1Launcher.exe` (Release, single-file, no update-test UI) |
| `dist\release_3.0.0\rFChallenge99-02_Friends_v3.0.0.zip` | `1,272,644,528` | `1,213.69 MiB` (`1.185 GiB`) | `9bf3d1010163325796091bf11a821322cb3a80905275308f0f812f8540d0d3e2` | `4,146` entries; top-level `rFChallenge99-02\`; `0` stray/dev/key/`.bak` files; includes `F1_Challenge.rfm` (`8,993` B, `Mod Name = F1 Challenge v3.0`, `6x FormationAndStart = 0`), Sunny `rfeweather.ini`, & `DrmStubKey` (`4,097` B) |
| `dist\release_3.0.0\mod-update-manifest.json` | `1,698,095` | `1.62 MiB` | `2dd36d79747a614caa5d6fbaca27e3d3732c67472cdc28fdfe90936764fb84e4` | `2,547` entries (`ModDeltaManifest` schema v1, forward slashes) |
| `dist\release_3.0.0\manifest.json` | `1,698,095` | `1.62 MiB` | `2dd36d79747a614caa5d6fbaca27e3d3732c67472cdc28fdfe90936764fb84e4` | Identical canonical bytes to `mod-update-manifest.json` |
| `dist\release_3.0.0\release_hashes.json` | `1,174` | `1.15 KiB` | `28a3dbc55d715d0fdefcd1640f9dbc580d9189b7583d9bf0c33200cd16108a48` | Asset hash inventory (`Triage-one/project-erl`, `v3.0.0`) |
| `dist\release_3.0.0\checksums.txt` | `374` | `0.37 KiB` | `49e0ed030c682c89c594fd8351634385198fa1f8963a0355e89924af754db744` | SHA-256 checksum list for all 4 core artifacts |

---

## 6. Exact Remaining Manual Steps for the User

1. **Sign Offline with Real Ed25519 Key (Single Command):**
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_friends_release.ps1 `
     -Version 3.0.0 `
     -SigningKeyPath "C:\Path\To\Offline\league.private.json"
   ```
   - This re-signs the bundled `rFactor\manifest.json` + `manifest.sig` (eliminating the pre-signing league mismatch), generates `mod-update-manifest.json.sig`, `manifest.json.sig`, `release_hashes.json.sig`, and `Rf1Launcher-v3.0.0-win-x64.zip.sig`, and verifies them automatically.
   - Refresh the final signed hashes in `RELEASE_NOTES.md` from `dist\release_3.0.0\checksums.txt` + `.sig` hashes.
2. **Commit & Push Source Changes via GitHub Desktop:**
   - Review changed files in GitHub Desktop (confirm zero keys, zero `dist/`, zero `rFChallenge99-02_v2/`, zero `GAME_BUG_HUNT_REPORT.md`; decide whether to ignore/exclude untracked `DXVK (Vulkan Wrapper)/`).
   - Commit and push to `origin/main`.
3. **Upload Draft Release (`v3.0.0`) on `Triage-one/project-erl`:**
   - Upload all final signed assets (`rFChallenge99-02_Friends_v3.0.0.zip`, `Rf1Launcher-v3.0.0-win-x64.zip`, `mod-update-manifest.json`, `mod-update-manifest.json.sig`, `manifest.json`, `manifest.json.sig`, `release_hashes.json`, `checksums.txt`) as a **Draft** at `https://github.com/Triage-one/project-erl/releases/new` (Web UI, `gh release create --draft`, or `Rf1Launcher.ReleasePublisher`).
4. **Clean-Folder Smoke Test -> Promote Draft to Latest:**
   - Extract `rFChallenge99-02_Friends_v3.0.0.zip` to a brand-new folder (e.g., `C:\Temp\SmokeTest_v300\`).
   - Verify `Rf1Launcher.exe` opens with no update-test UI, applies DX8+/RFE presets without creating a new profile, and `rFactor.exe` launches cleanly without excluded `DRMStub-AM.txt` (if `rFactor.exe` requires it, remove `DRMStub-AM.txt` from the exclusion list in `tools\build_friends_release.ps1` and re-run Step 1).
   - Run standing-start tests on 2–3 tracks (e.g., Imola / Melbourne / Interlagos), run an in-game RFE rain + pit-stop test, and verify a `v2.x` launcher detects `v3.0.0` from GitHub Releases.
   - Once all smoke tests pass, promote the Draft release to **Latest**.
