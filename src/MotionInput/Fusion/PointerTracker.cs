// src/MotionInput/Fusion/PointerTracker.cs
using MotionInput.Wiimote;

namespace MotionInput.Fusion;

/// <summary>Pointer solution for one frame.</summary>
/// <param name="X">Normalised screen X, 0..1, left to right.</param>
/// <param name="Y">Normalised screen Y, 0..1, top to bottom.</param>
/// <param name="Roll">Roll about the pointing axis, radians, from the tilt of the bar.</param>
/// <param name="Valid">False when no usable solution exists this frame.</param>
public readonly record struct PointerSolution(float X, float Y, float Roll, bool Valid)
{
    /// <summary>No solution.</summary>
    public static PointerSolution Invalid => new(float.NaN, float.NaN, 0f, false);
}

/// <summary>
/// Turns IR blobs into a screen position. The sensor bar is two emitter clusters a fixed
/// distance apart; their midpoint in camera space gives where the remote is aimed, the angle
/// between them gives roll, and their separation gives distance.
/// </summary>
public sealed class PointerTracker
{
    private readonly OneEuroFilter2D _smoothing;

    /// <summary>Creates a tracker.</summary>
    /// <param name="minCutoff">One Euro cutoff at rest, Hz.</param>
    /// <param name="beta">One Euro speed coefficient.</param>
    public PointerTracker(float minCutoff = 1.0f, float beta = 0.02f)
    {
        _smoothing = new OneEuroFilter2D(minCutoff, beta);
    }

    /// <summary>True to mirror X, for a remote held pointing at the user rather than the screen.</summary>
    public bool InvertX { get; set; }

    /// <summary>Last computed solution.</summary>
    public PointerSolution Current { get; private set; } = PointerSolution.Invalid;

    /// <summary>Clears smoothing and any carried state.</summary>
    public void Reset()
    {
        _smoothing.Reset();
        Current = PointerSolution.Invalid;
    }

    /// <summary>Computes a pointer position from this frame's IR blobs.</summary>
    /// <param name="points">IR slots from the parser.</param>
    /// <param name="timestamp">Monotonic sample time, seconds.</param>
    /// <returns>The solution; invalid when fewer than two blobs are visible.</returns>
    public PointerSolution Update(ReadOnlySpan<IrPoint> points, double timestamp)
    {
        int a = -1, b = -1;
        for (int i = 0; i < points.Length; i++)
        {
            if (!points[i].Visible) continue;
            if (a < 0) a = i;
            else if (b < 0) b = i;
        }

        if (a < 0 || b < 0)
        {
            _smoothing.Reset();
            Current = PointerSolution.Invalid;
            return Current;
        }

        IrPoint p0 = points[a];
        IrPoint p1 = points[b];

        float midX = (p0.X + p1.X) * 0.5f;
        float midY = (p0.Y + p1.Y) * 0.5f;
        float roll = MathF.Atan2(p1.Y - p0.Y, p1.X - p0.X);

        // Camera X grows the opposite way to screen X because the remote faces the screen.
        float nx = 1f - (midX / IrCamera.Width);
        float ny = midY / IrCamera.Height;
        if (InvertX) nx = 1f - nx;

        (float fx, float fy) = _smoothing.Filter(nx, ny, timestamp);
        Current = new PointerSolution(Math.Clamp(fx, 0f, 1f), Math.Clamp(fy, 0f, 1f), roll, true);
        return Current;
    }
}
