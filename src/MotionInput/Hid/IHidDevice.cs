// src/MotionInput/Hid/IHidDevice.cs
namespace MotionInput.Hid;

/// <summary>Raised when a read or write exceeds its timeout.</summary>
/// <param name="message">Description of the operation that timed out.</param>
public sealed class HidTimeoutException(string message) : IOException(message);

/// <summary>
/// Minimal HID transport. Exists so the report parser and device logic can be exercised over a
/// recorded byte stream with no hardware attached; <c>HidSharpDevice</c> is the real one.
/// </summary>
public interface IHidDevice : IDisposable
{
    /// <summary>True once <see cref="Open"/> has succeeded and no close has happened.</summary>
    bool IsOpen { get; }

    /// <summary>Length in bytes of the largest input report, for buffer sizing.</summary>
    int InputReportLength { get; }

    /// <summary>Opens the device.</summary>
    /// <exception cref="InvalidOperationException">No matching device, or already open.</exception>
    void Open();

    /// <summary>Closes the device. Idempotent.</summary>
    void Close();

    /// <summary>Reads one input report into <paramref name="buffer"/>.</summary>
    /// <param name="buffer">Destination, at least <see cref="InputReportLength"/> bytes.</param>
    /// <param name="timeoutMs">Milliseconds to wait; <see cref="Timeout.Infinite"/> to block.</param>
    /// <returns>Bytes written to <paramref name="buffer"/>.</returns>
    /// <exception cref="HidTimeoutException">Nothing arrived in time. Surfaced, not swallowed:
    /// a silent remote is information the caller needs.</exception>
    /// <exception cref="ObjectDisposedException">The device is closed.</exception>
    int Read(Span<byte> buffer, int timeoutMs);

    /// <summary>Writes one output report.</summary>
    /// <param name="report">Report bytes including the leading report ID.</param>
    /// <param name="timeoutMs">Milliseconds to wait for the write to be accepted.</param>
    /// <exception cref="HidTimeoutException">The write did not complete in time.</exception>
    /// <exception cref="ObjectDisposedException">The device is closed.</exception>
    void Write(ReadOnlySpan<byte> report, int timeoutMs);
}
