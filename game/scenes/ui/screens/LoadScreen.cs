using Godot;
using BusSimulator.Autoloads;

namespace BusSimulator.UI.Screens;

/// <summary>
/// The content loader: a full overlay board with three ways in - a local file
/// path (with a folder browser), a download URL, and the recent content the player
/// already loaded (persisted in settings.cfg).
///
/// Closing rules (the point of this screen):
///   - a SUCCESSFUL load closes the screen automatically - the board is done,
///     the title screen picks up the new manifest and Drive unlocks;
///   - a FAILED load keeps the screen open with the error in the status line,
///     so the player can fix the path/URL without reopening everything.
/// </summary>
public sealed partial class LoadScreen : Control
{
    [Signal] public delegate void ClosedEventHandler();

    public LineEdit PathEdit = null!;
    public LineEdit UrlEdit = null!;
    public Button BrowseButton = null!;
    public Button LoadButton = null!;
    public Button DownloadButton = null!;
    public VBoxContainer RecentBox = null!;
    public Label RecentCaption = null!;
    public Label StatusLabel = null!;

    private FileDialog _fileDialog = null!;

    public LoadScreen()
    {
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Visible = false;
    }

    public override void _Ready()
    {
        Build();
        Game.Instance.ContentChanged += OnPackLoaded;
        Game.Instance.ContentLoadFailed += OnLoadFailed;
    }

    public override void _ExitTree()
    {
        Game.Instance.ContentChanged -= OnPackLoaded;
        Game.Instance.ContentLoadFailed -= OnLoadFailed;
        base._ExitTree();
    }

    private void Build()
    {
        VBoxContainer vb = UiBuilder.Board(this, "LOAD CONTENT", 640, 0.45f);

        // --- load from file ------------------------------------------------
        UiBuilder.Caption(vb, "LOAD FROM FILE");
        HBoxContainer row1 = UiBuilder.Row(vb, 8);
        PathEdit = new LineEdit();
        PathEdit.Name = "PathEdit";
        PathEdit.PlaceholderText = "Path to a .scs content directory — Enter to load";
        PathEdit.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        PathEdit.TextSubmitted += _ => LoadFromPathField();
        row1.AddChild(PathEdit);
        BrowseButton = UiBuilder.Button(row1, "Browse…");
        BrowseButton.Pressed += () => _fileDialog.PopupCenteredRatio(0.6f);
        LoadButton = UiBuilder.Button(vb, "Load content");
        LoadButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        LoadButton.Pressed += LoadFromPathField;

        UiBuilder.Rule(vb);

        // --- download from URL ---------------------------------------------
        UiBuilder.Caption(vb, "DOWNLOAD FROM URL");
        HBoxContainer row2 = UiBuilder.Row(vb, 8);
        UrlEdit = new LineEdit();
        UrlEdit.Name = "UrlEdit";
        UrlEdit.PlaceholderText = "https://…/content.zip — Enter to download";
        UrlEdit.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        UrlEdit.TextSubmitted += _ => DownloadFromField();
        row2.AddChild(UrlEdit);
        DownloadButton = UiBuilder.Button(row2, "Download");
        DownloadButton.Pressed += DownloadFromField;

        UiBuilder.Rule(vb);

        // --- recent content directories ---------------------------------------
        RecentCaption = UiBuilder.Caption(vb, "RECENT CONTENT");
        RecentBox = UiBuilder.Vcol(vb, 6);
        RecentBox.Name = "Recent";

        UiBuilder.Spacer(vb, 4, true);

        StatusLabel = UiBuilder.Label(vb, "", "StatusLine", "Status");
        // NEVER set TextOverrunBehavior on an autowrapping label: on 4.7 the
        // combination lays out zero lines and paints NOTHING (min collapses
        // to 1x1) - the load failure reason was invisible until this was found.
        // The min WIDTH bounds the hidden-before-layout wrap (a naked autowrap
        // label wraps at 1 px and explodes its min height into the thousands).
        StatusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        StatusLabel.CustomMinimumSize = new Vector2(400, 20);

        UiBuilder.BackButton(vb, () => EmitSignal(SignalName.Closed));

        _fileDialog = new FileDialog();
        _fileDialog.FileMode = FileDialog.FileModeEnum.OpenDir;
        _fileDialog.Access = FileDialog.AccessEnum.Filesystem;
        // DirSelected, not FileSelected: OPEN_DIR mode confirms with
        // dir_selected only, so the old file_selected wiring never fired.
        _fileDialog.DirSelected += path =>
        {
            PathEdit.Text = path;
            LoadPath(path);
        };
        AddChild(_fileDialog);
    }

