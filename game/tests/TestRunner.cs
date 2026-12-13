using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Autoloads;

namespace BusSimulator.Tests;

/// <summary>
/// Headless test coordinator (CI gate) — booted as a SCENE, not via --script:
///   godot --headless --path game res://tests/test_scene.tscn
/// Full pipeline with a real content set (not committed — put the .scs
/// archives in a directory with a gameplay.json sidecar first):
///   godot --headless --path game res://tests/test_scene.tscn -- \
///       --scs=/path/to/content-dir
///
/// Why a scene and not `--script`: --script mode parses before the global
/// class cache and autoload names are registered, so half the project
/// cannot even compile there. Booting a scene exercises the SAME load path
/// as the real game (autoloads, class cache, main.tscn instantiation).
///
/// The coordinator does nothing itself: one suite per file under tests/
/// (each extends TestCase and overrides RunAsync()), this file only fixes
/// the order, aggregates the counters and turns failures into the exit
/// code — Quit(1) — because script errors and failed checks do NOT make
/// godot exit non-zero by themselves (see the godot-gdscript-headless-
/// testing skill). A suite that throws costs ONE failure and the loop moves
/// on; the summary and Quit() sit in a finally, so no exception can leave a
/// headless run alive.
/// </summary>
public sealed partial class TestRunner : Node
{
    private int _checks;
    private int _fails;

    public override async void _Ready()
    {
        try
        {
            await RunAll();
        }
        catch (Exception ex)
        {
            // Nothing may escape an async void override: the exception would
            // land on Godot's synchronization context, skip the summary and
            // leave the headless process waiting forever.
            _fails += 1;
            GD.Print($"  FAIL  runner threw {ex.GetType().Name}: {ex.Message}");
            GD.PushError($"test runner aborted:\n{ex}");
        }
        finally
        {
            GD.Print($"=== {_checks} checks, {_fails} failed ===");
            GetTree().Quit(_fails > 0 ? 1 : 0);
        }
    }

    private async Task RunAll()
    {
        // Order matters: TestScsLoader writes the user://scs_fixture content
        // sets the camera / collision / converters / UI / boot suites read.
        List<TestCase> order = new()
        {
            new TestParseAll(),
            new TestRoadNetwork(),
            new TestScsLoader(),
            new TestScsMapResilience(),
            new TestScsConverters(),
            new TestCameraCollision(),
            new TestCollisionModel(),
            new TestUpdater(),
            new TestLogger(),
        };
        if (Game.Instance.ArgValue("--scs=") != "")
        {
            // the real-content integration suite: swap the synthetic fixture
            // for the player's own .scs set (--scs=)
            order.Add(new TestScsReal());
        }
        else
        {
            // UI flow first (screens, focus, auto-close of the load screen),
            // then the fixture app boot for the drive pipeline
            order.Add(new TestUiFlow());
            order.Add(new TestAppBoot());
        }

        foreach (TestCase suite in order)
        {
            // a throwing suite costs one failure — never the remaining
            // suites and never the final Quit()
            try
            {
                AddChild(suite);
                await suite.RunAsync();
            }
            catch (Exception ex)
            {
                _fails += 1;
                string name = suite.GetType().Name;
                GD.Print($"  FAIL  {name} threw {ex.GetType().Name}: {ex.Message}");
                GD.PushError($"test suite {name} threw:\n{ex}");
            }
            _checks += suite.Checks;
            _fails += suite.Fails;
            suite.QueueFree();
        }
    }
}
