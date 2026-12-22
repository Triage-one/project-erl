# In-Game Test Checklist — rFactor F1 Challenge (1999–2002)

Use this step-by-step checklist with your friends to verify every fix and multiplayer feature in-game.

---

## 1. Track Menu & Smooth vs Bumpy (`_B`) Visibility
- **Where:** Track Selection menu -> `F1 99-02 Smooth` and `F1 99-02 Bumpy`.
- **Test:** Confirm all **21** circuits appear under **both** `F1 99-02 Smooth` and `F1 99-02 Bumpy` (including `11 Hockenheim Old (99-01)`, `11 Hockenheim New (02)`, `10 Silverstone`, `08 Nurburgring (99-01)` & `(02)`, `04 Catalunya`, `02 Interlagos`, `15 Indianapolis`).
- **Pass Criteria:** Every venue lists all 21 tracks; no circuits missing.

## 2. Old Hockenheimring Dry + Wet Zero-Error Test
- **Where:** `F1 99-02 Smooth` -> `11 Hockenheim Old (99-01)` (`Hockenheim_RFE`), and `F1 99-02 Bumpy` -> `11 Hockenheim Old (99-01) [B]` (`Hockenheim_RFE_B`).
- **Test:** Load a Dry Practice session, then a Wet/Rain session (drive 2+ laps on each).
- **Pass Criteria:** **Zero** popup errors for `RFEWETGROOVEHOCKENHEIM_RFE` (`RT_WETGROOVE_15`) or `RFESKIDWET` (`RT_WETSKID_09` / `RT_WETSKID_02`); wet groove and spray render normally.

## 3. Hungaroring Rain Temperature Window Test (Inter / Wet / Monsoon)
- **Where:** `12 Hungaroring (99-02)` with RFE Weather set to Rain (`Wet` / `Overcast & Rain`).
- **Test:** Drive 3–5 laps at race pace on **Intermediate**, **Wet**, and **Monsoon** tyres while watching tyre temps (HUD / GID).
- **Pass Criteria:**
  - **Intermediate:** Stabilizes near `~70–82°C` (target `78°C`), not `95°C+`.
  - **Wet:** Stabilizes near `~55–68°C` (target `62°C`), not `95°C+`.
  - **Monsoon:** Stabilizes near `~45–58°C` (target `52°C`), noticeably cooler than Wet.

## 4. Drying-Line Overheat Test
- **Where:** Any track transitioning from Wet to Drying (or a Dry track on `Wet` / `Monsoon` tyres).
- **Test:** Stay out on **Wet** or **Monsoon** tyres for 2–3 laps on a dry racing line.
- **Pass Criteria:** Tyre temperatures climb rapidly above `85–95°C+`, grip drops noticeably (`GripTempPress` overheat curve), and **Soft/Hard** slicks become faster once the dry line forms.

## 5. Slicks-in-Rain Grip Test (58% Wet Grip Reduction)
- **Where:** Any track in full Rain (`RFEWeather` Wet).
- **Test:** Leave pits on **Soft** or **Hard** dry tyres and attempt braking/cornering.
- **Pass Criteria:** Severe aquaplaning/wheelspin (`WetLatLong` reduced by 58% to `~0.42–0.46`); significantly slower and more treacherous than **Intermediate**, **Wet**, and **Monsoon** — while on a **Dry** track Soft/Hard retain 100% original grip.

## 6. 4-Compound Visual Tread Swap Test (`RFETire`)
- **Where:** Garage + Trackside/Swingman camera on any 1999–2002 car (test both a Bridgestone car e.g. 1999/2000 and a Michelin car e.g. 2001/2002).
- **Test:** Switch compounds in garage between `Soft`/`Hard`, `Intermediate`, `Wet`, and `Monsoon` and view the car on track.
- **Pass Criteria:**
  - `Soft` / `Hard`: Smooth grooved dry slick (`t*a.GMT`) with **no** overlapping wet tread.
  - `Intermediate`: Distinct Intermediate tread (`t*aI.GMT`).
  - `Wet`: Full Wet tread (`t*aW.GMT`).
  - `Monsoon`: Deep Monsoon tread (`t*aM.GMT`).

## 7. Per-Team Engine Sound Test
- **Where:** Garage / On-track onboard + external camera.
- **Test:** Load 3–4 different teams in the same year (e.g. `Ferrari`, `McLaren`, `Arrows`, `Sauber` in 2001).
- **Pass Criteria:** Each team plays its own distinct engine note (`<Y>_<Team>_sounds.sfx`) rather than everyone sharing Ferrari's sound.

## 8. Smooth vs `_B` Bumpy Track A/B Test
- **Where:** `2001_Spa` vs `2001_Spa_B`, `Suzuka98` vs `Suzuka98_B`, and `Monza98` vs `Monza98_B`.
- **Test:** Drive 2 laps on the Smooth version, then 2 laps on the `[B]` Bumpy version.
- **Pass Criteria:** Smooth version has noticeably calmer FFB/suspension over high-speed straights and kerbs; `[B]` version reproduces the original rough/bumpy surface.

## 9. Equal-Physics Multiplayer Parity & Dedicated Server RFE Sync Test
- **Where:** `rFactor Dedicated.exe` hosting a multiplayer session with 2+ players in different teams (e.g. `Ferrari` vs `Minardi` vs `Arrows` in the same year).
- **Test:**
  1. Compare top speed, acceleration, braking, and lap times across different teams in the same year.
  2. Set `RFEWeather` to Rain (`Random` or `Scripted`) and verify all clients see rain/spray (enforced by `RFEWeatherMinimumFXSettings = 2`) and stay synced with zero mismatches or `RaceCast` hangs.
- **Pass Criteria:** All 22 cars in a season have identical physics (`F1_Y_Std.hdv` / `F1_Y_Std_engine.ini`), identical tyre wear/grip, zero join mismatches, and synced RFE weather/rain visuals for all clients.
