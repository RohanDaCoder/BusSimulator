extends Node
## UI rect probe - dump the HUD tree with global rects (headless).
## Run: godot --headless --path game res://tests/ui_rect_probe.tscn -- --bspack=PATH

func _ready() -> void:
	var path := ""
	for a in OS.get_cmdline_user_args():
		if a.begins_with("--bspack="):
			path = a.substr("--bspack=".length())
	if path == "":
		print("no --bspack=")
		get_tree().quit(1)
		return
	Game.load_pack_path(path)
	Game.auto_start = true
	var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
	await get_tree().process_frame
	get_tree().root.add_child(main)
	await get_tree().process_frame
	await get_tree().process_frame
	await get_tree().process_frame
	var hud: CanvasLayer = main.get_node_or_null("HUD")
	if hud == null:
		print("no HUD")
		get_tree().quit(1)
		return
	var vp := get_viewport()
	print("viewport size: ", vp.get_visible_rect().size)
	_dump(hud.get_node("Root"), 0)
	get_tree().quit(0)


func _dump(n: Node, depth: int) -> void:
	if n is Control:
		var c := n as Control
		var rect := c.get_global_rect()
		print("%s%s [%s] vis=%s rect=(%.0f, %.0f, %.0f x %.0f) min=%s" % [
				"  ".repeat(depth), c.name, c.get_class(), c.visible,
				rect.position.x, rect.position.y, rect.size.x, rect.size.y,
				c.get_minimum_size()])
	for child in n.get_children():
		_dump(child, depth + 1)
