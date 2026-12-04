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


func dlog(msg: String) -> void:
	if not enabled:
		return
	_lines.append({"t": _elapsed(), "msg": msg})
	if _lines.size() > MAX_LINES:
		_lines.remove_at(0)
	print(msg)


func set_stat(key: String, value) -> void:
	stats[key] = value


## Everything a bug report needs (matches the Rust dump() layout).
func dump() -> String:
	var out := ""
	out += "BUS SIM DEBUG  (F3 overlay - F4 log - --debug)\n"
	out += "time: %.2fs after debug init\n\n" % _elapsed()
	var keys := stats.keys()
	keys.sort()
	for k: String in keys:
		out += "%s: %s\n" % [k, str(stats[k])]
	out += "\nrecent log:\n"
	for l in _lines:
		out += "[%8.2fs] %s\n" % [float(l["t"]), l["msg"]]
	return out


func recent_lines() -> Array[Dictionary]:
	return _lines


func _elapsed() -> float:
	if _t0 < 0.0:
		return 0.0
	return Time.get_ticks_msec() / 1000.0 - _t0
