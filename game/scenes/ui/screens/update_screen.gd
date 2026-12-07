extends Control
## The update board: a newer release was found at launch (Updater.check()).
## Three ways on, per the update flow:
##   Update now            download -> SHA-256 verify -> single-file swap ->
##                         the engine restarts into the new version
##   Play current version  dismiss for THIS session (asked again next launch)
##   Remind me in N hours  dismiss AND write user://bs_update_delay, the
##                         timestamp until which the board stays hidden
## The progress/error line is driven by the Updater service (polled here);
## this screen only formats it - it never touches files or the network
## itself. "View release notes online" opens the release page in a browser.

const UiTheme := preload("res://scenes/ui/ui_theme.gd")
const UiBuilder := preload("res://scenes/ui/ui_builder.gd")

signal closed

var update_button: Button
var play_button: Button
var delay_button: Button
var notes_button: Button
var status_label: Label

var _installed_value: Label
var _available_value: Label
var _size_value: Label
var _info: Dictionary = {}


func _init() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	visible = false


func _ready() -> void:
	_build()
	Updater.install_failed.connect(_on_install_failed)


func _build() -> void:
	var vb := UiBuilder.board(self, "UPDATE AVAILABLE", 560)

	UiBuilder.label(vb, "A new version of Bus Simulator is ready to install.", "Body")
	UiBuilder.spacer(vb, 6, false)

	# the ticket-manifest rows of the two versions
	var rows := UiBuilder.vcol(vb, 4)
	rows.name = "Manifest"
	_installed_value = _manifest_row(rows, "Installed")
	_available_value = _manifest_row(rows, "Available")
	_size_value = _manifest_row(rows, "Download size")

	UiBuilder.rule(vb)
	UiBuilder.spacer(vb, 4, false)

	# the three ways on (this order is the update flow itself)
	update_button = UiBuilder.menu_button(vb, "Update now")
	update_button.pressed.connect(_on_update_pressed)
	play_button = UiBuilder.menu_button(vb, "Play current version")
	play_button.pressed.connect(func() -> void: closed.emit())
	delay_button = UiBuilder.menu_button(vb, "Remind me in 24 hours")
	delay_button.pressed.connect(_on_delay_pressed)
	notes_button = UiBuilder.button(vb, "View release notes online")
	notes_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	notes_button.pressed.connect(_on_notes_pressed)

	UiBuilder.spacer(vb, 4, true)

	# progress while installing, the reason when it failed (min width bounds
	# the hidden-before-layout autowrap - see AGENTS.md §3b; never combine
	# autowrap with text_overrun_behavior on this label)
	status_label = UiBuilder.label(vb, "", "StatusLine", "Status")
	status_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	status_label.custom_minimum_size = Vector2(400, 20)


## The screen became visible: fill the manifest rows from the update info
## and put focus on Update now (the primary action of this board).
func opened(info: Dictionary) -> void:
	_info = info
	var hours := int(info.get("delay_hours", 24))
	UiBuilder.set_text(_installed_value, "v%s" % Game.version())
	UiBuilder.set_text(_available_value, "v%s" % str(info.get("version", "?")))
	UiBuilder.set_text(_size_value, "%.1f MB" % (float(info.get("size", 0)) / 1048576.0))
	delay_button.text = "Remind me in 1 hour" if hours == 1 else "Remind me in %d hours" % hours
	_status("", UiTheme.STEEL_D)
	_set_busy(Updater.installing)
	update_button.grab_focus()


func _process(_dt: float) -> void:
	if not visible or not Updater.installing:
		return
	match Updater.phase:
		"download":
			var done := Updater.progress_bytes()
			var total := Updater.progress_total()
			if total > 0:
				_status("Downloading… %s of %s (%d%%)" % [
					_fmt_mb(done), _fmt_mb(total), int(done * 100.0 / float(total))], UiTheme.AMBER)
			else:
				_status("Downloading… %s" % _fmt_mb(done), UiTheme.AMBER)
		"verify":
			_status("Verifying the download…", UiTheme.AMBER)
		"apply":
			_status("Installing…", UiTheme.AMBER)


# ---------------------------------------------------------------------------
# the three ways on
# ---------------------------------------------------------------------------

func _on_update_pressed() -> void:
	if Updater.info.is_empty():
		_status("No update is available anymore - restart the game.", UiTheme.CRIMSON)
		return
	_set_busy(true)
	_status("Starting the download…", UiTheme.AMBER)
	Updater.install()


func _on_delay_pressed() -> void:
	Updater.delay_update(int(_info.get("delay_hours", 24)))
	closed.emit()


func _on_notes_pressed() -> void:
	var url := str(_info.get("notes_url", ""))
	if url != "":
		OS.shell_open(url)


func _on_install_failed(reason: String) -> void:
	if not visible:
		return
	_status(reason, UiTheme.CRIMSON)
	_set_busy(false)


# ---------------------------------------------------------------------------
# formatting
# ---------------------------------------------------------------------------

func _manifest_row(parent: Node, text: String) -> Label:
	var row := UiBuilder.row(parent, 8)
	UiBuilder.field_label(row, text, "ManifestLabel")
	# single-line ellipsis for long version strings (no autowrap here, so
	# overrun behavior is safe on this label)
	return UiBuilder.value_label(row, "ManifestValue", 200, true)


func _set_busy(busy: bool) -> void:
	update_button.disabled = busy
	play_button.disabled = busy
	delay_button.disabled = busy


func _status(text: String, color: Color) -> void:
	status_label.text = text
	status_label.add_theme_color_override("font_color", color)
	Debug.dlog("[update-board] %s" % text)


func _fmt_mb(bytes: int) -> String:
	return "%.1f MB" % (float(bytes) / 1048576.0)
