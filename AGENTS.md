# AGENTS.md — rules for AI coding agents working on this repo

The game is **Godot 4.7.2 (stable), C# (.NET 8), desktop-first** (Linux +
Windows). The game layer was ported from GDScript to strongly typed C#
(refactor/port-csharp); the CLI workflow, checks and architecture are
unchanged.
Windows). The previous Bevy/wasm web engine was removed — see "The web
decision" below. Everything below is enforceable from the CLI; the editor
GUI is never needed and never to be opened by an agent.

## 0. Non-negotiables

- **English only, forever.** Every reply to the user, commit message,
  code comment, doc, and CI log is in English. Chinese is forbidden in
  all of them.
- **Every game change ships visual proof.** After changing or doing
  anything game related, run the game and attach the final in-game
  screenshots to the user (the visual-check command in §1), so nobody has
  to install the game to verify the result. A gameplay/UI/visual change
  without attached screenshots is NOT done.
- **UI changes get machine-reviewed.** After modifying UI, additionally
  verify the screenshots with the VLM model if it is available on the
  running platform (zcode), and report what it saw, before declaring
  the work done.
- **Git identity:** every commit is authored and committed as
  `RohanDaCoder <102975537+RohanDaCoder@users.noreply.github.com>` — set
  it repo-local (`git config user.name RohanDaCoder; git config user.email
  102975537+RohanDaCoder@users.noreply.github.com`) on a fresh clone.
- **Releases are tag-based only** (§8): `git tag vX.Y.Z && git push
  origin vX.Y.Z` → release.yml gates, exports Windows + Linux, and
  publishes the GitHub Release. Never publish a release by hand or from
  a branch push.
- **Swarm work follows `SWARM.md` (repo root):** orchestrator + implementer
  subagents, subagent model `opencode/deepseek-v4.1-flash-free` (explicit
  always, never inherited). Quota fallback ruling: if the free model hits
  its usage limit, workers may run on the session model with a ledger
  ruling until quota returns; never silently inherit. Pushing
  branches/commits is allowed; RELEASES remain tag-based only (above).
- **If the GitHub token is invalid/expired/recycled and the push is
  refused: ALWAYS produce a git bundle instead** — you cannot always
  push, but the finished work must never be lost. Commit locally, then:
  `git bundle create BusSimulator-<topic>.bundle main` (add `--tags` or
  explicit tags when a release tag exists), copy it to
  `download/`, and hand the user the exact commands to apply it:
  `git clone BusSimulator-<topic>.bundle BusSimulator && cd BusSimulator
  && git fetch origin main --tags 2>/dev/null; git push https://github.com/
  RohanDaCoder/BusSimulator.git main --tags` (or from the existing clone:
  `git fetch /path/to/BusSimulator-<topic>.bundle main && git merge
  FETCH_HEAD`). Verify with `git bundle verify`. Do the same whenever the
  sandbox recycles away an unpushed clone — the bundle IS the backup.

## 1. The CLI is the only interface (always)

Every workflow below is a shell command. Godot 4.7.2 stable is pinned:

```sh
GODOT=Godot_v4.7.2-stable_mono_linux.x86_64   # download once (the .NET build:
# the C# content layer needs the mono runtime — the plain build cannot run it):
# https://github.com/godotengine/godot/releases/download/4.7.2-stable/Godot_v4.7.2-stable_mono_linux_x86_64.zip
```

**Windows (winget):** via winget `GodotEngine.GodotEngine.Mono` the `godot`
alias is a symlink and the mono build crashes with ".NET: Assemblies not
found" because it resolves `GodotSharp/` relative to its real exe. Always
invoke the real console exe
(`…\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`
under the winget package dir on this machine).

**After any script change, run the checks in this order:**

