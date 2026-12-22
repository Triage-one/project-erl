# RFE (rFactor Enhancement) Plugin Series — Inventory, Audit & Compatibility Report

## 1. Installed Plugin Inventory

The RFE Plugin Series v1.2 is installed under `d:\Programlar\AntiGravity\rFChallange99-02\rFactor\Plugins\`:

| Component | File | Version (per Changelog) | Size | Purpose |
| :--- | :--- | :--- | :--- | :--- |
| **RFETire** | `Plugins\RFETire.dll` | **0.110** | 104,448 B | Multi-compound tire physics, wear/temp interaction, network compound sync & broadcast |
| **RFETrack** | `Plugins\RFETrack.dll` | **0.006** | 72,192 B | Dynamic track surface / drying-line support & `introISIRFE.bik` playback |
| **RFEWeather** | `Plugins\RFEWeather.dll` | **0.122** | 123,392 B | Dynamic weather (Sunny/Overcast/Rainy/Monsoon/Random/Season/Scripted/RealTime), ambient/track temps, rain audio |

Supporting directories under `rFactor\Plugins\RFE\`:
- `Config\`: `RFETire.ini`, `rfetrack.ini`, `rfeweather.ini`
- `Scripts\Weather\`: `default.wet` (sample scripted weather profile)
- `Movies\`: `introISIRFE.bik`
- `Log\RFETire\`: session log output directory
- `Support\`: `RFE_Manual_Eng.pdf` (Rev 1.7), `RFE Tire Development.pdf`, `RFE Weather Development.pdf`, changelogs, `License.txt`

> **OS / Runtime Note:** Per the included changelogs (`RFETire 0.108+`, `RFETrack 0.005+`, `RFEWeather 0.111+`), these builds support rFactor `1.255F/G` (`rFactor.exe` is `1.2.5.5`), support Windows 8+, and no longer require the VC++ 2010 Redistributable.

---

## 2. Configuration Audit (`Plugins\RFE\Config\`)

### A. `RFETire.ini` — **OK**
- `EnablePlugin = true`, `EnableNetwork = true`, `EnableLogFiles = true`
- `BroadcastAddress = 127.0.0.1`, `BroadcastPort = 1975`
- `RFETireMinimumVersion = 0.100f` (valid for `0.110`)
- `EnableVisualChanges = true`, `UseTeamColumn = 1`, `UseClassColumn = 0`

### B. `rfetrack.ini` — **OK**
- `EnablePlugin = true`

### C. `rfeweather.ini` — **Configured for v3.0 (Sunny Defaults + Competitive MP)**
- `EnablePlugin = true`, `RFEWeatherMinimumVersion = default`
- `quick weather=0`, `multi weather=0`, `pract weather=0`, `gprix weather=0`, `champ weather=0` (**Sunny** default across all sessions; players/hosts can still select `Scripted` or `Random` in UI/Dedicated Server)
- `RFEWeatherMinimumShadowSettings = 0`, `RFEWeatherMinimumFXSettings = 2` (Medium — enforces rainspray/raindrop rendering on all MP clients)
- `Average Rain = 0.0`, `Average Rain Intensity = 0.0`, `Average Day Temp = 0.0` -> delegates to each track's `.gdb` values in Random mode (or defaults `0.5` / `0.5` / `20.0` if absent in `.gdb`).
- Random bounds (from `rFChallenge99-02_RainPhysicsVisual_Patch.zip`): `RandomMaxOnPathWetness = 0.92`, `RandomMaxOffPathWetness = 0.96`, `RandomMinAmbientTemp = 10.0`, `RandomMaxAmbientTemp = 34.0`, `RandomMinTrackTemp = 12.0`, `RandomMaxTrackTemp = 42.0`, `RandomMaxConditions = 0.92`.
- `CarDampFactor = 2.23148148e-5` (-5x), `AmbDampFactor = 2.31481476475892e-6` (-5x drying speed from v3.0 patch; `default.wet` also updated from patch, 12 custom venue `.wet` scripts preserved).

---

## 2B. Legacy Plugins & `RFETire` Visual Switching Fixes (2026-12-15)

- **Disabled `RaceCastPlugin.dll`:** Moved `rFactor\Plugins\RaceCastPlugin.dll` to `_disabled_plugins\RaceCastPlugin.dll` (backed up to `_backup_polish_20261215\Plugins\RaceCastPlugin.dll`). `RaceCastPlugin.dll` targets the defunct `racecast.rfactor.net` service and is unnecessary in 2026.
- **Kept `NetCommUtilPlugin.dll` and `rFactorTrackIRPlugin.dll`:** `NetCommUtilPlugin.dll` is required for rFactor networking; `rFactorTrackIRPlugin.dll` provides harmless TrackIR head-tracking support.
- **`RFETire` `.gen` 5-Slot LOD Fix (coordinated with `@physics`):** `Teams\RFE_Tires.mas` contains `*I.GMT` (Inter), `*W.GMT` (Wet), and `*M.GMT` (Monsoon) tire meshes, while `.tbc`s define 5 compounds (`0=Soft, 1=Hard, 2=Inter, 3=Wet, 4=Monsoon`). `Generic_F1.gen` and `Unique_Logo_Suspension.gen` were updated to remove the permanently-visible `LODIn=(0.00)` dry mesh and map all 5 `LODIn=(800.00) LODOut=(80.0)` slots per wheel (`tlfa`, `tlfa`, `tlfaW`, `tlfaW`, `tlfaM` for `LFTIRE`, and matching `trfa`/`tlra`/`trra` for `RFTIRE`/`LRTIRE`/`RRTIRE`). `EnableVisualChanges = true` remains enabled in `RFETire.ini`.
- **Wet Grip & `Hockenheim_RFE` Audit:**
  - `RFETire.ini`, `rfetrack.ini`, and `rfeweather.ini` have **no** tire wet-grip multipliers; wet grip is governed solely by `.tbc` `WetLatLong` + `.tdf` `RoadWetGrip`.
  - `Hockenheim_RFE` / `Hockenheim_RFE_B` `RT_WETGROOVE_15` and `RT_WETSKID_09`/`02` errors originate from `.tdf` `Reaction=wetgroove` (`RFEwetgrooveHockenheim_RFE.TGA`) and `Reaction=wetskid` (`RFESKIDWET.TGA`) because those valid 32-bit `.TGA` files were loose in `Hockenheim_RFE\Hockenheim_RFE\` rather than in `Locations\` (`SearchPath=.`) or a `MASFile=` archive (handed off to `@tracks` to resolve).

---

## 2C. Changeable-Weather `.wet` Scripts (`Plugins\RFE\Scripts\Weather\`)

When **Scripted** weather mode is active (`multi weather=6`, `pract weather=6`, `gprix weather=6` in `rfeweather.ini`), `RFEWeather.dll` loads `<SCN_basename>.wet` if present (falling back to `default.wet` otherwise). In addition to `default.wet`, **12 venue-specific `.wet` scripts** (covering both Smooth and `_B` layouts) are installed:

| Scripts | Profile | Race Timeline (`Conditions` / `AmbientTemp`) |
| :--- | :--- | :--- |
| `2001_Spa.wet`, `2001_Spa_B.wet` | **Ardennes Classic** | Dry Qualify; dry Race start (`42`, `21°C`) -> mid-race shower (`Min 12`: `78`) -> heavy rain (`Min 20`: `84`) -> clearing & drying line (`Min 32`: `35`, `Min 48`: `22`) |
| `Silverstone2006.wet`, `Silverstone2006_B.wet` | **British Changeable** | Overcast cool start (`65`, `17°C`) -> light/mod Inter rain (`Min 10`: `70`) -> drying window (`Min 24`: `38`) -> late drizzle (`Min 40`: `66`) |
| `Interlagos2006.wet`, `Interlagos2006_B.wet` | **Sao Paulo Late Storm** | Warm dry start (`30`, `26°C`) -> building clouds (`Min 18`: `56`) -> tropical downpour (`Min 26`: `86`, `Min 36`: `90`) -> easing to wet (`Min 48`: `74`) |
| `Nurburgring2001.wet`, `Nurburgring2001_B.wet`, `Nuerburgring2006.wet`, `Nuerburgring2006_B.wet` | **Eifel Mixed** | Damp start (`64`, `OnPath=25`, `OffPath=35`, `16°C`) -> drying to slicks (`Min 14`: `32`) -> late shower (`Min 34`: `76`) |
| `Sepang2006.wet`, `Sepang2006_B.wet` | **Malaysian Monsoon** | Hot humid dry start (`45`, `31°C`) -> torrential monsoon (`Min 16`: `92`, `Min 28`: `88`) -> rapid steamy clearing (`Min 38`: `35`) |

---

## 3. Mod Compatibility (`F1_Challenge` Vehicles, Tyres, Sounds)

**No edits required** to `.veh`, `.hdv`, `.tbc`, `.gen`, or `.rfm`:
- **Vehicles (`.veh` / `.gen`):** All 88 `.veh` files (`1999`–`2002`) include `[RFETire]` (`RFETireCompat= 1`, `RFETireGMTCount= 1`, `RFETireGMTLOD0= 0.0f`, `RFETireGMTLOD1= 80.0f`, `RFETireGMTLODOut = 10000.0f`), and `Generic_F1.gen` / `Unique_Logo_Suspension.gen` load `Teams/RFE_Tires.mas`.
- **Tyres (`.tbc` / `.hdv`):** All 4 referenced `.tbc` files (`1999_Bridgestone`, `2000_Bridgestone`, `2001_Michelin`, `2002_Michelin`) define 5 standard `[COMPOUND]` blocks (`Soft`, `Hard`, `Intermediate`, `Wet`, `Monsoon`) with `DryLatLong` and `WetLatLong`, aligned with `F1_Y_Std.hdv` (`TireCompoundSetting=1`, `CompoundRestrictions=2`).
- **Sounds:** `rFm\F1_Challenge.rfm` sets `SoundDir=MODDATA\F1_CHALLENGE\SOUNDS\`, and `ModData\F1_Challenge\Sounds\Ambient\RFE\` contains `rain.WAV`, `rain_ex.wav`, `rain_in.wav`.

---

## 4. Track RFE Compatibility Report

### A. Native RFE Assets Found Across Candidate Trackpacks
- **`F1 2006 Season Trackpack\Extra 3 - Old Hockenheimring\Hockenheim_RFE\`:** Full native RFE track (`Hockenheim_RFE.scn` with `CLOUDRNY`/`CLOUDSNY`, `RFEwetgrooveHockenheim_RFE.TGA`, `RFESKIDWET.TGA`, `Hockenheim_RFE.tdf` with active `wetskid` & `spray`).
- **`Nurburgring2001\`:** Includes `RFE_SKY_BASIC.mas` referenced in `Nurburgring2001.scn` (RFE skybox).
- **`F1 2006 Season Trackpack\16 - China\Shanghai2006\`:** Includes `RFESKIDWET.TGA` and `RFEwetgrooveChina_12RFE.TGA` (non-99-02 calendar circuit).
- **`F1_1998\`, `RMT\F1_2001\`, `ImolaGTL\`:** Standard rFactor tracks without native RFE skybox (`CLOUDRNY`/`CLOUDSNY`/`RFE_SKY_BASIC.mas`) or wetgroove assets.

### B. Safe Text/Config Edits Applied to Selected Tracks
1. **`.gdb` Random Weather Parameters:** Add realistic climate values before the closing `}` of each selected track's `.gdb`:
   ```ini
   Average rain = <0.0..1.0>
   Average Rain Intensity = <0.0..1.0>
   Average Day Temp = <Celsius>
   ```
2. **`.tdf` Rain Spray & Wet Skid:** Ensure `[FEEDBACK]` road/asphalt entries in each selected track's `.tdf` have uncommented `Reaction=spray` (referencing `rainspray.tga` in `Locations\commonmaps.mas`) and `Reaction=wetskid` (referencing `skidwet.tga` or `rfeskidwet.tga` if present in the track folder), with realistic `RoadWetGrip` (`0.75`–`0.80`).

### C. Asset Limitations (Require 3D GMT / Shader Recompilation)
- **Wet-road reflection shaders & `RFEwetgroove*.TGA`:** Cannot be added via text edits; require 3D road mesh shader/material updates (3DSimED / BTB / RFE Track Adapter).
- **RFE dynamic sky (`CLOUDRNY` / `CLOUDSNY` / `RFE_SKY_BASIC.mas`):** Require matching skybox GMTs. Non-RFE-modeled tracks still run **RFEWeather** physics (dynamic rain, wet grip, drying-line physics, temperatures, rain audio, and `.tdf` rainspray) cleanly without crashing, using their existing static skybox.
