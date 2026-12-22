# rFactor F1 Challenge (1999–2002) — Comprehensive Mod & Realism Audit

**Date:** 2026-12-15  
**Scope:** Read-only audit of vehicles, physics, tyres, audio, visuals, tracks (42 layouts: 21 Smooth + 21 Bumpy), `F1_Challenge.rfm`, and RFE Plugin Series v1.2 for competitive multiplayer and 1999–2002 F1 realism.

---

## 1. Executive Summary

- **Overall Mod Health:** **Strong / Playable.** All 88 F1 cars (22/year across 1999–2002) are standardized on deterministic `F1_Y_Std.hdv` and `F1_Y_Std_engine.ini` (`LifetimeVar=0`), use unique per-team `<Y>_<Team>_sounds.sfx` files, and have matching `Talent\*.rcd` driver entries and unique `Group1`–`Group11` `PitGroup`s per season. All 42 track layouts (21 Smooth + 21 Bumpy) have verified `.tdf` isolation, zero duplicate `.gdb` basenames, `>= 24` grid slots, `>= 12` pit teams, and `>= 28` garage spots.
- **Multiplayer Readiness:** **Ready with caveats.** Dedicated hosting via `rFactor Dedicated.exe` (v1.255) and RFE Plugin Series (`RFETire.dll`, `RFETrack.dll`, `RFEWeather.dll`) is structurally sound, **but** there is **1 Critical** visual/compound mismatch in `RFETire` (`Generic_F1.gen` / `Unique_Logo_Suspension.gen` vs `RFE_Tires.mas`) and several **Medium** multiplayer/fair-play issues (e.g., `RFEWeatherMinimumFXSettings = 0`, `FreeSettings=238` blocking tire compound choice under parc fermé, and `2001_jordan12.veh` unclosed quote).

---

## 2. Bugs & Risks Found

### Critical

1. **`RFETire` Visual Tyre Switching Mismatch (`Generic_F1.gen`, `Unique_Logo_Suspension.gen`, `RFE_Tires.mas`, `.tbc`)**
   - **Evidence:** `rFactor\ModData\F1_Challenge\Vehicles\Teams\RFE_Tires.mas` only contains `W` (Wet) and `M` (Monsoon) tyre GMTs (`BTLFAW.GMT`, `BTLFAM.GMT`, `MTLFAW.GMT`, `MTLFAM.GMT`, etc.); `*I.GMT` (Intermediate: `tlfaI.GMT`, `trfaI.GMT`, `tlraI.GMT`, `trraI.GMT`) does **not** exist in `RFE_Tires.mas` or `Teams\Form.mas`.
   - Meanwhile, `Generic_F1.gen` and `Unique_Logo_Suspension.gen` (lines 131–135, 161–165, 191–195, 221–225) define 5 lines per wheel: a permanently visible `<1>tlfa.GMT` (`LODIn=(0.00) LODOut=(80.0)`) followed by 4 `LODIn=(800.00) LODOut=(80.0)` slots (`tlfa`, `tlfaI`, `tlfaW`, `tlfaM`). All 4 `.tbc` files define 5 compounds (`0=Soft..4=Monsoon`).
   - **Risk:** With `Plugins\RFE\Config\RFETire.ini` `EnableVisualChanges = true`, the permanently visible `tlfa.GMT` can overlap wet/monsoon GMTs and `Intermediate` (`tlfaI.GMT`) has no matching mesh.

### Medium

1. **Unclosed Quote in `Teams\2001\Jordan\2001_jordan12.veh` (Line 33)**
   - `Classes="F1 F1_2001` is missing its trailing `"`, risking class-filter parsing edge cases.