```sh
# 0. UI fonts are GENERATED (never committed — gitignored like the packs,
#    the repo stays 100% text; a fresh clone or CI needs this once or every
#    label falls back to Godot's default font and the fonts-loaded check
#    fails):
pip install fonttools && python3 tools/font_build.py

# 1. import (MANDATORY first on a fresh clone or after adding files:
#    without it there is no .godot/global_script_class_cache.cfg and
#    NOTHING that references a class_name can even parse)
$GODOT --headless --path game --import

# 1b. the C# content layer (TruckLib is vendored; only godot.net.sdk comes
#     from NuGet — a plain clone builds offline after the first restore):
dotnet build game/BusSimulator.csproj

# 2. full test suite (currently 223 checks, headless: one suite per file under tests/ —
#    parse-every-script, RoadNetwork units incl. the deterministic traffic
#    LCG, the SCS loader battery (union index, duplicate hash, missing dir,
#    bad version), the asset converters (PMD/PMG, MAT/TOBJ/BC1 DDS, PMC
#    collision, the user:// cache), camera collision, the collision model,
#    screen flow incl. the load-screen auto-close, app boot + drive smoke;
#    exit code is meaningful — quit(1) on any failure)
$GODOT --headless --path game res://tests/test_scene.tscn

# 3. with real content (not committed — see zero content): a directory of
#    .scs archives + gameplay.json; the BSN file list lives at
#    https://aramit.org/manifest.json (verify sizes/hashes, never commit):
$GODOT --headless --path game res://tests/test_scene.tscn -- --scs=/path/to/content

# 4. grep for the def trap before committing (see pitfalls):
grep -rn '^[[:space:]]*def ' game/   # MUST be empty
```

**Run the game:** `--scs=` loads a content directory; `--auto-start` enters DRIVE;
`--demo` self-drives (trailers/screenshots); `--debug` verbose dlog;
`--debug-colliders` starts the collision wireframe view up;
`--update-url=` points the self-updater at another manifest (E2E testing;
lifts the editor/headless guards) and `--update-auto` installs without a
click.
In-game: Esc pauses while driving, Esc backs out of every screen; F3 the
debug overlay, F4 the verbose log, F5 the collision wireframe view.

**Visual check (CLI, no editor):** the game saves its own screenshots.
`--ui=SCREEN` (title / load / load-error / settings / pause / update)
brings a specific screen up
before `--shot` captures it (`load-error` re-tries a failed `--scs=` so
the status line shows the rejection reason; `update` opens the update
board with a synthetic manifest); a drive HUD shot is
`--auto-start --demo` (+ `--at=X,Z[,YAW]` for a road spot — the pack spawn is
a depot parking bay).

```sh
Xvfb :99 -screen 0 1280x720x24 &
DISPLAY=:99 $GODOT --path game --rendering-method gl_compatibility \
    --rendering-driver opengl3 -- --scs=/path/to/content --auto-start --demo \
    --at=160,-697,1.5708 --debug --shot=/tmp/shot.png
DISPLAY=:99 $GODOT --path game --rendering-method gl_compatibility \
    --rendering-driver opengl3 -- --scs=/path/to/content --ui=load \
    --shot=/tmp/load.png
```

`--rendering-method gl_compatibility` is only for software GL (Xvfb/CI has
no Vulkan); the project itself is Forward+.

