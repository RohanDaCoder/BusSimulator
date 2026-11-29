# Porting Analysis — Bus Simulator Indonesia 4.7.1 → Windows

This document records what the original game package actually contains (all numbers
were measured, not estimated), and the reasoning behind the porting strategy used in
this repository. Raw tool outputs are archived in [docs/analysis/](analysis/).

## 1. Package identity

| Property | Value |
| --- | --- |
| Game | Bus Simulator Indonesia (BUSSID) |
| Package | `com.maleo.bussimulatorid` |
| Version | 4.7.1 (versionCode 2006550) |
| Source file | `BusSimulatorIndonesia_4.7.1.xapk`, 915,100,004 bytes |
| SHA-256 | `72d48d897c103c69ea871332019da95fb5882b7e3cfe4d2a05a1d5692d304ce4` |
| min/target SDK | 24 / 36 |
| Signing | Maleo (RSA), schemes v1 + v2 + v3, certificate valid 2017-03-19 → 2067-03-07 |

The XAPK is a zip of split APKs (Play Asset Delivery layout). Sizes measured from the
manifest and entries:

| Split | Size | Content |
| --- | --- | --- |
| `com.maleo.bussimulatorid.apk` | 15.5 MB | base APK: manifest, Java classes, ad SDKs |
| `config.arm64_v8a.apk` | 106.5 MB | native libraries (ARM64 only) |
| `base_assets.apk` | 489.7 MB | Unity player data: `assets/bin/Data/*` (globalgamemanagers, levels, sharedassets, thousands of serialized files + `.resource` streams) |
| `default.apk` | 147.8 MB | AssetBundle `assets/assetpack/default` (base map content) |
| `d_jateng.apk` | 136.5 MB | AssetBundle — Central Java map |
| `d_jatim.apk` | 7.7 MB | AssetBundle — East Java map |
| `d_sumatera.apk` | 6.6 MB | AssetBundle — Sumatra map |
| `d_sulawesi.apk` | 2.5 MB | AssetBundle — Sulawesi map |
| `d_bali.apk` | 1.7 MB | AssetBundle — Bali map |
| `d_kalimantan.apk` | 0.6 MB | AssetBundle — Kalimantan map |

## 2. Engine

Identified from `assets/bin/Data/globalgamemanagers` and the bundle headers:

- **Unity 2022.3.62f2 LTS**, IL2CPP scripting backend, metadata version 31
- FMOD audio (`libfmod.so`, `libfmodstudio.so`), Burst (`lib_burst_generated.so`),
  Firebase, Crashlytics, Facebook SDK, InMobi/Google ad SDKs in the Java layer

## 3. Where the game logic lives — the decisive finding

The Java layer is almost entirely third-party: 19,559 top-level classes and 205,457
methods across 4 DEX files, of which `com.google` is 7,084 classes / 52,592 methods,
`androidx` 2,649 / 30,654, `com.inmobi` (ads) 1,423 / 6,215, while `com.unity3d` is
only 153 classes. The game itself is C# compiled to ARM64 machine code:

| Artifact | Size | SHA-256 |
| --- | --- | --- |
| `libil2cpp.so` | 70,048,712 bytes | `54774ce5…4ca75` |
| `global-metadata.dat` | 14,943,696 bytes | `dd8d0c39…ab3a3` |

The IL2CPP metadata inventory (from the REA global-metadata reader, see
[analysis/rea_il2cpp_full.json](analysis/rea_il2cpp_full.json)):

| Section | Count |
| --- | --- |
| Methods | 114,526 |
| Types | 18,164 |
| Fields | 82,535 |
| Parameters | 113,081 |
| Properties | 21,286 |
| Events | 1,316 |
| String literals | 22,225 |
| Images (assemblies) | 131 |