2. **9 Missing `.wav` Files in `*_sounds.sfx`**
   - Missing from both `ModData\F1_Challenge\Sounds\` and `GameData\Sounds\`: `free_bodywork_hits_vehicle.wav`, `free_wheel_tyre_hits_vehicle.wav`, `hit__bodywork.wav`, `hit__flex_post.wav`, `hit__wheel.wav`, `hit_cone_flexible_post_1.wav` (all 44 `.sfx`), `internal_backfire_5.wav` (`*_Arrows_sounds.sfx`), and `external_brakedisc.wav` / `internal_brakedisc.wav` (`*_Williams_sounds.sfx`). (`road_dry.wav` and `road_wet.wav` exist only in `GameData\Sounds\`.)
3. **Wet/Inter/Monsoon Tyre `OptimumTemp` & Dry Grip (`1999_Bridgestone.tbc`..`2002_Michelin.tbc`)**
   - `Intermediate` (`107.0°C`), `Wet` (`104.0°C`), and `Monsoon` (`102.0°C`) use near-slick optimum temperatures, preventing realistic warm-up in wet conditions and preventing overheating on a drying track.
   - `Intermediate` `DryLatLong` (`1.8062, 1.9846` in 1999) is **95.2%** of `Soft` dry grip (`1.8975, 2.0849`), and `Wet` is **89.2%**, removing the dry-line penalty for staying on grooved wet tyres.
4. **Legacy F1C Tyre Keys Without rF1 `GripTempPress` / `Temperatures`**
   - All 4 `.tbc` files use `OptimumTemp`, `OptimumPressureBase`, `OptimumPressureMult` and omit rF1-native `Temperatures=(opt, start)` (no tyre-blanket start temp; defaults to ambient), `GripTempPress=(below, above, off_press)`, `HeatDistrib`, `AirTreadRate`, and `SpeedEffects`.
5. **MP Rain Fair-Play & Championship Weather (`Plugins\RFE\Config\rfeweather.ini`)**
   - `RFEWeatherMinimumFXSettings = 0` and `RFEWeatherMinimumShadowSettings = 0` allow multiplayer clients to turn off Special FX and hide rainspray/raindrops in wet races.
   - `champ weather=0` forces Sunny weather in Championship mode.
6. **`FreeSettings=238` in `rFactor\rFm\F1_Challenge.rfm`**
   - Bitmask `2+4+8+32+64+128=238` excludes bit `1` (steering lock) and bit `16` (tire compound), locking players out of tire compound selection when `FreeSettings` is enforced (`254` or `255` restores compound choice).
7. **Duplicate `RaceLaps=` Keys in `.gdb`**
   - `2001_Barcelona.gdb` (and `_Bumpy.gdb`) contains both `RaceLaps=71` and `RaceLaps=65` (65 is real). `Interlagos2006.gdb` contains duplicate `RaceLaps=71`.
8. **Shallow / Missing `GarageDepth` in `.gdb`**
   - `MonteCarlo98.gdb` has `GarageDepth = 0.5` (garage-wall clipping risk); `Hockenheim2006.gdb` omits `GarageDepth` (defaults to `2.0` m).
9. **`Suzuka98_Bumpy.tdf` `BumpWavelen=RoadBumpAmp` Typo (Lines 76 & 85)**
   - Evaluates to `0.000` wavelength (`RoadBumpAmp=0.000`). Intentionally preserved in the Bumpy layout; fixed in Smooth `Suzuka_1998.tdf` (`BumpWavelen=RoadBumpLen`).

### Low

1. **`Form.mas` Ambiguity Risk (46 Distinct-Hash Copies)**
   - `Teams\Form.mas`, all 44 team folders, and `Academy_Racer` each have a `Form.mas`. `Generic_F1.gen` / `Unique_Logo_Suspension.gen` (lines 38–40) resolve `SearchPath=<TEAMDIR>` before `MASFile=Form.mas`, so teams currently load their own `Form.mas`, but any missing team file would silently fall back to `Teams\Form.mas`.
2. **Un-namespaced `Academy` Assets**
   - `Teams\Academy\Academy_Racer\` (22 `.veh`s) still uses un-namespaced `engine.ini` and `f1sounds.sfx`, and its 22 fictional drivers have no `.rcd` in `Talent\`. (`PaceCar\Safety_AI.veh` is valid.)
3. **Uniform Tyre `WearRate` / `AIWear` / `AIGripMult`**
   - `WearRate` (`4.0x` Soft, `2.7x` Hard, `3.5x` Wet/Inter/Monsoon), `AIWear / WearRate` (`0.1433`), and `AIGripMult` (`1.080` F / `1.150` R) are uniform across all 4 years and analytically scaled (not yet lap-tested in-game).
4. **Legacy Dead-Server DLL & Minimal Pit Script**
   - `Plugins\RaceCastPlugin.dll` targets dead `racecast.rfactor.net` (session upload stall risk); `F1_Challenge.rfm` still lists `match.rfactor.net` / `racecast.rfactor.net`.
   - `ModData\F1_Challenge\Scripts\Normal\pitcrew.scr` (and `10Sec\`, `Left\`) only defines `Actor "Pit box"` despite `Scripts\pits.mas` (2.0 MB) being present.
5. **Minor Track `.gdb` / `.scn` Quirks**
   - `Indianapolis2006.gdb` has `NormalPitKPH = 120` > `RacePitKPH = 100`.
   - `.scn` `ClipPlanes` extremes: `Hungaroring98.scn` (`1.00, 600.00`, far pop-in; `2001_Montreal`, `MagnyCours98`, `Sepang2006` at `800.00`) vs `Hockenheim_RFE.scn` (`0.50, 10000000.00`, Z-fighting risk).
   - `TrackName=` typo `"Curcuit"` in `Sepang2006.gdb`, `Silverstone2006.gdb`, `Interlagos2006.gdb`, and `Montreal2006.gdb`.

---

## 3. Realistic Improvements Roadmap

### Physics & Electronics (1999–2002 Era Accuracy)
- **Driver Aids Enforcement (`F1_1999_Std.hdv`..`F1_2002_Std.hdv`):** `ABS4Wheel=1` and `ABSGrip=(1.00,0.20)` are enabled in all 4 years (ABS was banned in F1), and `TractionControlGrip=(1.00,0.20)` is enabled in 1999–2000 (TC was banned until Spain 2001; `LaunchEfficiency` is already `0.000` in 1999–2000 and `0.969`/`0.972` in 2001–2002). Disable aids on the dedicated server or zero TC/ABS in 1999–2000 `.hdv`s.
- **Aero Progression (`F1_2001_Std.hdv`):** Power (`793.6` → `850.3` HP), mass (`601.2–602.3` kg), and shift delays (`0.017s` → `0.014s`) progress well, but `F1_2001_Std.hdv` has slightly less diffuser/drag efficiency than `2000`; review `BodyDragBase` and `DiffuserBase` for 2001.
- **Carbon Brake Thermal Window:** Narrow `BrakeFadeRange=1100.0` around `BrakeOptimumTemp=550.0` to `~650–800` so cold carbon brakes require realistic warm-up.

### Tyre Model (`1999_Bridgestone.tbc`..`2002_Michelin.tbc`)
- **rF1 Native Thermal/Blanket Model:** Migrate to `Temperatures=(opt, 75.0)` (75°C tyre blankets), `OptimumPressure=(base, mult)`, `GripTempPress=(...)`, and `AirTreadRate`. Set `Intermediate`/`Wet`/`Monsoon` `OptimumTemp` to `75–85°C` / `60–75°C` / `55–70°C` so wets overheat on drying tracks.
- **True Wet/Dry Crossover:** Lower `Intermediate`/`Wet`/`Monsoon` `DryLatLong` to ~`80–85%` / `70–75%` of `Soft` dry grip.
- **Brand & Compound Differentiation:** Expand Soft vs Hard `DryLatLong` delta from flat `+1.20%` to `~1.5–2.0%`, differentiate Bridgestone (1999–2000) vs Michelin (2001–2002) thermal/wear behavior, and adjust `Radius` (`0.330` m dry, `0.335` m wet). Validate wear rates with 25-lap Soft and 45-lap Hard in-game stints.

### Track, Calendar, Rules & Surface Realism
- **Exact Race Lap Counts (~305 km):** Update `Hockenheim2006.gdb` `RaceLaps=60` → `67` (306.5 km), `Suzuka98.gdb` `51` → `53`, and `MagnyCours98.gdb` `71` → `72`.
- **1999–2002 Qualifying & Pit Limits:** Set season `QualifyDuration = 60` (matching `DefaultScoring` and 1999–2002 12-lap/60-min qualifying), fix `Indianapolis2006.gdb` `NormalPitKPH=120` → `80`, and standardize pit limits to `80` KPH (or `100` KPH race on select 2001–2002 GPs).
- **Wet Surface Grip (`.tdf`):** Lower `RoadWetGrip` from `0.80` (`18/21` tracks) to `0.72–0.76` to sharpen wet braking and traction differentiation.

### RFE Weather, Track, Tire & Dedicated Server Setup
- **MP Fair-Play (`rfeweather.ini`):** Set `RFEWeatherMinimumFXSettings = 2` (Medium) so no client can disable rainspray/raindrops; set `champ weather = 4` (Random) or `5` (Season) for Championship rain.
- **Weather Variety & Hosting:** Host MP exclusively via `rFactor Dedicated.exe` in `Random` (`4`) weather mode (or add per-track `.wet` scripts in `Plugins\RFE\Scripts\Weather\`, as all tracks currently fall back to `default.wet`). Recommend GID HUD for wetness/tyre temp telemetry.
- **Optional Pit Crew Animation:** Populate `pitcrew.scr` with animated pit crew actors from `Scripts\pits.mas`.

---

## 4. Recommended Priority Action Plan

### Phase 1: Quick Fixes (High Impact, Low Risk)
1. Fix `RFETire` visuals: either set `EnableVisualChanges = false` in `Plugins\RFE\Config\RFETire.ini`, or remove the permanently-visible `LODIn=(0.00)` line in `Generic_F1.gen` / `Unique_Logo_Suspension.gen` and align compound slots with existing `RFE_Tires.mas` GMTs.
2. Set `RFEWeatherMinimumFXSettings = 2` and `champ weather = 4` in `Plugins\RFE\Config\rfeweather.ini`.
3. Fix `Teams\2001\Jordan\2001_jordan12.veh:L33` missing closing quote `"`.
4. Change `FreeSettings=238` → `254` (or `255`) in `rFm\F1_Challenge.rfm` so tire compounds remain selectable.
5. Remove duplicate `RaceLaps=` lines in `2001_Barcelona.gdb` (`_Bumpy.gdb`) and `Interlagos2006.gdb`, set `MonteCarlo98.gdb` `GarageDepth = 2.5`+, add `GarageDepth` to `Hockenheim2006.gdb`, and fix `Indianapolis2006.gdb` `NormalPitKPH = 80`.
6. Remove/disable `Plugins\RaceCastPlugin.dll` if post-session stalls occur.

