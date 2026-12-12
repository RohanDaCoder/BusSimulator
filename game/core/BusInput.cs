namespace BusSimulator.Core;

/// <summary>
/// Test/demo driving override ({"fwd": true} from --demo in the old engine;
/// keyboard input still applies for anything left false here).
/// </summary>
public sealed class BusInput
{
    public bool Fwd;
    public bool Brake;
    public bool Left;
    public bool Right;
    public bool Handbrake;
}
