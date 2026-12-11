using Godot;

namespace BusSimulator.UI.Screens;

/// <summary>
/// A 12-segment LED fuel bar - the gauge vernacular of a real bus dashboard
/// (Godot's ProgressBar is a smooth web-app bar and reads as one).
/// </summary>
public sealed partial class FuelGauge : Control
{
    public const int Segments = 12;

    public float Fraction = 1.0f;
    public bool Low;
    public Color FillColor = Colors.White;
    public Color LowColor = Colors.Red;
    public Color TrackColor = new(0.3f, 0.34f, 0.4f);

    private int _lastKey = -1;

    public FuelGauge()
    {
        CustomMinimumSize = new Vector2(152, 12);
        MouseFilter = Control.MouseFilterEnum.Ignore;
    }

    public void SetFuel(float value, bool isLow)
    {
        Fraction = Mathf.Clamp(value / 100.0f, 0.0f, 1.0f);
        Low = isLow;
        int key = (int)Mathf.Round(Fraction * Segments) * 2 + (Low ? 1 : 0);
        if (key != _lastKey)
        {
            _lastKey = key;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        float gap = 2.0f;
        float segW = (Size.X - gap * (Segments - 1)) / Segments;
        int lit = (int)Mathf.Round(Fraction * Segments);
        Color on = Low ? LowColor : FillColor;
        for (int i = 0; i < Segments; i++)
        {
            float x0 = i * (segW + gap);
            DrawRect(new Rect2(x0, 0.0f, segW, Size.Y), i < lit ? on : TrackColor);
        }
    }
}
