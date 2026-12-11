extends TestCase
## UI flow: separated screens, keyboard focus, the load screen's
## auto-close on success / stay-open-with-reason on failure, pause
## stacking over DRIVE, and settings persistence (AGENTS.md §3b —
## screens never reach into each other, only ui.gd connects).

func run() -> void:
	print("=== ui flow (screens + auto-close) ===")
	# fresh-boot equivalent for the no-content title checks (a local
	# user:// may remember the last content and autoload it at boot)
	Game.content = null
	Game.auto_start = false
	var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
	await get_tree().process_frame
	get_tree().root.add_child(main)
	await get_tree().process_frame
	await get_tree().process_frame
	var ui: CanvasLayer = main.get_node_or_null("UI")
	_check("ui: coordinator exists", ui != null)
	if ui == null:
		return
	_check("ui: fonts loaded", ui.fonts_loaded())
	_check("ui: title visible in MENU", ui.title_screen.visible)
	_check("ui: drive hud hidden in MENU", not ui.drive_hud.visible)
	_check("ui: title explains the no-content state", ui.title_screen.explainer_label.visible)
	_check("ui: drive disabled without content", ui.title_screen.drive_button.disabled)

	# the load screen opens on top of the title and keeps focus on the path
	ui.open_load()
	await get_tree().process_frame
	_check("ui: load screen opens", ui.load_screen.visible)
	_check("ui: title hidden behind the load screen", not ui.title_screen.visible)

	# a FAILED load keeps the screen open with the reason — the player
	# fixes the path and tries another directory (never a crash)
	var bad := ProjectSettings.globalize_path("user://scs_fixture_badsidecar")
	_check("ui: invalid content rejected from the loader", not Game.load_content_path(bad))
	await get_tree().process_frame
	_check("ui: load screen stays open on failure", ui.load_screen.visible)
	_check("ui: failure reason shown in the status line", ui.load_screen.status_label.text != "")

	# a successful load closes the load screen AUTOMATICALLY and unlocks
	# Drive on the title screen
	var fixture := ProjectSettings.globalize_path("user://scs_fixture")
	_check("ui: fixture content loads from the loader", Game.load_content_path(fixture))
	await get_tree().process_frame
	_check("ui: load screen auto-closed after a load", not ui.load_screen.visible)
	_check("ui: title back after the load", ui.title_screen.visible)
	_check("ui: drive unlocked after a load", not ui.title_screen.drive_button.disabled)
	_check("ui: title manifest shows the map", ui.title_screen.manifest_rows[2].value.text == "fixture")
	_check("ui: money formatted with the content currency", Game.fmt_money(60000) == "$ 60,000")

	# pause: Esc freezes the world, the pause board comes up, Esc resumes
	Game.set_state(Game.State.DRIVE)
	await get_tree().process_frame
	_check("ui: drive hud visible in DRIVE", ui.drive_hud.visible)
	ui.open_pause()
	await get_tree().process_frame
	_check("ui: pause freezes the tree", get_tree().paused and ui.pause_menu.visible)
	ui.open_settings("pause")
	await get_tree().process_frame
	_check("ui: settings stacks over pause", ui.settings_screen.visible and ui.pause_menu.visible == false)
	ui.close_settings()
	await get_tree().process_frame
	_check("ui: closing settings returns to pause", ui.pause_menu.visible)
	ui.close_pause()
	await get_tree().process_frame
	_check("ui: resume unfreezes the tree", not get_tree().paused and not ui.pause_menu.visible)

	# settings persist through the Game service
	Game.set_volume(0.5)
	Game.set_muted(true)
	_check("ui: settings persist", absf(Game.volume() - 0.5) < 0.001 and Game.is_muted())
	Game.set_muted(false)

	Game.set_state(Game.State.MENU)
	await get_tree().process_frame
	_check("ui: back to the title screen", ui.title_screen.visible and not ui.drive_hud.visible)
	main.queue_free()
	await get_tree().process_frame