**Export (release):** CI does it — pushing a `v*` tag runs release.yml
(gate → export → publish, §8). For a local export, unpack the export
templates into `~/.local/share/godot/export_templates/4.7.2.stable/`
first (CI's setup-godot step does this for you), then
`$GODOT --headless --path game --export-release "Windows Desktop"`.

## 2. Zero content (reVC model) — unchanged from the old engine

The engine ships **no bus, no map, no sound, no gameplay numbers**.
Everything comes from a CONTENT DIRECTORY of `.scs` archives the PLAYER
provides (ETS2 1.48 / map format 898 — **docs/CONTENT.md is the full,
authoritative documentation**: the loader, the gameplay.json sidecar, the
cache, licensing and the Android plan). Content is never committed; CI
never needs any (the test scene generates a complete synthetic SCS content
set in code — a v898 map ZIP, a HashFS assets archive with real-world
quirks, models, textures, defs, sidecar — and drives the whole pipeline
with it).

## 3. Architecture (invariants carried over from the old engine)

The bugs these rules fixed once already — they stay fixed:

- **Traffic lives in WORLD space.** `TrafficManager.cs` sits at the world
  origin; car positions are world positions. Never parent cars to the
  camera or the bus (that was the "traffic glued to camera" bug).
- **The camera is its own root child**, never a bus child (it would
  inherit every bump and fight the chase smoothing). Updated after the
  bus moves, once per frame: Drive → Traffic → Collisions → Stops →
  Camera → audio/stats (`World._PhysicsProcess` — keep the order).
- **Run state lives on the bus node** (`speed, steer, yaw, fuel, money,
  passengers, dwell…` — BusState parity). Services (config, state
  machine, pack) live on autoloads. This split is deliberate: the bus is
  the future `MultiplayerSynchronizer` target.
- **Coordinates: SCS/ETS2 is left-handed, the engine right-handed.** The
  C# content layer mirrors every position (`x' = -x`), flips triangle
  winding once more (Godot renders CW fronts); UVs pass through unchanged
  (`u' = u, v' = v` — SCS/D3D and Godot share the v=0-at-image-top
  convention, and the world mirror carries the viewpoint with it, so no
  axis flip is needed or correct) — see `ModelConverter.Convert` and
  `ScsMapLoader.ToEngineTransform`. Never hand-mirror in gameplay code —
  everything the ContentSource hands out is already engine-space. (The
  content layer is `game/src/Content`: `ContentSource` is the interface
  the world/bus/traffic builders consume; `ScsContent` implements it over
  TruckLib + the archives; `Fmt` still owns the English number
  formatting.)
- **The bus model's nose is local +Z**; forward = `(sin(yaw), 0,
  cos(yaw))`; the rotation is rebuilt from `yaw` every frame.
- **Traffic is deterministic.** `RoadNetwork._rand` is a line-for-line
  port of the Rust TRAFFIC_RNG (golden-ratio LCG; the constants exceed
  i64 max so they are written as two's-complement negatives). Never
  `randi()` anything gameplay-visible — multiplayer peers must simulate
  identical traffic streams.
- **Collisions are the solids-circle model, not physics bodies.** No
  StaticBody/CharacterBody exists in the world; `_check_collisions` tests
  the bus nose circle (`Bus.nose` + `NOSE_CLEARANCE` padding) against the
  `world.solids` `{pos, radius}` circles, and a circle only hits inside
  the bus's own height band (`Bus.hits_circle` — an XZ-only test once
  crashed the bus into rooftop colliders "in thin air"). Road-marker
  furniture circles and big footprints reaching the road corridor never
  enter the list at build time (the camera reads the same list).
  `CollisionDebugView.cs` (F5 / `--debug-colliders`) draws the list as
  wireframes — the game's own visible-collision-shapes view (Godot's
  `--debug-collisions` shows nothing here: there are no physics bodies).
  The circles come from the placed models' `.pmc` collision proxies.
- **Sample()/Respawn() return null when empty** (the old GDScript rule
  "Dictionaries cannot be null, callers test is_empty()" became a plain
  nullable return in the C# port); callers null-check.
- **NO fallback world/bus.** `CanDrive` requires a loaded scene with
  instances > 0 AND a real bus; the fallback box body is gone
  (`Bus.BuildFallbackBody` deleted; `ScsContent` reports `HasBus() = false`
  when bus models are missing). `Game.LoadContentPath` rejects incomplete
  sets with the missing piece named; on non-headless runs it also requires
  the official archive names (`BSN MAP.scs` + `BSNMODELS.scs`) — the game
  runs on official BSN assets only (the headless test-scene harness is
  exempt from the filename check only — detected via cmdline; no other run,
  windowed or headless, may load non-BSN content).
- **Model definitions live in `/def/world/*.sii` on real content**
  (`model_def`/`sign_model`/`building_model` units carrying the `.pmd` in
  `model_desc`; only `road_edge`/`terrain_edge` use `model` directly). The
  `/model/**/*.sii` `model_data` convention is the synthetic fixture's
  shape and is still walked. The unit registry is case-insensitive (map
  tokens are lowercased by TruckLib's `Token` charset while definition
  names keep case). Buildings items reference `building_scheme` units,
  resolved conservatively (all refs must agree on one `.pmd`). Some tokens
  (base-game defs) legitimately stay unresolved when only mod archives are
  present — skipped with a log line, never a crash.
- **Traffic/bus def resolution on real content:** `traffic_vehicle` units
  carry NO direct model attribute — resolve via `accessories[]` →
  `vehicle_accessory` `data_path` → chassis def `.pmd` chain (deduped by
  mesh). Vehicle defs are `accessory_truck_data` `fallback[]` slot files
  (chassis/cabin via `detail_model`); with no sidecar vehicle named, the
  loader scans `def/vehicle/truck/` for a loadable truck def (preferring
  both-slots).

## 3b. UI (the "destination board" design system, separated screens)

The UI is a screen flow, not one panel: `game/scenes/ui/Ui.cs` is the
coordinator (a CanvasLayer) and every screen is its own script under
`game/scenes/ui/screens/` — title, load, settings, pause, drive HUD. One
design system: tokens and rules live in `UiTheme.cs`'s header comment.

- **The coordinator owns the flow.** `Ui.cs` decides what is visible
  (`_refresh_visibility` is the single source of truth), routes Esc
  (settings → load → pause → open-pause), pauses the world
  (`SceneTree.paused`) and runs ALWAYS; the drive HUD gates its own
  updates on pause. Screens NEVER reach into each other — they emit
  signals; only Ui.cs connects them.
- **The load screen auto-closes on success** (a `pack_changed` while it is
  visible emits `closed`) and stays open with the error on failure
  (`Game.pack_load_failed`). This behavior is test-verified — keep it.
- **One Theme, built in code** (`UiTheme.GetTheme()`), assigned to
  the UI root Control; children inherit. New look = a type variation in
  the theme file (declared through `_label_variation` — one line per
  variation, nothing to drift), NOT per-node `add_theme_*_override`
  sprawl. Screens override layout only: anchors, alignment, focus.
- **Widgets come from `UiBuilder.cs`, the ONE construction vocabulary**
  (`label` / `field_label` / `value_label` / `caption` / `button` /
  `menu_button` / `back_button` / `vcol` / `row` / `spacer` / `rule` /
  `line_edit` / `v_rule` / `set_text` / the `board()` overlay skeleton).
  Every builder adds the child itself and returns it — call sites stay one
  line per widget.
  Do NOT hand-roll `Label.new()` chains in a screen: the shared look
  (LiveryButton vernacular, section captions, hairline rules) lives in
  the builder, not copy-pasted per screen.
  EXCEPTION — free-anchored widgets (drive-HUD sign/cash/hint, the debug
  overlay): see the anchored-widget trap below; those few configure
  themselves before `add_child`.
- **Fonts are generated artifacts, not committed** (`tools/font_build.py`:
  pinned google/fonts sources + sha256 pins, fonttools instancing, and the
  bakes below; deterministic — head.modified is pinned because fontTools
  stamps it with the save time). Fresh clone / CI: `pip install fonttools
  && python3 tools/font_build.py` before `--import`. Readouts use Saira
  SemiBold with **tabular figures baked into the font** (`tools/font_tnum.py`
  — Godot has no per-label `tnum`); the LED strips use the Condensed
  SemiBold with **letter tracking baked in** (`tools/font_tracking.py` —
  Godot 4.7 has NO letter-spacing property on FontFile/Label; do not go
  looking for one).
- **Palette roles are semantic** (livery blue chrome, bus-body white,
  sign amber = destination signage/live data ONLY, rubber-black sign
  beds, livery red = edge stripe + warnings only). Do not use amber or
  red decoratively.
- **Progress/status text on ivory boards uses navy.** Amber on ivory is
  ~1.9:1 and unreadable; amber is reserved for dark sign beds/live data.
- **Engine copy is ENGLISH, always.** The engine is content-agnostic;
  content (stop names, map names, the `currency_symbol` in the sidecar's
  economy) may carry its own language and is displayed verbatim.
  Money goes through `Game.fmt_money` (English thousands separators +
  the content's optional symbol).
- **Keyboard-first focus rule:** `opened()` puts focus where the next
  action is (Drive once a pack can drive, Load Content otherwise, the path
  field on the load screen, Resume on pause). A hidden screen must never
  keep focus — `_refresh_visibility` releases it.
- **Keyboard focus styleboxes are explicit in the theme** for
  `HSlider`/`CheckBox`/`CheckButton`/`LiveryButton` — focus must be
  visible, not incidental.
- **Content loading is staged and threaded on desktop.** `Game` emits
  `ContentLoadProgress(fraction, status)`; the load screen's bar eases toward
  the reported fraction (exponential smoothing, snap at 1.0). Threaded loads
  run the pure parse core on a worker thread with progress/log mirroring
  marshaled to the main thread (`Game._Process` drain); mesh/texture/audio
  creation stays on main (world build chunks with frame yields). Headless
  sync paths are unchanged — tests depend on them.
- **Settings sub-boards** (Controls/Graphics/Sound) stack on Settings via
  Ui.cs (`_overlay`), never reach into each other; bindings persist in
  `[keybinds]`, graphics in `[graphics]` (World re-applies its Environment on
  `GraphicsSettingsChanged`), audio per-bus (Engine/SFX created at boot,
  volumes in `[audio]`).
- **Layout traps found by probe** (`tests/ui_rect_probe.tscn` — run it to
  dump real rects):
  - a standalone (non-container) Control tracks its minimum size, but the
    BOTTOM/TOP presets do NOT set the grow direction — after
    `set_anchors_and_offsets_preset(PRESET_BOTTOM_*)` you must set
    `grow_vertical = GROW_DIRECTION_BEGIN` or the panel grows DOWN off-screen.
  - an autowrapping Label inside an HBox collapses its minimum width to one
    character (a 1-px vertical text column). Give it `custom_minimum_size.x`
    or use `text_overrun_behavior` for single-line values — but NEVER on an
    autowrapping label (next point).
  - **`text_overrun_behavior` + `autowrap_mode` together lay out ZERO lines
    and paint NOTHING** (the label's min collapses to 1x1, no crash, no
    error — the load screen's error message was silently invisible until a
    pixel-scan caught it). Overrun is for single-line labels only.
  - **a naked autowrap Label (no `custom_minimum_size.x`) explodes its
    minimum HEIGHT into the thousands** whenever it is laid out at ~1 px
    width — which happens to a screen that goes `visible = false` BEFORE its
    first layout pass (found via `--ui=load-error` + the probe: warn label
    1365 px, explainer 3481 px, board 5293 px). Always give autowrap labels
    a `custom_minimum_size.x`.
  - `Control` parents do not propagate children's min sizes: size any clip
    wrapper explicitly (see the title screen's LedWrap).
  - **an ANCHORED widget must be fully configured BEFORE `add_child`**:
    calling `set_anchors_and_offsets_preset` (or setting offsets) on a
    node already inside the tree shifts the laid-out rect by a few px
    (found by probe: the drive-HUD hint sat 3 px low after a refactor
    moved its preset after `add_child`). Container children are immune —
    only free-anchored widgets carry this trap.
  - the tooltip property is `tooltip_text` (`hint_tooltip_text` is Godot 3
    and aborts the calling function on 4.x — one such line once killed
    half a screen build silently).

## 3c. File hygiene — one purpose per file, no clutter

The project stays typed, modular and small-file on purpose; these rules
keep it that way (they apply to every new file, game or test alike):

- **One purpose per file, and the name says it.** A file must be
  understandable from its name alone: `scs_content` (C#) loads the
  archives, `TitleScreen.cs` is the title screen. If a second, unrelated responsibility shows up, split the file;
  if no honest name fits the contents, the contents are wrong. No
  "misc"/"utils"/"common" dumping grounds — and no growing one file into
  a copy of the whole project (the old 777-line single runner file was
  exactly that; tests are now one suite per file, see below).
- **Size discipline: split before you sprawl.** Aim for ≤ ~400 lines per
  file; past ~600 lines a file MUST be split by responsibility (Godot classes
  that must stay one type split via `partial` files named by concern —
  `Game.Keybinds.cs`, `ScsContent.Resolvers.cs`; everything else extracts a
  helper/service class in the layer that owns the concept). A file past
  ~800 lines needs a recorded exception in its header comment, or it gets
  split before merge. Splits are behavior-preserving: same public API, same
  order of operations; the integrator proves it by build + full suite.
  DRY + OOP restated: one copy of every repeated piece, behavior on the class
  that owns the data — a second, unrelated responsibility in a file is a
  missing class, not a longer file.
- **No clutter.** No dead code, no commented-out blocks, no leftover
  debug prints (`GameLog` is the one logging path — `Debug.dlog` feeds it for
  the F4 ring buffer), no "temporary"
  duplicates parked for later. If it is not used, delete it — git keeps
  the history.
- **Typed everywhere.** Parameters, returns, members and `const`s are
  annotated; `:=` only when the right side is statically typed. Anything
  crossing a JSON/Dictionary boundary gets an explicit type, and a
  Variant is `typeof`-guarded before it lands in a typed var (§4). Never
  silence a typing warning to make a line parse.
- **Modular, scalability in mind.** Code goes in the layer that owns the
  concept: autoloads are services only, `core/` is pure statics,
  `scenes/` is one script per node or screen, `tools/` is build-time
  Python. Never reach across layers — use the owning API (UI screens
  emit signals; only Ui.cs connects them, §3b).
- **DRY.** One copy of every repeated piece: the look lives once in
  `UiTheme.cs`, widget construction once in `UiBuilder.cs`, the test
  fixture writers once in `tests/helpers/`. Writing a second copy of
  anything is the signal to extract and share it, not to fork it.
- **OOP.** Behavior lives on the class that owns the data (the bus node
  owns speed/steer/fuel and the methods that step them; the content
  source owns its cache and exposes queries, not raw archives). Polymorphism via
  `class_name` + extends — every test suite extends `TestCase` and
  overrides `run()`. Prefer a virtual method on the owner over a
  type-switch at the call site; prefer composition (child nodes) over
  reach-ins.
- **Tests live in `game/tests/`, one suite per file.** A new test area
  is a NEW `Test<Subject>.cs` extending `TestCase` (override `RunAsync()`),
  registered in `TestRunner.cs`'s order — never appended to another
  suite. Shared fixture builders go in `tests/helpers/` as pure-static
  scripts, preloaded by path (no global `class_name`s for test code —
  `TestCase` is the one exception, suites extend it). The runner itself
  stays a pure coordinator: order, aggregate counters, exit code.

## 4. GDScript pitfalls found the hard way (4.7.2)

- **`def` is Python.** GDScript methods are `func`. LLM-generated code
  keeps writing `def` — that is why the parse check + grep exist. 38
  instances shipped once; do not repeat it.
- **Never call a stateful getter twice inside one argument list.** The
  compiler treats identical subexpressions as one (CSE) —
  `Vector3(buf.get_float(), buf.get_float(), buf.get_float())` yields
  `(f1, f1, f2)` and silently corrupts mesh data. Read into locals
  first. The same applies to anything with side effects.
- **`StreamPeerBuffer` traps:** the byte buffer property is `data_array`
  (`data` is read-only), and `seek()` corrupts subsequent `get_float()`
  reads on 4.7.2 (reads return scrambled floats while `get_u32` stays
  correct). Prefer stateless `PackedByteArray.decode_*()` at explicit
  offsets when you can.
- **PackedArrays are copy-on-write.** `(dict[key] as
  PackedInt32Array).append(i)` mutates a copy and the append is lost.
  Read → append → write back (`RoadNetwork.FromMarkers`).
- **Strict typing:** the project errors on untyped inference. Type
  `var x := dict.get(...)` chains carefully; JSON gives Variant — guard
  `typeof(...) == TYPE_DICTIONARY` before assigning to a typed
  Dictionary (packs write `"terrain": null` for missing sections).
- **`--script` mode parses before autoloads and the global class cache
  exist** — a `--script` file cannot reference `Game`/`Debug` or
  `class_name`s. That is why the test suite is a SCENE
  (`res://tests/test_scene.tscn`), not a MainLoop script.
