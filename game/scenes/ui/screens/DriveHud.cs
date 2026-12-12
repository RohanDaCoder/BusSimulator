using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Scenes;

namespace BusSimulator.UI.Screens;

/// <summary>
/// The drive HUD: the driver's signage, hung on the screen edges.
///   top left     the destination sign - NEXT STOP, its name and distance
///   top right    the cash readout
///   bottom left  the instrument cluster - speed + km/h, passengers /
///                crashes / distance, the segmented fuel gauge
///   bottom right the controls hint, which fades away after the first
///                seconds of the run (a driver does not need it forever)
///
/// Readouts use the baked-tabular Saira figures (nothing jitters) and
/// change-gated text (nothing relayouts unless the value really changed).
/// </summary>
public sealed partial class DriveHud : Control
{
    /// <summary>Set by Ui — the live world (null while no pack is loaded).</summary>
    public World? World;

    public Label StopNameLabel = null!;
    public Label StopDistLabel = null!;
    public Label CashLabel = null!;
    public Label SpeedLabel = null!;
    public Label PassengersValue = null!;
    public Label CrashesValue = null!;
    public Label DistanceValue = null!;
    public FuelGauge FuelGauge = null!;
    public Label FuelPct = null!;
    public Label HintLabel = null!;

    private bool _fuelLow;
    private bool _routeDwell;
    private float _hintTime;

    public DriveHud()
    {
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        MouseFilter = Control.MouseFilterEnum.Ignore;
    }

    public override void _Ready()
    {
        Build();
    }

    public override void _Process(double dt)
    {
        if (World == null || World.Bus == null)
            return;
        // the controls hint fades out a few seconds into every run (frozen
        // while paused - it is a live-run affordance)
        if (!GetTree().Paused)
        {
            if (_hintTime > 0.0f && HintLabel.Visible)
            {
                _hintTime -= (float)dt;
                float a = Mathf.Clamp(_hintTime / 2.0f, 0.0f, 1.0f);
                HintLabel.Modulate = HintLabel.Modulate with { A = a };
                if (_hintTime <= 0.0f)
                    HintLabel.Visible = false;
            }
        }
        // the readouts are change-gated, so this stays inert while the world
        // is frozen - but a HUD paused before its first tick still fills in
        Update();
    }

    /// <summary>A run started: restart the hint timer.</summary>
    public void EnteredDrive()
    {
        _hintTime = 12.0f;
        HintLabel.Visible = true;
        HintLabel.Modulate = HintLabel.Modulate with { A = 1.0f };
    }

    // ---------------------------------------------------------------------------
    // build
    // ---------------------------------------------------------------------------

    private void Build()
    {
        // the destination sign, top left
        PanelContainer sign = new();
        sign.Name = "NextStop";
        sign.ThemeTypeVariation = "SignPanel";
        sign.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        sign.OffsetLeft = 24.0f;
        sign.OffsetTop = 20.0f;
        AddChild(sign);

        VBoxContainer sv = UiBuilder.Vcol(sign, 3);
        UiBuilder.Label(sv, "NEXT STOP", "SignCaption");

        HBoxContainer route = UiBuilder.Row(sv, 12);
        StopNameLabel = UiBuilder.Label(route, "", "StopName", "StopName");
        StopNameLabel.CustomMinimumSize = new Vector2(240, 0);
        StopDistLabel = UiBuilder.Label(route, "", "StopDist", "StopDist");
        StopDistLabel.CustomMinimumSize = new Vector2(82, 0);
        StopDistLabel.HorizontalAlignment = HorizontalAlignment.Right;
        StopDistLabel.VerticalAlignment = VerticalAlignment.Center;
        StopDistLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

        // the cash readout, top right (an anchored widget: configure fully
        // BEFORE AddChild - setting the preset after joining the tree shifts
        // the laid-out rect by a few px; see the probe note in AGENTS.md §3b)
        CashLabel = new Label();
        CashLabel.Name = "Cash";
        CashLabel.ThemeTypeVariation = "CashLabel";
        CashLabel.Text = "";
        CashLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        CashLabel.OffsetRight = -24.0f;
        CashLabel.OffsetTop = 20.0f;
        CashLabel.GrowHorizontal = Control.GrowDirection.Begin;
        CashLabel.CustomMinimumSize = new Vector2(176, 0);
        CashLabel.HorizontalAlignment = HorizontalAlignment.Right;
        AddChild(CashLabel);

        // the instrument cluster, bottom left
        PanelContainer cluster = new();
        cluster.Name = "Cluster";
        cluster.ThemeTypeVariation = "SignPanel";
        cluster.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        cluster.GrowVertical = Control.GrowDirection.Begin;
        cluster.OffsetLeft = 24.0f;
        cluster.OffsetBottom = -24.0f;
        AddChild(cluster);

        VBoxContainer cv = UiBuilder.Vcol(cluster, 14);
        HBoxContainer topRow = UiBuilder.Row(cv, 22);

        // the speed column: big readout + unit
        VBoxContainer speedCol = UiBuilder.Vcol(topRow, 0);
        SpeedLabel = UiBuilder.Label(speedCol, "0", "ReadoutBig", "Speed");
        SpeedLabel.CustomMinimumSize = new Vector2(112, 0);
        SpeedLabel.HorizontalAlignment = HorizontalAlignment.Center;
        Label unit = UiBuilder.Label(speedCol, "km/h", "ReadoutUnit");
        unit.CustomMinimumSize = new Vector2(112, 0);
        unit.HorizontalAlignment = HorizontalAlignment.Center;

        VSeparator vsep = new();
        topRow.AddChild(vsep);

        VBoxContainer stats = UiBuilder.Vcol(topRow, 6);
        PassengersValue = StatRow(stats, "Passengers");
        CrashesValue = StatRow(stats, "Crashes");
        DistanceValue = StatRow(stats, "Distance");

        // the fuel gauge: a segmented LED bar
        HBoxContainer fuelRow = UiBuilder.Row(cv, 10);
        UiBuilder.Label(fuelRow, "Fuel", "StatLabel");
        FuelGauge = new FuelGauge();
        FuelGauge.FillColor = UiTheme.Ivory;
        FuelGauge.LowColor = UiTheme.Crimson;
        FuelGauge.TrackColor = new Color(UiTheme.Steel, 0.28f);
        fuelRow.AddChild(FuelGauge);
        FuelPct = UiBuilder.ValueLabel(fuelRow, "StatValue", 48);
        FuelPct.Name = "FuelPct";
        FuelPct.Text = "100%";

        // the controls hint, bottom right - fades out early in the run
        // (anchored widget: configured before AddChild, like the cash label)
        HintLabel = new Label();
        HintLabel.Name = "Hint";
        HintLabel.ThemeTypeVariation = "Legend";
        HintLabel.AddThemeColorOverride("font_color", UiTheme.Steel);
        HintLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        HintLabel.OffsetRight = -24.0f;
        HintLabel.OffsetBottom = -26.0f;
        HintLabel.GrowHorizontal = Control.GrowDirection.Begin;
        HintLabel.HorizontalAlignment = HorizontalAlignment.Right;
        HintLabel.Text = "W/S drive   A/D steer   Space handbrake   H horn   C camera   R reset   Esc menu";
        HintLabel.Visible = false;
        HintLabel.Modulate = HintLabel.Modulate with { A = 0.0f };
        AddChild(HintLabel);
    }

