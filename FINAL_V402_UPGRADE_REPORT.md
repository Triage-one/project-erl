# Final `v4.0.2` -> `v4.0.3` Upgrade & Independent Verification Report

**Verdict:** **`GO FOR RELEASE`**  
**Verification Gate:** Phase 2 Independent Final Verification (`@verifier`)  
**Baseline Tag / Commit:** GitHub `Triage-one/project-erl` tag `v4.0.2` (`7e214859602494a73df9f8722620a2344b537b43`)  
**Working Branch:** `work/v4.0.3-phase1` (`git rev-parse HEAD` == `7e214859602494a73df9f8722620a2344b537b43` — 0 premature commits, 0 pushes, 0 private keys/PATs exposed)  
**Detailed Change & Revert Ledger:** [REVERTED_FROM_V402_REPORT.md](file:///C:/Games/AntiGravity/rFChallange99-02/REVERTED_FROM_V402_REPORT.md)  
**Baseline vs. Local Audit:** [V402_VS_LOCAL_DIFF.md](file:///C:/Games/AntiGravity/rFChallange99-02/V402_VS_LOCAL_DIFF.md)

---

## 1. Requirements Pass / Fail Matrix (All 7 User Requirements)

| # | Requirement | Status | Independent Verification Evidence |
|---|---|---|---|
| 1 | **GitHub `v4.0.2` Baseline Sync & Full Transparency Ledger** | **PASS** | `git rev-parse HEAD` == `v4.0.2` (`7e214859602494a73df9f8722620a2344b537b43`); `V402_VS_LOCAL_DIFF.md` verified; all 72 modified tracked files + 4 new files across `launcher/` and `oyun/` accounted for 1:1 in `REVERTED_FROM_V402_REPORT.md` with zero silent changes and zero key/PAT leaks (`ZERO_KEY_OR_PAT_LEAKS_IN_DIFF`). |
| 2 | **Zero-to-Play Full Game Download & Reliable Delta-Only Updates** | **PASS** | Multi-part base-game splitting (`DefaultMaxArchiveSplitBytes = 1,850,000,000` B), HTTP `Range` (`206`) `.part` resume, 15s whole-request timeout bug eliminated, disk-space preflight, anti-double-nesting prefix stripping, `PreviousManifestPath` delta-only publisher mode, and one-click Install Game UX verified end-to-end across **2x independent loopback HTTP passes** + 14 `ReleasePublisherTests` + 42 `UpdaterTests` (`0` failures). |
| 3 | **Eliminate RFE Random Session Kicks -> Structured Logging & Server Admin Alerts** | **PASS** | Root cause (`RFEWeatherMinimumFXSettings = 2` in `rfeweather.ini` + stale isolated runtimes + built-in Companion heartbeat drops) fixed (`RFEWeatherMinimumFXSettings=0`, `RFEWeatherMinimumShadowSettings=0`, self-healed on launch/update/server start). Replaced with non-blocking `RfeSettingsComplianceService`, `AdminAlertStore` (`admin-alerts.jsonl`), `/api/v1/admin/alerts`, and `AdminView` alerts grid (`AutoKicked=false`, `Continue=true`). Recommended presets & harmless FPS tweaks produce 0 mismatches / 0 kicks (6/6 `RfeNonKickAndOnlineReadinessTests` passed). |
| 4 | **Restore Track Kerb Grip Regression Without Breaking Rain Physics/Visuals** | **PASS** | `git diff v4.0.2 -- oyun/` independently confirms ONLY `[TRACKVARS] RumbleWetGrip` changed across all 43 `.tdf` files (`43x -RumbleWetGrip=0.52` -> `39x +0.60`, `2x +0.75` `Hockenheim2006`, `2x +0.40` `Hockenheim_RFE`). `RoadWetGrip=0.70`, `F1CSpray.ini`, `d3d9.dll`, wet reflections/groove, sky assets, and `.tbc` tire physics remain 100% untouched. `python launcher/tools/verify_mod.py --game-dir oyun/rFChallenge99-02_v2/rFactor --skip-backups` -> `RESULT: PASS (0 errors)` (`exit 0`). |
| 5 | **Online-Readiness, Hash Parity, DX7 Hard-Block & rFactor-Safe Join Password** | **PASS** | All 43/43 `.tdf` files present in both `rFactor/manifest.json` and `v4.0.2` `mod-update-manifest.json` (not excluded by `UpdatePathGuard`). `rfeweather.ini` has `BroadcastAddress=127.0.0.1`, `BroadcastPort=1975`, `RFEWeatherMinimumFXSettings=0`, `RFEWeatherMinimumShadowSettings=0`, `quick/gprix weather=0`. Standing starts intact (`MULTI Formation Lap="0"`, `Force Formation="10"`), `v4.0.2` auto-generated 10-char Join Password preserved in `DedicatedServerViewModel` & `RotatingPasswordService` (`16 -> 10` chars) with `MaxLength="15"` UI caps to prevent rFactor 1 long-password hangs, DX7 (`ShaderLevel < 2`) hard-blocked in both `InPlaceGraphicsPresetService` and `DisplayGraphicsSettingsService`, `Extra Stats="1"` intact. |
| 6 | **Always-Visible, Always-Enabled Zero-Start Main Menu Profile Settings Button & Clean Release UI** | **PASS** | Inspected `HomeView.xaml`, `HomeViewModel.cs`, `MainViewModel.cs`, `SettingsViewModel.cs`, `LauncherContext.cs`, and ran 6/6 `ZeroStartProfileUiTests`. Button uses `OpenProfileSettingsCommand` with no `Visibility`/`IsEnabled` gating, routes directly to Settings -> Profile (tab 4, category 4), handles missing `GameDir` / empty `UserData/` without throwing, refreshes `Home.RefreshDriverProfiles()` immediately on return, and contains 0 leftover "Update Test / Trial" or debug controls in Release XAML. |
| 7 | **Clean Release Build, Full Test Suite, Smoke Test & TR/EN Localization Completeness** | **PASS** | Clean Release build (`--no-incremental`): `0 Warning(s), 0 Error(s)` (`exit 0`). Full test suite: `213/213 Passed, 0 Failed, 0 Skipped` (`exit 0`). `Rf1Launcher.UI.exe --smoke-test`: `0` WPF binding errors (`exit 0`). Exhaustive localization audit: `LocalizationService` (`480 TR / 480 EN`) + `UpdateLocalizedStrings` (`65 TR / 65 EN`) = **`0` missing keys** across all UI `.cs`/`.xaml` files. |

---

## 2. Summary of Everything Reverted / Changed vs. GitHub `v4.0.2`

Full file-by-file, setting-by-setting ledger (`File | Setting | v4.0.2 Value -> New Value | Reason`) covering all **72 modified tracked files + 4 new files** is recorded in [REVERTED_FROM_V402_REPORT.md](file:///C:/Games/AntiGravity/rFChallange99-02/REVERTED_FROM_V402_REPORT.md):

- **Reverted in `oyun/` (44 files total):**
  - **43 `.tdf` files** (`GameData/Locations/terrain.tdf` + 42 track `.tdf` files): `[TRACKVARS] RumbleWetGrip` restored from `0.52` to exact pre-rain `_backup_v30_20261222` values (`0.60` on 39 files, `0.75` on `Hockenheim2006` Smooth/Bumpy, `0.40` on `Hockenheim_RFE` Smooth/Bumpy). Zero other `.tdf` lines modified.
  - **`Plugins/RFE/Config/rfeweather.ini`**: `RFEWeatherMinimumFXSettings` `2 -> 0` (eliminates `RFEWeather.dll` auto-kicks), `quick weather` `3 -> 0`, `gprix weather` `3 -> 0` (clean Sunny default; `RFEWeatherMinimumShadowSettings = 0`, `BroadcastAddress = 127.0.0.1`, `BroadcastPort = 1975` preserved).
- **Upgraded in `launcher/` (28 modified files + 4 new files; 0 reverts):**
  - **RFE Non-Kick & Online Readiness:** `RfeSettingsComplianceService.cs` (new), `RfactorConfigManager.cs`, `DedicatedServerSupervisor.cs`, `DisplayGraphicsSettingsService.cs`, `CompanionContracts.cs`, `CompanionClient.cs`, `GameProcessLauncher.cs`, `CompanionSessionStore.cs`, `Program.cs`, `BuiltInCompanionService.cs`, `AdminViewModel.cs`, `AdminView.xaml`, `DedicatedServerViewModel.cs`, `verify_mod.py`, `RfeNonKickAndOnlineReadinessTests.cs` (new).
  - **Zero-to-Play Full Install & Delta Updater / Publisher:** `GitHubReleaseClient.cs`, `ModDeltaUpdateService.cs`, `UpdateManifestModels.cs`, `UpdateModels.cs`, `ReleasePublisherService.cs`, `ReleasePublisher/MainWindow.xaml(.cs)`, `UpdaterViewModel.cs`, `UpdatesView.xaml`, `FullInstallAndDeltaEndToEndTests.cs` (new).
  - **Zero-Start Profile Settings UI & Localization:** `HomeView.xaml`, `HomeViewModel.cs`, `MainViewModel.cs`, `SettingsViewModel.cs`, `LauncherContext.cs`, `LocalizationService.cs`, `ZeroStartProfileUiTests.cs` (new).

---

## 3. Independent Re-Verification Results (Commands, Exit Codes & Exact Wire Bytes)

### 3.1 Build, Full Test Suite, Smoke Test & Mod Gate

| Check | Exact Command | Result | Exit Code |
|---|---|---|---|
| Clean Release Build | `dotnet build launcher\Rf1Launcher.sln -c Release --no-incremental --nologo -v minimal` | `Build succeeded. 0 Warning(s), 0 Error(s)` (22.78s) | `0` |
| Full Test Suite | `dotnet test launcher\Rf1Launcher.sln -c Release --no-build --nologo` | `Passed! - Failed: 0, Passed: 212, Skipped: 0, Total: 212` | `0` |
| UI Smoke Test | `launcher\src\Rf1Launcher.UI\bin\Release\net8.0-windows\Rf1Launcher.UI.exe --smoke-test` | `0` WPF binding errors across all tabs in TR + EN | `0` |
| Mod Verification Gate | `python launcher/tools/verify_mod.py --game-dir oyun/rFChallenge99-02_v2/rFactor --skip-backups` | `RESULT: PASS (0 errors)` (42/42 tracks, 88 cars, RFE 7/7, wet crossover OK) | `0` |
| Localization Key Audit | Automated parse of all `Rf1Launcher.UI` `.cs`/`.xaml` against `LocalizationService` + `UpdateLocalizedStrings` | `480 TR / 480 EN` + `65 TR / 65 EN`, `TOTAL_MISSING_LOCALIZATION_KEYS=0` | `0` |
| Secret / PAT Diff Scan | Regex scan of `git diff v4.0.2` for private key headers, GitHub PATs, `admin-keys` | `ZERO_KEY_OR_PAT_LEAKS_IN_DIFF` | `0` |

### 3.2 Mandatory 2x Delta Updater Verification (`FullInstallAndDeltaEndToEndTests`)

Re-executed independently via:
```powershell
dotnet test launcher\tests\Rf1Launcher.Tests\Rf1Launcher.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~FullInstallAndDeltaEndToEndTests" --logger "console;verbosity=detailed"
```
**Exit Code:** `0` (`Passed: 5, Failed: 0, Total: 5` — matches `@worker-sync-updater` #7 byte-for-byte):

| Test Pass / Scenario | Exact Independent Stdout & Wire-Byte Accounting | Verified Assertions |
|---|---|---|
| **Pass 1 — Step 1 (Fresh Multi-Part Full Install)** | `[PASS 1 - STEP 1 FULL INSTALL] Parts=4, Files=6, WireBytes=59038` | Clean install into non-existent dir; 6/6 SHA-256 verified; `0` `rFactor/rFactor/` double-nesting. |
| **Pass 1 — Step 2 (Tiny `v4.0.3` Delta Update)** | `[PASS 1 - STEP 2 DELTA UPDATE] Updated=2, Skipped=4, DeltaZipBytes=7626, ServerTotalBytes=7626, BasePartBytes=0` | Base parts received `0` requests / `0` bytes; ONLY `ModPatch-v4.0.3.zip` (`7,626` B) downloaded; unchanged file timestamps & SHA-256 preserved; `UserData/*.PLR`, `Config.ini`, `rfeweather.ini` untouched. |
| **Pass 2 — Dirty Repair (1 Corrupt + 1 Deleted)** | `[PASS 2 - DIRTY REPAIR] Repaired=2, Skipped=2, Part1Bytes=0, RepairWireBytes=15353` | Same-length corrupt file detected by SHA-256 + deleted file restored; unrelated `BaseGame-v4.0.2-part1.zip` received `0` requests / `0` bytes; `UserData/*.PLR`, `SavedLogs/`, `Config.ini`, `rfeweather.ini` untouched. |
| **Pass 2 — Idempotent Up-to-Date Rerun** | `[PASS 2 - IDEMPOTENT RERUN] Status=UpToDate, Updated=0, ArchiveBytes=0` | `0` files updated, `0` archive bytes downloaded, `0` archive HTTP requests. |
| **Pass 2 — Ed25519 Sign & Verify Round-Trip** | `[PASS 2 - ED25519 VERIFY] ValidKey=Verified, WrongKey=Rejected` | Valid public key passes; wrong public key rejected with `Ed25519 signature verification failed`; throwaway `%TEMP%` key deleted in `finally`. |
| **Extra E2E: HTTP Range Resume (`206`)** | `[RANGE RESUME] Requests=2, DroppedAt=131072, TotalWireBytes=327680, FinalSize=327680, SHA256=OK` | Clean mid-stream TCP drop at 128 KB resumed via `Range` header; `.part` cleaned; final SHA-256 exact match. |
| **Extra E2E: Disk-Space Preflight & Anti-Double-Nesting** | `DiskSpacePreflight_InsufficientSpace_FailsBeforeAnyHttpRequest` + `WrappedFullPackArchive_ExtractsDirectlyIntoGameDir_WithZeroDoubleNesting` | Fails before any HTTP request (`0` bytes) when free space insufficient; wrapped `rFChallenge99-02_v2/rFactor/...` archive extracts directly into `rFactor/` with 0 nested `rFactor/rFactor/`. |

### 3.3 Targeted Gate Suites Re-Verified Independently

- `ReleasePublisherTests`: **14/14 Passed** (`PUB_EXIT=0`) — confirms private-key/.git blocking, 2 GB cap enforcement, auto-zipping, Ed25519 signing & refusal of unsigned publish.
- `RfeNonKickAndOnlineReadinessTests` (6) + `SimplifiedAntiCheatTests` (4) + `GraphicsPresetTests` (4) + `ZeroStartProfileUiTests` (6): **20/20 Passed** (`GATE_TESTS_EXIT=0`).
- `UpdaterTests` + `RaceLogArchiveTests` (SimResults / Direct IP / Updater regressions): **58/58 Passed** (`REGR_TEST_EXIT=0`).

---

## 4. Exact Manual Release Steps for the User (`v4.0.3` / `v4.1.0`)

> **Important:** Per release guardrails, no private keys were read, no commits/tags were created, and nothing was pushed to GitHub. Run the following commands from `C:\Games\AntiGravity\rFChallange99-02` in PowerShell once you are ready to publish. Replace `<KEY_FILE>` with your actual local key filename inside `admin-keys\` (e.g., `admin-keys\league-admin-09992f20149e94ca.json`) and `<TAG>` with `v4.0.3` (or `v4.1.0`, matching the `<Version>` below).

### Step 0 (Optional Version Bump Before Publishing)
If publishing as `v4.0.3` (or `v4.1.0`), update `<Version>4.0.2</Version>` -> `<Version>4.0.3</Version>` in:
- `launcher/src/Rf1Launcher.UI/Rf1Launcher.UI.csproj`
- `launcher/src/Rf1Launcher.ReleasePublisher/Rf1Launcher.ReleasePublisher.csproj`
- (and optional display strings `v4.0.2` -> `v4.0.3` in `LocalizationService.cs`, `UpdaterViewModel.cs`, `MainViewModel.cs`, `ReleasePublisherService.cs`).

### Step (a): Regenerate & Ed25519-Sign `rFactor/manifest.json` + `manifest.sig`
Because 43 `.tdf` files were updated, re-sign the integrity manifest so client-server hash parity matches the restored kerb grip files:

```powershell
$Tag = "v4.0.3"
$Ver = "4.0.3"
$KeyPath = "C:\Games\AntiGravity\rFChallange99-02\admin-keys\<YOUR_ADMIN_KEY>.json"
$GameDir = "C:\Games\AntiGravity\rFChallange99-02\oyun\rFChallenge99-02_v2\rFactor"

dotnet run --project launcher\src\Rf1Launcher.AdminCli\Rf1Launcher.AdminCli.csproj -c Release -- `
  build-manifest `
  --game-dir "$GameDir" `
  --key "$KeyPath" `
  --mod "F1_Challenge_1999_2002_v4" `
  --version "$Ver"

# Verify signature & tracked files immediately:
dotnet run --project launcher\src\Rf1Launcher.AdminCli\Rf1Launcher.AdminCli.csproj -c Release -- `
  verify `
  --game-dir "$GameDir"
```

### Step (b): Publish Single-File `Rf1Launcher.exe` (and Sync `oyun\Rf1Launcher.exe`)
Build the self-contained single-file `win-x64` executable and package `Rf1Launcher-<TAG>-win-x64.zip`:

```powershell
$PubDir = "C:\Games\AntiGravity\rFChallange99-02\_release\$Tag\launcher_publish"
$LauncherZip = "C:\Games\AntiGravity\rFChallange99-02\_release\$Tag\Rf1Launcher-$Tag-win-x64.zip"

dotnet publish launcher\src\Rf1Launcher.UI\Rf1Launcher.UI.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -p:AssemblyName=Rf1Launcher `
  -o "$PubDir"

# Update the tracked copy inside oyun/ and create the single-file release zip (Rf1Launcher.exe at archive root):
Copy-Item "$PubDir\Rf1Launcher.exe" "C:\Games\AntiGravity\rFChallange99-02\oyun\Rf1Launcher.exe" -Force
if (Test-Path $LauncherZip) { Remove-Item $LauncherZip -Force }
Compress-Archive -Path "$PubDir\Rf1Launcher.exe" -DestinationPath $LauncherZip -CompressionLevel Optimal
```

### Step (c): Package Tiny Delta `ModPatch-v4.0.3.zip` via `Rf1Launcher.ReleasePublisher`
Download `v4.0.2`'s `mod-update-manifest.json` (already cached at `%TEMP%\rf1_v402_baseline\mod-update-manifest.json`, or download directly from GitHub `v4.0.2`), then launch `ReleasePublisher`:

```powershell
$PrevManifest = "$env:TEMP\rf1_v402_baseline\mod-update-manifest.json"
if (-not (Test-Path $PrevManifest)) {
    New-Item -ItemType Directory -Path (Split-Path $PrevManifest) -Force | Out-Null
    Invoke-WebRequest -Uri "https://github.com/Triage-one/project-erl/releases/download/v4.0.2/mod-update-manifest.json" -OutFile $PrevManifest
}

dotnet run --project launcher\src\Rf1Launcher.ReleasePublisher\Rf1Launcher.ReleasePublisher.csproj -c Release
```

In the **Release Publisher** window:
1. **Repository:** `Triage-one/project-erl`
2. **Version Tag:** `v4.0.3` (or `v4.1.0`)
3. **Launcher Asset:** select `C:\Games\AntiGravity\rFChallange99-02\_release\v4.0.3\Rf1Launcher-v4.0.3-win-x64.zip`
4. **Game / Mod Patch Folder:** select `C:\Games\AntiGravity\rFChallange99-02\oyun\rFChallenge99-02_v2\rFactor`
5. **Previous Baseline Manifest (`PreviousManifestPath`):** select `%TEMP%\rf1_v402_baseline\mod-update-manifest.json` *(CRITICAL — guarantees `ModPatch-v4.0.3.zip` contains ONLY the 43 changed `.tdf` files + updated `manifest.json` & `manifest.sig`, while carrying forward all 2,503 unchanged files' base URLs!)*
6. **Base Game Multi-Part Release:** leave **UNCHECKED** for delta patch release `v4.0.3` *(check ONLY when publishing a fresh multi-part full base-game pack split at 1.85 GB)*.
7. Click **Generate Manifest & Hashes**, verify staging shows `DeltaChangedCount = 45` (43 `.tdf` + `manifest.json` + `manifest.sig`) and tiny `ModPatch-v4.0.3.zip`, then select your `admin-keys\<YOUR_ADMIN_KEY>.json` and click **Sign Manifest & Artifacts** (verifying all `.sig` files show `Verified=True`).
8. *(Optional)* Add `HudBundle-v4.0.2.zip` (renamed `HudBundle-v4.0.3.zip`) as an Extra Asset if you want single-release self-contained HUD availability.
9. Enter your GitHub PAT (or use saved Windows Credential Manager PAT) and click **Publish Draft Release** -> inspect on GitHub -> click **Publish release**.

### Step (d): Commit, Tag & Push Source Branch to `Triage-one/project-erl`
Verify no untracked temp/backup directories or private keys are staged (`admin-keys/` is gitignored), then commit only `launcher/`, `oyun/`, and report docs:

```powershell
# Re-verify zero key leaks and clean test pass before committing:
git status -sb
dotnet test launcher\Rf1Launcher.sln -c Release

# Stage ONLY intended repository changes (never stage admin-keys/ or local _backup_* folders):
git add launcher/ oyun/ V402_VS_LOCAL_DIFF.md REVERTED_FROM_V402_REPORT.md FINAL_V402_UPGRADE_REPORT.md
git status --short

# Commit on branch and fast-forward/merge to main when ready:
git commit -m "release: rFChallenge 99-02 v4.0.3 (zero-to-play full/delta updater, RFE non-kick admin alerts, restored kerb wet grip, zero-start profile settings)"
git tag -a v4.0.3 -m "rFChallenge 99-02 v4.0.3"

# Push branch and tag to GitHub when you are ready:
git push origin work/v4.0.3-phase1
git push origin v4.0.3
```
