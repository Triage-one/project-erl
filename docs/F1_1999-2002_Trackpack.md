# F1 1999–2002 Trackpack Mapping, RFE Compatibility & Cleanup Audit

This document maps every round of the 1999, 2000, 2001, and 2002 Formula One World Championships to the curated 21-track set in `rFactor\GameData\Locations\`, as configured in `rFactor\rFm\F1_Challenge.rfm`.

All 21 selected `.gdb` and `.tdf` files (backed up in `_backup_tracks_20261215\`) have been updated with:
- **Standardised `.gdb` metadata**: `VenueName = F1 1999-2002 Trackpack`, era-accurate `EventName`, de-duplicated `Filter Properties` with `F1_9902` added (redundant `*` removed), and original `TrackName=` / filenames preserved.
- **RFE Weather `.gdb` keys**: `Average rain`, `Average Rain Intensity`, and `Average Day Temp` added/verified in every `.gdb` for `RFEWeather.dll` Random mode.
- **RFE `.tdf` wet feedback**: `Reaction=spray` (`rainspray.tga`) and `Reaction=wetskid` (`skidwet.tga` / `RFESKIDWET.TGA`) enabled in `[FEEDBACK]` road blocks, with `RoadWetGrip=0.80`.

---

## 1999 Formula One Season (16 Rounds — 16/16 Layout-Correct)

| Round | Date | Grand Prix | Circuit | Mapped GDB | Layout Correct? | RFE Status |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | 7 March 1999 | Australian Grand Prix | Albert Park Circuit, Melbourne | `Melbourne2006` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 2 | 11 April 1999 | Brazilian Grand Prix | Autódromo José Carlos Pace (Interlagos) | `Interlagos2006` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 3 | 2 May 1999 | San Marino Grand Prix | Autodromo Enzo e Dino Ferrari, Imola | `2001_Imola` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 4 | 16 May 1999 | Monaco Grand Prix | Circuit de Monaco, Monte Carlo | `MonteCarlo98` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 5 | 30 May 1999 | Spanish Grand Prix | Circuit de Catalunya, Montmeló | `2001_Barcelona` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 6 | 13 June 1999 | Canadian Grand Prix | Circuit Gilles Villeneuve, Montreal | `2001_Montreal` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 7 | 27 June 1999 | French Grand Prix | Circuit de Nevers Magny-Cours | `MagnyCours98` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 8 | 11 July 1999 | British Grand Prix | Silverstone Circuit | `Silverstone2006` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 9 | 25 July 1999 | Austrian Grand Prix | A1-Ring, Spielberg | `A1Ring2003` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 10 | 1 August 1999 | German Grand Prix | Hockenheimring (Old) | `Hockenheim_RFE` | Yes | **Full Native RFE** (`CLOUDRNY`/`CLOUDSNY`, `RFEwetgroove`, `RFESKIDWET`) |
| 11 | 15 August 1999 | Hungarian Grand Prix | Hungaroring, Mogyoród | `Hungaroring98` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 12 | 29 August 1999 | Belgian Grand Prix | Circuit de Spa-Francorchamps | `2001_Spa` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 13 | 12 September 1999 | Italian Grand Prix | Autodromo Nazionale Monza | `Monza98` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 14 | 26 September 1999 | European Grand Prix | Nürburgring | `Nurburgring2001` | Yes | **Partial Native RFE** (`RFE_SKY_BASIC.mas`) + Config/TDF RFE |
| 15 | 17 October 1999 | Malaysian Grand Prix | Sepang International Circuit | `Sepang2006` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |
| 16 | 31 October 1999 | Japanese Grand Prix | Suzuka Circuit | `Suzuka98` | Yes | Config/TDF RFE (weather, grip, spray, wetskid) |

---

## 2000 Formula One Season (17 Rounds — 17/17 Layout-Correct)

| Round | Date | Grand Prix | Circuit | Mapped GDB | Layout Correct? | RFE Status |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | 12 March 2000 | Australian Grand Prix | Albert Park Circuit, Melbourne | `Melbourne2006` | Yes | Config/TDF RFE |
| 2 | 26 March 2000 | Brazilian Grand Prix | Autódromo José Carlos Pace (Interlagos) | `Interlagos2006` | Yes | Config/TDF RFE |
| 3 | 9 April 2000 | San Marino Grand Prix | Autodromo Enzo e Dino Ferrari, Imola | `2001_Imola` | Yes | Config/TDF RFE |
| 4 | 23 April 2000 | British Grand Prix | Silverstone Circuit | `Silverstone2006` | Yes | Config/TDF RFE |
| 5 | 7 May 2000 | Spanish Grand Prix | Circuit de Catalunya, Montmeló | `2001_Barcelona` | Yes | Config/TDF RFE |
| 6 | 21 May 2000 | European Grand Prix | Nürburgring | `Nurburgring2001` | Yes | **Partial Native RFE** + Config/TDF RFE |
| 7 | 4 June 2000 | Monaco Grand Prix | Circuit de Monaco, Monte Carlo | `MonteCarlo98` | Yes | Config/TDF RFE |
| 8 | 18 June 2000 | Canadian Grand Prix | Circuit Gilles Villeneuve, Montreal | `2001_Montreal` | Yes | Config/TDF RFE |
| 9 | 2 July 2000 | French Grand Prix | Circuit de Nevers Magny-Cours | `MagnyCours98` | Yes | Config/TDF RFE |
| 10 | 16 July 2000 | Austrian Grand Prix | A1-Ring, Spielberg | `A1Ring2003` | Yes | Config/TDF RFE |
| 11 | 30 July 2000 | German Grand Prix | Hockenheimring (Old) | `Hockenheim_RFE` | Yes | **Full Native RFE** |
| 12 | 13 August 2000 | Hungarian Grand Prix | Hungaroring, Mogyoród | `Hungaroring98` | Yes | Config/TDF RFE |
| 13 | 27 August 2000 | Belgian Grand Prix | Circuit de Spa-Francorchamps | `2001_Spa` | Yes | Config/TDF RFE |
| 14 | 10 September 2000 | Italian Grand Prix | Autodromo Nazionale Monza | `Monza2006` | Yes | Config/TDF RFE |
| 15 | 24 September 2000 | United States Grand Prix | Indianapolis Motor Speedway | `Indianapolis2006` | Yes | Config/TDF RFE |
| 16 | 8 October 2000 | Japanese Grand Prix | Suzuka Circuit | `Suzuka98` | Yes | Config/TDF RFE |
| 17 | 22 October 2000 | Malaysian Grand Prix | Sepang International Circuit | `Sepang2006` | Yes | Config/TDF RFE |

---

## 2001 Formula One Season (17 Rounds — 17/17 Layout-Correct)

| Round | Date | Grand Prix | Circuit | Mapped GDB | Layout Correct? | RFE Status |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | 4 March 2001 | Australian Grand Prix | Albert Park Circuit, Melbourne | `Melbourne2006` | Yes | Config/TDF RFE |
| 2 | 18 March 2001 | Malaysian Grand Prix | Sepang International Circuit | `Sepang2006` | Yes | Config/TDF RFE |
| 3 | 1 April 2001 | Brazilian Grand Prix | Autódromo José Carlos Pace (Interlagos) | `Interlagos2006` | Yes | Config/TDF RFE |
| 4 | 15 April 2001 | San Marino Grand Prix | Autodromo Enzo e Dino Ferrari, Imola | `2001_Imola` | Yes | Config/TDF RFE |
| 5 | 29 April 2001 | Spanish Grand Prix | Circuit de Catalunya, Montmeló | `2001_Barcelona` | Yes | Config/TDF RFE |
| 6 | 13 May 2001 | Austrian Grand Prix | A1-Ring, Spielberg | `A1Ring2003` | Yes | Config/TDF RFE |
| 7 | 27 May 2001 | Monaco Grand Prix | Circuit de Monaco, Monte Carlo | `MonteCarlo98` | Yes | Config/TDF RFE |
| 8 | 10 June 2001 | Canadian Grand Prix | Circuit Gilles Villeneuve, Montreal | `2001_Montreal` | Yes | Config/TDF RFE |
| 9 | 24 June 2001 | European Grand Prix | Nürburgring | `Nurburgring2001` | Yes | **Partial Native RFE** + Config/TDF RFE |
| 10 | 1 July 2001 | French Grand Prix | Circuit de Nevers Magny-Cours | `MagnyCours98` | Yes | Config/TDF RFE |
| 11 | 15 July 2001 | British Grand Prix | Silverstone Circuit | `Silverstone2006` | Yes | Config/TDF RFE |
| 12 | 29 July 2001 | German Grand Prix | Hockenheimring (Old) | `Hockenheim_RFE` | Yes | **Full Native RFE** |
| 13 | 19 August 2001 | Hungarian Grand Prix | Hungaroring, Mogyoród | `Hungaroring98` | Yes | Config/TDF RFE |
| 14 | 2 September 2001 | Belgian Grand Prix | Circuit de Spa-Francorchamps | `2001_Spa` | Yes | Config/TDF RFE |
| 15 | 16 September 2001 | Italian Grand Prix | Autodromo Nazionale Monza | `Monza2006` | Yes | Config/TDF RFE |
| 16 | 30 September 2001 | United States Grand Prix | Indianapolis Motor Speedway | `Indianapolis2006` | Yes | Config/TDF RFE |
| 17 | 14 October 2001 | Japanese Grand Prix | Suzuka Circuit | `Suzuka98` | Yes | Config/TDF RFE |

---

## 2002 Formula One Season (17 Rounds — 17/17 Layout-Correct)

| Round | Date | Grand Prix | Circuit | Mapped GDB | Layout Correct? | RFE Status |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | 3 March 2002 | Australian Grand Prix | Albert Park Circuit, Melbourne | `Melbourne2006` | Yes | Config/TDF RFE |
| 2 | 17 March 2002 | Malaysian Grand Prix | Sepang International Circuit | `Sepang2006` | Yes | Config/TDF RFE |
| 3 | 31 March 2002 | Brazilian Grand Prix | Autódromo José Carlos Pace (Interlagos) | `Interlagos2006` | Yes | Config/TDF RFE |
| 4 | 14 April 2002 | San Marino Grand Prix | Autodromo Enzo e Dino Ferrari, Imola | `2001_Imola` | Yes | Config/TDF RFE |
| 5 | 28 April 2002 | Spanish Grand Prix | Circuit de Catalunya, Montmeló | `2001_Barcelona` | Yes | Config/TDF RFE |
| 6 | 12 May 2002 | Austrian Grand Prix | A1-Ring, Spielberg | `A1Ring2003` | Yes | Config/TDF RFE |
| 7 | 26 May 2002 | Monaco Grand Prix | Circuit de Monaco, Monte Carlo | `MonteCarlo98` | Yes | Config/TDF RFE |
| 8 | 9 June 2002 | Canadian Grand Prix | Circuit Gilles Villeneuve, Montreal | `Montreal2006` | Yes | Config/TDF RFE |
| 9 | 23 June 2002 | European Grand Prix | Nürburgring | `Nuerburgring2006` | Yes | Config/TDF RFE |
| 10 | 7 July 2002 | British Grand Prix | Silverstone Circuit | `Silverstone2006` | Yes | Config/TDF RFE |
| 11 | 21 July 2002 | French Grand Prix | Circuit de Nevers Magny-Cours | `MagnyCours98` | Yes | Config/TDF RFE |
| 12 | 28 July 2002 | German Grand Prix | Hockenheimring (2002) | `Hockenheim2006` | Yes | Config/TDF RFE |
| 13 | 18 August 2002 | Hungarian Grand Prix | Hungaroring, Mogyoród | `Hungaroring98` | Yes | Config/TDF RFE |
| 14 | 1 September 2002 | Belgian Grand Prix | Circuit de Spa-Francorchamps | `2001_Spa` | Yes | Config/TDF RFE |
| 15 | 15 September 2002 | Italian Grand Prix | Autodromo Nazionale Monza | `Monza2006` | Yes | Config/TDF RFE |
| 16 | 29 September 2002 | United States Grand Prix | Indianapolis Motor Speedway | `Indianapolis2006` | Yes | Config/TDF RFE |
| 17 | 13 October 2002 | Japanese Grand Prix | Suzuka Circuit | `Suzuka98` | Yes | Config/TDF RFE |

---

## Track Selection Rationale

- **Imola (`2001_Imola` vs `Imola98`, `ImolaGP`, `Imola2006`):** `2001_Imola` and `Imola98` share identical 2010 `.mas` (31.6 MB), `.AIW`, and `.tdf` assets with the era-correct 1995–2005 *Variante Alta* chicane; `2001_Imola` was chosen for its 2001 F1 branding. `Imola2006` has the post-2005 tightened *Variante Alta*, and `ImolaGTL` (`ImolaGP`) is an older 2006 GTL conversion.
- **Unchanged-Layout Circuits (`Melbourne2006`, `Sepang2006`, `Interlagos2006`, `Silverstone2006`, `A1Ring2003`, `Indianapolis2006`):** Layouts were unchanged between 1999–2002 and 2003–2006, so the newest 2015 `F1 2006 Season Trackpack` builds were selected.
- **Pre-2003/2004 Layout Circuits (`MonteCarlo98`, `2001_Barcelona`, `MagnyCours98`, `Hungaroring98`, `2001_Spa`, `Suzuka98`):** Selected from `F1_1998` (2010–2011 builds) or `RMT\F1_2001` (identical 2010–2011 builds) to preserve pre-2003 Swimming Pool/Rascasse, sweeping La Caixa, pre-2003 Lycée, pre-2003 Hungaroring, pre-2004 Bus Stop, and pre-2003 single-apex 130R.
- **Era-Split Circuits:**
  - **Montreal:** `2001_Montreal` (1999–2001 pre-2002 hairpin) vs `Montreal2006` (2002 moved-back hairpin).
  - **Nürburgring:** `Nurburgring2001` (1999–2001 Castrol-S, native `RFE_SKY_BASIC.mas`) vs `Nuerburgring2006` (2002 Mercedes-Arena).
  - **Hockenheim:** `Hockenheim_RFE` (1999–2001 old forest layout, full native RFE) vs `Hockenheim2006` (2002 Tilke layout).
  - **Monza:** `Monza98` (1999 pre-2000 double-bend Rettifilo) vs `Monza2006` (2000–2002 tight Rettifilo).

---

## Removed / Archived Tracks (`_removed_tracks\`)

All unselected/duplicate/non-F1-99-02 track folders were moved out of `rFactor\GameData\Locations\` into `d:\Programlar\AntiGravity\rFChallange99-02\_removed_tracks\` (shared root assets `commonmaps.mas`, `RTS_commonmaps.mas`, `terrain.tdf`, `F1_1998\*.TGA`, and `Nurburgring2001\*.*` preserved in place):

- **Non-F1-99-02 / Other Mods:** `EasternCreekLaser`, `F1SR`, `ImolaGTL`, `LakeSuperiorRaceway`, `OranParkLiDAR`, `Ring_2007`, `Simraceway Tracks`, `Spa_1988`, `Toban`
- **From `F1_1998\` (14 folders):** `01_Melbourne`, `02_Interlagos`, `03_Argentina`, `04_Imola`, `05_Barcelona`, `07_Montreal`, `09_Silverstone`, `09_SilverstoneWET`, `10_A1Ring`, `10_A1RingWET`, `11_Hockenheim`, `13_Belgio`, `13_BelgioWET`, `15_Luxembourg`
- **From `RMT\F1_2001\` (13 folders):** `1-Melbourne`, `2-Sepang`, `3-Interlagos`, `6-A1Ring`, `7-Monaco`, `9-Europe`, `10-Magny-Cours`, `11-Silverstone`, `12-Hockenheim`, `13-Hungaroring`, `15-Monza`, `16-Indianapolis`, `17-Suzuka`
- **From `F1 2006 Season Trackpack\` (11 folders):** `01 - Bahrain`, `04 - Imola`, `06 - Spain`, `07 - Monaco`, `11 - France`, `13 - Hungary`, `14 - Turkey`, `16 - China`, `17 - Japan`, `Extra 1 - Spa Francorchamps 2005`, `Extra 1 - Spa Francorchamps 2005 (2007 Layout)`

---

## Track Surface Smoothing Audit (`.tdf` BumpAmp & BumpWavelen)

User feedback reported extreme bumpiness on **98 Belgium (`2001_Spa`)**, **98 Suzuka (`Suzuka98`)**, and **98 Monza (`Monza98`)**. Inspection of all 21 curated `.tdf` files revealed that the bumpiness was driven by aggressive `.tdf` surface parameters (high `BumpAmp` up to `0.044` and short `BumpWavelen` down to `2.0` m):

- **`2001_Spa.tdf`**: `RoadBumpAmp` `0.010` → `0.003`, `RoadBumpLen` `8.0` → `16.0`; `OLDB`/`rdax` (`0.010`/4.0m) → `0.003`/14.0m; `rdta` (`0.020`/3.0m) → `0.005`/14.0m.
- **`Suzuka_1998.tdf`**: Fixed `BumpWavelen=RoadBumpAmp` typo → `BumpWavelen=RoadBumpLen`; `RoadBumpAmp` `0.000` → `0.003`, `RoadBumpLen` `0.0` → `16.0`; `RumbleBumpAmp` `0.042` → `0.015`, `RumbleBumpLen` `2.0` → `4.0`; smoothed hardcoded road bump blocks (`rdax_slow` `0.016`/2.0m, `rdax_lite` `0.012`/4.0m, `rdax_heavy` `0.022`/4.0m, `bmp_4m` `0.012`/4.0m, `bmp_4m_big`/`rdt_4m` `0.032`/4.0m, `bmp_4m_sg` `0.044`/4.0m, `bmp_8m` `0.006`/8.0m) to `0.003`–`0.005` with `14.0`m wavelength.
- **`Monza98.tdf`**: `RoadBumpAmp` `0.007` → `0.003`, `RoadBumpLen` `9.0` → `16.0`; smoothed `bmpa` (`0.012`/3.0m), `bmpb` (`0.020`/4.0m), `bmpc` (`0.014`/7.0m), `rdax` (`0.011`/4.0m), `rdta` (`0.020`/6.0m) to `0.003`–`0.005` with `14.0`m wavelength.
- **Other curated `.tdf`s smoothed**:
  - `2001_Imola.tdf`: `RoadBumpAmp` `0.010` → `0.003`, `RumbleBumpAmp` `0.035` → `0.015`, `rdax`/`rdta` smoothed.
  - `2001_Montreal.tdf`, `Montreal2006.tdf`, `MonteCarlo_1998.tdf`, `Hungaroring_1998.tdf`, `MagnyCours_1998.tdf`, `Hockenheim_RFE.tdf`: `RoadBumpAmp` `0.010`–`0.011` → `0.003`, `rdax`/`rdta` smoothed.
  - `Interlagos2006.tdf`: `RoadBumpAmp` `0.014` → `0.003`, `RoadBumpLen` `10.0` → `16.0`.
  - `Melbourne2006.tdf`: `RoadBumpAmp` `0.009` → `0.002`, `RoadBumpLen` `10.0` → `16.0`.
  - `Indianapolis2006.tdf`: `RoadBumpAmp` `0.005` → `0.002`, `RoadBumpLen` `1.0` → `16.0`, `RumbleBumpAmp` `0.04` → `0.015`.
  - `A1Ring2003.tdf`, `Hockenheim2006.tdf`, `Monza2006.tdf`, `Nuerburgring2006.tdf`, `Nurburgring2001.tdf`, `Sepang2006.tdf`, `Silverstone2006.tdf`: `RoadBumpAmp` `0.007`–`0.011` → `0.002` (and `Hockenheim2006` `rdax`/`rdta` smoothed).
  - `2001_Barcelona.tdf`: unchanged (`RoadBumpAmp=0.001`, `RoadBumpLen=15.0`).
- **Mesh-vs-TDF note**: All three reported tracks (`2001_Spa`, `Suzuka98`, `Monza98`) had strong `.tdf` bumpiness rather than flat `.tdf`s; if any residual 3D `.gmt` mesh roughness remains on `Suzuka98` or `2001_Spa`, smoother-mesh alternatives (`2001_Suzuka` and `Spa2005`) are preserved in `_removed_tracks\`.

---

## Smooth vs. Bumpy Dual-Layout Structure (A/B Multiplayer Testing)

Every curated track now has two selectable layouts in rFactor 1 without duplicating any `.mas` files:

- **Smooth (Default in `F1 1999`–`F1 2002` & `Academy Challenge`):**
  - Folder: original track folder (e.g., `RMT\F1_2001\14-Spa\`)
  - `VenueName = F1 1999-2002 Trackpack (Smooth)`
  - Uses the smoothed `.tdf` (`RoadBumpAmp <= 0.003`, road `BumpAmp <= 0.005`, `BumpWavelen >= 13.0–18.0` m).
- **Bumpy — Original (`<Base>_Bumpy`):**
  - Folder: sibling `<SmoothDir>_Bumpy\` (e.g., `RMT\F1_2001\14-Spa_Bumpy\`)
  - `VenueName = F1 1999-2002 Trackpack (Bumpy - Original)`
  - `EventName = <SmoothEventName> [Bumpy]` and `TrackName = <SmoothTrackName> (Bumpy)`
  - `.tdf` isolation: `TerrainDataFile = <Base>_Bumpy.tdf` points to a local `.tdf` in the `_Bumpy` folder restored from `_backup_tracks_20261215\` (preserving original pre-smoothing `RoadBumpAmp`/`BumpAmp`/`BumpWavelen` — including `Suzuka98`'s original `BumpWavelen=RoadBumpAmp` & `0.044` bumps — while keeping RFE `Reaction=spray` and `Reaction=wetskid` active).
  - Zero `.mas` duplication: `<Base>_Bumpy.scn` adds `SearchPath=<SmoothRelDir>` so all `.mas`, `.tga`, and `.dds` assets are shared from the Smooth folder.
  - Note: `2001_Barcelona` already had `RoadBumpAmp=0.001` (`RoadBumpLen=15.0`), so `2001_Barcelona` and `2001_Barcelona_Bumpy` have identical road bumpiness.

---

## Trackpack Polish & Rules Fixes (`_backup_polish_20261215\`)

- **Wet Surface Grip (`.tdf`, all 42 tracks):** Standardized `RoadWetGrip = 0.74` across all 21 Smooth and 21 Bumpy `.tdf` files (sharpening wet-vs-dry braking/traction differentiation while preserving `Reaction=spray`, `Reaction=wetskid`, and Smooth vs Bumpy bumpiness isolation).
- **`.rfm` Rules & Networking (`rFactor\rFm\F1_Challenge.rfm`):**
  - `FreeSettings = 255` (enables tyre compound + steering lock + all standard setup adjustments).
  - `QualifyDuration = 10` across `DefaultScoring` and all 5 seasons (`Academy Challenge`, `F1 1999`–`F1 2002`).
  - Standardized pit lane speed limits across `DefaultScoring` and all 5 seasons: `NormalPitKPH = 80`, `QualPitKPH = 80`, `RacePitKPH = 100`.
  - Commented out dead ISI legacy endpoints (`Matchmaker`, `Matchmaker TCP/UDP Port`, `RaceCast Location`).
- **`.gdb` Fixes (all 42 tracks — Smooth & Bumpy):**
  - Fixed `RaceLaps`: `Hockenheim2006` (`60 -> 67`), `Suzuka98` (`51 -> 53`), `MagnyCours98` (`71 -> 72`); removed duplicate `RaceLaps=` keys in `2001_Barcelona` (kept `65`) and `Interlagos2006` (kept `71`).
  - Fixed `GarageDepth`: `MonteCarlo98` (`0.5 -> 2.0`), `Hockenheim2006` (added `GarageDepth = 2.0`).
  - Standardized pit lane speed limits (`NormalPitKPH = 80`, `QualPitKPH = 80`, `RacePitKPH = 100`, fixing `Indianapolis2006`'s `NormalPitKPH = 120`).
  - Fixed `"Curcuit"` → `"Circuit"` typo in `TrackName=` of `Sepang2006`, `Silverstone2006`, `Interlagos2006`, `Montreal2006`.
- **`.scn` `ClipPlanes` Fixes (Smooth & Bumpy):**
  - `Hungaroring98` (`600.00 -> 2500.00`), `2001_Montreal` / `MagnyCours98` / `Sepang2006` (`800.00 -> 2500.00`), and `Hockenheim_RFE` (`10000000.00 -> 5000.00`).

---

## Missing Tracks Root Cause & Default-Style Venue Restructure

### Root Cause Why Tracks (e.g. Brazil Interlagos) Were Missing in rFactor's Menu
1. **`VenueName` Buffer Overflow & Per-Venue Layout Limit:** `F1 1999-2002 Trackpack (Bumpy - Original)` was **41 characters** (exceeding rFactor 1's 31-char `VenueName` buffer) and both `Smooth` and `Bumpy` stuffed **21 layouts** into a single `VenueName` spanning multiple top-level folders, causing rFactor 1 to truncate/drop tracks such as `Interlagos2006` / `Interlagos2006_Bumpy`.
2. **Folder Nesting Depth (Depth 3 & 4):** Tracks from `F1 2006 Season Trackpack\*` and `RMT\F1_2001\*` were nested at depth 3 (`Locations\<Pack>\<Circuit>\<Layout>\<Layout>.gdb`) and `Hockenheim_RFE` at depth 4, whereas default rFactor 1 tracks live at **depth 2** (`Locations\<VenueDir>\<LayoutDir>\<Layout>.gdb`).
3. **Non-ASCII Bytes & Inconsistent `Filter Properties`:** `Interlagos2006.gdb` (`TELEFÓNICA`) and `Melbourne2006.gdb` (`©`) contained non-ASCII bytes, and `Filter Properties` differed across tracks (`F1_9902` only vs `RoadCourse 2005 SRGrandPrix OWChallenge F1_9902`).

### Restructured Default-Style Venues (All 17 Venues / 42 Layouts at Depth 2)

Every `.gdb` now lives at **depth 2** (`Locations\<VenueDir>\<LayoutDir>\<Layout>.gdb`), uses pure ASCII (`0` BOM, `0` non-ASCII bytes), standardized `Filter Properties = RoadCourse 2005 SRGrandPrix OWChallenge F1_9902`, `VenueName` <= 24 chars, `EventName` <= 16 chars, and updated `.scn` `SearchPath=`s:

| VenueName (`<= 24` chars) | Depth-2 Folder | Layouts (2 or 4 per venue) |
| :--- | :--- | :--- |
| `01 Australia - Melbourne` | `Melbourne2006\` | `Melbourne2006` (`1999-2002 Smooth`), `Melbourne2006_Bumpy` (`1999-2002 Bumpy`) |
| `02 Brazil - Interlagos` | `Interlagos2006\` | `Interlagos2006` (`1999-2002 Smooth`), `Interlagos2006_Bumpy` (`1999-2002 Bumpy`) |
| `03 San Marino - Imola` | `2001_Imola\` | `2001_Imola` (`1999-2002 Smooth`), `2001_Imola_Bumpy` (`1999-2002 Bumpy`) |
| `04 Spain - Catalunya` | `2001_Barcelona\` | `2001_Barcelona` (`1999-2002 Smooth`), `2001_Barcelona_Bumpy` (`1999-2002 Bumpy`) |
| `05 Austria - A1-Ring` | `A1Ring2003\` | `A1Ring2003` (`1999-2002 Smooth`), `A1Ring2003_Bumpy` (`1999-2002 Bumpy`) |
| `06 Monaco - Monte Carlo` | `F1_1998\` | `MonteCarlo98` (`1999-2002 Smooth`), `MonteCarlo98_Bumpy` (`1999-2002 Bumpy`) |
| `07 Canada - Montreal` | `Montreal\` | `2001_Montreal` (`1999-2001 Smooth`), `2001_Montreal_Bumpy` (`1999-2001 Bumpy`), `Montreal2006` (`2002 Smooth`), `Montreal2006_Bumpy` (`2002 Bumpy`) |
| `08 Europe - Nurburgring` | `Nurburgring2001\` / `Nuerburgring2006\` | `Nurburgring2001` (`1999-2001 Smooth`), `Nurburgring2001_Bumpy` (`1999-2001 Bumpy`), `Nuerburgring2006` (`2002 Smooth`), `Nuerburgring2006_Bumpy` (`2002 Bumpy`) |
| `09 France - Magny-Cours` | `F1_1998\` | `MagnyCours98` (`1999-2002 Smooth`), `MagnyCours98_Bumpy` (`1999-2002 Bumpy`) |
| `10 Britain - Silverstone` | `Silverstone2006\` | `Silverstone2006` (`1999-2002 Smooth`), `Silverstone2006_Bumpy` (`1999-2002 Bumpy`) |
| `11 Germany - Hockenheim` | `Hockenheim_RFE\` / `Hockenheim2006\` | `Hockenheim_RFE` (`1999-2001 Smooth`), `Hockenheim_RFE_Bumpy` (`1999-2001 Bumpy`), `Hockenheim2006` (`2002 Smooth`), `Hockenheim2006_Bumpy` (`2002 Bumpy`) |
| `12 Hungary - Hungaroring` | `F1_1998\` | `Hungaroring98` (`1999-2002 Smooth`), `Hungaroring98_Bumpy` (`1999-2002 Bumpy`) |
| `13 Belgium - Spa` | `2001_Spa\` | `2001_Spa` (`1999-2002 Smooth`), `2001_Spa_Bumpy` (`1999-2002 Bumpy`) |
| `14 Italy - Monza` | `F1_1998\` / `Monza2006\` | `Monza98` (`1999 Smooth`), `Monza98_Bumpy` (`1999 Bumpy`), `Monza2006` (`2000-2002 Smooth`), `Monza2006_Bumpy` (`2000-2002 Bumpy`) |
| `15 USA - Indianapolis` | `Indianapolis2006\` | `Indianapolis2006` (`2000-2002 Smooth`), `Indianapolis2006_Bumpy` (`2000-2002 Bumpy`) |
| `16 Malaysia - Sepang` | `Sepang2006\` | `Sepang2006` (`1999-2002 Smooth`), `Sepang2006_Bumpy` (`1999-2002 Bumpy`) |
| `17 Japan - Suzuka` | `F1_1998\` | `Suzuka98` (`1999-2002 Smooth`), `Suzuka98_Bumpy` (`1999-2002 Bumpy`) |

---

## 19-Character `.gdb` Basename Limit Fix (`_B` Suffix) & Two-Group `VenueName`

- **Root Cause:** rFactor 1 enforces a strict **19-character (`char[20]` null-terminated)** limit on `.gdb` scene basenames. Every layout with a `>= 20`-char `_Bumpy` basename (`Nuerburgring2006_Bumpy` 22, `Indianapolis2006_Bumpy` 22, `Nurburgring2001_Bumpy` 21, `Silverstone2006_Bumpy` 21, `Hockenheim2006_Bumpy` 20, `Hockenheim_RFE_Bumpy` 20, `Interlagos2006_Bumpy` 20, `2001_Barcelona_Bumpy` 20) was silently dropped from the track menu, while `<= 19`-char layouts appeared.
- **Fix:** Shortened all 21 `_Bumpy` folders, `.gdb`/`.scn`/`.aiw`/`.cam`/`.tdf`/image basenames, `.gdb` block headers, `SearchPath=`s, and `F1_Challenge.rfm` global `SceneOrder` entries to **`<Base>_B`** (max basename length across all 42 `.gdb`s is now **18 characters**).
- **Reorganized `VenueName`:**
  - `F1 99-02 Smooth` (15 chars, 21 chronological tracks `01 Melbourne (99-02)` .. `17 Suzuka (99-02)`)
  - `F1 99-02 Bumpy` (14 chars, 21 chronological tracks `01 Melbourne (99-02) [B]` .. `17 Suzuka (99-02) [B]`)

---

## `Hockenheim_RFE` Texture Fix & Deep Track Bug Hunt

- **Root Cause (`Hockenheim_RFE` / `Hockenheim_RFE_B`):** `Error loading texture RFEWETGROOVEHOCKENHEIM_RFE for material RT_WETGROOVE_15` and `RFESKIDWET` for `RT_WETSKID_09` / `RT_WETSKID_02` came from `Hockenheim_RFE.tdf` Reaction Table (`RT_`) entries (`Reaction=wetgroove` / `Reaction=wetskid`). rFactor 1's `.tdf` Reaction Table loader searches `MASFile=` archives and `GameData\Locations\` (`SearchPath=.`), not loose `.TGA` files in nested layout subfolders.
- **Deep Bug Hunt (all 42 `.scn`s, `.tdf`s, `.gdb`s, `.aiw`s, `.cam`s, and `.mas` archives):**
  - All 42 `.scn` `SearchPath=` entries resolve to existing directories (`0` broken).
  - All 42 `.tdf`s' `Tex=` references were checked against `Locations\commonmaps.mas` (41 entries), track `.mas` archives, and `Locations\` root: **only 2 tracks** had loose-only `.tdf` `Tex=` textures not in any `.mas` or `Locations\`: `Hockenheim_RFE` (`RFESKIDWET.TGA`, `RFEwetgrooveHockenheim_RFE.TGA`) and `Montreal2006` (`montSKIDDRY.tga`, `montGROOVEDRY.tga`).
  - **Fix Applied:** Copied `RFESKIDWET.TGA`, `RFEwetgrooveHockenheim_RFE.TGA`, `montSKIDDRY.tga`, and `montGROOVEDRY.tga` into `GameData\Locations\` (and into `Hockenheim_RFE_B\` / `Montreal2006_B\`), resulting in **0 unresolved `.tdf` `Tex=` references** across all 42 tracks.
  - **Minor Cosmetic Note:** `2001_Barcelona`, `2001_Imola`, `2001_Montreal`, `2001_Spa` (and their `_B` variants) have `*_loading.jpg` but no `mini.tga`/`Thmb.tga` track map preview icons (non-fatal).

---

## Interlagos 50% Surface & Championship Grid Fixes (`_backup_20261218\`)

- **Interlagos Smooth (`Interlagos2006.tdf`) = Exact 50% of Bumpy (`Interlagos2006_B.tdf`):**
  - `RoadBumpAmp`: `0.003 -> 0.007` (exact 50% of `Interlagos2006_B.tdf` `0.014`), `RoadBumpLen`: `16.0 -> 14.0` (vs Bumpy `10.0`).
  - `rdax,roada`: `BumpAmp=0.005 -> 0.0105` (exact 50% of Bumpy `0.021`), `BumpWavelen=14.0` (vs Bumpy `8.0`).
  - `rdta,road_tar`: `BumpAmp=0.005 -> 0.0125` (exact 50% of Bumpy `0.025`), `BumpWavelen=14.0` (vs Bumpy `6.0`).
  - Preserved `RoadWetGrip = 0.74`, `Reaction=spray`, `Reaction=wetskid`.
- **Championship Missing Cars / Drivers Diagnosis & `.rfm` Fix:**
  - **Root Cause:** `UserData\Alperen KISI\F1_Challenge.cch` showed `[CAREERSEASON]` had `GAMEOPT_opponents=19` (19 AI + 1 player = 20 cars, dropping 2 cars from the 22-car grid!), permitted because `F1_Challenge.rfm` had `Min Championship Opponents = 5` (and `Max Opponents = 29`, plus `EntryFee = 300` vs `StartingMoney = 100`). All 88 `.veh`s (`Classes`, `PitGroup`, `Driver`) and all 42 `.aiw`s (`Grid >= 24`, `PitTeams >= 12`) were already complete.
  - **Fix (`rFactor\rFm\F1_Challenge.rfm`):** Set `Max Opponents = 21` and `Min Championship Opponents = 21` (enforces full 22-car grid in every new Championship), and `EntryFee = 0` across `F1 1999`–`F1 2002`. *(Note: Existing saved `.cch` seasons retain their saved `GAMEOPT_opponents=19`; start a New Championship or set Opponents to 21 in-game.)*

---

## Track Preview Icons (`*mini.tga` & `*Thmb.tga`)

- Copied era-accurate `mini.tga` and `Thmb.tga` preview icons from `_removed_tracks\F1_1998\` (`Barcelona98`, `Imola98`, `Montreal98`, `Spa98`) into all 8 layout folders for the 4 RMT 2001 tracks (`2001_Barcelona`, `2001_Imola`, `2001_Montreal`, `2001_Spa`, both Smooth and `_B` variants; 16 files added).
- Verified all **42/42** curated track layouts now have both `*mini.tga` and `*Thmb.tga` preview icons (`0` missing).

---

## v3.0 Rain Physics & Visual Patch (`_backup_v30_20261222\`)

- **Applied Track Patch Files (`rFChallenge99-02_RainPhysicsVisual_Patch.zip`):**
  - Extracted 43 `.tdf`s (`terrain.tdf` + 42 tracks), 40 `.scn`s (`CLOUDRNY` / `CLOUDSNY` dynamic rain/cloud sky), and 4 root `.tga`s (`F1C_RAINSPRAY.TGA`, `F1C_SKIDWET.TGA`, `RFEWETGROOVE.tga`, `RFE_RACEGROOVE.TGA` in `GameData\Locations\`).
  - Verified **0 regressions** to Smooth vs `_B` `.tdf` bumpiness isolation (`Interlagos2006.tdf` remains 50% of `Interlagos2006_B.tdf`), `SearchPath=`, `MASFile=`, or `ClipPlanes`; `RoadWetGrip` is now `0.70` across all 42 `.tdf`s.
- **Bug Found & Fixed (`RAINDROP.DDS`):** The 40 patched `.tdf`s changed `Reaction=rain Tex=` to `RAINDROP.DDS`, which only existed in `Hockenheim_RFE\`. Copied `RAINDROP.DDS` (87,508 B) into `GameData\Locations\` so all 42 tracks resolve `Tex=` cleanly (`0` unresolved).
- **Version 3.0 (`rFactor\rFm\F1_Challenge.rfm`):** Updated `Mod Name = F1 Challenge 99-02 v3.0`.
