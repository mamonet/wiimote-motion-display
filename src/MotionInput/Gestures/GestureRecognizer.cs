// src/MotionInput/Gestures/GestureRecognizer.cs
namespace MotionInput.Gestures;

/// <summary>Motions the recognizer reports.</summary>
public enum GestureKind
{
    /// <summary>No gesture.</summary>
    None,
    /// <summary>Short sharp acceleration spike, one direction, then stop.</summary>
    Flick,
    /// <summary>Sustained large-amplitude arc.</summary>
    Swing,
    /// <summary>Repeated sign reversals on one axis.</summary>
    Shake,
    /// <summary>Held near-still for the hold duration.</summary>
    Hold,
}

/// <summary>A recognised motion.</summary>
/// <param name="kind">What was recognised.</param>
/// <param name="direction">Dominant motion direction, unit-ish. Zero for hold.</param>
/// <param name="magnitude">Peak acceleration magnitude in g over the window.</param>
/// <param name="timestamp">Monotonic time the gesture fired, seconds.</param>
public sealed class GestureEventArgs(GestureKind kind, Vec3 direction, float magnitude, double timestamp)
    : EventArgs
{
    /// <summary>What was recognised.</summary>
    public GestureKind Kind { get; } = kind;

    /// <summary>Dominant motion direction.</summary>
    public Vec3 Direction { get; } = direction;

    /// <summary>Peak magnitude in g, gravity removed.</summary>
    public float Magnitude { get; } = magnitude;

    /// <summary>When it fired.</summary>
    public double Timestamp { get; } = timestamp;
}

/// <summary>
/// Recognises flick, swing, shake, and hold from a ring buffer of recent acceleration samples.
/// Each gesture fires once per motion: after a hit the recognizer will not fire again until a
/// refractory period has passed and the signal has fallen back below the trigger, so a single
/// swing does not emit ten times on the way through.
/// </summary>
public sealed class GestureRecognizer
{
    private const int Capacity = 64;

    private readonly Vec3[] _samples = new Vec3[Capacity];
    private readonly double[] _times = new double[Capacity];
    private int _head;
    private int _count;

    private double _lastFireTime = double.NegativeInfinity;
    private GestureKind _lastFired = GestureKind.None;
    private bool _armed = true;

    private double _stillSince = double.NaN;
    private bool _holdFired;

    /// <summary>Peak magnitude above 1g that counts as a flick, in g.</summary>
    public float FlickThreshold { get; set; } = 1.2f;

    /// <summary>Peak magnitude above 1g that counts as a swing, in g. Above the flick threshold.</summary>
    public float SwingThreshold { get; set; } = 2.0f;

    /// <summary>Per-sample magnitude above which a sign reversal counts toward a shake, in g.</summary>
    public float ShakeThreshold { get; set; } = 0.8f;

    /// <summary>Reversals needed inside the window to call it a shake.</summary>
    public int ShakeReversals { get; set; } = 4;

    /// <summary>Deviation from 1g below which the remote counts as still, in g.</summary>
    public float StillTolerance { get; set; } = 0.12f;

    /// <summary>Seconds of stillness before Hold fires.</summary>
    public double HoldDuration { get; set; } = 0.6;

    /// <summary>Seconds after a gesture during which nothing else fires.</summary>
    public double RefractoryPeriod { get; set; } = 0.35;

    /// <summary>Analysis window, seconds. Older samples are ignored.</summary>
    public double WindowSeconds { get; set; } = 0.35;

    /// <summary>Raised when a gesture is recognised.</summary>
    public event EventHandler<GestureEventArgs>? GestureDetected;

    /// <summary>Clears the buffer and all latches.</summary>
    public void Reset()
    {
        _head = 0;
        _count = 0;
        _lastFireTime = double.NegativeInfinity;
        _lastFired = GestureKind.None;
        _armed = true;
        _stillSince = double.NaN;
        _holdFired = false;
    }

    /// <summary>Feeds one acceleration sample and evaluates the window.</summary>
    /// <param name="accelG">Acceleration in g, gravity included.</param>
    /// <param name="timestamp">Monotonic sample time, seconds.</param>
    /// <returns>The gesture that fired this sample, or <see cref="GestureKind.None"/>.</returns>
    public GestureKind Update(Vec3 accelG, double timestamp)
    {
        _samples[_head] = accelG;
        _times[_head] = timestamp;
        _head = (_head + 1) % Capacity;
        if (_count < Capacity) _count++;

        float deviation = MathF.Abs(accelG.Length - 1f);

        // Hold is the only gesture that wants stillness, so it gets its own latch.
        if (deviation <= StillTolerance)
        {
            if (double.IsNaN(_stillSince)) _stillSince = timestamp;
            if (!_holdFired && timestamp - _stillSince >= HoldDuration)
            {
                _holdFired = true;
                return Fire(GestureKind.Hold, Vec3.Zero, deviation, timestamp);
            }
        }
        else
        {
            _stillSince = double.NaN;
            _holdFired = false;
        }

        // Re-arm once the signal has quietened; this is what makes one motion give one event.
        if (deviation < FlickThreshold * 0.4f) _armed = true;

        if (!_armed || timestamp - _lastFireTime < RefractoryPeriod) return GestureKind.None;

        (float peak, Vec3 direction, int reversals) = Analyse(timestamp);

        if (reversals >= ShakeReversals)
        {
            return Fire(GestureKind.Shake, direction, peak, timestamp);
        }

        if (peak >= SwingThreshold)
        {
            return Fire(GestureKind.Swing, direction, peak, timestamp);
        }

        if (peak >= FlickThreshold)
        {
            return Fire(GestureKind.Flick, direction, peak, timestamp);
        }

        return GestureKind.None;
    }

    /// <summary>The last gesture that fired.</summary>
    public GestureKind LastGesture => _lastFired;

    // Walk the window newest to oldest, tracking peak deviation, the direction at the peak, and
    // sign reversals on the dominant axis.
    private (float Peak, Vec3 Direction, int Reversals) Analyse(double now)
    {
        float peak = 0f;
        Vec3 direction = Vec3.Zero;
        int reversals = 0;
        int lastSign = 0;

        for (int i = 0; i < _count; i++)
        {
            int idx = (_head - 1 - i + Capacity * 2) % Capacity;
            if (now - _times[idx] > WindowSeconds) break;

            Vec3 s = _samples[idx];
            float deviation = MathF.Abs(s.Length - 1f);
            if (deviation > peak)
            {
                peak = deviation;
                direction = s.Normalized();
            }

            // Dominant-axis sign, only counted when the sample is energetic enough to be motion
            // rather than noise around gravity.
            if (deviation < ShakeThreshold) continue;

            float ax = MathF.Abs(s.X), ay = MathF.Abs(s.Y), az = MathF.Abs(s.Z);
            float dominant = ax >= ay && ax >= az ? s.X : ay >= az ? s.Y : s.Z;
            int sign = dominant >= 0f ? 1 : -1;

            if (lastSign != 0 && sign != lastSign) reversals++;
            lastSign = sign;
        }

        return (peak, direction, reversals);
    }

    private GestureKind Fire(GestureKind kind, Vec3 direction, float magnitude, double timestamp)
    {
        _lastFired = kind;
        _lastFireTime = timestamp;
        _armed = false;
        GestureDetected?.Invoke(this, new GestureEventArgs(kind, direction, magnitude, timestamp));
        return kind;
    }
}