Recoverable original class names include
`BUSSIDEVPCarController`, `BUSSIDVehicleAudio`, `BUSSIDVehicleCameraController`,
`BUSSIDVehicleStandardInput`, `BUSSIDVehicleParticle`, `BUSSIDVehicleVisualEffects`,
`VehicleController`, `VehicleImpactController`, `GameModeBUSSID`, `BUSSIDPSInfo`,
`BUSSIDPSCompletedTrip`, `BUSSID_lastFarePayment_`, `BUSSID_routeStartTime_`.
Those names are the blueprint for the C# classes in this port (`BusController`
+ `BusAudio` + `ChaseCameraController` + `InputReader` cover the four vehicle
controllers; `PassengerEconomy` covers the fare/trip counters).

**The entire game simulation exists only as ARM64 machine code.** There is no IL, no
C# source, and no x86/x64 binary anywhere in the 915 MB package. (The full name inventory
— 18 MB of class/method/field names — is archived as
[analysis/rea_il2cpp_summary.json.gz](analysis/rea_il2cpp_summary.json.gz).)

## 4. Why not...?

| Option | Verdict | Reason |
| --- | --- | --- |
| **WSA (Windows Subsystem for Android)** | Rejected | Microsoft retired WSA in March 2025; it is a dead platform, and it is an emulation layer, not a port. |
| **Emulator wrapper** | Rejected | Explicitly out of scope (native implementation required). Same failure: it ships the Android game, not a Windows game. |
| **Binary translation / ARM→x64 recompiler** | Rejected | No x64 IL2CPP binary exists in the package. Recompiling `libil2cpp.so` would need Unity's build pipeline with the original project, which only Maleo has. |
| **Unity player + original ARM64 IL2CPP** | Rejected | A Windows Unity player cannot load Android IL2CPP game assemblies. |
| **Native Unity-for-Windows rebuild** | **Chosen** | The game is a Unity 2022.3.62f2 title; rebuilding the gameplay natively in the same Unity version gives real Windows software, asset compatibility, and full control. |

## 5. What the native rebuild can reuse from the package

Conveniently, almost everything except code is reusable, because the bundles are
version-matched:

- The asset packs are **UnityFS AssetBundles built by the very same editor,
  2022.3.62f2** (verified from the `UnityFS` headers). The `default` pack alone holds
  240,070 GameObjects, 31,165 meshes and 53 textures (Kebun Raya Bogor, Tol Merak,
  Bangkalan, Sumedang, Racing City...); the `d_*` packs contain the regional maps.
- `base_assets.apk` carries classic Unity player data (`globalgamemanagers`, `levelN`,
  `sharedassetsN.assets` + `.resource` streams), readable by UnityPy for extraction.
- Audio is FMOD (`.bank` files inside the data) — extraction note in
  [ASSET_EXTRACTION.md](ASSET_EXTRACTION.md).

The extraction pipeline in `tools/` turns these into PNG / OBJ / WAV / JSON for the
Windows project. Everything extracted stays local and gitignored.

## 6. Porting approach (this repository)

- **Engine:** Unity 2022.3.62f2 LTS for Windows — asset-path parity with the original.
- **Gameplay:** rewritten natively in C# from the recovered class inventory: bus
  physics, drivetrain, doors + interlock, fares, route/fuel economy, day/night, HUD.
- **Assets:** zero committed assets; everything procedural for the vertical slice, with
  a local, gitignored pipeline to import the original game's own assets.
- **CI:** GitHub Actions (game-ci) runs the EditMode tests and produces the Windows
  x64 build artifact; the default Mono backend matches the default game-ci image, with
  a documented switch to IL2CPP (the original's backend) — see
  [CI_BUILD.md](CI_BUILD.md).
- **Reproducibility:** the analysis outputs and the generator/validator script used for
  this project's scene/material/meta files are archived in this repository.

## 7. Tooling used for the analysis

- **apkscope** 0.13.0 (official binary, SHA-256 verified against the GitHub release):
  package info, security scan, size/layout, base APK stats — outputs in
  [analysis/](analysis/).
- **REA (rea-agents) 6.10.1**: IL2CPP `global-metadata.dat` inventory with the
  libil2cpp.so evidence chain — [analysis/rea_il2cpp_full.json](analysis/rea_il2cpp_full.json).
- **UnityPy 1.25.4**: bundle structure verification and the extraction worker
  (`tools/extract_assets.py`).
- Analysis date: 2026-11-29.
