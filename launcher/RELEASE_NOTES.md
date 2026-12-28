# rFChallenge 99-02 — Release Notes (`v3.0.0`)

**Release Tag:** `v3.0.0`  
**Repository:** [https://github.com/Triage-one/project-erl](https://github.com/Triage-one/project-erl)  
**Target Version:** `3.0.0`

---

## Highlights in `v3.0.0`

### 1. Direct Standing Start Enforced Across All Tracks
- All tracks in the season now launch directly into a **standing start** on the grid — no formation lap, rolling start, or pace-car lap.
- Enforced consistently across `F1_Challenge.rfm`, track `.gdb` definitions, and launcher/dedicated server defaults.

### 2. Cleaned Production Launcher UI
- Removed the internal update test/trial/sandbox UI section from the production launcher so players see a clean, focused interface while real GitHub auto-updating remains fully active.

### 3. Graphics DX8+ / RFE Presets (DX7 Blocked, Profile Preserved)
- Added curated graphics presets targeting **DX8+ / RFE** compatibility (`ShaderLevel=0` / DX7 is hard-blocked across all presets to prevent broken rain/shader rendering).
- Applying a graphics preset updates `Config.ini` and preserves your existing driver profile (`Extra Stats="1"` and RFE minimum settings kept intact without creating a duplicate profile).

### 4. Native SimResults XML Archive & Analytics
- Built-in **Results** view reads and archives native rFactor `Results/*.xml` session logs directly inside the launcher.
- Handles malformed or incomplete XML logs gracefully without crashing.

### 5. Simplified Anti-Cheat & Manual Admin Driver List
- Streamlined league joining: **no forced anti-cheat join password** and **no aggressive auto-kick or auto-ban**.
- League admins manage verified drivers cleanly via the manual admin driver list.

### 6. GitHub Auto-Updater (`Triage-one/project-erl`) & Upgrade Path from `v2.x`
- The launcher checks [https://api.github.com/repos/Triage-one/project-erl/releases/latest](https://api.github.com/repos/Triage-one/project-erl/releases/latest) with ETag caching and graceful offline handling.
- **Upgrading from `v2.x` (e.g. `2.1.0.2` / `2.1.0.3`):** Existing `v2.x` installations automatically detect `v3.0.0` as a newer release. You can either update via the in-launcher **Updates** tab or perform a clean `.zip` extraction below.

### 7. Physics & Mod Integrity Note
- Core car physics and geometry remain untouched in `v3.0.0` (verified by automated mod/bug-hunt audit; no unauthorized `.hdv`/`.tbc`/`.pm`/`.gmt` modifications).

---

## Installation (Fresh `.zip` Extraction)

1. Download **`rFChallenge99-02_Friends_v3.0.0.zip`** (full package) or **`Rf1Launcher-v3.0.0-win-x64.zip`** (standalone launcher update) from the [GitHub Releases page](https://github.com/Triage-one/project-erl/releases/tag/v3.0.0).
2. Extract **`rFChallenge99-02_Friends_v3.0.0.zip`** directly to a clean folder (for example, `C:\Games\`) — the archive extracts a single top-level `rFChallenge99-02\` directory containing `Rf1Launcher.exe`, `BENI_OKU.txt`, and `rFChallenge99-02_v2\`. Do **not** extract inside `C:\Program Files\`.
3. Launch **`Rf1Launcher.exe`** from the extracted `rFChallenge99-02\` folder.
4. Select your graphics preset (**DX8+ / RFE**), verify your driver profile, and race.

---

## Verification & SHA-256 Checksums

> **Note:** Below are the frozen pre-signing SHA-256 checksums from `dist/release_3.0.0/`. After running the final offline Ed25519 signing pass (`tools\build_friends_release.ps1 -Version 3.0.0 -SigningKeyPath "..."`), refresh any changed `.zip` / `.sig` hashes from `dist/release_3.0.0/checksums.txt` before promoting the Draft release to Latest.

| File | SHA-256 |
| --- | --- |
| `rFChallenge99-02_Friends_v3.0.0.zip` | `9bf3d1010163325796091bf11a821322cb3a80905275308f0f812f8540d0d3e2` |
| `Rf1Launcher-v3.0.0-win-x64.zip` | `26c093090fe76ba9d14601cf1ce47ff861006cf51fd6526bdef733402e6e3f0d` |
| `mod-update-manifest.json` | `2dd36d79747a614caa5d6fbaca27e3d3732c67472cdc28fdfe90936764fb84e4` |
| `mod-update-manifest.json.sig` | `<POPULATE_AFTER_OFFLINE_ED25519_SIGN>` |
| `manifest.json` | `2dd36d79747a614caa5d6fbaca27e3d3732c67472cdc28fdfe90936764fb84e4` |
| `manifest.json.sig` | `<POPULATE_AFTER_OFFLINE_ED25519_SIGN>` |
| `release_hashes.json` | `28a3dbc55d715d0fdefcd1640f9dbc580d9189b7583d9bf0c33200cd16108a48` |
| `checksums.txt` | `49e0ed030c682c89c594fd8351634385198fa1f8963a0355e89924af754db744` |
