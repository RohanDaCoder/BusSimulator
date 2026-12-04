extends Node
## Debug service (autoload): verbose dlog ring buffer, F3 overlay flag,
## live stats registry and a text dump for bug reports.
## Ported from src/debug.rs (Bevy): `?debug=1` became `--debug` (CLI).

## Verbose logging (F4 / --debug). When off, dlog() is a no-op (like the
## Rust `dlog!` macro gating on the same flag).
var enabled := false
## Debug overlay visibility (F3).
var overlay_visible := false

const MAX_LINES := 200

var _lines: Array[Dictionary] = []
## Live stats for the overlay: "bus.kmh" -> value. Systems push each frame.
var stats: Dictionary = {}
var _t0 := -1.0


func _ready() -> void:
	_t0 = Time.get_ticks_msec() / 1000.0


default_func_dlog_placeholder


placeholder_more


func set_stat(key: String, value) -> void:
	stats[key] = value


placeholder_dump

func recent_lines() -> Array[Dictionary]:
	return _lines


func _elapsed() -> float:
	if _t0 < 0.0:
		return 0.0
	return Time.get_ticks_msec() / 1000.0 - _t0