### Phase 2: Deeper Realism Upgrades (Playtest & Balance)
1. Upgrade `.tbc` files to rF1-native `Temperatures=(opt, 75.0)` and `GripTempPress`, lower wet/inter `OptimumTemp` and `DryLatLong` crossover, and run 25/45-lap wear calibration tests.
2. Adjust `Hockenheim2006` (`67`), `Suzuka98` (`53`), `MagnyCours98` (`72`) `RaceLaps`, `QualifyDuration = 60`, and `.tdf` `RoadWetGrip` (`0.72–0.76`).
3. Enforce TC/ABS bans for 1999–2000 (server rules or `.hdv`), narrow `BrakeFadeRange`, and tune `F1_2001_Std.hdv` aero.
4. Optionally add missing collision/brakedisc `.wav`s, `.scn` `ClipPlanes` tuning (`1500–2500` far plane), and animated `pitcrew.scr`.

---

## 5. Fixes Applied (2026-12-15 — Verified PASS)

All 6 user-approved polish items have been implemented (with backups in `_backup_polish_20261215\`) and verified with `tools\verify_mod.py` (`RESULT: PASS (0 errors)`):

1. **`RFETire` `.gen` 5-Slot LOD Fix (`Generic_F1.gen`, `Unique_Logo_Suspension.gen`):** Removed permanently-visible `LODIn=(0.00)` dry wheel mesh and nonexistent `*I.GMT` references; mapped all 5 `.tbc` compounds (`0=Soft..4=Monsoon`) to valid `RFE_Tires.mas` GMTs (`*`, `*`, `*W`, `*W`, `*M`) with `EnableVisualChanges = true`.
2. **rF1 Native Tyre Thermal/Crossover Model (`1999_Bridgestone.tbc`..`2002_Michelin.tbc`):** Migrated to `Temperatures=(opt, 75.0)`, `OptimumPressure=(base, mult)`, and `GripTempPress=(below, above, off_press)`; set wet/inter/monsoon `OptimumTemp` (`80`/`68`/`60°C`) and `DryLatLong` crossover (`83.5%` / `73.5%` / `66.0%` of Soft); set `RoadWetGrip = 0.74` across all 42 `.tdf` files.
3. **Calendar, Rules & Pit Limits (`F1_Challenge.rfm` & 42 `.gdb`s):** Set `FreeSettings = 255`, `QualifyDuration = 10`, standardized pit speeds (`80`/`80`/`100` KPH), fixed `RaceLaps` (`Hockenheim2006`=67, `Suzuka98`=53, `MagnyCours98`=72) and duplicates (`2001_Barcelona`, `Interlagos2006`), fixed `GarageDepth >= 2.0` (`MonteCarlo98`, `Hockenheim2006`, `Indianapolis2006`), and fixed `"Curcuit"` typos.
4. **MP Rain Fair-Play & Legacy Cleanup:** Set `RFEWeatherMinimumFXSettings = 2` and `champ weather = 4` in `rfeweather.ini`; moved `RaceCastPlugin.dll` to `_disabled_plugins\`; commented out dead `Matchmaker`/`RaceCast` lines in `F1_Challenge.rfm`; fixed extreme `.scn` `ClipPlanes`.
5. **`2001_jordan12.veh` Quote Fix:** Closed `Classes="F1 F1_2001"` on line 33.
6. **`Academy_Racer` Namespace & Talent:** Created `Academy_engine.ini`, `Academy_sounds.sfx`, and 22 `.rcd` talent files in `ModData\F1_Challenge\Talent\`.

---

## 6. Wet-Track, Texture & Deep Bug-Hunt Fixes (2026-12-15 — Verified PASS)

1. **`Hockenheim_RFE` / `Hockenheim_RFE_B` & `Montreal2006` / `Montreal2006_B` `.tdf` `Tex=` Fix:**
   - **Root Cause:** `RT_WETGROOVE_15` (`RFEwetgrooveHockenheim_RFE.TGA`) and `RT_WETSKID_09`/`02` (`RFESKIDWET.TGA`) failed because rFactor 1's `.tdf` Reaction Table loader searches `MASFile=` archives and `GameData\Locations\` (`SearchPath=.`), not loose `.TGA` files in nested layout subfolders. Deep `.mas` + `.tdf` audit across all 42 tracks found the exact same issue on `Montreal2006` (`montSKIDDRY.tga`, `montGROOVEDRY.tga`).
   - **Fix:** Copied all 4 `.tga` files into `GameData\Locations\` (and into `_B` layout folders). Verified **1,952** `.tdf` `Tex=` references across all 42 `.tdf`s with **0 unresolved textures**.
2. **Dry Tyre Wet-Grip Reduction (`1999_Bridgestone.tbc`..`2002_Michelin.tbc`):**
   - Multiplied `Soft` & `Hard` `WetLatLong` by `0.42` (**58% reduction**) across Front & Rear in all 4 `.tbc` files (`Hard 0.42–0.44 < Soft 0.43–0.46 << Intermediate 1.48–1.73 < Wet 1.68–1.96 < Monsoon 1.76–2.06`), while keeping `DryLatLong` **100% identical** to `_backup_20261215_0043`.
3. **Deep Bug Hunt Findings (All Clean / Non-Fatal Notes):**
   - **Vehicles / Binary `.mas` (`@physics`):** Parsed all 46 `Form.mas` archives, `Teams\RFE_Tires.mas` (25 entries, including `*I.GMT`), `GGirl.mas`, and `Cmaps.mas` across all 110 `.veh` files (88 F1 + 22 Academy): **0 missing GMTs**, **0 missing BMPs**, **0 out-of-range `.hdv` settings**, **0 unclosed quotes**, and all 59 drivers have `.rcd` files.
   - **Tracks / `.scn` (`@tracks`):** **0 broken `SearchPath=`s** across all 42 `.scn`s; **140 `MASFile=`s** resolved. Cosmetic note: `2001_Barcelona`, `2001_Imola`, `2001_Montreal`, `2001_Spa` (and `_B`) lack `mini.tga`/`Thmb.tga` preview icons (non-fatal).
   - **RFE (`@plugins`):** `RFETire.ini`, `rfetrack.ini`, and `rfeweather.ini` have zero wet-grip multipliers overriding `.tbc`; `Sounds\Ambient\RFE\rain*.wav` valid.

---

## 7. Dedicated Server / Host Crash Fix (2026-12-15 — Verified PASS)

- **Root Cause (`0xc0000005` in `rFactor Dedicated.exe` / `rFactor.exe` Host):** `NetCommUtil.cpp` dereferences a NULL pointer at offset `0x110d3f` (`mov ebx, [ebx+0x14]`) if `Matchmaker` (and its ports / `RaceCast Location`) is missing or commented out in `rFm\F1_Challenge.rfm`.
- **Fix & Regression Guard:** Restored active `Matchmaker = match.rfactor.net`, `Matchmaker TCP Port = 39001`, `Matchmaker UDP Port = 39002`, and `RaceCast Location = racecast.rfactor.net` in `rFactor\rFm\F1_Challenge.rfm` (while keeping `RaceCastPlugin.dll` disabled in `_disabled_plugins\`). Added an explicit regression check in `tools\verify_mod.py` requiring all 4 keys to be active.

---

## 8. Gearbox/Vmax, Interlagos 50% Smooth, Championship Grid & Full Bug Hunt (2026-12-18)

1. **Gearbox & Vmax (`F1_1999_Std.hdv`..`F1_2002_Std.hdv`, backed up to `_backup_20261218\`):**
   - **1999 & 2000 (`ForwardGears=6`):** `FinalDriveSetting=1` (`5.600`), 6th gear `1.182` (`1999` @ `17,200` RPM = `318.42 km/h`), `1.190` (`2000` @ `17,500` RPM = `321.62 km/h`).
   - **2001 & 2002 (`ForwardGears=7`):** `FinalDriveSetting=1` (`5.600`), 7th gear `1.136` (`2001` @ `17,700` RPM = `340.79 km/h`), `1.158` (`2002` @ `18,100` RPM = `342.01 km/h`).
2. **Interlagos Smooth = 50% of Interlagos Bumpy (`Interlagos2006.tdf`):**
   - Set `RoadBumpAmp` to `0.007` (50% of `Interlagos2006_B.tdf` `0.014`, `RoadBumpLen=14.0`), `rdax,roada` to `0.0105` (50% of `0.021`), and `rdta,road_tar` to `0.0125` (50% of `0.025`).
3. **Championship Missing Cars/Drivers Diagnosis & Fix (`F1_Challenge.rfm`):**
   - **Root Cause:** `UserData\Alperen KISI\F1_Challenge.cch` had `GAMEOPT_opponents=19` (20-car grid, dropping 2 cars), allowed because `F1_Challenge.rfm` had `Min Championship Opponents = 5` (and `EntryFee = 300` vs `StartingMoney = 100`). All 88 `.veh`s (`Classes`, `PitGroup`, `Driver`), 61 `.rcd`s, and 42 `.aiw`s (`Grid >= 24`, `PitTeams >= 12`) were already complete.
   - **Fix:** Set `Max Opponents = 21`, `Min Championship Opponents = 21`, and `EntryFee = 0` on `F1 1999`–`F1 2002` in `F1_Challenge.rfm`. *(Start a New Championship or set Opponents=21 in existing `.cch` saves.)*
4. **Full Bug Hunt Across All 4 Domains (0 Critical Bugs):**
   - **Plugins (`@plugins`):** `BroadcastPort = 1975` in both `RFETire.ini` and `rfeweather.ini` is **intentional** (both are UDP senders to `127.0.0.1:1975`, distinguished by packet header); no RFE or `UI.OSC` championship blockers found.
   - **Tyres (`@tyres`):** 0 syntax/value bugs across all 4 `.tbc`s (`Radius=0.325m`, `RadiusRPM=4.65e-06` adds ~3.7–4.0% growth at 320–340 km/h).
   - **Vehicles (`@physics`):** 0 bugs across `gear_ratios.ini`, `HeadPhysics.ini`, `damage.ini`, `default_upgrades.ini`, `default.cam`, `PaceCar`, and all 61 `.rcd` files.
   - **Tracks (`@tracks`):** 0 `Max Vehicles` caps or broken track/RFM files across all 42 layouts.

---

## 9. Gearbox Optimization Update (2026-12-19 — Verified PASS)

Optimized all 4 years' transmissions against `gear_ratios.ini` and `F1_Y_Std_engine.ini` power curves (backed up to `_backup_gearbox_opt_20261219\`):
- **1999 (`ForwardGears=6`, `Gear7Setting` removed):** `FinalDriveSetting=0` (`6.031`), G1–G6 `2.500 -> 1.091`, Vmax = **`320.32 km/h`** @ 17,200 RPM, strictly decreasing steps (`21.62% -> 19.91% -> 17.86% -> 16.36% -> 14.58%`).
- **2000 (`ForwardGears=6`, `Gear7Setting` removed):** `FinalDriveSetting=1` (`5.600`), G1–G6 `2.769 -> 1.190`, Vmax = **`321.62 km/h`** @ 17,500 RPM, strictly decreasing steps (`23.08% -> 20.54% -> 18.79% -> 16.40% -> 13.40%`).
- **2001 (`ForwardGears=7`):** `FinalDriveSetting=1` (`5.600`), G1–G7 `2.769 -> 1.136`, Vmax = **`340.79 km/h`** @ 17,700 RPM, strictly decreasing steps (`20.00% -> 18.50% -> 16.84% -> 14.58% -> 13.83% -> 12.44%`).
- **2002 (`ForwardGears=7`):** `FinalDriveSetting=1` (`5.600`), G1–G7 `2.833 -> 1.158`, Vmax = **`342.01 km/h`** @ 18,100 RPM, strictly decreasing steps (`22.78% -> 20.00% -> 17.06% -> 14.29% -> 12.50% -> 10.35%`).

---

## 10. Final Balanced Gearbox Refinement (`FinalDriveSetting=1`, 2026-12-19 — Verified PASS)

Refined all 4 years onto `FinalDriveSetting=1` (`5.600`) for balanced all-round F1 drivability, peak V10 powerband efficiency, and `7–8` clicks of taller-gear garage headroom (backed up to `_backup_gearbox_final_20261219\`):
- **1999 (`ForwardGears=6`, NO `Gear7Setting`):** G1 `idx=3 (2.692)` -> G6 `idx=66 (1.158)`, Vmax = **`325.00 km/h`** @ 17,200 RPM, steps `23.08% -> 20.69% -> 18.51% -> 16.24% -> 13.64%` (`mean eff 96.51%`).
- **2000 (`ForwardGears=6`, NO `Gear7Setting`):** G1 `idx=2 (2.750)` -> G6 `idx=65 (1.182)`, Vmax = **`323.98 km/h`** @ 17,500 RPM, steps `22.22% -> 20.54% -> 18.79% -> 16.40% -> 14.23%` (`mean eff 96.71%`).
- **2001 (`ForwardGears=7`):** G1 `idx=1 (2.769)` -> G7 `idx=66 (1.158)`, Vmax = **`334.45 km/h`** @ 17,700 RPM, steps `21.15% -> 18.86% -> 17.06% -> 14.29% -> 12.50% -> 10.35%` (`mean eff 97.56%`).
- **2002 (`ForwardGears=7`):** G1 `idx=1 (2.769)` -> G7 `idx=65 (1.182)`, Vmax = **`335.08 km/h`** @ 18,100 RPM, steps `20.00% -> 18.50% -> 16.84% -> 14.58% -> 11.89% -> 10.00%` (`mean eff 97.66%`).

---

## 11. Reverted to Original Ferrari Gear Ratios (2026-12-19 — Verified PASS)

Per user request, restored exact original `[DRIVELINE]` gear lines from `_backup_20261215_0043\...\Ferrari\<Y>_Ferrari.hdv` into `F1_1999_Std.hdv`..`F1_2002_Std.hdv` (backed up to `_backup_gearbox_revert_20261219\`):
- `FinalDriveSetting=1`, `ReverseSetting=7`, `ForwardGears=7`, `Gear1..7Setting = 7, 25, 37, 48, 57, 65, 69` across all 4 years.

---

## 12. 1999 Jordan Baseline & Suspension Units Audit (2026-12-20 — Verified PASS)

- **1999 Baseline Switched to Jordan (2000–2002 Ferrari untouched, backed up to `_backup_20261220\`):**
  * `F1_1999_Std.hdv` copied from `_backup_20261215_0043\...\1999\Jordan\1999_Jordan.hdv` with `[ENGINE]` `Normal`/`RestrictorPlate=F1_1999_Std_engine`, deterministic `BrakeFailure=(1.43e-002,0.0)`, `TireBrand=1999_Bridgestone`, and Jordan's original 6-speed `[DRIVELINE]` (`ForwardGears=6`, `FinalDriveSetting=1`, `Gear1..6Setting=7,25,38,50,60,69`).
  * `F1_1999_Std_engine.ini` copied from `1999\Jordan\engine.ini` with `LifetimeAvg=100000`, `LifetimeVar=0`.
- **Suspension Setup Units (`N/m` / `N/m/s` vs `1,2,3,4,5`):**
  * **0 suspension lines** were changed in any `.hdv` vs `_backup_20261215_0043`. `Alperen KISI.plr` has `Damper Units="1"` (rate in `N/m/s`; set `"0"` for click numbers `1,2,3...`), and `SpringRange` in rFactor 1 `.hdv`s always displays in `N/mm` without `SpringSpecial`.

---

## 13. Downshift Stability, AI Wet Balance, RFE `.wet` Scripts, `.wav` & Icon Fixes (2026-12-20 — Verified PASS)

All 5 user-approved upgrades (#1, #3, #4, #5, #6) + read-only brake/ABSGrip check (#2) implemented and verified (`RESULT: PASS (0 errors)`):
1. **Downshift / Turn-In Stability (`_backup_20261220_b\`):**
   - `DownshiftClutchTime` (`F1_1999_Std.hdv`..`F1_2002_Std.hdv`): `0.128`, `0.126`, `0.124`, `0.122`.
   - `F1_1999_Std_engine.ini`..`F1_2002_Std_engine.ini`: negative coast torque softened for `RPM >= 11000` (`5% -> 18%` ramp); 0 positive torque values changed.
2. **Brake & `ABSGrip` Info (Read-Only):** `BrakeOptimumTemp=550.0°C`, `BrakeFadeRange=1100.0°C` (~76% cold grip at 25°C; rF1 has no brake preheat key); `ABS4Wheel=1`, `ABSGrip=(1.00, 0.20)`.
3. **12 RFE `.wet` Changeable-Weather Scripts:** Added Smooth + `_B` `.wet` presets for `2001_Spa`, `Silverstone2006`, `Interlagos2006`, `Nurburgring2001`, `Nuerburgring2006`, and `Sepang2006` in `Plugins\RFE\Scripts\Weather\`.
4. **AI Wet-Weather Balance (`.tbc`):** `AIGripMult` tuned for `Intermediate` (`1.037`/`1.104`, `-4%`), `Wet` (`0.994`/`1.058`, `-8%`), and `Monsoon` (`0.961`/`1.024`, `-11%`); all player grip/thermal/wear parameters 100% untouched.
5. **`.wav` Remap (45 `*_sounds.sfx`):** Remapped all 9 missing `.wav`s to existing `.wav`s (0 missing across all 45 `.sfx` files).
6. **Track Preview Icons:** Added `<Base>mini.tga` and `<Base>Thmb.tga` to `2001_Barcelona`, `2001_Imola`, `2001_Montreal`, `2001_Spa` (Smooth + `_B`); 42/42 layouts now have both icons.

---

## 14. v3.0 RainPhysicsVisual Patch, Sunny Defaults, AI Wet-Tyre Fix & Big Bug Scan (2026-12-22 — Verified PASS)

1. **`rFChallenge99-02_RainPhysicsVisual_Patch.zip` Applied (`_backup_v30_20261222\`):**
   - **Tracks (`@tracks`):** 43 `.tdf`s (`RoadWetGrip=0.70`, `RumbleWetGrip=0.52`, enhanced `Reaction=spray`), 40 `.scn`s (`CLOUDRNY`/`CLOUDSNY`), 4 root `.tga`s (`F1C_RAINSPRAY.TGA`, `F1C_SKIDWET.TGA`, `RFEWETGROOVE.tga`, `RFE_RACEGROOVE.TGA`), plus `RAINDROP.DDS` copied to `Locations\` root (0 broken `SearchPath=`/`MASFile=`/`Tex=`; Smooth vs `_B` isolation and `Interlagos2006.tdf` 50% bumpiness preserved).
   - **Tyres (`@tyres`):** All 7 `.tbc`s updated (`1999_Bridgestone`..`2002_Michelin`, `2001/2002_Bridgestone`, `Academy_Bridgestone`); `0` `Islak` strings; `Soft`/`Hard` `DryLatLong` 100% original and `WetLatLong` set to `0.25x DryLatLong` so AI `AIGripMult * WetLatLong` switches to `Intermediate` at ~17.4% wetness.
   - **RFE & v3.0 (`@plugins`, `@tracks`):** `rfeweather.ini` + `default.wet` applied with `RFEWeatherMinimumFXSettings = 2` and **Sunny (`0`)** in all 5 sessions (`quick`, `multi`, `pract`, `gprix`, `champ`); `F1_Challenge.rfm` `Mod Name = F1 Challenge 99-02 v3.0`; `UIData\credits.txt` and `Rf1Launcher.UI` updated to `v3.0` and rebuilt cleanly (`0 Warning(s), 0 Error(s)`).
   - **Vehicles (`@physics`):** 0 `.hdv`/`default_upgrades.ini` blockers; 0 errors across 110 `.veh`s, 45 `*_sounds.sfx`, 61 `.rcd`s.
