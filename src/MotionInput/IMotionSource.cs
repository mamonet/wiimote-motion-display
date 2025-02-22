// src/MotionInput/IMotionSource.cs
namespace MotionInput;

/// <summary>Optional hardware features a source may or may not have.</summary>
[Flags]
public enum MotionCapabilities
{
    /// <summary>Buttons and nothing else.</summary>
    None = 0,
    /// <summary>Reports linear acceleration.</summary>
    Acceleration = 1 << 0,
    /// <summary>Reports IR blobs usable for absolute pointing.</summary>
    InfraredPointing = 1 << 1,
    /// <summary>Reports angular rate from a gyro.</summary>
    Gyroscope = 1 << 2,
    /// <summary>Has a vibration motor.</summary>
    Rumble = 1 << 3,
    /// <summary>Has addressable player LEDs.</summary>
    Leds = 1 << 4,
    /// <summary>Reports battery level.</summary>
    Battery = 1 << 5,
}

/// <summary>Carries a published <see cref="MotionState"/> snapshot.</summary>
/// <param name="state">The snapshot.</param>
public sealed class MotionStateEventArgs(MotionState state) : EventArgs
{
    /// <summary>The published snapshot.</summary>
    public MotionState State { get; } = state;
}

/// <summary>Carries a button edge.</summary>
/// <param name="pressed">Buttons that went down this frame.</param>
/// <param name="released">Buttons that came up this frame.</param>
/// <param name="held">Full button state after the edge.</param>
public sealed class ButtonEventArgs(ButtonState pressed, ButtonState released, ButtonState held) : EventArgs
{
    /// <summary>Buttons that transitioned to down.</summary>
    public ButtonState Pressed { get; } = pressed;

    /// <summary>Buttons that transitioned to up.</summary>
    public ButtonState Released { get; } = released;

    /// <summary>Buttons held after applying the edge.</summary>
    public ButtonState Held { get; } = held;
}

/// <summary>
/// The seam between input hardware and everything downstream. The canvas depends on this
/// interface and nothing else: it never names a Wii Remote type, so a Kinect skeletal source,
/// a gamepad shim, or a recorded-trace playback source can slot in behind it unchanged.
/// </summary>
/// <remarks>
/// <para>Threading: implementations run their own reader thread and publish snapshots from it.
/// <see cref="Current"/> is a lock-free read of the last published snapshot and is what the
/// render loop should sample. Events fire on the reader thread; handlers must not block.</para>
/// <para>Optional features are advertised through <see cref="Capabilities"/>. A source with no
/// rumble or LEDs is still a valid source: the corresponding calls are defined as no-ops rather
/// than throwing, so callers never have to branch on hardware.</para>
/// </remarks>
public interface IMotionSource : IDisposable
{
    /// <summary>Human-readable identity of the underlying device.</summary>
    string Name { get; }

    /// <summary>What this source actually supports. Unset flags mean the corresponding
    /// <see cref="MotionState"/> fields stay at their neutral values.</summary>
    MotionCapabilities Capabilities { get; }

    /// <summary>True between a successful <see cref="ConnectAsync"/> and <see cref="Disconnect"/>.</summary>
    bool IsConnected { get; }

    /// <summary>Latest published snapshot. Cheap; safe to call every frame from any thread.</summary>
    MotionState Current { get; }

    /// <summary>Raised once per published snapshot, on the reader thread.</summary>
    event EventHandler<MotionStateEventArgs>? StateUpdated;

    /// <summary>Raised on button edges only, on the reader thread.</summary>
    event EventHandler<ButtonEventArgs>? ButtonChanged;

    /// <summary>Raised when the link drops unexpectedly.</summary>
    event EventHandler? Disconnected;

    /// <summary>Opens the device and starts the reader thread.</summary>
    /// <param name="cancellationToken">Cancels the connect attempt.</param>
    /// <exception cref="InvalidOperationException">No matching device is present.</exception>
    Task ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops the reader thread and closes the device. Idempotent.</summary>
    void Disconnect();

    /// <summary>Sets vibration. No-op when <see cref="MotionCapabilities.Rumble"/> is absent.</summary>
    /// <param name="on">True to run the motor.</param>
    void SetRumble(bool on);

    /// <summary>Sets the player LEDs. No-op when <see cref="MotionCapabilities.Leds"/> is absent.</summary>
    /// <param name="mask">Bit per LED, bit 0 is the leftmost.</param>
    void SetLeds(int mask);
}
