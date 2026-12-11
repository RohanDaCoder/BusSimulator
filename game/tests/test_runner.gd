extends Node
## Headless test coordinator (CI gate) — booted as a SCENE, not via --script:
##   godot --headless --path game res://tests/test_scene.tscn
## Full pipeline with a real content set (not committed — put the .scs
## archives in a directory with a gameplay.json sidecar first):
##   godot --headless --path game res://tests/test_scene.tscn -- \
##       --scs=/path/to/content-dir
##
## Why a scene and not `--script`: --script mode parses before the global
## class_name cache and autoload names are registered, so half the project
## cannot even compile there. Booting a scene exercises the SAME load path
## as the real game (autoloads, class cache, main.tscn instantiation).
##
## The coordinator does nothing itself: one suite per file under tests/
## (each extends TestCase and overrides run()), this file only fixes the
## order, aggregates the counters and turns failures into the exit code —
## quit(1) — because script errors and failed checks do NOT make godot
## exit non-zero by themselves (see the godot-gdscript-headless-testing
## skill).

# Order matters: test_scs_loader writes the user://scs_fixture content sets
# the camera / collision / converters / UI / boot suites read.
const ALWAYS: Array = [
	preload("res://tests/test_parse_all.gd"),
	preload("res://tests/test_road_network.gd"),
	preload("res://tests/test_scs_loader.gd"),
	preload("res://tests/test_scs_converters.gd"),
	preload("res://tests/test_camera_collision.gd"),
	preload("res://tests/test_collision_model.gd"),
	preload("res://tests/test_updater.gd"),
]
const WITHOUT_CONTENT: Array = [
	# UI flow first (screens, focus, auto-close of the load screen),
	# then the fixture app boot for the drive pipeline
	preload("res://tests/test_ui_flow.gd"),
	preload("res://tests/test_app_boot.gd"),
]
const WITH_CONTENT: Array = [
	# the real-content integration suite: swap the synthetic fixture for
	# the player's own .scs set (--scs=)
	preload("res://tests/test_scs_real.gd"),
]


func _ready() -> void:
	var order := ALWAYS.duplicate()
	order.append_array(
		WITH_CONTENT if Game.arg_value("--scs=") != "" else WITHOUT_CONTENT
	)
	var checks := 0
	var fails := 0
	for script: GDScript in order:
		var suite := script.new() as TestCase
		add_child(suite)
		await suite.run()
		checks += suite._checks
		fails += suite._fails
		suite.queue_free()
	print("=== %d checks, %d failed ===" % [checks, fails])
	get_tree().quit(1 if fails > 0 else 0)
