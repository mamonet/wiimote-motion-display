// src/MotionDisplay/MouseMotionSource.cs
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MotionInput;

namespace MotionDisplay;

/// <summary>
/// An <see cref="IMotionSource"/> backed by mouse and keyboard, so the canvas runs with no Wii
/// Remote attached. It also proves the seam is real rather than decorative: this source names no
/// HID type, reports fewer capabilities, and the canvas neither knows nor cares.
/// </summary>
/// <remarks>
/// Unlike the hardware sources there is no reader thread. Windows input is only readable on the
/// thread that owns the window, so <see cref="Poll"/> is driven from the game loop and publishes
/// into the same <see cref="Current"/> slot the render loop samples.
/// </remarks>
public sealed class MouseMotionSource : IMotionSource
{
    // Left drag stands in for A, right for B; the number row covers the rest.
    private static readonly (Keys Key, ButtonState Button)[] KeyMap =
    [
        (Keys.Left, ButtonState.Left),
        (Keys.Right, ButtonState.Right),
        (Keys.Up, ButtonState.Up),
        (Keys.Down, ButtonState.Down),
        (Keys.D1, ButtonState.One),
        (Keys.D2, ButtonState.Two),
        (Keys.OemPlus, ButtonState.Plus),
        (Keys.OemMinus, ButtonState.Minus),
        (Keys.H, ButtonState.Home),
    ];

    private readonly Func<Point> _viewport;
    private MotionState _current;
    private ButtonState _lastButtons;
    private Vector2 _lastPointer;
    private double _lastTime;
    private bool _connected;

    /// <summary>Creates a source reading the current mouse and keyboard.</summary>
    /// <param name="viewportSize">Returns the current backbuffer size, used to normalise the
    /// pointer to 0..1 so downstream code sees the same space a real IR pointer produces.</param>
    public MouseMotionSource(Func<Point> viewportSize)
    {
        _viewport = viewportSize;
        _current = new MotionState(ReadOnlySpan<IrPoint>.Empty);
    }

    /// <inheritdoc/>
    public string Name => "Mouse + keyboard (no device)";

    /// <inheritdoc/>
    /// <remarks>Acceleration is synthesised from pointer movement so gestures still work.
    /// No rumble, no LEDs, no battery: the canvas must degrade, not break.</remarks>
    public MotionCapabilities Capabilities =>
        MotionCapabilities.Acceleration | MotionCapabilities.InfraredPointing;

    /// <inheritdoc/>
    public bool IsConnected => _connected;

    /// <inheritdoc/>
    public MotionState Current => _current;

    /// <inheritdoc/>
    public event EventHandler<MotionStateEventArgs>? StateUpdated;

    /// <inheritdoc/>
    public event EventHandler<ButtonEventArgs>? ButtonChanged;

    /// <inheritdoc/>
    public event EventHandler? Disconnected;

    /// <inheritdoc/>
    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        _connected = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Disconnect()
    {
        if (!_connected)
        {
            return;
        }

        _connected = false;
        Disconnected?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>No motor. Deliberately silent, not an exception.</summary>
    /// <param name="on">Ignored.</param>
    public void SetRumble(bool on)
    {
    }

    /// <summary>No LEDs. Deliberately silent.</summary>
    /// <param name="mask">Ignored.</param>
    public void SetLeds(int mask)
    {
    }

    /// <summary>
    /// Samples the OS input devices and publishes a snapshot. Called once per Update from the
    /// game loop; hardware sources do the equivalent on their own reader thread.
    /// </summary>
    /// <param name="totalSeconds">Monotonic game time, seconds.</param>
    public void Poll(double totalSeconds)
    {
        if (!_connected)
        {
            return;
        }

        MouseState mouse = Mouse.GetState();
        KeyboardState keys = Keyboard.GetState();
        Point size = _viewport();

        ButtonState buttons = ButtonState.None;
        if (mouse.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed)
        {
            buttons |= ButtonState.A;
        }

        if (mouse.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed)
        {
            buttons |= ButtonState.B;
        }

        foreach ((Keys key, ButtonState bit) in KeyMap)
        {
            if (keys.IsKeyDown(key))
            {
                buttons |= bit;
            }
        }

        float nx = size.X > 0 ? Math.Clamp(mouse.X / (float)size.X, 0f, 1f) : 0.5f;
        float ny = size.Y > 0 ? Math.Clamp(mouse.Y / (float)size.Y, 0f, 1f) : 0.5f;
        var pointer = new Vector2(nx, ny);

        double dt = _lastTime > 0 ? totalSeconds - _lastTime : 0d;
        Vec3 accel = SynthesiseAccel(pointer, dt);
        _lastPointer = pointer;
        _lastTime = totalSeconds;

        // Two fake IR blobs so the HUD's "points visible" readout has something honest to show.
        Span<IrPoint> ir = stackalloc IrPoint[2];
        ir[0] = new IrPoint(nx * 1023f - 60f, ny * 767f, 5, true);
        ir[1] = new IrPoint(nx * 1023f + 60f, ny * 767f, 5, true);

        var state = new MotionState(ir)
        {
            Buttons = buttons,
            Acceleration = accel,
            AngularRate = Vec3.Zero,
            Orientation = new Orientation((ny - 0.5f) * 1.2f, (nx - 0.5f) * 1.2f),
            PointerX = nx,
            PointerY = ny,
            PointerValid = true,
            Battery = float.NaN,
            Timestamp = totalSeconds,
        };

        _current = state;
        StateUpdated?.Invoke(this, new MotionStateEventArgs(state));

        if (buttons != _lastButtons)
        {
            ButtonState pressed = buttons & ~_lastButtons;
            ButtonState released = _lastButtons & ~buttons;
            _lastButtons = buttons;
            ButtonChanged?.Invoke(this, new ButtonEventArgs(pressed, released, buttons));
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Disconnect();

    // Pointer velocity change stands in for linear acceleration, plus 1g down so the magnitude
    // sits where the gesture thresholds expect it. A fast mouse flick then reads as a flick.
    private Vec3 SynthesiseAccel(Vector2 pointer, double dt)
    {
        if (dt <= 1e-4)
        {
            return new Vec3(0f, 0f, -1f);
        }

        Vector2 v = (pointer - _lastPointer) / (float)dt;
        return new Vec3(v.X * 0.25f, v.Y * 0.25f, -1f);
    }
}
