// src/MotionDisplay/DrawingLayer.cs
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MotionDisplay;

/// <summary>
/// Freehand strokes laid down by the pointer while the draw button is held.
/// </summary>
/// <remarks>
/// Strokes are composited into a <see cref="RenderTarget2D"/> and the source points are dropped.
/// Keeping every point and re-drawing the whole history each frame makes cost grow with how long
/// the user has been drawing, which is exactly the wrong shape for a real-time canvas. Only the
/// segments added this frame are drawn, onto a target that already holds everything before them,
/// so per-frame cost is bounded by pointer speed instead of session length.
/// </remarks>
public sealed class DrawingLayer : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly SpriteBatch _batch;
    private readonly Primitives _prim;

    private RenderTarget2D _target;
    private Vector2 _last;
    private bool _stroking;
    private bool _dirty;

    /// <summary>Creates the layer at the current backbuffer size.</summary>
    /// <param name="device">Graphics device.</param>
    /// <param name="batch">Batch used for compositing.</param>
    /// <param name="primitives">Line drawing helpers.</param>
    public DrawingLayer(GraphicsDevice device, SpriteBatch batch, Primitives primitives)
    {
        _device = device;
        _batch = batch;
        _prim = primitives;
        _target = CreateTarget(device);
    }

    /// <summary>Stroke width in pixels.</summary>
    public float Thickness { get; set; } = 3f;

    /// <summary>Current stroke colour.</summary>
    public Color Color { get; set; } = new(120, 220, 255);

    /// <summary>True while a stroke is being laid down.</summary>
    public bool IsStroking => _stroking;

    /// <summary>Begins a stroke at the pointer. Does not mark the target dirty on its own.</summary>
    /// <param name="point">Pointer in pixels.</param>
    public void BeginStroke(Vector2 point)
    {
        _last = point;
        _stroking = true;
    }

    /// <summary>Extends the current stroke. No-op when not stroking.</summary>
    /// <param name="point">Pointer in pixels.</param>
    public void Extend(Vector2 point)
    {
        if (!_stroking)
        {
            return;
        }

        // Skip sub-pixel moves; they cost a draw call and change nothing visible.
        if (Vector2.DistanceSquared(point, _last) < 1f)
        {
            return;
        }

        _device.SetRenderTarget(_target);
        _batch.Begin(blendState: BlendState.AlphaBlend);
        _prim.Line(_last, point, Color, Thickness);

        // Round the joint so fast strokes do not show mitre gaps at direction changes.
        _prim.FillCircle(point, Thickness * 0.5f, Color);
        _batch.End();
        _device.SetRenderTarget(null);

        _last = point;
        _dirty = true;
    }

    /// <summary>Ends the current stroke.</summary>
    public void EndStroke() => _stroking = false;

    /// <summary>Clears the layer.</summary>
    public void Clear()
    {
        _device.SetRenderTarget(_target);
        _device.Clear(Color.Transparent);
        _device.SetRenderTarget(null);
        _stroking = false;
        _dirty = false;
    }

    /// <summary>Composites the accumulated strokes. Call inside an active batch.</summary>
    public void Draw() => _batch.Draw(_target, Vector2.Zero, Color.White);

    /// <summary>
    /// Rebuilds the target after a resize. The old contents are discarded: rescaling strokes
    /// would resample them, and a resize is rare enough that losing the drawing is acceptable.
    /// </summary>
    public void OnResize()
    {
        if (_target.Width == _device.PresentationParameters.BackBufferWidth &&
            _target.Height == _device.PresentationParameters.BackBufferHeight)
        {
            return;
        }

        _target.Dispose();
        _target = CreateTarget(_device);
        _dirty = false;
    }

    /// <summary>True when anything has been drawn since the last clear.</summary>
    public bool HasContent => _dirty;

    /// <inheritdoc/>
    public void Dispose() => _target.Dispose();

    // PreserveContents is the whole point: without it the target is cleared on every SetRenderTarget
    // and each frame's segments would be all that survives.
    private static RenderTarget2D CreateTarget(GraphicsDevice device) => new(
        device,
        Math.Max(1, device.PresentationParameters.BackBufferWidth),
        Math.Max(1, device.PresentationParameters.BackBufferHeight),
        false,
        SurfaceFormat.Color,
        DepthFormat.None,
        0,
        RenderTargetUsage.PreserveContents);
}
