// src/MotionDisplay/MotionGame.cs
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MotionInput;

namespace MotionDisplay;

/// <summary>
/// The interactive canvas. It holds an <see cref="IMotionSource"/> and nothing else from the input
/// side: no Wii Remote type is named anywhere in this project, so any source that implements the
/// interface drives the same display.
/// </summary>
public sealed class MotionGame : Game
{
    private readonly IMotionSource _source;
    private readonly GraphicsDeviceManager _graphics;

    private SpriteBatch _batch = null!;
    private Primitives _prim = null!;

    private MotionState _state;
    private Vector2 _pointer;
    private bool _pointerValid;

    /// <summary>Creates the canvas over a source and sets up the window.</summary>
    /// <param name="source">Input source, already constructed and connected by the caller.</param>
    /// <param name="width">Initial backbuffer width.</param>
    /// <param name="height">Initial backbuffer height.</param>
    public MotionGame(IMotionSource source, int width = 1280, int height = 720)
    {
        _source = source;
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
    }

    /// <inheritdoc/>
    protected override void Initialize()
    {
        // Fixed timestep off: the source publishes at its own rate and the canvas should present
        // as fast as the display allows rather than stepping in fake 1/60 chunks.
        IsFixedTimeStep = false;
        base.Initialize();
    }

    /// <inheritdoc/>
    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _prim = new Primitives(_batch);
    }

    /// <inheritdoc/>
    protected override void Update(GameTime gameTime)
    {
        // Sample the latest published snapshot. This is a plain read of the source's Current slot,
        // never a blocking device call, so a slow or stalled device cannot stall the render loop.
        _state = _source.Current;

        _pointerValid = _state.PointerValid && !float.IsNaN(_state.PointerX);
        if (_pointerValid)
        {
            _pointer = new Vector2(
                _state.PointerX * GraphicsDevice.Viewport.Width,
                _state.PointerY * GraphicsDevice.Viewport.Height);
        }

        base.Update(gameTime);
    }

    /// <inheritdoc/>
    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(14, 16, 22));

        _batch.Begin(blendState: BlendState.AlphaBlend);
        DrawPointer();
        _batch.End();

        base.Draw(gameTime);
    }

    /// <inheritdoc/>
    protected override void UnloadContent()
    {
        _prim.Dispose();
        _batch.Dispose();
    }

    private void DrawPointer()
    {
        if (!_pointerValid)
        {
            return;
        }

        _prim.Circle(_pointer, 14f, new Color(120, 220, 255), 2f);
        _prim.Crosshair(_pointer, 22f, new Color(120, 220, 255, 160));
        _prim.FillCircle(_pointer, 3f, Color.White);
    }
}
