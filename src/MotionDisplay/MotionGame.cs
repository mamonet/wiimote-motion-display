// src/MotionDisplay/MotionGame.cs
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MotionInput;
using MotionInput.Gestures;

namespace MotionDisplay;

/// <summary>
/// The interactive canvas: pointer, grabbable and throwable objects, freehand drawing, gesture
/// actions, and feedback. It holds an <see cref="IMotionSource"/> and nothing else from the input
/// side. No Wii Remote type is named anywhere in this project, so any source implementing the
/// interface drives the same display unchanged.
/// </summary>
/// <remarks>
/// <para>Sampling discipline. An earlier version read <see cref="IMotionSource.Current"/> in both
/// Update and Draw, on the theory that a fresher pointer in Draw meant a more responsive cursor.
/// It does the opposite. The source publishes on its own clock and the render loop runs on the
/// display's, so the two rates drift against each other: some frames Draw picked up a snapshot
/// Update had never seen and some frames it re-read the same one, and the pointer advanced in
/// uneven steps. Visible as stutter whenever the frame rate was not a clean multiple of the report
/// rate, which is most of the time.</para>
/// <para>The fix is to sample exactly once per Update, keep the previous sample, and have Draw
/// interpolate between the two by how far the frame sits into the current interval. Draw then
/// consumes only state Update already saw, motion is smooth at any combination of frame rate and
/// report rate, and simulation order stays deterministic. Draw performs no source reads at all.
/// </para>
/// </remarks>
public sealed class MotionGame : Game
{
    private static readonly Color[] Palette =
    [
        new(120, 220, 255), new(255, 170, 90), new(160, 240, 160),
        new(240, 130, 200), new(230, 220, 120),
    ];

    private readonly IMotionSource _source;
    private readonly GraphicsDeviceManager _graphics;
    private readonly InputMapping _mapping;
    private readonly ThrowPhysics _throw = new();
    private readonly GestureRecognizer _gestures = new();
    private readonly List<CanvasObject> _objects = [];
    private readonly Random _rng = new(7);

    private SpriteBatch _batch = null!;
    private Primitives _prim = null!;
    private DrawingLayer _drawing = null!;
    private FeedbackController _feedback = null!;
    private Hud _hud = null!;

    private MotionState _state;

    // Pointer at the last two Update ticks, and the length of the interval between them.
    // Draw interpolates across these; it never touches the source.
    private Vector2 _pointer;
    private Vector2 _pointerPrev;
    private bool _pointerValid;
    private bool _pointerValidPrev;
    private float _tickLength = 1f / 60f;
    private double _lastUpdateTime;

    private CanvasObject? _grabbed;
    private GestureKind _lastGesture = GestureKind.None;
    private int _colorIndex;
    private double _now;

    /// <summary>Creates the canvas over a source.</summary>
    /// <param name="source">Input source, constructed by the caller behind the interface.</param>
    /// <param name="mapping">Button and gesture bindings, or null for the stock layout.</param>
    /// <param name="width">Initial backbuffer width.</param>
    /// <param name="height">Initial backbuffer height.</param>
    public MotionGame(IMotionSource source, InputMapping? mapping = null, int width = 1280, int height = 720)
    {
        _source = source;
        _mapping = mapping ?? InputMapping.Default();

        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = width,
            PreferredBackBufferHeight = height,
            SynchronizeWithVerticalRetrace = true,
        };

