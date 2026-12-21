namespace Deckshift.Core;

public readonly record struct PointerMeasurement(int Stability, int StickCenter, float Noise, int Samples);

public sealed class PointerCalibration
{
    private readonly List<float> _x = [], _y = [], _stick = [];
    public int Count => _x.Count;

    public void Add(in DeckState state)
    {
        if (Count >= 200 || !state.Has(DeckButton.RightPadTouch) || state.Has(DeckButton.RightPadClick)) return;
        _x.Add(state.RightPad.X);
        _y.Add(state.RightPad.Y);
        _stick.Add(state.RightStick.Length());
    }

    public PointerMeasurement? Measure()
    {
        if (Count < 44) return null;
        _x.Sort(); _y.Sort(); _stick.Sort();
        int low = Count / 25, high = Count - 1 - low;
        // Drop a few outliers at each end so one bad packet can't set the deadzone.
        float spread = Math.Max(_x[high] - _x[low], _y[high] - _y[low]);
        if (!float.IsFinite(spread) || spread > .020f || _stick[high] > .28f) return null;
        float margin = spread * .67f + .00065f;
        int value = 20;
        while (value < 100 && PointerSettings.NoiseRadius(value) < margin) value++;
        int center = Math.Clamp((int)MathF.Ceiling(_stick[high] * 100) + 4, 12, 32);
        return new(value, center, spread, Count);
    }
}
