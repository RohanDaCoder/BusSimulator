extends Node
## Game service (autoload): top-level state machine, gameplay config,
## InputMap registration, .bspk pack loading (path + URL) and CLI args.
##
## Ported from src/config.rs + src/state.rs + src/input.rs + src/flow.rs.
## The web shell's `?url=`/upload became CLI `--bspack=`/`--url=` and the
## in-menu loader (no browser needed on desktop).
##
## Multiplayer note (see Net autoload + AGENTS.md): this autoload holds
## SERVICES only (config, state id, pack). Per-run gameplay state lives on
## the World node, so a future host-authoritative session can own it.

enum State { BOOT, MENU, DRIVE, RELOAD }

const STATE_NAMES: PackedStringArray = ["boot", "menu", "drive", "reload"]

signal state_changed(from: int, to: int)
signal toast(text: String)
signal pack_changed()

var state: int = State.BOOT
## The loaded pack, or null (the engine ships no content - reVC model).
var pack = null  # BspkPack or null
## Gameplay tunables. Defaults are fallbacks; the pack's gameplay.json
## overrides them at load time (src/config.rs parity).
var cfg: Dictionary = {}
var args: PackedStringArray = []
var auto_start := false
var url_pending := ""

var _http: HTTPRequest


func _init() -> void:
        args = OS.get_cmdline_user_args()
        _register_input()
        cfg = {
                "fare": 3500,
                "crash_cost": 10000,
                "board_batch": 6,
                "start_money": 50000,
                "spbu_refill_cost": 2000,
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
                _download_pack(url_pending)
        elif bspack_arg != "":
                load_pack_path(bspack_arg)
        else:
                # desktop replacement for the hosted auto-load sample: the last
                # successfully loaded pack loads again by itself
                var last := _settings_get("last_pack", "")
                if last != "" and FileAccess.file_exists(last):
                        load_pack_path(last)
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


## 10000 -> "Rp 10.000" (Indonesian currency: dot thousands separator).
func fmt_rp(v: int) -> String:
        var s := str(v)
        var out := ""
        var count := 0
        for i in range(s.length() - 1, -1, -1):
                out = s[i] + out
                count += 1
                if count % 3 == 0 and i > 0:
                        out = "." + out
        return "Rp " + out


## Load a .bspk from a local path. Returns true on success.
func load_pack_path(path: String) -> bool:
        Debug.dlog("[pack] loading %s" % path)
        var p := BspkPack.load_from_path(path)
        if p == null:
                Debug.dlog("[pack] failed to load '%s'" % path)
                toast.emit("Paket gagal dimuat — periksa lokasi file: %s" % path)
                return false
        _apply_pack(p)
        Debug.dlog("[pack] loaded '%s' (bus: %s)" % [p.manifest.get("name", "?"), p.bus_name()])
        return true


## Download a .bspk from a URL (desktop: no CORS restrictions).
func _download_pack(url: String) -> void:
        Debug.dlog("[pack] downloading %s" % url)
        _http = HTTPRequest.new()
        add_child(_http)
        _http.request_completed.connect(_on_download_done)
        var err := _http.request(url)
        if err != OK:
                toast.emit("Cannot start download: %s" % error_string(err))


func _on_download_done(result: int, code: int, _headers: PackedStringArray, body: PackedByteArray) -> void:
        if result != HTTPRequest.RESULT_SUCCESS or code < 200 or code >= 300:
                toast.emit("Download failed (result %d, code %d)" % [result, code])
                return
        var path := "user://downloaded_%d.bspk" % (Time.get_ticks_msec() % 1000000)
        var f := FileAccess.open(path, FileAccess.WRITE)
        if f == null:
                toast.emit("Cannot write downloaded pack")
                return
        f.store_buffer(body)
        f.close()
        load_pack_path(ProjectSettings.globalize_path(path))


func _apply_pack(p) -> void:
        pack = p
        var g: Dictionary = p.gameplay
        if not g.is_empty():
                for key: String in ["fare", "crash_cost", "start_money", "board_batch", "spbu_refill_cost"]:
                        if g.has(key):
                                cfg[key] = g[key]
                Debug.dlog("[config] gameplay from pack: fare %d, crash %d, start %d, batch %d, spbu %d" % [
                        cfg["fare"], cfg["crash_cost"], cfg["start_money"], cfg["board_batch"], cfg["spbu_refill_cost"]])
        _settings_set("last_pack", p.source_path)
        pack_changed.emit()


func _settings_get(key: String, fallback: String) -> String:
        var cf := ConfigFile.new()
        if cf.load("user://settings.cfg") != OK:
                return fallback
        var v = cf.get_value("game", key, fallback)
        return str(v)


func _settings_set(key: String, value: String) -> void:
        var cf := ConfigFile.new()
        cf.load("user://settings.cfg")
        cf.set_value("game", key, value)
        cf.save("user://settings.cfg")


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
