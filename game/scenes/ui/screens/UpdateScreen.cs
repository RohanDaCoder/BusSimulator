using Godot;
using BusSimulator.Autoloads;

namespace BusSimulator.UI.Screens;

/// <summary>
/// The update board: a newer release was found at launch (Updater.Check()).
/// Three ways on, per the update flow:
///   Update now            download -> SHA-256 verify -> single-file swap ->
///                         the engine restarts into the new version
///   Play current version  dismiss for THIS session (asked again next launch)
///   Remind me in N hours  dismiss AND write user://bs_update_delay, the
///                         timestamp until which the board stays hidden
/// The progress/error line is driven by the Updater service (polled here);
/// this screen only formats it - it never touches files or the network
/// itself. "View release notes online" opens the release page in a browser.
/// </summary>
public sealed partial class UpdateScreen : Control
{
    [Signal] public delegate void ClosedEventHandler();

    public Button UpdateButton = null!;
    public Button PlayButton = null!;
    public Button DelayButton = null!;
    public Button NotesButton = null!;
    public Label StatusLabel = null!;

    private Label _installedValue = null!;
    private Label _availableValue = null!;
    private Label _sizeValue = null!;
    private Updater.UpdateInfo? _info;

    public UpdateScreen()
    {
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Visible = false;
    }

    public override void _Ready()
    {
        Build();
        Updater.Instance.InstallFailed += OnInstallFailed;
    }

    public override void _ExitTree()
    {
        Updater.Instance.InstallFailed -= OnInstallFailed;
        base._ExitTree();
    }

    private void Build()
    {
        VBoxContainer vb = UiBuilder.Board(this, "UPDATE AVAILABLE", 560);

        UiBuilder.Label(vb, "A new version of Bus Simulator is ready to install.", "Body");
        UiBuilder.Spacer(vb, 6, false);

        // the ticket-manifest rows of the two versions
        VBoxContainer rows = UiBuilder.Vcol(vb, 4);
        rows.Name = "Manifest";
        _installedValue = ManifestRow(rows, "Installed");
        _availableValue = ManifestRow(rows, "Available");
        _sizeValue = ManifestRow(rows, "Download size");

        UiBuilder.Rule(vb);
        UiBuilder.Spacer(vb, 4, false);

        // the three ways on (this order is the update flow itself)
        UpdateButton = UiBuilder.MenuButton(vb, "Update now");
        UpdateButton.Pressed += OnUpdatePressed;
        PlayButton = UiBuilder.MenuButton(vb, "Play current version");
        PlayButton.Pressed += () => EmitSignal(SignalName.Closed);
        DelayButton = UiBuilder.MenuButton(vb, "Remind me in 24 hours");
        DelayButton.Pressed += OnDelayPressed;
        NotesButton = UiBuilder.Button(vb, "View release notes online");
        NotesButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        NotesButton.Pressed += OnNotesPressed;

        UiBuilder.Spacer(vb, 4, true);

        // progress while installing, the reason when it failed (min width bounds
        // the hidden-before-layout autowrap - see AGENTS.md §3b; never combine
        // autowrap with TextOverrunBehavior on this label)
        StatusLabel = UiBuilder.Label(vb, "", "StatusLine", "Status");
        StatusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        StatusLabel.CustomMinimumSize = new Vector2(400, 20);
    }

    /// <summary>
    /// The screen became visible: fill the manifest rows from the update info
    /// and put focus on Update now (the primary action of this board).
    /// </summary>
    public void Opened(Updater.UpdateInfo info)
    {
        _info = info;
        int hours = info.DelayHours;
        UiBuilder.SetText(_installedValue, $"v{Game.Instance.Version()}");
        UiBuilder.SetText(_availableValue, $"v{info.Version}");
        UiBuilder.SetText(_sizeValue, $"{info.Size / 1048576.0:F1} MB");
        DelayButton.Text = hours == 1 ? "Remind me in 1 hour" : $"Remind me in {hours} hours";
        Status("", UiTheme.SteelD);
        SetBusy(Updater.Instance.Installing);
        UpdateButton.GrabFocus();
    }

    public override void _Process(double dt)
    {
        if (!Visible || !Updater.Instance.Installing)
            return;
        switch (Updater.Instance.Phase)
        {
            case "download":
            {
                long done = Updater.Instance.ProgressBytes();
                long total = Updater.Instance.ProgressTotal();
                if (total > 0)
                    Status($"Downloading… {FmtMb(done)} of {FmtMb(total)} ({(long)(done * 100.0 / total)}%)", UiTheme.Amber);
                else
                    Status($"Downloading… {FmtMb(done)}", UiTheme.Amber);
                break;
            }
            case "verify":
                Status("Verifying the download…", UiTheme.Amber);
                break;
            case "apply":
                Status("Installing…", UiTheme.Amber);
                break;
        }
    }

    // ---------------------------------------------------------------------------
    // the three ways on
    // ---------------------------------------------------------------------------

    private void OnUpdatePressed()
    {
        if (Updater.Instance.Info == null)
        {
            Status("No update is available anymore - restart the game.", UiTheme.Crimson);
            return;
        }
        SetBusy(true);
        Status("Starting the download…", UiTheme.Amber);
        Updater.Instance.Install();
    }

    private void OnDelayPressed()
    {
        Updater.Instance.DelayUpdate(_info?.DelayHours ?? 24);
        EmitSignal(SignalName.Closed);
    }

    private void OnNotesPressed()
    {
        string url = _info?.NotesUrl ?? "";
        if (url != "")
            OS.ShellOpen(url);
    }

    private void OnInstallFailed(string reason)
    {
        if (!Visible)
            return;
        Status(reason, UiTheme.Crimson);
        SetBusy(false);
    }

    // ---------------------------------------------------------------------------
    // formatting
    // ---------------------------------------------------------------------------

    private static Label ManifestRow(Node parent, string text)
    {
        HBoxContainer row = UiBuilder.Row(parent, 8);
        UiBuilder.FieldLabel(row, text, "ManifestLabel");
        // single-line ellipsis for long version strings (no autowrap here, so
        // overrun behavior is safe on this label)
        return UiBuilder.ValueLabel(row, "ManifestValue", 200, true);
    }

    private void SetBusy(bool busy)
    {
        UpdateButton.Disabled = busy;
        PlayButton.Disabled = busy;
        DelayButton.Disabled = busy;
    }

    private void Status(string text, Color color)
    {
        StatusLabel.Text = text;
        StatusLabel.AddThemeColorOverride("font_color", color);
        Debug.Instance.Dlog($"[update-board] {text}");
    }

    private static string FmtMb(long bytes)
    {
        return $"{bytes / 1048576.0:F1} MB";
    }
}
