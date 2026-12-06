extends Node
## Game service (autoload): top-level state machine, gameplay config,
## settings persistence, audio bus control, InputMap registration, .bspk
## pack loading (path + URL) and CLI args.
##
## Ported from src/config.rs + src/state.rs + src/input.rs + src/flow.rs.
## The web shell's `?url=`/upload became CLI `--bspack=`/`--url=` and the
## in-game loader (no browser needed on desktop).
##
## Multiplayer note (see Net autoload + AGENTS.md): this autoload holds
## SERVICES only (config, state id, pack, settings). Per-run gameplay state
## lives on the World node, so a future host-authoritative session can own it.

enum State { BOOT, MENU, DRIVE, RELOAD }

const STATE_NAMES: PackedStringArray = ["boot", "menu", "drive", "reload"]

signal state_changed(from: int, to: int)
signal toast(text: String)
signal pack_changed()
signal pack_load_failed(reason: String)

var state: int = State.BOOT
## The loaded pack, or null (the engine ships no content - reVC model).
var pack = null  # BspkPack or null
## Gameplay tunables. Defaults are fallbacks; the pack's gameplay.json
## overrides them at load time (src/config.rs parity).
var cfg: Dictionary = {}
var args: PackedStringArray = []
var auto_start := false
var url_pending := ""
## A load failure that happened before the UI existed (a --bspack= that
## fails at boot). main.gd replays it when the UI comes up: a short toast
## plus the full reason on the title screen's warning line.
var boot_error := ""
var boot_error_file := ""

var _http: HTTPRequest


func _init() -> void:
        args = OS.get_cmdline_user_args()
        _register_input()
        cfg = {
                "fare": 3500,
                "crash_cost": 10000,
                "board_batch": 6,
                "start_money": 50000,
                "fuel_refill_cost": 2000,
                "spbu_refill_cost": 2000,   # legacy alias, packs may still write it
                "currency_symbol": "",
                "traffic_count": 12,
                "traffic_speed_kmh": 40.0,
                "bus_start": Vector3(2.25, 0.0, 30.0),
        }


func _ready() -> void:
        if "--debug" in args:
                Debug.enabled = true
                Debug.overlay_visible = true
                Debug.dlog("[debug] verbose logging ON (--debug)")
        auto_start = "--auto-start" in args
        var bspack_arg := _arg_value("--bspack=")
        url_pending = _arg_value("--url=")
        if url_pending != "":
                download_pack(url_pending)
        elif bspack_arg != "":
                load_pack_path(bspack_arg)
        else:
                # desktop replacement for the hosted auto-load sample: the last
                # successfully loaded pack loads again by itself
                var last := str(settings_get("game", "last_pack", ""))
                if last != "" and FileAccess.file_exists(last):
                        load_pack_path(last)
        apply_audio_settings()
        apply_display_settings()
        set_state(State.MENU)


func set_state(s: int) -> void:
        if s == state:
                return
        Debug.dlog("[flow] state %s -> %s" % [STATE_NAMES[state], STATE_NAMES[s]])
        var old := state
        state = s
        state_changed.emit(old, s)


func can_drive() -> bool:
        return pack != null and pack.can_drive()


## Engine version, from project.godot (application/config/version). Keep it
## in sync with the release tag - release.yml verifies the match on every tag.
func version() -> String:
        return str(ProjectSettings.get_setting("application/config/version", "0.0.0"))


# ---------------------------------------------------------------------------
# money - plain English formatting; the currency symbol is PACK content
# (gameplay.json "currency_symbol", e.g. "Rp" for an Indonesian pack)
# ---------------------------------------------------------------------------

## 10000 -> "10,000"; with a symbol set, "Rp 10,000".
func fmt_money(v: int) -> String:
        var s := str(v)
        var out := ""
        var count := 0
        for i in range(s.length() - 1, -1, -1):
                out = s[i] + out
                count += 1
                if count % 3 == 0 and i > 0:
                        out = "," + out
        var sym := str(cfg.get("currency_symbol", ""))
        return "%s %s" % [sym, out] if sym != "" else out


