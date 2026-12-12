namespace BusSimulator.Core;

/// <summary>
/// The bus's own dimensions and speed envelope, as resolved from the content
/// set (Bus.def() in the old engine handed the same numbers to the camera
/// rig as a Dictionary; the C# port hands this typed spec around instead).
/// </summary>
public sealed class BusSpec
{
    public float Length = 12.0f;
    public float Width = 2.5f;
    public float Height = 3.2f;
    public float MaxSpeed = 25.0f;
}
