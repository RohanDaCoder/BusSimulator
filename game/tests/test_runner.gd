extends Node
## Headless test coordinator (CI gate) — booted as a SCENE, not via --script:
##   godot --headless --path game res://tests/test_scene.tscn
## Full pipeline with a real pack (not committed — build one with
## tools/bussid_pack.py first):
##   godot --headless --path game res://tests/test_scene.tscn -- \
##       --bspack=/path/to/pack.bspk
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

# Order matters: test_pack_pipeline writes user://test_fixture.bspk, the
# camera / UI / boot suites read it, and test_invalid_packs writes the
# garbage file the UI flow re-tries. With a real --bspack the integration
# suite replaces the UI flow + fixture boot (a pack is already loaded).
const ALWAYS: Array = [
	preload("res://tests/test_parse_all.gd"),
	preload("res://tests/test_bmsh.gd"),
	preload("res://tests/test_road_network.gd"),
	preload("res://tests/test_pack_pipeline.gd"),
	preload("res://tests/test_camera_collision.gd"),
	preload("res://tests/test_collision_model.gd"),
	preload("res://tests/test_invalid_packs.gd"),
	preload("res://tests/test_updater.gd"),
]
const WITHOUT_PACK: Array = [
	# UI flow first (screens, focus, auto-close of the load screen),
	# then the fixture app boot for the drive pipeline
	preload("res://tests/test_ui_flow.gd"),
	preload("res://tests/test_app_boot.gd"),
]
const WITH_PACK: Array = [
	preload("res://tests/test_real_pack.gd"),
]


func _ready() -> void:
	var order := ALWAYS.duplicate()
	order.append_array(
		WITH_PACK if Game.arg_value("--bspack=") != "" else WITHOUT_PACK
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
