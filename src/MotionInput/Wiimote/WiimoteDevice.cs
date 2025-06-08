// src/MotionInput/Wiimote/WiimoteDevice.cs
using System.Diagnostics;
using MotionInput.Fusion;
using MotionInput.Hid;

namespace MotionInput.Wiimote;

/// <summary>
/// <see cref="IMotionSource"/> over a Wii Remote reached through <see cref="IHidDevice"/>.
/// Sets the data report mode, brings the IR camera up, then runs a dedicated reader thread that
/// parses each report and publishes a snapshot. The render loop only ever reads
/// <see cref="Current"/>, so a stalled Bluetooth link cannot stall drawing.
/// </summary>
public sealed class WiimoteDevice : IMotionSource
{
    private const int ReadTimeoutMs = 1000;
    private const int WriteTimeoutMs = 500;

    private readonly IHidDevice _hid;
    private readonly IrSensitivity _sensitivity;
    private readonly OrientationFilter _orientation = new();
    private readonly PointerTracker _pointer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _writeGate = new();

    private AccelCalibration _calibration = AccelCalibration.Nominal;
    private Thread? _reader;
    private CancellationTokenSource? _cts;
    private MotionState _current;
    private ButtonState _previousButtons;
    private bool _disposed;

    /// <summary>Creates a device over the given transport.</summary>
    /// <param name="hid">Transport, already constructed but not necessarily open.</param>
    /// <param name="sensitivity">IR sensitivity preset.</param>
    public WiimoteDevice(IHidDevice hid, IrSensitivity sensitivity = IrSensitivity.Level3)
    {
        _hid = hid;
        _sensitivity = sensitivity;
    }

    /// <inheritdoc/>
    public string Name => "Wii Remote";

    /// <inheritdoc/>
    public MotionCapabilities Capabilities =>
        MotionCapabilities.Acceleration | MotionCapabilities.InfraredPointing;

    /// <inheritdoc/>
    public bool IsConnected { get; private set; }

    /// <inheritdoc/>
    public MotionState Current => Volatile.Read(ref _current);

    /// <inheritdoc/>
    public event EventHandler<MotionStateEventArgs>? StateUpdated;

    /// <inheritdoc/>
    public event EventHandler<ButtonEventArgs>? ButtonChanged;

    /// <inheritdoc/>
    public event EventHandler? Disconnected;

    /// <inheritdoc/>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsConnected) return;

        if (!_hid.IsOpen) _hid.Open();

        await EnableIrAsync(cancellationToken).ConfigureAwait(false);
        SetReportMode(InputReport.ButtonsAccelIr12, continuous: true);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IsConnected = true;