# ---------------------------------------------------------------------------
# pack loading (local path + URL download)
# ---------------------------------------------------------------------------

## Load a .bspk from a local path. Returns true on success. A malformed
## pack never crashes: the reader rejects it with a player-readable reason
## (BspkPack.last_load_error) and the load screen stays open for another.
func load_pack_path(path: String) -> bool:
        Debug.dlog("[pack] loading %s" % path)
        var p := BspkPack.load_from_path(path)
        if p == null:
                var reason := BspkPack.last_load_error
                if reason == "":
                        reason = "unknown error"
                Debug.dlog("[pack] failed to load '%s': %s" % [path, reason])
                boot_error = reason
                boot_error_file = path.get_file()
                pack_load_failed.emit("Cannot load this pack — %s. Try another .bspk." % reason)
                toast.emit("Failed to load pack: %s" % path.get_file())
                return false
        boot_error = ""
        boot_error_file = ""
        _apply_pack(p)
        Debug.dlog("[pack] loaded '%s' (bus: %s)" % [p.manifest.get("name", "?"), p.bus_name()])
        return true


## Download a .bspk from a URL (desktop: no CORS restrictions).
func download_pack(url: String) -> void:
        Debug.dlog("[pack] downloading %s" % url)
        _http = HTTPRequest.new()
        add_child(_http)
        _http.request_completed.connect(_on_download_done)
        var err := _http.request(url)
        if err != OK:
                var reason := "Cannot start the download: %s" % error_string(err)
                pack_load_failed.emit(reason)
                toast.emit(reason)


func _on_download_done(result: int, code: int, _headers: PackedStringArray, body: PackedByteArray) -> void:
        if result != HTTPRequest.RESULT_SUCCESS or code < 200 or code >= 300:
                var reason := "Download failed (result %d, code %d)" % [result, code]
                pack_load_failed.emit(reason)
                toast.emit(reason)
                return
        var path := "user://downloaded_%d.bspk" % (Time.get_ticks_msec() % 1000000)
        var f := FileAccess.open(path, FileAccess.WRITE)
        if f == null:
                var reason := "Cannot save the downloaded pack"
                pack_load_failed.emit(reason)
                toast.emit(reason)
                return
        f.store_buffer(body)
        f.close()
        load_pack_path(ProjectSettings.globalize_path(path))


func _apply_pack(p) -> void:
        pack = p
        var g: Dictionary = p.gameplay
        if not g.is_empty():
                for key: String in ["fare", "crash_cost", "start_money", "board_batch",
                                "fuel_refill_cost", "spbu_refill_cost", "currency_symbol"]:
                        if g.has(key):
                                cfg[key] = g[key]
                # legacy packs write only spbu_refill_cost - mirror it into the
                # canonical key so every reader can use fuel_refill_cost
                if g.has("spbu_refill_cost") and not g.has("fuel_refill_cost"):
                        cfg["fuel_refill_cost"] = cfg["spbu_refill_cost"]
                Debug.dlog("[config] gameplay from pack: fare %d, crash %d, start %d, batch %d, fuel %d" % [
                                cfg["fare"], cfg["crash_cost"], cfg["start_money"],
                                cfg["board_batch"], cfg["fuel_refill_cost"]])
        _settings_set("game", "last_pack", p.source_path)
        _remember_recent(p.source_path)
        pack_changed.emit()


# ---------------------------------------------------------------------------
# recent packs (the Load Content screen lists them for one-click loading)
# ---------------------------------------------------------------------------

## The most recent successfully loaded pack paths, newest first, capped at 5.
## Only files that still exist are listed.
func recent_packs() -> Array:
        var out: Array = []
        for path in settings_get("game", "recent_packs", []):
                if FileAccess.file_exists(str(path)):
                        out.append(str(path))
        return out


func _remember_recent(path: String) -> void:
        if path == "":
                return
        var recents: Array = []
        for p in settings_get("game", "recent_packs", []):
                if str(p) != path:
                        recents.append(str(p))
        recents.push_front(path)
        _settings_set("game", "recent_packs", recents.slice(0, 5))


