// src/MotionInput/Hid/HidSharpDevice.cs
using HidSharp;

namespace MotionInput.Hid;

/// <summary>
/// Real HID transport over HidSharp. Matches by vendor/product id, which is how a Wii Remote is
/// found once Windows has paired it as an HID device.
/// </summary>
public sealed class HidSharpDevice : IHidDevice
{
    /// <summary>Nintendo vendor id.</summary>
    public const int NintendoVendorId = 0x057E;

    /// <summary>Original Wii Remote (RVL-CNT-01) product id.</summary>
    public const int WiimoteProductId = 0x0306;

    /// <summary>Wii Remote Plus (RVL-CNT-01-TR) product id. Different id, same report protocol.</summary>
    public const int WiimotePlusProductId = 0x0330;

    private readonly int _vendorId;
    private readonly int _productId;
    private readonly int? _productIdAlt;
    private readonly object _gate = new();

    private HidDevice? _device;
    private HidStream? _stream;
    private bool _disposed;

    /// <summary>Creates a transport that opens the first device matching the given ids.</summary>
    /// <param name="vendorId">USB vendor id.</param>
    /// <param name="productId">USB product id.</param>
    /// <param name="productIdAlt">Second acceptable product id, or null.</param>
    public HidSharpDevice(int vendorId, int productId, int? productIdAlt = null)
    {
        _vendorId = vendorId;
        _productId = productId;
        _productIdAlt = productIdAlt;
    }

    /// <summary>Transport preconfigured for both Wii Remote revisions.</summary>
    public static HidSharpDevice ForWiimote() =>
        new(NintendoVendorId, WiimoteProductId, WiimotePlusProductId);

    /// <inheritdoc/>
    public bool IsOpen
    {
        get { lock (_gate) { return _stream is not null; } }
    }

    /// <inheritdoc/>
    public int InputReportLength { get; private set; } = 22;

    /// <summary>Product path of the opened device, for diagnostics.</summary>
    public string? DevicePath => _device?.DevicePath;

    /// <inheritdoc/>
    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            if (_stream is not null) throw new InvalidOperationException("Device already open.");

            HidDevice? match = DeviceList.Local
                .GetHidDevices(_vendorId)
                .FirstOrDefault(d => d.ProductID == _productId ||
                                     (_productIdAlt is int alt && d.ProductID == alt));

            if (match is null)
            {
                throw new InvalidOperationException(
                    $"No HID device with VID 0x{_vendorId:X4} and PID 0x{_productId:X4} present. " +
                    "Pair the remote in Windows Bluetooth settings first.");
            }

            // Exclusive access would block other readers and is not needed here.
            var config = new OpenConfiguration();
            config.SetOption(OpenOption.Exclusive, false);
            config.SetOption(OpenOption.Interruptible, true);

            if (!match.TryOpen(config, out HidStream? stream))
            {
                throw new InvalidOperationException(
                    $"Failed to open {match.DevicePath}. Another process may hold it.");
            }

            _device = match;
            _stream = stream;
            InputReportLength = Math.Max(match.GetMaxInputReportLength(), 22);
        }
    }

    /// <inheritdoc/>
    public void Close()
    {
        lock (_gate)
        {
            _stream?.Dispose();
            _stream = null;
            _device = null;
        }
    }

    /// <inheritdoc/>
    public int Read(Span<byte> buffer, int timeoutMs)
    {
        HidStream stream = RequireStream();
        stream.ReadTimeout = timeoutMs;
        try
        {
            // HidSharp's span overload avoids a per-report array.
            return stream.Read(buffer);
        }
        catch (TimeoutException ex)
        {
            // Surface it. A dropped Bluetooth link looks exactly like a slow one until the
            // caller decides how long a silence it will tolerate.
            throw new HidTimeoutException($"HID read timed out after {timeoutMs} ms.") { Source = ex.Source };
        }
        catch (IOException) when (!IsOpen)
        {
            throw new ObjectDisposedException(nameof(HidSharpDevice));
        }
    }

    /// <inheritdoc/>
    public void Write(ReadOnlySpan<byte> report, int timeoutMs)
    {
        HidStream stream = RequireStream();
        stream.WriteTimeout = timeoutMs;
        try
        {
            stream.Write(report);
        }
        catch (TimeoutException ex)
        {
            throw new HidTimeoutException($"HID write timed out after {timeoutMs} ms.") { Source = ex.Source };
        }
        catch (IOException) when (!IsOpen)
        {
            throw new ObjectDisposedException(nameof(HidSharpDevice));
        }
    }

    private HidStream RequireStream()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            return _stream ?? throw new ObjectDisposedException(nameof(HidSharpDevice), "Device is not open.");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
    }
}