    /// <summary>A quiet stat row: caption left, right-aligned tabular value right.</summary>
    private static Label StatRow(Node parent, string caption)
    {
        HBoxContainer row = UiBuilder.Row(parent, 10);
        UiBuilder.FieldLabel(row, caption, "StatLabel");
        Label val = UiBuilder.ValueLabel(row, "StatValue", 64);
        val.Text = "0";
        return val;
    }

    // ---------------------------------------------------------------------------
    // per-frame updates (change-gated)
    // ---------------------------------------------------------------------------

    private void Update()
    {
        Bus bus = World!.Bus!;
        UiBuilder.SetText(SpeedLabel, ((int)bus.Kmh()).ToString());
        UiBuilder.SetText(CashLabel, Game.Instance.FmtMoney(bus.Money));
        UiBuilder.SetText(PassengersValue, bus.Passengers.ToString());
        UiBuilder.SetText(CrashesValue, bus.Crashes.ToString());
        UiBuilder.SetText(DistanceValue, Fmt.Km(bus.Distance));

        FuelGauge.SetFuel(bus.Fuel, bus.Fuel < 25.0f);
        UiBuilder.SetText(FuelPct, $"{(int)bus.Fuel}%");
        bool low = bus.Fuel < 25.0f;
        if (low != _fuelLow)
        {
            _fuelLow = low;
            FuelPct.AddThemeColorOverride("font_color", low ? UiTheme.Amber : UiTheme.Ivory);
        }

        // route guidance: the next stop's name + distance, or the run's state
        if (bus.Dwell > 0.0f)
        {
            SetRoute("Boarding passengers…", true);
            UiBuilder.SetText(StopDistLabel, "");
        }
        else if (bus.CurrentTarget >= 0)
        {
            StopZone zone = World.Stops[bus.CurrentTarget];
            float dx = zone.Pos.X - bus.GlobalPosition.X;
            float dz = zone.Pos.Z - bus.GlobalPosition.Z;
            int d = (int)Mathf.Round(Mathf.Sqrt(dx * dx + dz * dz));
            SetRoute(zone.Name, false);
            UiBuilder.SetText(StopDistLabel, d >= 20 ? Fmt.Dist(d) : "");
        }
        else
        {
            // no target resolved yet (spawn flash) - the route-complete
            // toast comes from the world, the sign just idles
            SetRoute("NO ACTIVE STOP", true);
            UiBuilder.SetText(StopDistLabel, "");
        }
    }

    private void SetRoute(string text, bool dwell)
    {
        if (StopNameLabel.Text != text || _routeDwell != dwell)
        {
            StopNameLabel.Text = text;
            _routeDwell = dwell;
            StopNameLabel.AddThemeColorOverride("font_color",
                dwell ? UiTheme.Amber : UiTheme.Ivory);
        }
    }
}
