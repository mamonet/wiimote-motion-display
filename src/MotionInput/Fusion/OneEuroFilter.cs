// src/MotionInput/Fusion/OneEuroFilter.cs
namespace MotionInput.Fusion;

/// <summary>
/// One Euro filter: a low-pass whose cutoff rises with the observed speed of the signal.
/// </summary>
/// <remarks>
/// A fixed low-pass forces one choice for both cases. Set the cutoff low and a hand held still
/// gives a still cursor, but a fast sweep lags behind the hand by a visible distance. Set it
/// high and the sweep tracks, but the resting cursor jitters over the noise floor of the IR
/// camera. Both failures are what the user notices first.
///
/// One Euro sidesteps the trade by making the cutoff a function of speed: near-zero speed uses
/// <see cref="MinCutoff"/> and filters hard, and the cutoff climbs by <see cref="Beta"/> per
/// unit of (filtered) speed so fast motion is barely filtered at all. Jitter is attacked when
/// there is no motion to hide it, and lag is avoided when there is.
/// </remarks>
public sealed class OneEuroFilter
{
    private readonly LowPass _value = new();
    private readonly LowPass _derivative = new();
    private double _lastTimestamp = double.NaN;

    /// <summary>Creates a filter.</summary>
    /// <param name="minCutoff">Cutoff in Hz at zero speed. Lower is smoother at rest.</param>
    /// <param name="beta">Cutoff increase per unit speed. Higher cuts lag during fast motion.</param>
    /// <param name="derivativeCutoff">Cutoff in Hz for the speed estimate itself.</param>
    public OneEuroFilter(float minCutoff = 1.0f, float beta = 0.007f, float derivativeCutoff = 1.0f)
    {
        MinCutoff = minCutoff;
        Beta = beta;
        DerivativeCutoff = derivativeCutoff;
    }

    /// <summary>Cutoff in Hz applied when the signal is not moving.</summary>
    public float MinCutoff { get; set; }

    /// <summary>How fast the cutoff opens up with speed.</summary>
    public float Beta { get; set; }

    /// <summary>Cutoff for the internal derivative estimate. Keeps speed from being noisy itself.</summary>
    public float DerivativeCutoff { get; set; }

    /// <summary>True once at least one sample has been filtered.</summary>
    public bool HasValue => _value.HasValue;

    /// <summary>Last output.</summary>
    public float Value => _value.Value;

    /// <summary>Clears history so the next sample is taken as-is. Use after a tracking dropout,
    /// or the filter will drag the cursor across from the stale position.</summary>
    public void Reset()
    {
        _value.Reset();
        _derivative.Reset();
        _lastTimestamp = double.NaN;
    }

    /// <summary>Filters one sample.</summary>
    /// <param name="x">Raw value.</param>
    /// <param name="timestamp">Monotonic sample time in seconds.</param>
    /// <returns>Filtered value.</returns>
    public float Filter(float x, double timestamp)
    {
        float rate = 100f;
        if (!double.IsNaN(_lastTimestamp))
        {
            double dt = timestamp - _lastTimestamp;
            if (dt > 1e-6) rate = (float)(1.0 / dt);
        }

        _lastTimestamp = timestamp;

        float dx = _value.HasValue ? (x - _value.Value) * rate : 0f;
        float edx = _derivative.Filter(dx, Alpha(rate, DerivativeCutoff));

        float cutoff = MinCutoff + Beta * MathF.Abs(edx);
        return _value.Filter(x, Alpha(rate, cutoff));
    }

    private static float Alpha(float rate, float cutoff)
    {
        float tau = 1f / (2f * MathF.PI * MathF.Max(cutoff, 1e-4f));
        float te = 1f / MathF.Max(rate, 1e-4f);
        return 1f / (1f + tau / te);
    }

    private sealed class LowPass
    {
        public bool HasValue { get; private set; }

        public float Value { get; private set; }

        public float Filter(float x, float alpha)
        {
            Value = HasValue ? alpha * x + (1f - alpha) * Value : x;
            HasValue = true;
            return Value;
        }

        public void Reset()
        {
            HasValue = false;
            Value = 0f;
        }
    }
}

/// <summary>Two independent One Euro filters, for a pointer coordinate pair.</summary>
public sealed class OneEuroFilter2D
{
    private readonly OneEuroFilter _x;
    private readonly OneEuroFilter _y;

    /// <summary>Creates a pair of filters with shared parameters.</summary>
    /// <param name="minCutoff">Cutoff in Hz at zero speed.</param>
    /// <param name="beta">Cutoff increase per unit speed.</param>
    public OneEuroFilter2D(float minCutoff = 1.0f, float beta = 0.007f)
    {
        _x = new OneEuroFilter(minCutoff, beta);
        _y = new OneEuroFilter(minCutoff, beta);
    }

    /// <summary>Clears both axes.</summary>
    public void Reset()
    {
        _x.Reset();
        _y.Reset();
    }

    /// <summary>Filters one point.</summary>
    /// <param name="x">Raw X.</param>
    /// <param name="y">Raw Y.</param>
    /// <param name="timestamp">Monotonic sample time in seconds.</param>
    /// <returns>Filtered X and Y.</returns>
    public (float X, float Y) Filter(float x, float y, double timestamp) =>
        (_x.Filter(x, timestamp), _y.Filter(y, timestamp));
}
