using System.Linq;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Scenes;
using BusSimulator.UI;

namespace BusSimulator.Tests;

/// <summary>
/// Full app boot on the synthetic SCS fixture (CI needs no real content for
/// this): main.tscn instantiation, world/bus/camera build, DRIVE state via
/// --auto-start, camera-vs-bus blocker parity, live HUD readouts, and three
/// seconds of physics driving — the headless drive smoke.
/// </summary>
public sealed partial class TestAppBoot : TestCase
{
    public override async Task RunAsync()
    {
        GD.Print("=== fixture app boot (drive smoke) ===");
        string path = ProjectSettings.GlobalizePath("user://scs_fixture");
        Game.Instance.LoadContentPath(path);
        Game.Instance.AutoStart = true;
        Main main = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<Main>();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);  // root is busy during _ready — add once idle
        GetTree().Root.AddChild(main);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        World? world = main.GetNodeOrNull<World>("World");
        Check("app: world built", world != null);
        if (world == null)
            return;
        Check("app: bus built", world.Bus != null);
        Check("app: camera rig exists", world.Camera != null);
        Check("app: DRIVE state (--auto-start)", Game.Instance.CurrentState == Game.State.Drive);
        Check("app: stop zones present", world.Stops.Count == 3);
        Check("app: fuel station present", world.FuelStations.Count == 1);
        // road ribbons are classified out of the solids at build time — they
        // never block the bus NOR the camera
        Check("app: road ribbons never block the bus",
            world.Solids.All(s => s.Name != "road"));
        Check("app: traffic cars placed on the road network", world.Traffic!.Cars.Count >= 1);
        Check("app: camera blockers equal the bus blockers (one list)",
            world.Camera!.Solids.Count == world.Solids.Count);
        // a 2x-scaled map item scales its collision circle: the fixture's
        // second building (a 10x10 box, 7.07 m half-diagonal) is scaled 2x,
        // so a ~14.1 m solid must exist alongside the unscaled ~7.1 m ones
        bool hasScaled = world.Solids.Any(s => s.Name == "building" && Mathf.Abs(s.Radius - 14.14f) < 0.35f);
        bool hasUnscaled = world.Solids.Any(s => s.Name == "building" && Mathf.Abs(s.Radius - 7.07f) < 0.25f);
        Check("app: scaled instance scales its collider circle", hasScaled && hasUnscaled);
        // UI (the drive HUD is part of the boot - fonts must load, the HUD
        // must be up, and the readouts must tick)
        Ui? ui = main.GetNodeOrNull<Ui>("UI");
        Check("app: ui exists", ui != null);
        if (ui != null)
        {
            Check("app: ui fonts loaded", ui.FontsLoaded());
            Check("app: drive hud visible", ui.DriveHud.Visible);
            Check("app: speed readout live", ui.DriveHud.SpeedLabel.Text != "");
        }
        if (world.Bus != null)
        {
            world.Bus.TestInput = new BusInput { Fwd = true };
            for (int i = 0; i < 180; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Check("app: bus drove (distance)", world.Bus.Distance > 10.0f);
            Check("app: bus speed sane", world.Bus.Speed > 0.5f && world.Bus.Speed < world.Bus.MaxSpeed + 1.0f);
            if (ui != null)
                Check("app: readout followed the bus",
                    ui.DriveHud.SpeedLabel.Text != "0" && int.Parse(ui.DriveHud.SpeedLabel.Text) > 0);
        }
        main.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
