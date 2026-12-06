class_name Fmt
extends RefCounted
## English number formatting — the ONE copy of every digits-with-separators
## loop in the game (it was duplicated verbatim in Game.fmt_money and
## title_screen._fmt_int before this module). Pure statics.
##
## English conventions only, forever (AGENTS.md §0): "10,000" not "10.000",
## "1.4 km" not "1,4 km". The pack's currency_symbol is PACK content and
## is passed in by the caller — formatting stays engine-side English.


## 8000 -> "8,000" (English thousands separator).
static func thousands(v: int) -> String:
	var s := str(v)
	var out := ""
	var count := 0
	for i in range(s.length() - 1, -1, -1):
		out = s[i] + out
		count += 1
		if count % 3 == 0 and i > 0:
			out = "," + out
	return out


## 10000 -> "10,000"; with a symbol, "$ 10,000" (the symbol is pack content,
## already upper-cased/left-aligned by whoever wrote gameplay.json).
static func money(v: int, symbol := "") -> String:
	var out := thousands(v)
	return "%s %s" % [symbol, out] if symbol != "" else out


## 412 -> "412 m"; 1420 -> "1.4 km" (English decimal point).
static func dist(d: int) -> String:
	if d < 1000:
		return "%d m" % d
	return "%.1f km" % (float(d) / 1000.0)


## 874.2 -> "874 m"; 1530.0 -> "1.5 km".
static func km(m: float) -> String:
	if m < 1000.0:
		return "%d m" % int(m)
	return "%.1f km" % (m / 1000.0)
