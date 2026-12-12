extends Node
## Game service (autoload): top-level state machine, gameplay config,
## settings persistence, audio bus control, InputMap registration, SCS
## content loading (directory path + URL download) and CLI args.
##
## The engine ships no content (reVC model): every map, bus, texture and
## sound comes from a CONTENT DIRECTORY of .scs archives the player
## provides (BSN ETS2 1.48 mod files) plus the optional gameplay.json
## sidecar — see docs/CONTENT.md. The loaded set is a ContentSource (the
## C# layer, ScsContent); the builders consume the interface, never the
## format.
##
## Multiplayer note (see Net autoload + AGENTS.md): this autoload holds
## SERVICES only (config, state id, content, settings). Per-run gameplay
## state lives on the World node, so a future host-authoritative session
## can own it.

enum State { BOOT, MENU, DRIVE, RELOAD }

const STATE_NAMES: PackedStringArray = ["boot", "menu", "drive", "reload"]
const ScsContent := preload("res://src/Content/ScsContent.cs")
## The default content folder — the standard ETS2 mod location, where the
## player's installed mods already live. It auto-loads at boot when no
## --scs= was passed and nothing was previously loaded, and it prefills the
## load screen's path field.
const DEFAULT_CONTENT_DIR := "C:/Users/User/Documents/Euro Truck Simulator 2/mod"

signal state_changed(from: int, to: int)
signal toast(text: String)
signal content_changed()
signal content_load_failed(reason: String)

var state: int = State.BOOT
## The loaded content source, or null (the engine ships no content).
var content = null  # ContentSource (ScsContent) or null
## Gameplay tunables. Defaults are fallbacks; the sidecar's economy section
## overrides them at load time.
var cfg: Dictionary = {}
var args: PackedStringArray = []
var auto_start := false
var url_pending := ""
## A load failure that happened before the UI existed (a --scs= that fails
## at boot). main.gd replays it when the UI comes up: a short toast plus the
## full reason on the title screen's warning line.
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
        var scs_arg := arg_value("--scs=")
        url_pending = arg_value("--url=")
        if url_pending != "":
                download_content(url_pending)
        elif scs_arg != "":
                load_content_path(scs_arg)
        else:
                # the last successfully loaded content directory loads again
                # by itself
                var last := str(settings_get("game", "last_content", ""))
                if last != "" and DirAccess.dir_exists_absolute(last):
                        load_content_path(last)
                elif DirAccess.dir_exists_absolute(DEFAULT_CONTENT_DIR):
                        load_content_path(DEFAULT_CONTENT_DIR)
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
        return content != null and content.CanDrive()


## Engine version, from project.godot (application/config/version). Keep it
## in sync with the release tag - release.yml verifies the match on every tag.
func version() -> String:
        return str(ProjectSettings.get_setting("application/config/version", "0.0.0"))

# ---------------------------------------------------------------------------
# money - plain English formatting; the currency symbol is CONTENT
# (the sidecar's economy "currency_symbol")
# ---------------------------------------------------------------------------

## 10000 -> "10,000"; with a symbol set, "Rp 10,000". The loop lives in
## Fmt.thousands (the one copy); the currency symbol is content.
func fmt_money(v: int) -> String:
        return Fmt.money(v, str(cfg.get("currency_symbol", "")))

# ---------------------------------------------------------------------------
# content loading (local directory + URL download)
# ---------------------------------------------------------------------------

## Load a content directory of .scs archives. Returns true on success. A
## malformed set never crashes: the loader rejects it with a
## player-readable reason (ScsContent.LastError) and the load screen stays
## open for another.
func load_content_path(path: String) -> bool:
        Debug.dlog("[content] loading %s" % path)
        var source = ScsContent.new()
        if not source.OpenDir(path):
                var reason := str(source.LastError())
                if reason == "":
                        reason = "unknown error"
                Debug.dlog("[content] failed to load '%s': %s" % [path, reason])
                boot_error = reason
                boot_error_file = path.get_file()
                content_load_failed.emit("Cannot load this content — %s. Try another directory." % reason)
                toast.emit("Failed to load content: %s" % path.get_file())
                return false
        boot_error = ""
        boot_error_file = ""
        _apply_content(source)
        Debug.dlog("[content] loaded '%s' (map: %s, bus: %s)" % [
                        path.get_file(), source.MapName(), source.BusName()])
        return true


