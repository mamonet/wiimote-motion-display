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
    private const int MemoryReadTimeoutMs = 2000;

    private readonly IHidDevice _hid;
    private readonly IrSensitivity _sensitivity;
    private readonly OrientationFilter _orientation = new();
    private readonly PointerTracker _pointer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _writeGate = new();

    // Memory reads come back as 0x21 reports on the reader thread, so the request has to hand
    // off to whoever asked.
    private readonly object _memoryGate = new();
    private TaskCompletionSource<byte[]>? _pendingMemoryRead;
    private int _pendingMemoryLength;

    private AccelCalibration _calibration = AccelCalibration.Nominal;
    private Thread? _reader;
    private CancellationTokenSource? _cts;
    private MotionState _current;
    private ButtonState _previousButtons;
    private float _battery = float.NaN;

    // Guarded by _writeGate. Every outbound report re-asserts this.
    private bool _rumble;
    private int _ledMask;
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
        MotionCapabilities.Acceleration | MotionCapabilities.InfraredPointing |
        MotionCapabilities.Rumble | MotionCapabilities.Leds | MotionCapabilities.Battery;

    /// <inheritdoc/>
    public bool IsConnected { get; private set; }

    /// <inheritdoc/>
    public MotionState Current => Volatile.Read(ref _current);

    /// <summary>Accelerometer calibration in use. Nominal until the EEPROM read succeeds.</summary>
    public AccelCalibration Calibration => _calibration;

    /// <summary>True while the motor is commanded on.</summary>
    public bool IsRumbling
    {
        get { lock (_writeGate) { return _rumble; } }
    }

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

        // Buttons-only mode first so the 0x21 read replies are not competing with a full
        // stream of IR reports.
        SetReportMode(InputReport.Buttons, continuous: false);
        await LoadCalibrationAsync(cancellationToken).ConfigureAwait(false);

        await EnableIrAsync(cancellationToken).ConfigureAwait(false);
        SetReportMode(InputReport.ButtonsAccelIr12, continuous: true);
        RequestStatus();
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

    /// <inheritdoc/>
    public void SetRumble(bool on)
    {
        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = OutputReport.Leds;

        lock (_writeGate)
        {
            _rumble = on;
            report[1] = LedByte(_ledMask);
            WriteLocked(report);
        }
    }

    /// <inheritdoc/>
    public void SetLeds(int mask)
    {
        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = OutputReport.Leds;

        lock (_writeGate)
        {
            _ledMask = mask & 0x0F;
            report[1] = LedByte(_ledMask);
            WriteLocked(report);
        }
    }

    /// <summary>Asks the remote for a 0x20 status report, which carries the battery level.</summary>
    public void RequestStatus()
    {
        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = OutputReport.StatusRequest;
        Write(report);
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

    /// <summary>Reads bytes from EEPROM or a register. Completes when the 0x21 replies arrive.</summary>
    /// <param name="address">Source address; the top byte selects the space.</param>
    /// <param name="length">Bytes to read, 1 to 16.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The bytes read.</returns>
    /// <exception cref="TimeoutException">The remote did not reply.</exception>
    public async Task<byte[]> ReadMemoryAsync(int address, int length, CancellationToken cancellationToken = default)
    {
        if (length is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(length));

        TaskCompletionSource<byte[]> tcs;
        lock (_memoryGate)
        {
            if (_pendingMemoryRead is not null)
                throw new InvalidOperationException("A memory read is already in flight.");
            tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingMemoryRead = tcs;
            _pendingMemoryLength = length;
        }

        SendMemoryReadRequest(address, length);

        using var timeout = new CancellationTokenSource(MemoryReadTimeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        await using (linked.Token.Register(() => tcs.TrySetCanceled()).ConfigureAwait(false))
        {
            try
            {
                return await tcs.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException($"Memory read at 0x{address:X6} timed out.");
            }
            finally
            {
                lock (_memoryGate) { _pendingMemoryRead = null; }
            }
        }
    }

    private void SendMemoryReadRequest(int address, int length)
    {
        Span<byte> report = stackalloc byte[ReportLayout.OutputReportLength];
        report.Clear();
        report[0] = OutputReport.ReadMemory;
        report[1] = (byte)((address >> 24) & 0xFF);
        report[2] = (byte)((address >> 16) & 0xFF);
        report[3] = (byte)((address >> 8) & 0xFF);
        report[4] = (byte)(address & 0xFF);
        report[5] = (byte)((length >> 8) & 0xFF);
        report[6] = (byte)(length & 0xFF);
        Write(report);
    }

    private async Task LoadCalibrationAsync(CancellationToken token)
    {
        try
        {
            byte[] block = await ReadMemoryAsync(
                MemoryMap.AccelCalibrationAddress,
                MemoryMap.AccelCalibrationLength,
                token).ConfigureAwait(false);
            _calibration = AccelCalibration.FromEeprom(block);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            // Nominal values give a usable if slightly biased tilt; better than refusing to run.
            _calibration = AccelCalibration.Nominal;
        }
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

    private static byte LedByte(int mask) => (byte)((mask & 0x0F) << LedBits.Shift);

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
            WriteLocked(report);
        }
    }

    // FIX: bit 0 of the first payload byte of EVERY output report is the rumble motor, not just
    // of the LED report. v2 built each report with that bit clear, so any SetLeds, SetReportMode,
    // IR init write, status request, or memory read silently stopped a running motor; and the
    // reverse, a SetRumble(true) followed by an unrelated write, gave a rumble that died after a
    // few milliseconds for no visible reason. Because the reader and the caller both write, the
    // bit also has to be re-asserted under the same lock that owns _rumble. This is the classic
    // Wii Remote bug: it only shows up when two subsystems write concurrently, so it looks like
    // flaky hardware. Every outbound report now goes through here and gets the current state
    // stamped in.
    private void WriteLocked(ReadOnlySpan<byte> report)
    {
        Span<byte> stamped = stackalloc byte[ReportLayout.OutputReportLength];
        report[..Math.Min(report.Length, stamped.Length)].CopyTo(stamped);

        if (_rumble) stamped[1] |= ReportModeFlags.Rumble;
        else stamped[1] &= unchecked((byte)~ReportModeFlags.Rumble);

        _hid.Write(stamped, WriteTimeoutMs);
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

            ReadOnlySpan<byte> report = buffer[..read];
            switch (report[ReportLayout.ReportIdOffset])
            {
                case InputReport.Status:
                    _battery = WiimoteParser.ParseBatteryLevel(report);
                    // A status report resets the reporting mode on the remote, so put it back.
                    SetReportMode(InputReport.ButtonsAccelIr12, continuous: true);
                    break;
                case InputReport.ReadData:
                    CompleteMemoryRead(report);
                    break;
                case InputReport.Acknowledge:
                    break;
                default:
                    ProcessReport(report, irPoints);
                    break;
            }
        }
    }

    // 0x21 layout: id, buttons(2), size/error nibble, address(2), then up to 16 data bytes.
    private void CompleteMemoryRead(ReadOnlySpan<byte> report)
    {
        TaskCompletionSource<byte[]>? pending;
        int expected;
        lock (_memoryGate)
        {
            pending = _pendingMemoryRead;
            expected = _pendingMemoryLength;
        }

        if (pending is null || report.Length < 7) return;

        int error = report[3] & 0x0F;
        if (error != 0)
        {
            pending.TrySetException(new IOException($"Memory read failed, error 0x{error:X}."));
            return;
        }

        int size = ((report[3] >> 4) & 0x0F) + 1;
        int available = Math.Min(Math.Min(size, expected), report.Length - 6);
        if (available <= 0) return;

        pending.TrySetResult(report.Slice(6, available).ToArray());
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
            Battery = _battery,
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

        // Leave the motor off regardless of what the app last asked for.
        try { if (IsConnected) SetRumble(false); } catch (IOException) { /* link already gone */ }

        Disconnect();
        _hid.Dispose();
    }
}