        _reader = new Thread(() => ReadLoop(_cts.Token))
        {
            Name = "WiimoteReader",
            IsBackground = true,
            // Above normal so a busy render thread cannot starve the input timeline.
            Priority = ThreadPriority.AboveNormal,
        };
        _reader.Start();
    }

    /// <inheritdoc/>
    public void Disconnect()
    {
        if (!IsConnected) return;
        IsConnected = false;

        _cts?.Cancel();
        _reader?.Join(TimeSpan.FromSeconds(2));
        _reader = null;
        _cts?.Dispose();
        _cts = null;

        _hid.Close();
    }

    /// <summary>Not supported in this revision.</summary>
    /// <param name="on">Ignored.</param>
    public void SetRumble(bool on)
    {
        // Rumble not wired up yet.
    }

    /// <summary>Not supported in this revision.</summary>
    /// <param name="mask">Ignored.</param>
    public void SetLeds(int mask)
    {
        // LEDs not wired up yet.
    }

    /// <summary>Sets the data reporting mode.</summary>
    /// <param name="mode">One of the 0x30-0x37 report IDs.</param>
    /// <param name="continuous">True to stream, false to report only on change.</param>
    public void SetReportMode(byte mode, bool continuous)
    {
        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = OutputReport.ReportMode;
        report[1] = continuous ? ReportModeFlags.Continuous : (byte)0;
        report[2] = mode;
        Write(report);
    }

    private async Task EnableIrAsync(CancellationToken token)
    {
        foreach (IrCamera.InitStep step in IrCamera.BuildInitSequence(IrMode.Extended))
        {
            switch (step.Kind)
            {
                case IrCamera.IrInitStepKind.OutputIrEnable:
                    WriteSimple(OutputReport.IrEnable, step.Value);
                    break;
                case IrCamera.IrInitStepKind.OutputIrEnable2:
                    WriteSimple(OutputReport.IrEnable2, step.Value);
                    break;
                case IrCamera.IrInitStepKind.WriteRegisterByte:
                case IrCamera.IrInitStepKind.WriteMode:
                    Span<byte> one = stackalloc byte[1];
                    one[0] = step.Value;
                    WriteMemory(step.Address, one);
                    break;
                case IrCamera.IrInitStepKind.WriteSensitivityBlock1:
                    WriteMemory(step.Address, IrCamera.SensitivityBlock1(_sensitivity));
                    break;
                case IrCamera.IrInitStepKind.WriteSensitivityBlock2:
                    WriteMemory(step.Address, IrCamera.SensitivityBlock2(_sensitivity));
                    break;
            }

            // The camera needs time between writes; back-to-back writes are dropped.
            await Task.Delay(IrCamera.SettleDelayMs, token).ConfigureAwait(false);
        }
    }

    /// <summary>Writes up to 16 bytes to a register or EEPROM address.</summary>
    /// <param name="address">Target address; the top byte selects the space.</param>
    /// <param name="data">Payload, 1 to 16 bytes.</param>
    public void WriteMemory(int address, ReadOnlySpan<byte> data)
    {
        if (data.Length is < 1 or > 16) throw new ArgumentException("1-16 bytes.", nameof(data));

        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = OutputReport.WriteMemory;
        report[1] = (byte)((address >> 24) & 0xFF);
        report[2] = (byte)((address >> 16) & 0xFF);
        report[3] = (byte)((address >> 8) & 0xFF);
        report[4] = (byte)(address & 0xFF);
        report[5] = (byte)data.Length;
        data.CopyTo(report[6..]);
        Write(report);
    }

    private void WriteSimple(byte reportId, byte value)
    {
        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = reportId;
        report[1] = value;
        Write(report);
    }

    private void Write(ReadOnlySpan<byte> report)
    {
        lock (_writeGate)
        {
            _hid.Write(report, WriteTimeoutMs);
        }
    }

    private void ReadLoop(CancellationToken token)
    {
        // Both buffers live for the whole loop; nothing is allocated per report.
        Span<byte> buffer = stackalloc byte[ReportLayout.MaxReportLength];
        Span<IrPoint> irPoints = stackalloc IrPoint[MotionLimits.MaxIrPoints];

        while (!token.IsCancellationRequested)
        {
            int read;
            try
            {
                read = _hid.Read(buffer, ReadTimeoutMs);
            }
            catch (HidTimeoutException)
            {
                // A quiet remote in on-change mode is normal; keep waiting.
                continue;
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                IsConnected = false;
                Disconnected?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (read < 3) continue;

            ProcessReport(buffer[..read], irPoints);
        }
    }

    private void ProcessReport(ReadOnlySpan<byte> report, Span<IrPoint> irPoints)
    {
        double now = _clock.Elapsed.TotalSeconds;
        ParsedReport parsed = WiimoteParser.Parse(report, irPoints);

        Vec3 accelG = parsed.HasAccel ? _calibration.ToG(parsed.Accel) : Vec3.Zero;
        Orientation attitude = parsed.HasAccel
            ? _orientation.Update(accelG, now)
            : _orientation.Current;

        PointerSolution pointer = parsed.HasIr
            ? _pointer.Update(irPoints, now)
            : _pointer.Current;

        var state = new MotionState(irPoints)
        {
            Buttons = parsed.Buttons,
            Acceleration = accelG,
            Orientation = attitude,
            PointerX = pointer.X,
            PointerY = pointer.Y,
            PointerValid = pointer.Valid,
            Timestamp = now,
        };

        Volatile.Write(ref _current, state);
        StateUpdated?.Invoke(this, new MotionStateEventArgs(state));

        if (parsed.Buttons != _previousButtons)
        {
            ButtonState pressed = parsed.Buttons & ~_previousButtons;
            ButtonState released = _previousButtons & ~parsed.Buttons;
            _previousButtons = parsed.Buttons;
            ButtonChanged?.Invoke(this, new ButtonEventArgs(pressed, released, parsed.Buttons));
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
        _hid.Dispose();
    }
}