        Content.RootDirectory = "Content";
        IsMouseVisible = false;
        Window.AllowUserResizing = true;
        Window.Title = "wiimote-motion-display";
        Window.ClientSizeChanged += (_, _) => _drawing?.OnResize();
    }

    /// <summary>
    /// Hook for sources that must be polled on the thread owning the window, such as
    /// <see cref="MouseMotionSource"/>. Runs at the top of Update, before the snapshot is taken.
    /// Hardware sources leave it null and publish from their own reader thread.
    /// </summary>
    public Action<double>? PollSource { get; init; }

    /// <summary>Canvas rectangle in pixels.</summary>
    private RectangleF CanvasBounds =>
        new(0f, 0f, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);

    /// <inheritdoc/>
    protected override void Initialize()
    {
        IsFixedTimeStep = false;
        base.Initialize();
    }

    /// <inheritdoc/>
    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _prim = new Primitives(_batch);
        _drawing = new DrawingLayer(GraphicsDevice, _batch, _prim);
        _feedback = new FeedbackController(_source);
        _hud = new Hud(_prim);

        _feedback.SetRestingLeds(0b0001);
        ResetLayout();
    }

    /// <inheritdoc/>
    protected override void Update(GameTime gameTime)
    {
        _now = gameTime.TotalGameTime.TotalSeconds;
        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

        PollSource?.Invoke(_now);

        // The one and only read of the source per frame. Non-blocking: a plain read of the last
        // published snapshot, so a slow or stalled device cannot stall the render loop.
        _state = _source.Current;

        _tickLength = dt > 1e-5f ? dt : _tickLength;
        _lastUpdateTime = _now;
        SamplePointer();

        _mapping.Begin();
        _mapping.Apply(_state);

        if ((_source.Capabilities & MotionCapabilities.Acceleration) != 0)
        {
            GestureKind g = _gestures.Update(_state.Acceleration, _now);
            if (g != GestureKind.None)
            {
                _lastGesture = g;
                _mapping.ApplyGesture(g);
                _feedback.OnGesture(_now, g);
            }
        }

        HandleTriggers();
        UpdateGrab();
        UpdateDrawing();

        RectangleF bounds = CanvasBounds;
        foreach (CanvasObject o in _objects)
        {
            o.Update(dt, bounds);
        }

        _feedback.Update(_now);
        base.Update(gameTime);
    }

    /// <inheritdoc/>
    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(14, 16, 22));

        // Fraction of the way from the previous Update tick to the one just taken. Clamped, so a
        // long frame extrapolates no further than one tick ahead.
        float alpha = _tickLength > 1e-5f
            ? Math.Clamp((float)((gameTime.TotalGameTime.TotalSeconds - _lastUpdateTime) / _tickLength), 0f, 1f)
            : 1f;

        bool valid = _pointerValid && _pointerValidPrev;
        Vector2 drawPointer = valid ? Vector2.Lerp(_pointerPrev, _pointer, alpha) : _pointer;

        _batch.Begin(blendState: BlendState.AlphaBlend);
        _drawing.Draw();
        DrawObjects();
        DrawPointer(drawPointer, _pointerValid);
        _hud.Draw(_source, _state, _lastGesture, _objects.Count, new Vector2(16f, 16f));
        _batch.End();

        base.Draw(gameTime);
    }

    /// <inheritdoc/>
    protected override void UnloadContent()
    {
        _feedback.Stop();
        _drawing.Dispose();
        _prim.Dispose();
        _batch.Dispose();
    }

    private void SamplePointer()
    {
        _pointerPrev = _pointer;
        _pointerValidPrev = _pointerValid;

        _pointerValid = _state.PointerValid && !float.IsNaN(_state.PointerX);
        if (!_pointerValid)
        {
            return;
        }

        _pointer = new Vector2(
            _state.PointerX * GraphicsDevice.Viewport.Width,
            _state.PointerY * GraphicsDevice.Viewport.Height);

        // Reacquiring after a dropout: snap rather than interpolate across the gap, otherwise the
        // pointer slides in from wherever it was lost.
        if (!_pointerValidPrev)
        {
            _pointerPrev = _pointer;
        }

        _throw.Sample(_pointer, _now);
    }

    private void HandleTriggers()
    {
        foreach (CanvasAction action in _mapping.Triggered)
        {
            switch (action)
            {
                case CanvasAction.ClearDrawing:
                    _drawing.Clear();
                    break;
                case CanvasAction.Scatter:
                    Scatter();
                    break;
                case CanvasAction.ResetLayout:
                    ResetLayout();
                    break;
                case CanvasAction.CycleColor:
                    _colorIndex = (_colorIndex + 1) % Palette.Length;
                    _drawing.Color = Palette[_colorIndex];
                    break;
                case CanvasAction.ToggleHud:
                    _hud.Visible = !_hud.Visible;
                    break;
                case CanvasAction.Exit:
                    Exit();
                    break;
            }
        }
    }

    // Hit-test on the press edge only: once something is grabbed the pointer can leave its bounds
    // without dropping it, which is how a drag is supposed to feel.
    private void UpdateGrab()
    {
        bool wantGrab = _mapping.IsHeld(CanvasAction.Grab) && _pointerValid;

        foreach (CanvasObject o in _objects)
        {
            o.IsHovered = _grabbed is null && _pointerValid && o.HitTest(_pointer);
        }

        if (wantGrab && _grabbed is null)
        {
            // Topmost first: later objects draw over earlier ones, so they win the hit test.
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (!_objects[i].HitTest(_pointer))
                {
                    continue;
                }

                _grabbed = _objects[i];
                _grabbed.Grab(_pointer);
                _throw.Reset();
                _throw.Sample(_pointer, _now);

                // Move to the end so a grabbed object renders on top.
                _objects.RemoveAt(i);
                _objects.Add(_grabbed);

                _feedback.OnGrab(_now);
                break;
            }
        }
        else if (!wantGrab && _grabbed is not null)
        {
            Vector2 v = _throw.ComputeVelocity(_now);
            _grabbed.Release(v);
            _feedback.OnThrow(_now, v.Length());
            _grabbed = null;
        }

        _grabbed?.DragTo(_pointer);
    }

    private void UpdateDrawing()
    {
        bool wantDraw = _mapping.IsHeld(CanvasAction.Draw) && _pointerValid && _grabbed is null;

        if (wantDraw && !_drawing.IsStroking)
        {
            _drawing.BeginStroke(_pointer);
        }
        else if (wantDraw)
        {
            _drawing.Extend(_pointer);
        }
        else if (_drawing.IsStroking)
        {
            _drawing.EndStroke();
        }
    }

    private void DrawObjects()
    {
        foreach (CanvasObject o in _objects)
        {
            RectangleF b = o.Bounds;
            _prim.FillRect(b, o.Color);

            if (o.IsGrabbed)
            {
                _prim.StrokeRect(b, Color.White, 3f);
            }
            else if (o.IsHovered)
            {
                _prim.StrokeRect(b, new Color(255, 255, 255, 120), 2f);
            }
        }
    }

    private void DrawPointer(Vector2 at, bool valid)
    {
        if (!valid)
        {
            return;
        }

        Color c = _grabbed is not null ? Color.White : Palette[_colorIndex];
        _prim.Circle(at, _grabbed is not null ? 9f : 14f, c, 2f);
        _prim.Crosshair(at, 22f, new Color(c.R, c.G, c.B, (byte)150));
        _prim.FillCircle(at, 3f, Color.White);
    }

    private void ResetLayout()
    {
        _objects.Clear();
        _grabbed = null;

        RectangleF b = CanvasBounds;
        const int cols = 4;
        const int rows = 2;

        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                var pos = new Vector2(
                    b.Width * (x + 1) / (cols + 1),
                    b.Height * (y + 1) / (rows + 1));
                _objects.Add(new CanvasObject(pos, new Vector2(90f, 90f),
                    Palette[(y * cols + x) % Palette.Length]));
            }
        }
    }

    private void Scatter()
    {
        foreach (CanvasObject o in _objects)
        {
            if (o.IsGrabbed)
            {
                continue;
            }

            double a = _rng.NextDouble() * Math.Tau;
            float speed = 350f + (float)_rng.NextDouble() * 550f;
            o.Velocity = new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * speed;
        }
    }
}
