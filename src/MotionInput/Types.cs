// src/MotionInput/Types.cs
namespace MotionInput;

/// <summary>Buttons reported by a motion source. Flags so a snapshot is one word.</summary>
/// <remarks>Bit positions match the Wii Remote core button bitfield for a free cast,
/// but the enum is part of the generic seam, not the Wii Remote layer.</remarks>
[Flags]
public enum ButtonState : ushort
{
    /// <summary>No button held.</summary>
    None = 0,
    /// <summary>D-pad left.</summary>
    Left = 1 << 0,
    /// <summary>D-pad right.</summary>
    Right = 1 << 1,
    /// <summary>D-pad down.</summary>
    Down = 1 << 2,
    /// <summary>D-pad up.</summary>
    Up = 1 << 3,
    /// <summary>Plus button.</summary>
    Plus = 1 << 4,
    /// <summary>Two button.</summary>
    Two = 1 << 8,
    /// <summary>One button.</summary>
    One = 1 << 9,
    /// <summary>B trigger on the underside.</summary>
    B = 1 << 10,
    /// <summary>A button.</summary>
    A = 1 << 11,
    /// <summary>Minus button.</summary>
    Minus = 1 << 12,
    /// <summary>Home button.</summary>
    Home = 1 << 15,
}

/// <summary>Three-component vector. Value type, no allocation on the hot path.</summary>
/// <param name="X">X component.</param>
/// <param name="Y">Y component.</param>
/// <param name="Z">Z component.</param>
public readonly record struct Vec3(float X, float Y, float Z)
{
    /// <summary>Zero vector.</summary>
    public static Vec3 Zero => default;

    /// <summary>Euclidean length.</summary>
    public float Length => MathF.Sqrt(X * X + Y * Y + Z * Z);

    /// <summary>Squared length; avoids the square root when only comparing magnitudes.</summary>
    public float LengthSquared => X * X + Y * Y + Z * Z;

    /// <summary>Unit vector, or zero if the length is degenerate.</summary>
    public Vec3 Normalized()
    {
        float len = Length;
        return len > 1e-6f ? new Vec3(X / len, Y / len, Z / len) : Zero;
    }

    /// <summary>Component-wise sum.</summary>
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    /// <summary>Component-wise difference.</summary>
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    /// <summary>Scalar multiply.</summary>
    public static Vec3 operator *(Vec3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    /// <summary>Scalar divide.</summary>
    public static Vec3 operator /(Vec3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);
}

/// <summary>A single blob seen by an IR camera, in the camera's own coordinate space.</summary>
/// <param name="X">Horizontal position in camera units (0..1023 for the Wii Remote sensor).</param>
/// <param name="Y">Vertical position in camera units (0..767 for the Wii Remote sensor).</param>
/// <param name="Size">Blob size, 0..15. Zero when the mode does not report size.</param>
/// <param name="Visible">False when the slot reported no blob this frame.</param>
public readonly record struct IrPoint(float X, float Y, int Size, bool Visible)
{
    /// <summary>An empty slot.</summary>
    public static IrPoint None => new(0f, 0f, 0, false);
}

/// <summary>Attitude of the device, radians. Yaw is absent: gravity alone cannot observe it.</summary>
/// <param name="Pitch">Nose up/down, radians.</param>
/// <param name="Roll">Rotation about the pointing axis, radians.</param>
public readonly record struct Orientation(float Pitch, float Roll)
{
    /// <summary>Level attitude.</summary>
    public static Orientation Level => default;
}

/// <summary>Number of IR blob slots a Wii-Remote-class camera reports.</summary>
public static class MotionLimits
{
    /// <summary>Maximum simultaneously tracked IR blobs.</summary>
    public const int MaxIrPoints = 4;
}

/// <summary>
/// Immutable snapshot of everything a motion source knows at one instant. The reader thread
/// builds these and publishes them whole; the render loop samples the latest one. Struct so
/// publication is a copy, not shared mutable state.
/// </summary>
public readonly struct MotionState
{
    /// <summary>Buttons held at the sample instant.</summary>
    public ButtonState Buttons { get; init; }

    /// <summary>Acceleration in g, including gravity. Zero-length when unavailable.</summary>
    public Vec3 Acceleration { get; init; }

    /// <summary>Angular rate in radians/second when a gyro is present, otherwise zero.</summary>
    public Vec3 AngularRate { get; init; }

    /// <summary>Fused attitude.</summary>
    public Orientation Orientation { get; init; }

    /// <summary>Pointer position in normalised screen space, 0..1. NaN when not pointing.</summary>
    public float PointerX { get; init; }

    /// <summary>Pointer position in normalised screen space, 0..1. NaN when not pointing.</summary>
    public float PointerY { get; init; }

    /// <summary>True when the pointer solution is usable this frame.</summary>
    public bool PointerValid { get; init; }

    /// <summary>Battery level 0..1, or NaN if the source does not report it.</summary>
    public float Battery { get; init; }

    /// <summary>Monotonic timestamp of the sample, seconds.</summary>
    public double Timestamp { get; init; }

    private readonly IrPointBuffer _ir;

    /// <summary>IR blob slots. Always <see cref="MotionLimits.MaxIrPoints"/> long.</summary>
    public ReadOnlySpan<IrPoint> IrPoints => _ir.AsSpan();

    /// <summary>Creates a snapshot carrying the given IR slots.</summary>
    /// <param name="ir">Up to four IR blobs; extra entries are ignored.</param>
    public MotionState(ReadOnlySpan<IrPoint> ir)
    {
        _ir = default;
        _ir.Set(ir);
        Battery = float.NaN;
        PointerX = float.NaN;
        PointerY = float.NaN;
    }

    /// <summary>Returns a copy of this snapshot with different IR slots.</summary>
    /// <param name="ir">Replacement IR blobs.</param>
    public MotionState WithIr(ReadOnlySpan<IrPoint> ir)
    {
        MotionState copy = this;
        copy._ir.Set(ir);
        return copy;
    }

    /// <summary>Inline fixed-size store so a snapshot never touches the heap.</summary>
    [System.Runtime.CompilerServices.InlineArray(MotionLimits.MaxIrPoints)]
    private struct IrPointBuffer
    {
        private IrPoint _e0;

        public readonly ReadOnlySpan<IrPoint> AsSpan() =>
            System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(
                ref System.Runtime.CompilerServices.Unsafe.AsRef(in _e0), MotionLimits.MaxIrPoints);

        public void Set(ReadOnlySpan<IrPoint> src)
        {
            Span<IrPoint> dst = this;
            dst.Clear();
            src[..Math.Min(src.Length, MotionLimits.MaxIrPoints)].CopyTo(dst);
        }
    }
}
