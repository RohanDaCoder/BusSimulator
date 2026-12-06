extends Control
## The content loader: a full overlay board with three ways in - a local file
## path (with a file browser), a download URL, and the recent packs the player
## already loaded (persisted in settings.cfg).
##
## Closing rules (the point of this screen):
##   - a SUCCESSFUL load closes the screen automatically - the board is done,
##     the title screen picks up the new manifest and Drive unlocks;
##   - a FAILED load keeps the screen open with the error in the status line,
##     so the player can fix the path/URL without reopening everything.

const UiTheme := preload("res://scenes/ui/ui_theme.gd")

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
        Game.pack_changed.connect(_on_pack_loaded)
        Game.pack_load_failed.connect(_on_load_failed)


func _build() -> void:
        # the dim: the world stays visible behind, but clearly not in focus
        var dim := ColorRect.new()
        dim.name = "Dim"
        dim.color = Color(UiTheme.RUBBER, 0.45)
        dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        add_child(dim)

        var host := CenterContainer.new()
        host.name = "BoardHost"
        host.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        add_child(host)

        var board := PanelContainer.new()
        board.name = "Board"
        board.custom_minimum_size = Vector2(640, 0)
        host.add_child(board)

        var vb := VBoxContainer.new()
        vb.add_theme_constant_override("separation", 10)
        board.add_child(vb)

        var title := Label.new()
        title.name = "Title"
        title.theme_type_variation = "PanelTitle"
        title.text = "LOAD CONTENT"
        vb.add_child(title)

        _rule(vb)

        # --- load from file ------------------------------------------------
        _caption(vb, "LOAD FROM FILE")
        path_edit = LineEdit.new()
        path_edit.name = "PathEdit"
        path_edit.placeholder_text = "Path to a .bspk pack — Enter to load"
        path_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        path_edit.text_submitted.connect(func(_t: String) -> void: _load_from_path_field())
        browse_button = Button.new()
        browse_button.text = "Browse…"
        browse_button.pressed.connect(func() -> void: file_dialog.popup_centered_ratio(0.6))
        var row1 := HBoxContainer.new()
        row1.add_theme_constant_override("separation", 8)
        row1.add_child(path_edit)
        row1.add_child(browse_button)
        vb.add_child(row1)
        load_button = Button.new()
        load_button.text = "Load pack"
        load_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        load_button.pressed.connect(func() -> void: _load_from_path_field())
        vb.add_child(load_button)

        _rule(vb)

        # --- download from URL ---------------------------------------------
        _caption(vb, "DOWNLOAD FROM URL")
        url_edit = LineEdit.new()
        url_edit.name = "UrlEdit"
        url_edit.placeholder_text = "https://…/pack.bspk — Enter to download"
        url_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        url_edit.text_submitted.connect(func(_t: String) -> void: _download_from_field())
        download_button = Button.new()
        download_button.text = "Download"
        download_button.pressed.connect(func() -> void: _download_from_field())
        var row2 := HBoxContainer.new()
        row2.add_theme_constant_override("separation", 8)
        row2.add_child(url_edit)
        row2.add_child(download_button)
        vb.add_child(row2)

        _rule(vb)

        # --- recent packs ----------------------------------------------------
        recent_caption = _caption(vb, "RECENT PACKS")
        recent_box = VBoxContainer.new()
        recent_box.name = "Recent"
        recent_box.add_theme_constant_override("separation", 6)
        vb.add_child(recent_box)

        var spacer := Control.new()
        spacer.mouse_filter = Control.MOUSE_FILTER_IGNORE
        spacer.custom_minimum_size = Vector2(0, 4)
        spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
        vb.add_child(spacer)

        status_label = Label.new()
        status_label.name = "Status"
        status_label.theme_type_variation = "StatusLine"
        # NEVER set text_overrun_behavior on an autowrapping label: on 4.7 the
        # combination lays out zero lines and paints NOTHING (min collapses
        # to 1x1) - the load failure reason was invisible until this was found.
        # The min WIDTH bounds the hidden-before-layout wrap (a naked autowrap
        # label wraps at 1 px and explodes its min height into the thousands).
        status_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        status_label.custom_minimum_size = Vector2(400, 20)
        vb.add_child(status_label)

        var back := Button.new()
        back.text = "Back"
        back.pressed.connect(func() -> void: closed.emit())
        vb.add_child(back)

        file_dialog = FileDialog.new()
        file_dialog.file_mode = FileDialog.FILE_MODE_OPEN_FILE
        file_dialog.access = FileDialog.ACCESS_FILESYSTEM
        file_dialog.filters = PackedStringArray(["*.bspk ; Bus Simulator resource pack"])
        file_dialog.file_selected.connect(func(path: String) -> void:
                        path_edit.text = path
                        _load_path(path))
        add_child(file_dialog)


func _rule(vb: VBoxContainer) -> void:
        var hair := HSeparator.new()
        hair.mouse_filter = Control.MOUSE_FILTER_IGNORE
        vb.add_child(hair)


func _caption(vb: VBoxContainer, text: String) -> Label:
        var lab := Label.new()
        lab.theme_type_variation = "SectionLabel"
        lab.text = text
        vb.add_child(lab)
        return lab


## The screen became visible: refresh the recent list, clear the status, put
## focus in the path field (typing a location is the next action).
func opened() -> void:
        _refresh_recent()
        _status("", UiTheme.STEEL_D)
        path_edit.grab_focus()


# ---------------------------------------------------------------------------
# loading (local + URL) - the auto-close lives in the pack_changed handler
# ---------------------------------------------------------------------------

## Load whatever is in the path field (the Load button, Enter in the field,
## a recent-pack click — and the --ui=load-error visual check).
func attempt_load() -> void:
        _load_from_path_field()


func _load_from_path_field() -> void:
        var path := path_edit.text.strip_edges()
        if path == "":
                _status("Enter a .bspk path first (or use Browse…).", UiTheme.CRIMSON)
                return
        _load_path(path)


func _load_path(path: String) -> void:
        _status("Loading %s …" % path.get_file(), UiTheme.AMBER)
        Game.load_pack_path(path)
        # success: _on_pack_loaded closes this screen.
        # failure: _on_load_failed keeps it open with the reason.


func _download_from_field() -> void:
        var url := url_edit.text.strip_edges()
        if url == "":
                _status("Enter a .bspk URL first.", UiTheme.CRIMSON)
                return
        _status("Downloading %s …" % url, UiTheme.AMBER)
        url_edit.text = ""
        Game.download_pack(url)


## A pack finished loading while this screen is up: close it automatically -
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
# recent packs (persisted by Game; shown as one-click loads)
# ---------------------------------------------------------------------------

func _refresh_recent() -> void:
        for child in recent_box.get_children():
                child.queue_free()
        var recents: Array = Game.recent_packs()
        recent_caption.visible = not recents.is_empty()
        recent_box.visible = not recents.is_empty()
        for path in recents:
                var b := Button.new()
                b.text = "%s  ·  %s" % [String(path).get_file(), String(path).get_base_dir()]
                b.tooltip_text = String(path)
                b.alignment = HORIZONTAL_ALIGNMENT_LEFT
                b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
                b.pressed.connect(func() -> void:
                                path_edit.text = String(path)
                                _load_path(String(path)))
                recent_box.add_child(b)
