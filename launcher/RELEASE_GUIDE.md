# Release Guide — `Triage-one/project-erl` (`v3.0.0`)

This guide covers the exact manual steps to finalize, sign, publish, and smoke-test the **`v3.0.0`** release on **[Triage-one/project-erl](https://github.com/Triage-one/project-erl)**.

---

## Step 1: Resolve Approved Fixes & Push Source Code (GitHub Desktop or git CLI)

1. Review `GAME_BUG_HUNT_REPORT.md` (local-only audit report) and apply any user-approved fixes (such as `F1_Challenge.rfm` Mod Name or game-file fixes). If any packaged mod files change, re-run the packaging script before signing.
2. Open **GitHub Desktop** (or run `git status` in the repo root) and inspect every staged/changed file:
   - Confirm **zero secrets or private keys** are staged (`*.key`, `*.pem`, `*.pfx`, `*.priv*`, `*private*.json`, `id_rsa`, `admin-keys/`, `*.pat`, `*token*.txt`, `.env`).
   - Confirm **zero build artifacts, staging zips, or multi-GB game folders** are staged (`bin/`, `obj/`, `dist/`, `_release/`, `*.zip`, `SavedLogs/`, `rFactor/`, `rFChallenge99-02_v2/`, `GAME_BUG_HUNT_REPORT.md`).
   - *(Optional cleanup)* If you want to untrack legacy zips already in git history without deleting them locally:
     ```powershell
     git rm --cached rFactor-Oyun-Ici-Paneller-Arkadas.zip rFChallenge99-02_RainPhysicsVisual_Patch.zip
     ```
3. Commit your source changes and push to `origin/main` via **GitHub Desktop** (or `git commit` + `git push`).

---

## Step 2: Offline Ed25519 Signing on the Frozen `v3.0.0` Release

Keep your real Ed25519 private key **offline / outside the repo** (never commit or log it).

**Option 1 — Re-package & sign in one step** (recommended if you applied any approved `GAME_BUG_HUNT_REPORT.md` / `F1_Challenge.rfm` fixes):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_friends_release.ps1 `
  -Version 3.0.0 `
  -SigningKeyPath "C:\Path\To\Offline\league.private.json"
```

**Option 2 — Sign the already-frozen `dist/release_3.0.0/` manifests directly** using `Rf1Launcher.AdminCli` (or `Rf1Launcher.ReleasePublisher` Step 2):

```powershell
# Sign manifest.json -> manifest.json.sig
dotnet run --project src/Rf1Launcher.AdminCli/Rf1Launcher.AdminCli.csproj -c Release -- sign-manifest `
  --manifest "dist/release_3.0.0/manifest.json" `
  --key "C:\Path\To\Offline\league.private.json" `
  --out "dist/release_3.0.0/manifest.json.sig"

# Sign mod-update-manifest.json -> mod-update-manifest.json.sig
dotnet run --project src/Rf1Launcher.AdminCli/Rf1Launcher.AdminCli.csproj -c Release -- sign-manifest `
  --manifest "dist/release_3.0.0/mod-update-manifest.json" `
  --key "C:\Path\To\Offline\league.private.json" `
  --out "dist/release_3.0.0/mod-update-manifest.json.sig"
```

After signing:
- Verify the signatures with `Rf1Launcher.AdminCli` `verify-sig`.
- Copy the final SHA-256 hashes from `dist/release_3.0.0/checksums.txt` / `release_hashes.json` (plus `Get-FileHash -Algorithm SHA256` on the `.sig` files) into `RELEASE_NOTES.md`.

---

## Step 3: Upload Draft / Pre-release to GitHub (`v3.0.0`)

Upload the frozen `dist/release_3.0.0/` assets (each asset must be `<= 2 GB`) as a **Draft** (or **Pre-release**) on:
**[https://github.com/Triage-one/project-erl/releases/new](https://github.com/Triage-one/project-erl/releases/new)** (Tag: `v3.0.0`).

Expected staged assets in `dist/release_3.0.0/`:
- `rFChallenge99-02_Friends_v3.0.0.zip`
- `Rf1Launcher-v3.0.0-win-x64.zip`
- `mod-update-manifest.json` & `mod-update-manifest.json.sig`
- `manifest.json` & `manifest.json.sig`
- `release_hashes.json` & `checksums.txt`

Choose **one** of the following upload methods:

### Option A — GitHub Web UI
1. Go to [https://github.com/Triage-one/project-erl/releases/new](https://github.com/Triage-one/project-erl/releases/new).
2. Set **Tag** to `v3.0.0` and **Release title** to `rFChallenge 99-02 v3.0.0`.
3. Paste the contents of `RELEASE_NOTES.md` (with final SHA-256 hashes).
4. Drag and drop all 8 staged assets from `dist/release_3.0.0/` into the binaries box.
5. Click **Save draft** (do **not** publish yet).

### Option B — GitHub CLI (`gh`)
```powershell
gh release create v3.0.0 `
  "dist/release_3.0.0/rFChallenge99-02_Friends_v3.0.0.zip" `
  "dist/release_3.0.0/Rf1Launcher-v3.0.0-win-x64.zip" `
  "dist/release_3.0.0/mod-update-manifest.json" `
  "dist/release_3.0.0/mod-update-manifest.json.sig" `
  "dist/release_3.0.0/manifest.json" `
  "dist/release_3.0.0/manifest.json.sig" `
  "dist/release_3.0.0/release_hashes.json" `
  "dist/release_3.0.0/checksums.txt" `
  --repo Triage-one/project-erl `
  --title "rFChallenge 99-02 v3.0.0" `
  --notes-file RELEASE_NOTES.md `
  --draft
```

### Option C — `Rf1Launcher.ReleasePublisher`
1. Run:
   ```powershell
   dotnet run --project src/Rf1Launcher.ReleasePublisher/Rf1Launcher.ReleasePublisher.csproj -c Release
   ```
2. Set **Target Repo** = `Triage-one/project-erl`, **Version / Tag** = `v3.0.0`, keep **Draft** checked, select your local artifacts + offline Ed25519 key + GitHub PAT (in memory only), and run steps 1 -> 2 -> 3.

---

## Step 4: Clean-Folder Smoke Test & Promote Draft to Latest

Before promoting the Draft release to **Latest**, run this end-to-end smoke test in a **fresh, clean folder**:

1. **Fresh `.zip` Install:** Extract the uploaded `v3.0.0` `.zip` into a brand-new folder (e.g. `C:\Temp\SmokeTest_v300\`) and verify no double-nested folders exist.
2. **Launcher UI & Graphics:** Open `Rf1Launcher.exe` -> confirm the update test/trial section is absent, apply a DX8+/RFE graphics preset, and verify `Config.ini` blocks DX7 (`ShaderLevel != 0`) while preserving the existing profile.
3. **Standing-Start Test (Multiple Tracks):** Launch a race on at least 2–3 different tracks and confirm every track starts directly on the standing-start grid (no formation/rolling lap).
4. **In-Game Rain & Pit Test:** Load a wet session / RFE rain test and complete a pit stop to verify visuals, tyres, and stability.
5. **Auto-Update Test (`v2.x` -> `3.0.0`):** Point a test `v2.x` launcher at the release (or pre-release) and verify `3.0.0` is detected from `https://api.github.com/repos/Triage-one/project-erl/releases/latest`.
6. **Promote to Latest:** Once all checks pass, open the Draft release on [https://github.com/Triage-one/project-erl/releases](https://github.com/Triage-one/project-erl/releases), click **Edit**, uncheck pre-release if set, and click **Publish release** (with **Set as the latest release** checked).
