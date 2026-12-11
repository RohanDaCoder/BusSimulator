using System.Linq;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Content;
using BusSimulator.Scenes;

namespace BusSimulator.Tests;

/// <summary>
/// Real-content integration (--scs=): the same pipeline against the player's
/// own .scs set — open, world/bus build, traffic placement, and a
/// self-driving smoke (the bus covers distance and stats push to the debug
/// overlay). Runs INSTEAD of the UI-flow + fixture-boot suites (content is
/// already on the command line). No copyrighted assets are committed for
/// this: the directory is wherever the player put their archives.
/// </summary>
public sealed partial class TestScsReal : TestCase
{
    public override async Task RunAsync()
    {
        GD.Print("=== real content integration ===");
        string path = Game.Instance.ArgValue("--scs=");
        Check("real: content loads", Game.Instance.LoadContentPath(path));
        ContentSource? content = Game.Instance.Content;
        if (content == null)
            return;
        Check("real: has a map or a fallback scene", content.HasScene());
        Check("real: bus resolvable or the documented fallback", content.HasBus());
        Godot.Collections.Dictionary stats = content.GetStats();
        int nObjects = stats.Get("objects", 0).AsInt32();
        Check("real: world data present (objects > 0)", nObjects > 0);
        Check("real: road data present (traffic needs it)", stats.Get("roads", 0).AsInt32() >= 8);
        Check("real: stops available (map-native or sidecar)", stats.Get("stops", 0).AsInt32() > 0);

        Game.Instance.AutoStart = true;
        Main main = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<Main>();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);  // root is busy during _ready — add once idle
        GetTree().Root.AddChild(main);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        World? world = main.GetNodeOrNull<World>("World");
        Check("real: world built", world != null);
        if (world == null)
            return;
        Check("real: bus built", world.Bus != null);
        Check("real: bus has wheels", world.Bus!.Wheels.Count >= 4);
        Check("real: traffic cars placed", world.Traffic!.Cars.Count >= 1);
        Check("real: stops built", world.Stops.Count > 0);
        Check("real: DRIVE state (--auto-start)", Game.Instance.CurrentState == Game.State.Drive);
        // collider classification on real content: road ribbons and footprints
        // that reach the road corridor never block the bus
        Check("real: road ribbons never block the bus",
            world.Solids.All(s => s.Name != "road"));
        if (world.Bus != null)
        {
            world.Bus.TestInput = new BusInput { Fwd = true };
            for (int i = 0; i < 240; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Check("real: bus drove (distance)", world.Bus.Distance > 20.0f);
        }
        Check("real: stats pushed (debug overlay data)", Debug.Instance.Stats.ContainsKey("bus.kmh"));
        main.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