# ---------------------------------------------------------------------------
# settings (user://settings.cfg) + the audio/display services they drive
# ---------------------------------------------------------------------------

func settings_get(section: String, key: String, fallback):
        var cf := ConfigFile.new()
        if cf.load("user://settings.cfg") != OK:
                return fallback
        return cf.get_value(section, key, fallback)


func settings_set(section: String, key: String, value) -> void:
        _settings_set(section, key, value)


func _settings_set(section: String, key: String, value) -> void:
        var cf := ConfigFile.new()
        cf.load("user://settings.cfg")
        cf.set_value(section, key, value)
        cf.save("user://settings.cfg")


# --- audio (master bus; the M key and the settings screen agree here) ------

func volume() -> float:
        return float(settings_get("audio", "volume", 0.8))


func set_volume(v: float) -> void:
        var linear := clampf(v, 0.0, 1.0)
        _settings_set("audio", "volume", linear)
        AudioServer.set_bus_volume_db(0, linear_to_db(linear))


func is_muted() -> bool:
        return bool(settings_get("audio", "muted", false))


func set_muted(on: bool) -> void:
        _settings_set("audio", "muted", on)
        AudioServer.set_bus_mute(0, on)


func toggle_mute() -> void:
        set_muted(not is_muted())
        Debug.dlog("[audio] mute %s" % ("ON" if is_muted() else "OFF"))


func apply_audio_settings() -> void:
        AudioServer.set_bus_volume_db(0, linear_to_db(volume()))
        AudioServer.set_bus_mute(0, is_muted())


# --- display (window mode; safe no-ops under the headless display server) ---

func is_fullscreen() -> bool:
        return bool(settings_get("display", "fullscreen", false))


func set_fullscreen(on: bool) -> void:
        _settings_set("display", "fullscreen", on)
        DisplayServer.window_set_mode(
                        DisplayServer.WINDOW_MODE_FULLSCREEN if on else DisplayServer.WINDOW_MODE_WINDOWED)


func vsync() -> bool:
        return bool(settings_get("display", "vsync", true))


func set_vsync(on: bool) -> void:
        _settings_set("display", "vsync", on)
        DisplayServer.window_set_vsync_mode(
                        DisplayServer.VSYNC_ENABLED if on else DisplayServer.VSYNC_DISABLED)


func apply_display_settings() -> void:
        DisplayServer.window_set_mode(
                        DisplayServer.WINDOW_MODE_FULLSCREEN if is_fullscreen() else DisplayServer.WINDOW_MODE_WINDOWED)
        DisplayServer.window_set_vsync_mode(
                        DisplayServer.VSYNC_ENABLED if vsync() else DisplayServer.VSYNC_DISABLED)


func _arg_value(prefix: String) -> String:
        for a in args:
                if a.begins_with(prefix):
                        return a.substr(prefix.length())
        return ""


# ---------------------------------------------------------------------------
# InputMap - registered in code (not project.godot) so the definitions and
# the headless tests share one source of truth. Physical keycodes only:
# layout-independent, keyboard-first.
# ---------------------------------------------------------------------------

func _register_input() -> void:
        _action("drive_forward", [KEY_W, KEY_UP])
        _action("drive_back", [KEY_S, KEY_DOWN])
        _action("steer_left", [KEY_A, KEY_LEFT])
        _action("steer_right", [KEY_D, KEY_RIGHT])
        _action("handbrake", [KEY_SPACE])
        _action("horn", [KEY_H])
        _action("mute", [KEY_M])
        _action("camera_cycle", [KEY_C])
        _action("reset_bus", [KEY_R])
        _action("debug_overlay", [KEY_F3])
        _action("debug_log", [KEY_F4])
        _action("start_drive", [KEY_ENTER, KEY_KP_ENTER])
        _action("back_menu", [KEY_ESCAPE])


func _action(name: String, keys: Array) -> void:
        if InputMap.has_action(name):
                return
        InputMap.add_action(name)
        for code in keys:
                var ev := InputEventKey.new()
                ev.physical_keycode = code
                InputMap.action_add_event(name, ev)