## Download a .zip that contains .scs archives (desktop: no CORS
## restrictions), unpack it into a content directory and load it.
func download_content(url: String) -> void:
        Debug.dlog("[content] downloading %s" % url)
        _http = HTTPRequest.new()
        add_child(_http)
        _http.request_completed.connect(_on_download_done)
        var err := _http.request(url)
        if err != OK:
                var reason := "Cannot start the download: %s" % error_string(err)
                content_load_failed.emit(reason)
                toast.emit(reason)


func _on_download_done(result: int, code: int, _headers: PackedStringArray, body: PackedByteArray) -> void:
        if result != HTTPRequest.RESULT_SUCCESS or code < 200 or code >= 300:
                var reason := "Download failed (result %d, code %d)" % [result, code]
                content_load_failed.emit(reason)
                toast.emit(reason)
                return
        var dir := "user://downloaded_content_%d" % (Time.get_ticks_msec() % 1000000)
        if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(dir)) != OK \
                        or not _unpack_scs_zip(body, dir):
                content_load_failed.emit("The download is not a .zip of .scs archives")
                toast.emit("The download is not a .zip of .scs archives")
                return
        load_content_path(ProjectSettings.globalize_path(dir))


## Unpack a zip's .scs files (top level or one folder deep) into dir.
func _unpack_scs_zip(body: PackedByteArray, dir: String) -> bool:
        var tmp := ProjectSettings.globalize_path("%s/_pack.zip" % dir)
        var f := FileAccess.open(tmp, FileAccess.WRITE)
        if f == null:
                return false
        f.store_buffer(body)
        f.close()
        var reader := ZIPReader.new()
        if reader.open(tmp) != OK:
                return false
        var writer := DirAccess.open(dir)
        var unpacked := 0
        for path in reader.get_files():
                if not path.to_lower().ends_with(".scs"):
                        continue
                var target := "%s/%s" % [dir, path.get_file()]
                var wf := FileAccess.open(target, FileAccess.WRITE)
                if wf == null:
                        continue
                wf.store_buffer(reader.read_file(path))
                wf.close()
                unpacked += 1
        writer.remove("_pack.zip")
        return unpacked > 0


func _apply_content(source) -> void:
        if content != null:
                content.CloseArchives() # release the replaced set's .scs handles
        content = source
        var g: Dictionary = source.GetGameplay()
        if not g.is_empty():
                for key: String in ["fare", "crash_cost", "start_money", "board_batch",
                                "fuel_refill_cost", "currency_symbol"]:
                        if g.has(key):
                                cfg[key] = g[key]
                Debug.dlog("[config] gameplay from sidecar: fare %d, crash %d, start %d, batch %d, fuel %d" % [
                                cfg["fare"], cfg["crash_cost"], cfg["start_money"],
                                cfg["board_batch"], cfg["fuel_refill_cost"]])
        _settings_set("game", "last_content", source.SourcePath())
        _remember_recent(source.SourcePath())
        content_changed.emit()

# ---------------------------------------------------------------------------
# recent content directories (the Load Content screen lists them for
# one-click loading)
# ---------------------------------------------------------------------------

## The most recent successfully loaded content directories, newest first,
## capped at 5. Only directories that still exist are listed.
func recent_content() -> Array:
        var out: Array = []
        for path in settings_get("game", "recent_content", []):
                if DirAccess.dir_exists_absolute(str(path)):
                        out.append(str(path))
        return out


func _remember_recent(path: String) -> void:
        if path == "":
                return
        var recents: Array = []
        for p in settings_get("game", "recent_content", []):
                if str(p) != path:
                        recents.append(str(p))
        recents.push_front(path)
        _settings_set("game", "recent_content", recents.slice(0, 5))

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


## The value of a `--key=value` CLI user argument, "" when absent. The ONE
## copy (main.gd, the test runner and the probe all used to carry their own).
func arg_value(prefix: String) -> String:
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
        _action("debug_collisions", [KEY_F5])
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
