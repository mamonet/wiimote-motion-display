// src/MotionDisplay/CanvasObject.cs
using Microsoft.Xna.Framework;

namespace MotionDisplay;

/// <summary>
/// A box on the canvas that can be pointed at, grabbed, dragged, and thrown. Free objects
/// integrate velocity with damping and bounce off the edges; a grabbed object is driven straight
/// from the pointer and its velocity is whatever <see cref="ThrowPhysics"/> hands back at release.
/// </summary>
/// <param name="position">Initial centre in pixels.</param>
/// <param name="size">Width and height in pixels.</param>
/// <param name="color">Fill tint.</param>
public sealed class CanvasObject(Vector2 position, Vector2 size, Color color)
{
    /// <summary>Velocity retained per second while free. Below 1 so throws settle.</summary>
    public const float Damping = 0.55f;

    /// <summary>Fraction of speed kept across an edge bounce.</summary>
    public const float Restitution = 0.6f;

    /// <summary>Speed below which a free object is snapped to rest, px/s.</summary>
    public const float SleepSpeed = 4f;

    /// <summary>Centre position in pixels.</summary>
    public Vector2 Position { get; set; } = position;

    /// <summary>Velocity in pixels/second. Zero while grabbed.</summary>
    public Vector2 Velocity { get; set; }

    /// <summary>Width and height in pixels.</summary>
    public Vector2 Size { get; } = size;

    /// <summary>Fill tint.</summary>
    public Color Color { get; } = color;

    /// <summary>True while the pointer holds this object.</summary>
    public bool IsGrabbed { get; private set; }

    /// <summary>True when the pointer is over this object and nothing else has it.</summary>
    public bool IsHovered { get; set; }

    /// <summary>Offset from the pointer to the centre at grab time, so it does not snap.</summary>
    private Vector2 _grabOffset;

    /// <summary>Axis-aligned bounds in pixels.</summary>
    public RectangleF Bounds => RectangleF.FromCenter(Position, Size.X, Size.Y);

    /// <summary>Hit test against a pointer position.</summary>
    /// <param name="point">Pointer in pixels.</param>
    public bool HitTest(Vector2 point) => Bounds.Contains(point);

    /// <summary>Attaches the object to the pointer and clears its motion.</summary>
    /// <param name="pointer">Pointer position in pixels.</param>
    public void Grab(Vector2 pointer)
    {
        IsGrabbed = true;
        _grabOffset = Position - pointer;
        Velocity = Vector2.Zero;
    }

    /// <summary>Releases the object with a throw velocity.</summary>
    /// <param name="velocity">Velocity in pixels/second, from <see cref="ThrowPhysics"/>.</param>
    public void Release(Vector2 velocity)
    {
        IsGrabbed = false;
        Velocity = velocity;
    }

    /// <summary>Moves a grabbed object with the pointer. No-op when free.</summary>
    /// <param name="pointer">Pointer position in pixels.</param>
    public void DragTo(Vector2 pointer)
    {
        if (IsGrabbed)
        {
            Position = pointer + _grabOffset;
        }
    }

    /// <summary>Integrates one frame and resolves edge collisions.</summary>
    /// <param name="dt">Elapsed seconds.</param>
    /// <param name="bounds">Canvas rectangle in pixels.</param>
    public void Update(float dt, RectangleF bounds)
    {
        if (IsGrabbed)
        {
            ClampInto(bounds);
            return;
        }

        Position += Velocity * dt;

        // Exponential damping, framerate independent. Linear damping would behave differently
        // at 60 and 144 Hz.
        Velocity *= MathF.Pow(Damping, dt);
        if (Velocity.LengthSquared() < SleepSpeed * SleepSpeed)
        {
            Velocity = Vector2.Zero;
        }

        Bounce(bounds);
    }

    private void Bounce(RectangleF bounds)
    {
        float hw = Size.X * 0.5f;
        float hh = Size.Y * 0.5f;
        Vector2 p = Position;
        Vector2 v = Velocity;

        if (p.X - hw < bounds.X)
        {
            p.X = bounds.X + hw;
            v.X = MathF.Abs(v.X) * Restitution;
        }
        else if (p.X + hw > bounds.Right)
        {
            p.X = bounds.Right - hw;
            v.X = -MathF.Abs(v.X) * Restitution;
        }

        if (p.Y - hh < bounds.Y)
        {
            p.Y = bounds.Y + hh;
            v.Y = MathF.Abs(v.Y) * Restitution;
        }
        else if (p.Y + hh > bounds.Bottom)
        {
            p.Y = bounds.Bottom - hh;
            v.Y = -MathF.Abs(v.Y) * Restitution;
        }

        Position = p;
        Velocity = v;
    }

    // Grabbed objects are clamped rather than bounced; the pointer can leave the window.
    private void ClampInto(RectangleF bounds)
    {
        float hw = Size.X * 0.5f;
        float hh = Size.Y * 0.5f;
        Position = new Vector2(
            Math.Clamp(Position.X, bounds.X + hw, bounds.Right - hw),
            Math.Clamp(Position.Y, bounds.Y + hh, bounds.Bottom - hh));
    }
}