    /// <summary>
    /// The screen became visible: refresh the recent list, clear the status,
    /// prefill the path with the last loaded directory (falling back to the
    /// detected ETS2 mod folder; left blank when neither is available), and
    /// put focus in the path field (Enter loads it straight away).
    /// </summary>
    public void Opened()
    {
        RefreshRecent();
        Status("", UiTheme.SteelD);
        if (PathEdit.Text.StripEdges() == "")
        {
            string last = Game.Instance.SettingsGet("game", "last_content", "").AsString();
            string prefill = last != "" ? last : Game.DefaultContentDir;
            if (prefill != "")
                PathEdit.Text = prefill;
        }
        PathEdit.GrabFocus();
    }

    // ---------------------------------------------------------------------------
    // loading (local + URL) - the auto-close lives in the ContentChanged handler
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Load whatever is in the path field (the Load button, Enter in the field,
    /// a recent-content click — and the --ui=load-error visual check).
    /// </summary>
    public void AttemptLoad()
    {
        LoadFromPathField();
    }

    private void LoadFromPathField()
    {
        string path = PathEdit.Text.StripEdges();
        if (path == "")
        {
            Status("Enter a content directory path first (or use Browse…).", UiTheme.Crimson);
            return;
        }
        LoadPath(path);
    }

    private void LoadPath(string path)
    {
        Status($"Loading {path.GetFile()} …", UiTheme.Amber);
        Game.Instance.LoadContentPath(path);
        // success: OnPackLoaded closes this screen.
        // failure: OnLoadFailed keeps it open with the reason.
    }

    private void DownloadFromField()
    {
        string url = UrlEdit.Text.StripEdges();
        if (url == "")
        {
            Status("Enter a .zip URL first.", UiTheme.Crimson);
            return;
        }
        Status($"Downloading {url} …", UiTheme.Amber);
        UrlEdit.Text = "";
        Game.Instance.DownloadContent(url);
    }

    /// <summary>
    /// Content finished loading while this screen is up: close it automatically -
    /// the title screen takes over with the new manifest.
    /// </summary>
    private void OnPackLoaded()
    {
        if (Visible)
            EmitSignal(SignalName.Closed);
    }

    /// <summary>A load failed: stay open, show the reason.</summary>
    private void OnLoadFailed(string reason)
    {
        if (Visible)
            Status(reason, UiTheme.Crimson);
    }

    private void Status(string text, Color color)
    {
        StatusLabel.Text = text;
        StatusLabel.AddThemeColorOverride("font_color", color);
        Debug.Instance.Dlog($"[load] status: {text}");
    }

    // ---------------------------------------------------------------------------
    // recent content directories (persisted by Game; shown as one-click loads)
    // ---------------------------------------------------------------------------

    private void RefreshRecent()
    {
        foreach (Node child in RecentBox.GetChildren())
            child.QueueFree();
        System.Collections.Generic.List<string> recents = Game.Instance.RecentContent();
        RecentCaption.Visible = recents.Count != 0;
        RecentBox.Visible = recents.Count != 0;
        foreach (string path in recents)
        {
            Button b = UiBuilder.Button(RecentBox, $"{path.GetFile()}  ·  {path.GetBaseDir()}");
            b.TooltipText = path;
            b.Alignment = HorizontalAlignment.Left;
            b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            string target = path;
            b.Pressed += () =>
            {
                PathEdit.Text = target;
                LoadPath(target);
            };
        }
    }
}
