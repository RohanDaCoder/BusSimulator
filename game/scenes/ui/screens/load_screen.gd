extends Control
## The content loader: a full overlay board with three ways in - a local file
## path (with a folder browser), a download URL, and the recent content the player
## already loaded (persisted in settings.cfg).
##
## Closing rules (the point of this screen):
##   - a SUCCESSFUL load closes the screen automatically - the board is done,
##     the title screen picks up the new manifest and Drive unlocks;
##   - a FAILED load keeps the screen open with the error in the status line,
##     so the player can fix the path/URL without reopening everything.

const UiTheme := preload("res://scenes/ui/ui_theme.gd")
const UiBuilder := preload("res://scenes/ui/ui_builder.gd")

signal closed

var path_edit: LineEdit
var url_edit: LineEdit
var browse_button: Button
var load_button: Button
var download_button: Button
var recent_box: VBoxContainer
var recent_caption: Label
var status_label: Label
var file_dialog: FileDialog


func _init() -> void:
        set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        visible = false


func _ready() -> void:
        _build()
        Game.content_changed.connect(_on_pack_loaded)
        Game.content_load_failed.connect(_on_load_failed)


func _build() -> void:
        var vb := UiBuilder.board(self, "LOAD CONTENT", 640, 0.45)

        # --- load from file ------------------------------------------------
        UiBuilder.caption(vb, "LOAD FROM FILE")
        var row1 := UiBuilder.row(vb, 8)
        path_edit = LineEdit.new()
        path_edit.name = "PathEdit"
        path_edit.placeholder_text = "Path to a .scs content directory — Enter to load"
        path_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        path_edit.text_submitted.connect(func(_t: String) -> void: _load_from_path_field())
        row1.add_child(path_edit)
        browse_button = UiBuilder.button(row1, "Browse…")
        browse_button.pressed.connect(func() -> void: file_dialog.popup_centered_ratio(0.6))
        load_button = UiBuilder.button(vb, "Load content")
        load_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        load_button.pressed.connect(func() -> void: _load_from_path_field())

        UiBuilder.rule(vb)

        # --- download from URL ---------------------------------------------
        UiBuilder.caption(vb, "DOWNLOAD FROM URL")
        var row2 := UiBuilder.row(vb, 8)
        url_edit = LineEdit.new()
        url_edit.name = "UrlEdit"
        url_edit.placeholder_text = "https://…/content.zip — Enter to download"
        url_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        url_edit.text_submitted.connect(func(_t: String) -> void: _download_from_field())
        row2.add_child(url_edit)
        download_button = UiBuilder.button(row2, "Download")
        download_button.pressed.connect(func() -> void: _download_from_field())

        UiBuilder.rule(vb)

        # --- recent content directories ---------------------------------------
        recent_caption = UiBuilder.caption(vb, "RECENT CONTENT")
        recent_box = UiBuilder.vcol(vb, 6)
        recent_box.name = "Recent"

        UiBuilder.spacer(vb, 4, true)

        status_label = UiBuilder.label(vb, "", "StatusLine", "Status")
        # NEVER set text_overrun_behavior on an autowrapping label: on 4.7 the
        # combination lays out zero lines and paints NOTHING (min collapses
        # to 1x1) - the load failure reason was invisible until this was found.
        # The min WIDTH bounds the hidden-before-layout wrap (a naked autowrap
        # label wraps at 1 px and explodes its min height into the thousands).
        status_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        status_label.custom_minimum_size = Vector2(400, 20)

        UiBuilder.back_button(vb, func() -> void: closed.emit())

        file_dialog = FileDialog.new()
        file_dialog.file_mode = FileDialog.FILE_MODE_OPEN_DIR
        file_dialog.access = FileDialog.ACCESS_FILESYSTEM
        file_dialog.file_selected.connect(func(path: String) -> void:
                        path_edit.text = path
                        _load_path(path))
        add_child(file_dialog)


## The screen became visible: refresh the recent list, clear the status,
## prefill the path with the last loaded directory (the ETS2 mod folder by
## default), and put focus in the path field (Enter loads it straight away).
func opened() -> void:
        _refresh_recent()
        _status("", UiTheme.STEEL_D)
        if path_edit.text.strip_edges() == "":
                var last := str(Game.settings_get("game", "last_content", ""))
                path_edit.text = last if last != "" else Game.DEFAULT_CONTENT_DIR
        path_edit.grab_focus()


# ---------------------------------------------------------------------------
# loading (local + URL) - the auto-close lives in the content_changed handler
# ---------------------------------------------------------------------------

## Load whatever is in the path field (the Load button, Enter in the field,
## a recent-content click — and the --ui=load-error visual check).
func attempt_load() -> void:
        _load_from_path_field()


func _load_from_path_field() -> void:
        var path := path_edit.text.strip_edges()
        if path == "":
                _status("Enter a content directory path first (or use Browse…).", UiTheme.CRIMSON)
                return
        _load_path(path)


func _load_path(path: String) -> void:
        _status("Loading %s …" % path.get_file(), UiTheme.AMBER)
        Game.load_content_path(path)
        # success: _on_pack_loaded closes this screen.
        # failure: _on_load_failed keeps it open with the reason.


func _download_from_field() -> void:
        var url := url_edit.text.strip_edges()
        if url == "":
                _status("Enter a .zip URL first.", UiTheme.CRIMSON)
                return
        _status("Downloading %s …" % url, UiTheme.AMBER)
        url_edit.text = ""
        Game.download_content(url)


## Content finished loading while this screen is up: close it automatically -
## the title screen takes over with the new manifest.
func _on_pack_loaded() -> void:
        if visible:
                closed.emit()


## A load failed: stay open, show the reason.
func _on_load_failed(reason: String) -> void:
        if visible:
                _status(reason, UiTheme.CRIMSON)


func _status(text: String, color: Color) -> void:
        status_label.text = text
        status_label.add_theme_color_override("font_color", color)
        Debug.dlog("[load] status: %s" % text)


# ---------------------------------------------------------------------------
# recent content directories (persisted by Game; shown as one-click loads)
# ---------------------------------------------------------------------------

func _refresh_recent() -> void:
        for child in recent_box.get_children():
                child.queue_free()
        var recents: Array = Game.recent_content()
        recent_caption.visible = not recents.is_empty()
        recent_box.visible = not recents.is_empty()
        for path in recents:
                var b := UiBuilder.button(recent_box, "%s  ·  %s" % [String(path).get_file(), String(path).get_base_dir()])
                b.tooltip_text = String(path)
                b.alignment = HORIZONTAL_ALIGNMENT_LEFT
                b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
                b.pressed.connect(func() -> void:
                                path_edit.text = String(path)
                                _load_path(String(path)))
