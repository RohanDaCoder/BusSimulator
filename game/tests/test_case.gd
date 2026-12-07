class_name TestCase
extends Node
## Base class for every test suite file under tests/ — owns the counters,
## the PASS/FAIL log line and nothing else. Suites override run() with
## their checks; the file name says what the suite covers.
##
## test_runner.gd (the coordinator) instantiates suites in a fixed order,
## awaits run(), then aggregates _checks/_fails into the exit code — a
## suite NEVER quits the tree itself.
##
## Why the counter exists: script errors and failed checks do NOT make
## godot exit non-zero by themselves (see the godot-gdscript-headless-
## testing skill) — counting here is what makes quit(1) meaningful.

var _checks := 0
var _fails := 0


## Override with the suite's checks. May await frames (the runner awaits).
func run() -> void:
	pass


func _check(name: String, ok: bool) -> void:
	_checks += 1
	if ok:
		print("  PASS  %s" % name)
	else:
		_fails += 1
		print("  FAIL  %s" % name)