- **`--path` chdir's into the project, and `--export-release` output paths
  are resolved from there** — `godot --path game --export-release "Linux"
  builds/foo` writes `game/builds/foo`; a workspace-relative
  `game/builds/foo` fails with "The given export path doesn't exist".
- **On Linux `OS.get_executable_path()` is a LIVE `/proc/self/exe`
  readlink** — once the self-updater unlinks the running binary it
  returns `"<path> (deleted)"`, and `OS.set_restart_on_exit` (which uses
  it) fails silently. The updater captures the path at boot and spawns
  the replacement with `OS.create_process` instead.
- **The C# assembly must be built before a headless run.** Godot's
  runtime does not compile C# — `dotnet build game/BusSimulator.csproj`
  puts the assembly where the mono runtime looks for it
  (`.godot/mono/temp/bin`), and `project.godot`'s
  `dotnet/project/assembly_name` is what makes the runtime find it at
  all. CI order: fonts → dotnet build → import → tests.
- **A .NET export needs two things beyond a successful `dotnet build`:**
  `game/BusSimulator.sln` must exist (the exporter checks `ProjectSlnPath`;
  it is generated/gitignored, so CI creates it before exporting) and the
  desktop presets must keep `dotnet/embed_build_outputs=true`. Missing
  either one still writes an exe, but its C# scripts cannot load and the
  game dies with `0xC0000005` on the first `.cs` resource — the v0.8.0
  crash. With both, the publish output is packed into the `.pck` and
  embedded in the executable, which is what makes the updater's
  single-file swap valid. `tools/check_export.py` parses the embedded
  PCK and requires the publish output (`BusSimulator.dll`, the manifest
  and the CLR): `game.yml` checks the Windows `.zip` on every push and
  `release.yml` checks both bare executables, then boots the Linux
  export headless to prove the assembly loads.
