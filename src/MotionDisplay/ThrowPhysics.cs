// src/MotionDisplay/ThrowPhysics.cs
using Microsoft.Xna.Framework;

namespace MotionDisplay;

/// <summary>
/// Turns recent pointer motion into a throw velocity.
/// </summary>
/// <remarks>
/// The obvious implementation, (last position - previous position) / dt, does not work. A real
/// flick ends with the hand decelerating and often with a jittery final sample, so the last frame
/// is frequently the slowest part of the throw and the object drops instead of flying. Worse, one
/// noisy sample at release becomes the entire throw. Fitting the velocity over a short trailing
/// window instead averages the noise out and captures the speed the hand actually reached, so a
/// flick throws and a slow drag-and-let-go does not.
/// </remarks>
public sealed class ThrowPhysics
{
    private const int Capacity = 16;

    private readonly Vector2[] _positions = new Vector2[Capacity];
    private readonly double[] _times = new double[Capacity];
    private int _head;
    private int _count;

    /// <summary>Trailing window used for the fit, seconds. Roughly one flick.</summary>
    public double WindowSeconds { get; set; } = 0.09;

    /// <summary>Scales the fitted velocity into canvas feel.</summary>
    public float Gain { get; set; } = 1.0f;

    /// <summary>Throw speed ceiling in px/s, so a spike cannot fire an object off the canvas.</summary>
    public float MaxSpeed { get; set; } = 2600f;

    /// <summary>Speeds below this release as a drop rather than a throw, px/s.</summary>
    public float MinSpeed { get; set; } = 40f;

    /// <summary>Clears the history. Call on grab so the previous throw does not leak in.</summary>
    public void Reset()
    {
        _head = 0;
        _count = 0;
    }

    /// <summary>Records one pointer sample.</summary>
    /// <param name="position">Pointer in pixels.</param>
    /// <param name="timestamp">Monotonic time, seconds.</param>
    public void Sample(Vector2 position, double timestamp)
    {
        _positions[_head] = position;
        _times[_head] = timestamp;
        _head = (_head + 1) % Capacity;
        if (_count < Capacity)
        {
            _count++;
        }
    }

    /// <summary>
    /// Velocity over the trailing window: the displacement between the oldest sample still
    /// inside the window and the newest, divided by the time between them.
    /// </summary>
    /// <param name="now">Current time, seconds.</param>
    /// <returns>Velocity in pixels/second, clamped, or zero below <see cref="MinSpeed"/>.</returns>
    public Vector2 ComputeVelocity(double now)
    {
        if (_count < 2)
        {
            return Vector2.Zero;
        }

        int newest = (_head - 1 + Capacity) % Capacity;
        int oldest = newest;

        for (int i = 1; i < _count; i++)
        {
            int idx = (_head - 1 - i + Capacity * 2) % Capacity;
            if (now - _times[idx] > WindowSeconds)
            {
                break;
            }

            oldest = idx;
        }

        double dt = _times[newest] - _times[oldest];
        if (dt <= 1e-4)
        {
            return Vector2.Zero;
        }

        Vector2 v = (_positions[newest] - _positions[oldest]) / (float)dt * Gain;

        float speed = v.Length();
        if (speed < MinSpeed)
        {
            return Vector2.Zero;
        }

        return speed > MaxSpeed ? v / speed * MaxSpeed : v;
    }
}
