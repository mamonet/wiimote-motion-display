// src/MotionInput/Fusion/PointerTracker.cs
using MotionInput.Wiimote;

namespace MotionInput.Fusion;

/// <summary>Pointer solution for one frame.</summary>
/// <param name="X">Normalised screen X, 0..1, left to right.</param>
/// <param name="Y">Normalised screen Y, 0..1, top to bottom.</param>
/// <param name="Roll">Roll about the pointing axis, radians, from the tilt of the bar.</param>
/// <param name="Valid">False when no usable solution exists this frame.</param>
/// <param name="Degraded">True when the solution came from a single blob and carried geometry
/// rather than a genuine pair.</param>
public readonly record struct PointerSolution(float X, float Y, float Roll, bool Valid, bool Degraded)
{
    /// <summary>No solution.</summary>
    public static PointerSolution Invalid => new(float.NaN, float.NaN, 0f, false, false);
}

/// <summary>
/// Turns IR blobs into a screen position. The sensor bar is two emitter clusters a fixed
/// distance apart; their midpoint in camera space gives where the remote is aimed, the angle
/// between them gives roll, and their separation gives distance.
/// </summary>
/// <remarks>
/// Handles all four blob counts. Two blobs is the normal case. Three or four means reflections
/// or a second light source, so the correct pair has to be chosen rather than the first two
/// taken. One blob is the degraded case and is what makes pointing survive a hand across half
/// the bar or a shallow off-axis angle.
/// </remarks>
public sealed class PointerTracker
{
    private readonly OneEuroFilter2D _smoothing;

    // Geometry carried from the last good pair, used to reconstruct the midpoint when only one
    // blob survives.
    private float _lastSeparationX;
    private float _lastSeparationY;
    private bool _lastWasLeftBlob;
    private bool _haveGeometry;
    private float _lastRoll;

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

    /// <summary>Clears smoothing and the carried single-point geometry.</summary>
    public void Reset()
    {
        _smoothing.Reset();
        _haveGeometry = false;
        Current = PointerSolution.Invalid;
    }

    /// <summary>Computes a pointer position from this frame's IR blobs.</summary>
    /// <param name="points">IR slots from the parser.</param>
    /// <param name="timestamp">Monotonic sample time, seconds.</param>
    /// <returns>The solution; invalid only when no blob is visible, or when one is visible and
    /// no prior pair geometry has been seen.</returns>
    public PointerSolution Update(ReadOnlySpan<IrPoint> points, double timestamp)
    {
        Span<int> visible = stackalloc int[MotionLimits.MaxIrPoints];
        int count = 0;
        for (int i = 0; i < points.Length && count < visible.Length; i++)
        {
            if (points[i].Visible) visible[count++] = i;
        }

        if (count == 0)
        {
            // Total loss. Drop the smoothing history too, otherwise reacquisition drags the
            // cursor in from wherever it was.
            _smoothing.Reset();
            Current = PointerSolution.Invalid;
            return Current;
        }

        if (count == 1) return SinglePoint(points[visible[0]], timestamp);

        (int ia, int ib) = SelectPair(points, visible[..count]);
        return Pair(points[ia], points[ib], timestamp);
    }

    // FIX: v1 bailed out whenever fewer than two blobs were visible, and separately took the
    // first two visible slots when more than two were present. Both misbehaved in practice.
    // A hand or a shallow angle regularly hides one emitter cluster; v1 returned Invalid, the
    // consumer fell back to its default, and the cursor snapped to a screen corner and back
    // several times a second. Here a single blob reuses the last known pair separation to
    // reconstruct the midpoint, so pointing degrades to a small position bias instead of
    // vanishing. Roll cannot be measured from one blob, so the last roll is held.
    private PointerSolution SinglePoint(IrPoint p, double timestamp)
    {
        if (!_haveGeometry)
        {
            // Never seen a pair, so there is no separation to carry and the blob's absolute
            // position is meaningless as a midpoint.
            Current = PointerSolution.Invalid;
            return Current;
        }

        // Half the last separation, applied in whichever direction the surviving blob sat on.
        float sign = _lastWasLeftBlob ? 1f : -1f;
        float midX = p.X + sign * _lastSeparationX * 0.5f;
        float midY = p.Y + sign * _lastSeparationY * 0.5f;

        return Emit(midX, midY, _lastRoll, timestamp, degraded: true);
    }

    // FIX (same defect class): with 3-4 blobs, reflections off a table or a window sit close to
    // one real cluster. Taking the first two slots picked a real point and its reflection, and
    // the midpoint jumped. Choose the pair whose separation is closest to the last known one;
    // before any pair is known, take the widest pair, which is the bar rather than a local
    // reflection.
    private (int A, int B) SelectPair(ReadOnlySpan<IrPoint> points, ReadOnlySpan<int> visible)
    {
        int bestA = visible[0];
        int bestB = visible[1];
        float bestScore = float.MaxValue;
        float reference = _haveGeometry
            ? MathF.Sqrt(_lastSeparationX * _lastSeparationX + _lastSeparationY * _lastSeparationY)
            : float.NaN;

        for (int i = 0; i < visible.Length; i++)
        {
            for (int j = i + 1; j < visible.Length; j++)
            {
                IrPoint p0 = points[visible[i]];
                IrPoint p1 = points[visible[j]];
                float dx = p1.X - p0.X;
                float dy = p1.Y - p0.Y;
                float separation = MathF.Sqrt(dx * dx + dy * dy);

                // Without a reference, "widest" scores best via the negated separation.
                float score = float.IsNaN(reference)
                    ? -separation
                    : MathF.Abs(separation - reference);

                if (score < bestScore)
                {
                    bestScore = score;
                    bestA = visible[i];
                    bestB = visible[j];
                }
            }
        }

        return (bestA, bestB);
    }

    private PointerSolution Pair(IrPoint p0, IrPoint p1, double timestamp)
    {
        // Order left to right so the carried separation keeps a consistent sign.
        if (p1.X < p0.X) (p0, p1) = (p1, p0);

        float midX = (p0.X + p1.X) * 0.5f;
        float midY = (p0.Y + p1.Y) * 0.5f;
        float roll = MathF.Atan2(p1.Y - p0.Y, p1.X - p0.X);

        _lastSeparationX = p1.X - p0.X;
        _lastSeparationY = p1.Y - p0.Y;
        _lastRoll = roll;
        _haveGeometry = true;

        // Which side the surviving blob is likely to be on if one drops next frame: assume the
        // one nearer the camera edge goes first.
        _lastWasLeftBlob = midX < IrCamera.Width * 0.5f;

        return Emit(midX, midY, roll, timestamp, degraded: false);
    }

    private PointerSolution Emit(float midX, float midY, float roll, double timestamp, bool degraded)
    {
        // Camera X grows the opposite way to screen X because the remote faces the screen.
        float nx = 1f - (midX / IrCamera.Width);
        float ny = midY / IrCamera.Height;
        if (InvertX) nx = 1f - nx;

        (float fx, float fy) = _smoothing.Filter(nx, ny, timestamp);
        Current = new PointerSolution(
            Math.Clamp(fx, 0f, 1f), Math.Clamp(fy, 0f, 1f), roll, true, degraded);
        return Current;
    }
}