- **`export_presets.cfg` is a ConfigFile — comments start with `;` only.**
  A `#` comment silently truncates parsing of the rest of the section, so
  `dotnet/embed_build_outputs=true` can be dropped without any error and
  the export falls back to a sidecar `data_*` folder (a bare exe copied
  out of it crashes). Use `;` when editing the presets by hand.
- **Fixed 60 Hz physics:** constants tuned for the old engine's
  variable ~30 Hz frame steps can misbehave (the bus deadzone 0.08 ate
  the 60 Hz accel step 3.8/60 = 0.063 and the bus could never move).
  Re-check any dt-multiplied thresholds.
- **`DirAccess.FileExistsAbsolute` does not exist** in the Godot 4.7 C#
  bindings — use `FileAccess.FileExists(path)`.
- **Winget `godot` symlink trap:** the winget `godot` alias crashes with
  ".NET: Assemblies not found" (§1 Windows note is the fix — invoke the
  real console exe).
- **The headless test gate must be exception-isolated:** a throwing suite
  must never hang the process. `TestRunner` runs suites in `RunAll()` with
  a per-suite catch and tally+`Quit` in `finally`; script errors alone do
  not set the exit code.
- **Reading a file the game itself holds open for writing** (the live log)
  needs `FileShare.ReadWrite | FileShare.Delete` on Windows;
  `File.ReadAllText` cannot coexist with the writer.
