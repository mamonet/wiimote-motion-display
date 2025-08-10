// src/MotionDisplay/Primitives.cs
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MotionDisplay;

/// <summary>
/// Shape drawing from a single 1x1 white texture. Everything on the canvas is a stretched,
/// rotated, tinted quad, so the project ships no content pipeline assets and `dotnet run`
/// works from a clean clone.
/// </summary>
public sealed class Primitives : IDisposable
{
    private const int CircleSegments = 32;

    private readonly SpriteBatch _batch;
    private readonly Texture2D _pixel;

    // Unit circle, precomputed once. Circles are drawn as line fans over these.
    private static readonly Vector2[] UnitCircle = BuildUnitCircle();

    /// <summary>Creates the pixel texture on the batch's device.</summary>
    /// <param name="batch">Batch used for every draw call.</param>
    public Primitives(SpriteBatch batch)
    {
        _batch = batch;
        _pixel = new Texture2D(batch.GraphicsDevice, 1, 1);
        _pixel.SetData([Color.White]);
    }

    /// <summary>The 1x1 white texture, for callers that want to draw their own quads.</summary>
    public Texture2D Pixel => _pixel;

    /// <summary>Fills an axis-aligned rectangle.</summary>
    /// <param name="rect">Destination in pixels.</param>
    /// <param name="color">Tint.</param>
    public void FillRect(RectangleF rect, Color color) =>
        _batch.Draw(_pixel, new Vector2(rect.X, rect.Y), null, color, 0f, Vector2.Zero,
            new Vector2(rect.Width, rect.Height), SpriteEffects.None, 0f);

    /// <summary>Strokes a rectangle outline.</summary>
    /// <param name="rect">Destination in pixels.</param>
    /// <param name="color">Tint.</param>
    /// <param name="thickness">Stroke width in pixels.</param>
    public void StrokeRect(RectangleF rect, Color color, float thickness = 1f)
    {
        FillRect(new RectangleF(rect.X, rect.Y, rect.Width, thickness), color);
        FillRect(new RectangleF(rect.X, rect.Bottom - thickness, rect.Width, thickness), color);
        FillRect(new RectangleF(rect.X, rect.Y, thickness, rect.Height), color);
        FillRect(new RectangleF(rect.Right - thickness, rect.Y, thickness, rect.Height), color);
    }

    /// <summary>Draws a line as a rotated 1px quad.</summary>
    /// <param name="a">Start point.</param>
    /// <param name="b">End point.</param>
    /// <param name="color">Tint.</param>
    /// <param name="thickness">Stroke width in pixels.</param>
    public void Line(Vector2 a, Vector2 b, Color color, float thickness = 1f)
    {
        Vector2 d = b - a;
        float len = d.Length();
        if (len < 1e-4f)
        {
            return;
        }

        float angle = MathF.Atan2(d.Y, d.X);
        _batch.Draw(_pixel, a, null, color, angle, new Vector2(0f, 0.5f),
            new Vector2(len, thickness), SpriteEffects.None, 0f);
    }

    /// <summary>Strokes a circle outline.</summary>
    /// <param name="center">Centre in pixels.</param>
    /// <param name="radius">Radius in pixels.</param>
    /// <param name="color">Tint.</param>
    /// <param name="thickness">Stroke width in pixels.</param>
    public void Circle(Vector2 center, float radius, Color color, float thickness = 1f)
    {
        Vector2 prev = center + UnitCircle[0] * radius;
        for (int i = 1; i <= CircleSegments; i++)
        {
            Vector2 next = center + UnitCircle[i % CircleSegments] * radius;
            Line(prev, next, color, thickness);
            prev = next;
        }
    }

    /// <summary>Fills a circle as a fan of horizontal spans. Cheap enough at canvas sizes.</summary>
    /// <param name="center">Centre in pixels.</param>
    /// <param name="radius">Radius in pixels.</param>
    /// <param name="color">Tint.</param>
    public void FillCircle(Vector2 center, float radius, Color color)
    {
        int r = (int)MathF.Ceiling(radius);
        for (int y = -r; y <= r; y++)
        {
            float half = radius * radius - y * y;
            if (half <= 0f)
            {
                continue;
            }

            half = MathF.Sqrt(half);
            FillRect(new RectangleF(center.X - half, center.Y + y, half * 2f, 1f), color);
        }
    }

    /// <summary>Draws a crosshair, used for the pointer.</summary>
    /// <param name="center">Centre in pixels.</param>
    /// <param name="size">Arm length in pixels.</param>
    /// <param name="color">Tint.</param>
    /// <param name="thickness">Stroke width in pixels.</param>
    public void Crosshair(Vector2 center, float size, Color color, float thickness = 2f)
    {
        Line(new Vector2(center.X - size, center.Y), new Vector2(center.X + size, center.Y), color, thickness);
        Line(new Vector2(center.X, center.Y - size), new Vector2(center.X, center.Y + size), color, thickness);
    }

    /// <inheritdoc/>
    public void Dispose() => _pixel.Dispose();

    private static Vector2[] BuildUnitCircle()
    {
        var pts = new Vector2[CircleSegments];
        for (int i = 0; i < CircleSegments; i++)
        {
            float t = MathHelper.TwoPi * i / CircleSegments;
            pts[i] = new Vector2(MathF.Cos(t), MathF.Sin(t));
        }

        return pts;
    }
}

/// <summary>Float rectangle. XNA's Rectangle is integer, which jitters at sub-pixel speeds.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct RectangleF(float X, float Y, float Width, float Height)
{
    /// <summary>Right edge.</summary>
    public float Right => X + Width;

    /// <summary>Bottom edge.</summary>
    public float Bottom => Y + Height;

    /// <summary>Centre point.</summary>
    public Vector2 Center => new(X + Width * 0.5f, Y + Height * 0.5f);

    /// <summary>True when the point falls inside.</summary>
    /// <param name="p">Point in the same space.</param>
    public bool Contains(Vector2 p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    /// <summary>Builds a rectangle centred on a point.</summary>
    /// <param name="center">Centre.</param>
    /// <param name="w">Width.</param>
    /// <param name="h">Height.</param>
    public static RectangleF FromCenter(Vector2 center, float w, float h) =>
        new(center.X - w * 0.5f, center.Y - h * 0.5f, w, h);
}
