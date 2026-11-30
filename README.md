# Bus Simulator — Indonesian Roads (web port)

Fan-made, keyboard-first browser remake of the Bus Simulator Indonesia
(Bussid) driving experience — Bevy 0.14 + WebAssembly, hosted on GitHub Pages.

**No copyrighted game assets are shipped.** The game runs with original
procedural content; players who own the official game can convert THEIR OWN
XAPK into a compact `.bspk` pack and load it — upload it in the browser, or
link it with `?url=<pack-url>`:

    https://rohandacoder.is-a.dev/BusSimulator/?url=https%3A%2F%2F…%2Fpack.bspk

## Build a pack from your own XAPK

    pip install UnityPy
    python3 tools/bussid_pack.py pack BusSimulatorIndonesia_4.7.1.xapk -o my.bspk
    python3 tools/bussid_pack.py pack https://example.com/bussid.xapk   # or from a URL
    python3 tools/bussid_pack.py inspect my.bspk
    python3 tools/bussid_pack.py serve my.bspk    # CORS server for local ?url= testing
    python3 tools/bussid_pack.py pack game-folder --list-buses

The pack contains: the real bus (mesh parts + livery textures), road/grass
textures, tree meshes, halte stop names, and the horn + engine sounds
(OmTeloletOm included). Packs stay in the browser (IndexedDB), so you only
upload once.

## Troubleshooting / notes

- The real horn/engine sounds come from the pack (`OmTeloletOm`!): press H
  once — browsers only allow audio after your first keypress.
- Pack unzipping is done natively in the browser (no dependencies); on very
  slow devices the first load takes a few seconds. The pack is cached in
  IndexedDB, so you only fetch/upload it once (`?nocache` skips the cache).
- `?url=` needs an https:// URL whose host sends CORS headers (GitHub
  releases/raw/pages all do). A sample pack built from the real 4.7.1 XAPK
  is published alongside this site: `sample.bspk` — try
  [`?url=https://rohandacoder.is-a.dev/BusSimulator/sample.bspk`](https://rohandacoder.is-a.dev/BusSimulator/?url=https%3A%2F%2Frohandacoder.is-a.dev%2FBusSimulator%2Fsample.bspk).

## Controls (keyboard first)

W/S/A/D or arrows — drive · SPACE handbrake · H horn · C camera · R reset ·
M mute · ENTER start · ESC menu. Stops every 250 m: pull over, wait for
passengers, earn Rp 3.500 each; fuel refills at every served stop.

## Build from source

    cargo build --release --target wasm32-unknown-unknown
    wasm-bindgen --target web --out-name bussid --out-dir dist \
      target/wasm32-unknown-unknown/release/bussid.wasm
    cp web/index.html dist/ && cp assets/audio/*.wav dist/audio/ (mkdir first)

Not affiliated with Maleo / Bus Simulator Indonesia. Original code, models and
sounds; user-supplied packs are the user's own property.
