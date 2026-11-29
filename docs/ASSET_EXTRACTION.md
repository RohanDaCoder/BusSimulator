# Asset Extraction

How to pull the original game's assets out of your XAPK and into the Windows project.
The pipeline was tested against the real 4.7.1 XAPK (915,100,004 bytes) — verified
outputs: 1024×1024 PNG textures, OBJ meshes, MonoBehaviour typetree JSON, object
name lists.

> **Legal:** run this only on your own legally obtained copy of the game, for personal
> study and interoperability. Output lands in `Assets/_BusSim/Content/`, which is
> **gitignored** — game assets must never be committed to this repository.

## Prerequisites

- Windows PC with PowerShell (the wrapper also works under pwsh on Linux/macOS with
  trivial changes)
- Python 3.9+ on PATH (or the `py` launcher) — the wrapper installs UnityPy on first run

## 1. See what's inside

```powershell
.\tools\extract-assets.ps1 -XapkPath C:\Downloads\BusSimulatorIndonesia_4.7.1.xapk -ListPacks
```

Verified output for 4.7.1:

```
com.maleo.bussimulatorid.apk (15.5 MB): player data (assets/bin/Data)
config.arm64_v8a.apk (106.5 MB): no game assets      # ARM64 native libraries
d_bali.apk (1.7 MB): asset packs: d_bali
d_jateng.apk (136.5 MB): asset packs: d_jateng
d_kalimantan.apk (0.6 MB): asset packs: d_kalimantan
default.apk (147.8 MB): asset packs: default
base_assets.apk (489.7 MB): player data (assets/bin/Data)
d_jatim.apk (7.7 MB): asset packs: d_jatim
d_sulawesi.apk (2.5 MB): asset packs: d_sulawesi
d_sumatera.apk (6.6 MB): asset packs: d_sumatera
```

The asset packs are **UnityFS AssetBundles built by Unity 2022.3.62f2** — the exact
version of this project. `default` is the base map content (measured: 240,070
GameObjects, 31,165 meshes, 53 textures — Kebun Raya Bogor, Tol Merak/Cikampek,
Bangkalan, Sumedang, Racing City...), the `d_*` packs are regional maps.

## 2. Count before you dump (recommended)

`default` alone has half a million objects. Start with an inventory, and extract from
the small packs first:

```powershell
.\tools\extract-assets.ps1 -XapkPath .\game.xapk -Packs d_bali -Inventory
.\tools\extract-assets.ps1 -XapkPath .\game.xapk -Packs d_bali             # 116 objects, ~2.5 MB
.\tools\extract-assets.ps1 -XapkPath .\game.xapk -Packs default -Types tex -Limit 50
```

Worker options (also usable directly: `python tools/extract_assets.py --help`):

| Option | Meaning |
| --- | --- |
| `-Packs a,b` | only these asset packs (default: all) |
| `-Types tex,mesh,audio,text,mono,objects` | what to export |
| `-Limit N` | cap exports per input (great for a first look) |
| `-IncludeData` | also process `base_assets.apk` player data (`levelN`, `sharedassetsN`, `globalgamemanagers*`) |
| `-DataAll` | with `-IncludeData`: every serialized file (thousands, slow — hash-named files) |
| `-Inventory` | only object counts per type |
| `-OutDir` | output root (default `Assets/_BusSim/Content`) |

Output layout:

```
Assets/_BusSim/Content/
  <pack>/textures/    Name_pathid.png     (PIL-exported PNGs)
  <pack>/meshes/      Name_pathid.obj     (OBJ text)
  <pack>/audio/       Name.wav            (when AudioClips are present)
  <pack>/text/        Name.bin            (TextAssets)
  <pack>/monobehaviour/ Name.json         (typetrees, when present)
  <pack>/gameobjects.txt                  (all GameObject names)
  manifest.json                           (what came from where, failures)
  inventory.json                          (counts per type)
```

Audio note: BUSSID uses **FMOD** — most sounds live in `.bank` files inside the player
data, not as `AudioClip` objects. The extractor exports AudioClips when found; for FMOD
banks use FMOD Studio / fsbext separately and drop the results into `Content/audio`.

## 3. Use the assets in the Unity project

1. Extract into `Assets/_BusSim/Content/...` (the default) while the project is open —
   Unity imports PNGs and OBJs automatically.
2. Textures: Unity re-encodes on import; the Android atlases (often ASTC) import fine
   in the editor, but check "Override for Standalone → DXT" in the texture import
   settings for shipping builds.
3. Meshes: OBJs lose their materials; assign the extracted atlas texture to a material
   manually.
4. Buses and liveries are expected in the player data (`-IncludeData`) — the community
   maps (asset packs) hold world geometry. Use `-DataAll` when you want to sweep
   everything (slow, GBs — point `--out` at a scratch disk first, cherry-pick, then copy
   winners into `Content/`).
5. The procedural bus remains the guaranteed-to-build fallback; swap-in is a prefab
   experiment, not a requirement — see [ROADMAP.md](ROADMAP.md) M2.

## 4. Direct use of AssetBundles (advanced)

Because the packs are version-matched (2022.3.62f2), you can also load a pack bundle
directly in the editor for inspection — copy `assets/assetpack/<name>` out of the APK
zip (it is one file) and:

```csharp
var bundle = AssetBundle.LoadFromFile(path); // editor 2022.3.62f2 only
```

Android shaders in the bundle will not compile for Direct3D, so treat this as a
content-inspection tool; the extraction route above is the supported path.

## Verified extraction sample (d_bali, this repo's CI-tested run)

6 textures (`CBN-Landmark1`, `KebunRayaBogor`, `Tol_Merak`, `Tol_Cikampek_Terrain` + glow
maps), 8 meshes (`GMK_Pelabuhan_Gate`, `GMK_StripGate`, `Hutan_04_Tebing001`, ...),
1 MonoBehaviour typetree, 17 GameObject names, 0 failures.
