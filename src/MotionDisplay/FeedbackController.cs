// src/MotionDisplay/FeedbackController.cs
using MotionInput;
using MotionInput.Gestures;

namespace MotionDisplay;

/// <summary>
/// Rumble pulses and LED patterns for canvas events.
/// </summary>
/// <remarks>
/// Everything here goes through <see cref="IMotionSource.SetRumble"/> and
/// <see cref="IMotionSource.SetLeds"/> and is gated on <see cref="IMotionSource.Capabilities"/>.
/// A source without a motor or LEDs is not an error and the canvas does not branch on hardware:
/// the calls simply do nothing. That is the seam working as intended.
/// </remarks>
/// <param name="source">Source to drive.</param>
public sealed class FeedbackController(IMotionSource source)
{
    private readonly IMotionSource _source = source;
    private readonly bool _hasRumble = (source.Capabilities & MotionCapabilities.Rumble) != 0;
    private readonly bool _hasLeds = (source.Capabilities & MotionCapabilities.Leds) != 0;

    private double _rumbleUntil = double.NegativeInfinity;
    private bool _rumbleOn;

    private double _ledUntil = double.NegativeInfinity;
    private int _ledMask;
    private int _restingMask = 0b0001;

    /// <summary>Pulse length for a grab, seconds. Short, it is a confirmation not an alarm.</summary>
    public double GrabPulse { get; set; } = 0.04;

    /// <summary>Pulse length for a throw, seconds.</summary>
    public double ThrowPulse { get; set; } = 0.08;

    /// <summary>Pulse length for a gesture, seconds.</summary>
    public double GesturePulse { get; set; } = 0.06;

    /// <summary>How long a gesture LED pattern stays up before returning to resting, seconds.</summary>
    public double LedHold { get; set; } = 0.5;

    /// <summary>Fires a short pulse for a successful grab.</summary>
    /// <param name="now">Current time, seconds.</param>
    public void OnGrab(double now) => Pulse(now, GrabPulse);

    /// <summary>Fires a pulse scaled by throw speed, so a hard throw feels harder.</summary>
    /// <param name="now">Current time, seconds.</param>
    /// <param name="speed">Release speed in px/s.</param>
    public void OnThrow(double now, float speed)
    {
        double scale = Math.Clamp(speed / 1500.0, 0.3, 1.0);
        Pulse(now, ThrowPulse * scale);
    }

    /// <summary>Pulses and sets an LED pattern identifying the gesture.</summary>
    /// <param name="now">Current time, seconds.</param>
    /// <param name="gesture">Gesture that fired.</param>
    public void OnGesture(double now, GestureKind gesture)
    {
        if (gesture == GestureKind.None)
        {
            return;
        }

        // Hold is a quiet gesture; buzzing at the user for holding still is wrong.
        if (gesture != GestureKind.Hold)
        {
            Pulse(now, GesturePulse);
        }

        SetLedsFor(now, gesture switch
        {
            GestureKind.Flick => 0b0010,
            GestureKind.Swing => 0b0110,
            GestureKind.Shake => 0b1111,
            GestureKind.Hold => 0b1001,
            _ => _restingMask,
        });
    }

    /// <summary>Sets the pattern shown when nothing else is happening.</summary>
    /// <param name="mask">Bit per LED.</param>
    public void SetRestingLeds(int mask)
    {
        _restingMask = mask;
        if (_ledUntil is double.NegativeInfinity)
        {
            ApplyLeds(mask);
        }
    }

    /// <summary>Expires timed pulses and patterns. Call once per Update.</summary>
    /// <param name="now">Current time, seconds.</param>
    public void Update(double now)
    {
        if (_rumbleOn && now >= _rumbleUntil)
        {
            _rumbleOn = false;
            if (_hasRumble)
            {
                _source.SetRumble(false);
            }
        }

        if (_ledUntil > double.NegativeInfinity && now >= _ledUntil)
        {
            _ledUntil = double.NegativeInfinity;
            ApplyLeds(_restingMask);
        }
    }

    /// <summary>Stops the motor. Call on shutdown so the remote is not left buzzing.</summary>
    public void Stop()
    {
        _rumbleOn = false;
        if (_hasRumble)
        {
            _source.SetRumble(false);
        }
    }

    // A new pulse extends an in-flight one rather than restarting the motor, which would click.
    private void Pulse(double now, double duration)
    {
        if (!_hasRumble)
        {
            return;
        }

        _rumbleUntil = Math.Max(_rumbleUntil, now + duration);
        if (!_rumbleOn)
        {
            _rumbleOn = true;
            _source.SetRumble(true);
        }
    }

    private void SetLedsFor(double now, int mask)
    {
        _ledUntil = now + LedHold;
        ApplyLeds(mask);
    }

    private void ApplyLeds(int mask)
    {
        if (!_hasLeds || mask == _ledMask)
        {
            return;
        }

        _ledMask = mask;
        _source.SetLeds(mask);
    }
}
