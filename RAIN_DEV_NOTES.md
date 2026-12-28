# Rain & Spray Development Notes

## Active Game Folder
- **Historical working test folder:** `C:\Users\omerf\Downloads\rFChallenge99-02_Friends_v2.1.0.2\rFChallenge99-02\rFChallenge99-02_v2\rFactor`
- Note: `v2.1.0` was the legacy copy; edits were applied inside **`v2.1.0.2`** (and are now maintained in `oyun/rFChallenge99-02_v2/rFactor`).

## Hot-Reload Test Results (Verified)
- **No need to close the game!**
- `Reaction=spray` changes in `.tdf` files:
  - Do **not** take effect mid-session (Garage / Restart Session / Restart Weekend).
  - Take effect **immediately** when returning to the Main Menu and reloading the track (without restarting rFactor).
- To disable native TDF spray completely (when using the `d3d9.dll` + `F1CSpray.ini` renderer), comment out the line with `//F1CSPRAY_OFF Reaction=spray ...` instead of setting `Max=0`.

## Spray File Layout
- **Texture:** `rFactor\GameData\Locations\F1C_RAINSPRAY.TGA` (`ModData\F1_Challenge\Vehicles\RAINSPRAY.TGA` is also present)
- **Global TDF:** `rFactor\GameData\Locations\terrain.tdf`
- **Track-Specific TDFs:** Every track has its own `.tdf` file referenced from its `.gdb` (`TerrainDataFile = ...`).
  - Primary iteration track: `rFactor\GameData\Locations\2001_Barcelona\2001_Barcelona_B\2001_Barcelona_B.tdf`
  - Once finalized, spray settings must be propagated across all track `.tdf` files and `terrain.tdf`.

## Reference Native Spray Parameters (Baseline)
```ini
Reaction=spray Tex=F1C_RAINSPRAY.TGA Max=6144 Pixel=NoReduceDetail Scale=(1.5,.7,2.6) Growth=(2.4,1.15,3.2) GrowthVel=(.068,.055,.36) Power=.16 RampSpeed=48 OffsetVel=.1 ASDEnvelope=(.35,1.15,2.3) DestBlend=InvSrcAlpha SrcBlend=SrcAlpha
```

### Parameter Reference
- `Scale=(x,y,z)`: Initial particle size
- `Growth=(x,y,z)`: Size growth from start to end
- `GrowthVel=(x,y,z)`: Additional velocity-scaled growth
- `Power`: Growth curve exponent
- `RampSpeed`: Below this speed, spray opacity ramps down
- `OffsetVel`: Initial velocity-aligned offset relative to the car
- `ASDEnvelope=(Attack, Sustain, Decay)`: Particle lifetime / fade envelope

## Status
- `2001_Barcelona_B.tdf` was used for rapid main-menu reload iteration before propagating the final rain spray and `F1CSpray.ini` / `d3d9.dll` setup across all 43 `.tdf` files.
