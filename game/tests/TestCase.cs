using System.Threading.Tasks;
using Godot;

namespace BusSimulator.Tests;

/// <summary>
/// Base class for every test suite file under tests/ — owns the counters,
/// the PASS/FAIL log line and nothing else. Suites override RunAsync()
/// with their checks; the file name says what the suite covers.
///
/// TestRunner (the coordinator) instantiates suites in a fixed order,
/// awaits RunAsync(), then aggregates the counters into the exit code — a
/// suite NEVER quits the tree itself.
///
/// Why the counter exists: script errors and failed checks do NOT make
/// godot exit non-zero by themselves (see the godot-gdscript-headless-
/// testing skill) — counting here is what makes Quit(1) meaningful.
/// </summary>
public abstract partial class TestCase : Node
{
    public int Checks;
    public int Fails;

    /// <summary>Override with the suite's checks. May await frames (the runner awaits).</summary>
    public virtual Task RunAsync()
    {
        return Task.CompletedTask;
    }

    protected void Check(string name, bool ok)
    {
        Checks += 1;
        if (ok)
            GD.Print($"  PASS  {name}");
        else
        {
            Fails += 1;
            GD.Print($"  FAIL  {name}");
        }
    }
}
