# Roadmap

Milestones build on each other; M0/M1 are complete in this repository. Names in
*italics* reference original game classes recovered from the IL2CPP metadata
(see [PORTING_ANALYSIS.md](PORTING_ANALYSIS.md)).

## M0 — Scaffold (done)

- [x] Unity 2022.3.62f2 project (exact engine match to the original), settings and
      `.meta` files generated and validated by script
- [x] CI: game-ci EditMode tests + Windows x64 build, quiet until the license secret
      is configured
- [x] Docs, legal guardrails (`.gitignore` keeps all Maleo content out), MIT code license

## M1 — Vertical slice (done)

- [x] Native bus: 6-wheel physics, automatic gearbox + manual override, engine braking,
      RPM governor, speed limiter, reverse from standstill (*BUSSIDEVPCarController*)
- [x] Doors with driving interlock, turn signals, horn, headlights (*BUSSIDVehicleAudio*)
- [x] Chase / driver / bumper cameras (*BUSSIDVehicleCameraController*)
- [x] Keyboard/mouse + gamepad input (*BUSSIDVehicleStandardInput*)
- [x] Procedural ring road, 8 halts, depot + fuel pump; left-hand traffic, left doors
- [x] Route loop: alighting/boarding, per-passenger fares, day summary
      (*BUSSIDPSInfo*, *BUSSIDPSCompletedTrip*, *BUSSID_lastFarePayment_*)
- [x] Fuel economy; day/night cycle; save/load; EN + ID HUD; 19 EditMode unit tests

## M2 — Original assets in the Windows build

- [ ] Extract the bus fleet and liveries from the game data (base_assets levels /
      sharedassets) via `tools/extract-assets.ps1`
- [ ] Material mapping guide: extracted PNG atlases → Standard-shader materials
- [ ] Replace the procedural bus with an extracted model (drop-in `Content/` prefab
      recipe; procedural body stays as the fallback)
- [ ] FMOD `.bank` note: pull bus/engine sounds with fsbext/FMOD tools and swap the
      synthesized clips in `BusAudio` for real ones (config flag)

## M3 — Real worlds

- [ ] Rebuild one original map from extracted mesh/texture packs (`d_bali` is the
      smallest — 116 objects; `default` = Kebun Raya Bogor is the flagship)
- [ ] Scene-builder script that places extracted OBJs using the bundle's
      `GameObject`/`Transform` typetrees (`gameobjects.txt` + `manifest.json` from the
      extractor)
- [ ] Navigation for AI later: driveable road graph extracted from road meshes

## M4 — Player-facing structure

- [ ] Main menu + garage + livery painter (the original's `BUSSID_Favorites`,
      `BUSSID_Accessories`, `BUSSID_SelectedBusId` flow)
- [ ] Multiple routes selectable from the world's halt graph
- [ ] Settings menu (language, audio, camera sensitivity, key rebinding)

## M5 — Living world

- [ ] Traffic AI on the road graph (*NetworkVehicleController*,
      *NetworkVehiclesOverlapController*)
- [ ] Pedestrians at and around halts (*BUSSIDVehicleParticle* ambient systems)
- [ ] Weather: rain + lightning already have original classes (*BUSSIDRain*,
      *BUSSIDLightning*) to mirror

## M6 — Economy depth

- [ ] Day/expenses/taxi fleet management (repair costs, driver income)
- [ ] Full trip log with the original's counters (*BUSSIDPSCompletedTrip* pattern)

## M7 — Release engineering

- [ ] Switch CI to IL2CPP (matches the original backend) + `windows-il2cpp` customImage
- [ ] Crash reporting, versioned releases from GitHub Actions, itch.io/Steam page if
      it grows beyond a study project — with an asset-clearing review of the legal
      position first (this port ships **no** Maleo content)

## Stretch

- Local co-op split screen? Mod loader for BUSSID community liveries (the
  `BUSSIDFolder` classes suggest the original has a file-based modding convention —
  a Windows mod loader could read the same layout)