- **HashFS packs may lack intermediate directory entries** (bare file
  entries): directory listings then return empty for those paths (handled
  in the vendored reader) — discovery code must tolerate missing listings
  and prefer direct path lookups where possible.
- **Vendored TruckLib sector reader:** a duplicate item UID across
  `.aux`/`.base` must be last-copy-wins (`Dictionary.Add` threw
  `ArgumentException` and aborted the whole map on real BSN content);
  per-sector drops (incl. `ArgumentException`) keep the rest of the map
  loadable.
- **Python on the dev machine:** use `py` (uv-managed CPython 3.14); bare
  `python`/`python3` resolve to the Microsoft Store stub and fail.

## 5. Multiplayer roadmap (explicitly deferred)

`Net` autoload is the skeleton: ENet host/join from the CLI
(`--host` / `--join <addr>`, port 24565), connection signals printed for
the two-instance headless smoke test. Gameplay replication is
INTENTIONALLY not wired yet — finish single-player stability first.
When wiring it (follow `.agents/skills/godot-multiplayer/`):

1. `MultiplayerSpawner` for the World + traffic cars, host-authoritative
   traffic (the sim is deterministic — replicate seeds/ownership, not
   transforms).
2. `MultiplayerSynchronizer` on the bus node (it already owns all run
   state; passengers/money are host-side gameplay, speed/steer/yaw sync
   client→host or host→clients per the skill's authority patterns).
3. `Game` autoload stays services-only (never per-run state).
4. **Vanilla parity is a hard requirement.** Gameplay must be bit-identical
   across peers: the deterministic sim consumes content constants verbatim,
   with no client-side physics/economy divergence. The host validates every
   replicated gameplay claim (transforms within physics plausibility;
   money/passengers host-owned) — anything a modified client could fabricate
   is re-derived or rejected, so legitimate clients never trip
   anti-cheat-style sanity flags and modified clients gain nothing.

## 6. The web decision (dropped — do not rebuild it)

The Bevy→wasm web build was removed with the Bevy engine it served.
Reasons: a threaded wasm build needs COOP/COEP on the static host, which
GitHub Pages does not support reliably (and non-threaded builds break
the pack-loading worker), plus wasm audio latency. Desktop-first now:
Linux + Windows export presets. (The gh-pages landing page is gone with
the .bspk pipeline.)

## 7. Skills library

Before touching Godot code, read the matching skill in
`.agents/skills/` (start at the router): `godot-gdscript`,
`godot-3d-gamedev`, `godot-physics`, `godot-camera`, `godot-export`,
`godot-gdscript-headless-testing`, `godot-multiplayer`. Their pitfalls
lists are the reason half of section 4 exists.

Tooling skills (same place, tracked in `skills-lock.json` — `npx skills
install` restores them on a fresh clone):

- **`github-actions-hardening`, `github-actions-efficiency`,
  `github-actions-templates`** — read before editing anything in
  `.github/workflows/` (their rules are restated in §8).
- **`gh-cli`** — GitHub operations go through the `gh` CLI (auth, runs,
  releases, api), not unauthenticated curl; tokens are used via `gh`
  only, never embedded in remotes or URLs.
- **`frontend-design`** — read before any UI work in `game/scenes/ui/`
  (§3b is the distilled result of the first pass).
- **`SWARM.md`** (repo root) — the swarm protocol: orchestrator/worker
  roles, report contract, ledger (§0).

## 8. CI & releases (tag-based)

Two workflows, one shared gate — do not duplicate steps between them.
Job naming is deliberate: gate.yml's job id is `test` and the callers'
job ids are `verify`/`build`/`publish`, so the run page reads
"verify / test", "build", "publish" — never a duplicated name (a caller
job and the called job must not share a name).

- **gate.yml** — the reusable `workflow_call` test gate: font build →
  `--import` → `tests/test_scene.tscn` → def-grep. It exists exactly
  once; the callers below `uses:` it, so the steps can never drift.
- **game.yml** — every branch push + PRs: calls the gate,
  concurrency-cancels superseded runs. Pushes also export the Windows
  Desktop preset and upload the .zip as a run artifact, so every commit
  ships a runnable Windows binary; PRs gate the merge commit and skip
  the export (the head commit's binary already ran on its own push, so
  a PR never double-builds). Still no releases here — releases stay
  tag-only. The export job mirrors release.yml's export steps
  (Windows-only subset, no bare .exe — the self-updater only exists on
  releases); keep the two in sync.
- **release.yml** — `push: tags: v*` ONLY: gate → export
  ("Windows Desktop" + "Linux" presets via chickensoft-games/setup-godot
  with `include-templates`) → publish via softprops/action-gh-release
  (`generate_release_notes`, `fail_on_unmatched_files`, SHA256SUMS.txt).
  The export job first verifies the tag matches
  `application/config/version` in game/project.godot — bump the version
  when tagging, or the release fails on purpose. Hyphenated tags
  (`v0.7.0-beta.1`) publish as prereleases.
  Self-updater assets: the export also emits the BARE executables
  (the presets embed the .pck AND the .NET publish output — one file is
  the whole game; see §4) and tools/update_manifest.py writes
  `bs_update.json` (asset URLs, SHA-256,
  sizes) into the release. The updater autoload fetches
  `releases/latest/download/bs_update.json` — a plain asset download,
  never the API — so do not hand-edit releases: a missing manifest or a
  stale checksum means players silently stay on their version. The
  `latest/download` shortcut only serves non-prereleases, so prerelease
  tags never self-install onto players.

Rules for anyone editing these files (from the github-actions skills):

- **Every `uses:` is pinned to a full 40-char commit SHA** with a
  `# vX.Y.Z` trailing comment for humans and Dependabot. Tags and
  branches are mutable — never pin to them.
- **Least privilege:** top-level `permissions: {}`; only jobs that must
  write declare it (release.yml `publish`: `contents: write`). Project
  code (font build, import, export, test
  scene) runs only in `contents: read` jobs.
- **Never interpolate `${{ github.event.* }}` into `run:`** — untrusted
  data goes through an `env:` var, read quoted in the shell.
- **`persist-credentials: false`** on every checkout that doesn't push.
- Releasing: push the tag, then `gh run watch` the release run, then
  `gh release view vX.Y.Z` — the assets must include both zips plus
  SHA256SUMS.txt.
