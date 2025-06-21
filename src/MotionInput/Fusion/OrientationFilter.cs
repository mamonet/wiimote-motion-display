// src/MotionInput/Fusion/OrientationFilter.cs
namespace MotionInput.Fusion;

/// <summary>
/// Accelerometer to pitch/roll, optionally blended with a MotionPlus gyro.
/// </summary>
/// <remarks>
/// <para>The accelerometer measures gravity plus whatever the hand is doing. While the remote is
/// near rest, gravity dominates and the direction of the measured vector gives pitch and roll
/// directly. Under motion it does not, so the accel estimate is trusted in proportion to how
/// close the measured magnitude is to 1g.</para>
/// <para>Yaw is not observable here. Rotating the remote about the gravity vector leaves the
/// accelerometer reading unchanged, so no amount of filtering recovers heading from accel alone.
/// A gyro gives yaw rate but integrates into unbounded drift with nothing to correct it; heading
/// in this project comes from the IR pointer, which has an absolute reference in the sensor bar.
/// </para>
/// <para>With a gyro present this is a complementary filter: integrate the gyro for the fast,
/// drift-prone part and pull it back toward the accel estimate slowly. The accel provides the
/// long-term reference the gyro lacks, the gyro provides the responsiveness the accel lacks
/// under motion.</para>
/// </remarks>
public sealed class OrientationFilter
{
    private double _lastTimestamp = double.NaN;
    private bool _initialised;

    /// <summary>Creates a filter.</summary>
    /// <param name="gyroWeight">Fraction of each step taken from the integrated gyro when a gyro
    /// is present. 0.98 is a normal starting point at 100 Hz.</param>
    public OrientationFilter(float gyroWeight = 0.98f)
    {
        GyroWeight = Math.Clamp(gyroWeight, 0f, 1f);
    }

    /// <summary>Complementary blend factor toward the gyro.</summary>
    public float GyroWeight { get; set; }

    /// <summary>How far the accel magnitude may stray from 1g before it is ignored, in g.</summary>
    public float AccelTrustBand { get; set; } = 0.35f;

    /// <summary>Smoothing applied to the accel-only estimate when no gyro is present, 0..1.
    /// Lower is smoother and laggier.</summary>
    public float AccelOnlySmoothing { get; set; } = 0.2f;

    /// <summary>Current attitude estimate, radians.</summary>
    public Orientation Current { get; private set; } = Orientation.Level;

    /// <summary>Drops history; the next sample is taken as the new attitude.</summary>
    public void Reset()
    {
        _initialised = false;
        _lastTimestamp = double.NaN;
        Current = Orientation.Level;
    }

    /// <summary>Updates from accelerometer only.</summary>
    /// <param name="accelG">Acceleration in g, gravity included.</param>
    /// <param name="timestamp">Monotonic sample time, seconds.</param>
    /// <returns>The updated attitude.</returns>
    public Orientation Update(Vec3 accelG, double timestamp) =>
        Update(accelG, Vec3.Zero, hasGyro: false, timestamp);

    /// <summary>Updates from accelerometer and gyro.</summary>
    /// <param name="accelG">Acceleration in g, gravity included.</param>
    /// <param name="gyroRadPerSec">Angular rate, radians/second. X is pitch rate, Y is roll rate.</param>
    /// <param name="hasGyro">False to ignore <paramref name="gyroRadPerSec"/>.</param>
    /// <param name="timestamp">Monotonic sample time, seconds.</param>
    /// <returns>The updated attitude.</returns>
    public Orientation Update(Vec3 accelG, Vec3 gyroRadPerSec, bool hasGyro, double timestamp)
    {
        float dt = double.IsNaN(_lastTimestamp) ? 0f : (float)(timestamp - _lastTimestamp);
        _lastTimestamp = timestamp;
        if (dt is <= 0f or > 0.5f) dt = 0f;

        float magnitude = accelG.Length;
        bool accelUsable = MathF.Abs(magnitude - 1f) <= AccelTrustBand && magnitude > 1e-3f;

        Orientation accelEstimate = Current;
        if (accelUsable)
        {
            // Remote's Z axis points out of the back, Y forward along the barrel, X to the right.
            accelEstimate = new Orientation(
                Pitch: MathF.Atan2(accelG.Y, MathF.Sqrt(accelG.X * accelG.X + accelG.Z * accelG.Z)),
                Roll: MathF.Atan2(-accelG.X, accelG.Z));
        }

        if (!_initialised)
        {
            _initialised = true;
            Current = accelUsable ? accelEstimate : Orientation.Level;
            return Current;
        }

        if (hasGyro && dt > 0f)
        {
            float gyroPitch = Current.Pitch + gyroRadPerSec.X * dt;
            float gyroRoll = WrapPi(Current.Roll + gyroRadPerSec.Y * dt);

            // Only let the accel correct when it is actually measuring gravity; otherwise ride
            // the gyro through the swing and re-anchor once the remote settles.
            float w = accelUsable ? GyroWeight : 1f;
            Current = new Orientation(
                Pitch: w * gyroPitch + (1f - w) * accelEstimate.Pitch,
                Roll: BlendAngle(gyroRoll, accelEstimate.Roll, w));
        }
        else if (accelUsable)
        {
            float a = AccelOnlySmoothing;
            Current = new Orientation(
                Pitch: Current.Pitch + a * (accelEstimate.Pitch - Current.Pitch),
                Roll: BlendAngle(Current.Roll, accelEstimate.Roll, 1f - a));
        }

        return Current;
    }

    // Blend two angles the short way round so the +/-pi seam does not spin the estimate.
    private static float BlendAngle(float a, float b, float weightOnA)
    {
        float delta = WrapPi(b - a);
        return WrapPi(a + (1f - weightOnA) * delta);
    }

    private static float WrapPi(float radians)
    {
        const float twoPi = MathF.PI * 2f;
        radians = (radians + MathF.PI) % twoPi;
        if (radians < 0f) radians += twoPi;
        return radians - MathF.PI;
    }
}
