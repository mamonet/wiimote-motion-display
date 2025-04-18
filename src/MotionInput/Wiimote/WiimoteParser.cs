// src/MotionInput/Wiimote/WiimoteParser.cs
namespace MotionInput.Wiimote;

/// <summary>Raw, uncalibrated accelerometer counts straight off the wire, 0..1023.</summary>
/// <param name="X">Raw X count.</param>
/// <param name="Y">Raw Y count.</param>
/// <param name="Z">Raw Z count.</param>
public readonly record struct RawAccel(int X, int Y, int Z)
{
    /// <summary>All axes zero.</summary>
    public static RawAccel Zero => default;
}

/// <summary>Everything one data report yielded.</summary>
public readonly ref struct ParsedReport
{
    /// <summary>The report ID this was parsed from.</summary>
    public byte ReportId { get; init; }

    /// <summary>Buttons held.</summary>
    public ButtonState Buttons { get; init; }

    /// <summary>Raw accelerometer counts, valid only when <see cref="HasAccel"/>.</summary>
    public RawAccel Accel { get; init; }

    /// <summary>True when the report mode carries accelerometer data.</summary>
    public bool HasAccel { get; init; }

    /// <summary>True when the report mode carries IR data.</summary>
    public bool HasIr { get; init; }

    /// <summary>Number of IR slots written into the caller's buffer.</summary>
    public int IrCount { get; init; }
}

/// <summary>
/// Turns a raw HID input report into buttons, accelerometer counts, and IR blobs.
/// Pure over the input span, writes IR into a caller-owned span, allocates nothing.
/// Calibration and filtering happen downstream; this layer only decodes the wire format.
/// </summary>
public static class WiimoteParser
{
    /// <summary>Parses one input report.</summary>
    /// <param name="report">Report bytes including the leading report ID.</param>
    /// <param name="irPoints">Destination for IR blobs, at least
    /// <see cref="MotionLimits.MaxIrPoints"/> long. Cleared before use.</param>
    /// <returns>The decoded fields. Unset fields carry their neutral value.</returns>
    /// <exception cref="ArgumentException">The buffers are too short for the report mode.</exception>
    public static ParsedReport Parse(ReadOnlySpan<byte> report, Span<IrPoint> irPoints)
    {
        if (report.Length < 3) throw new ArgumentException("Report too short.", nameof(report));
        if (irPoints.Length < MotionLimits.MaxIrPoints)
            throw new ArgumentException("IR buffer too small.", nameof(irPoints));

        irPoints.Clear();

        byte id = report[ReportLayout.ReportIdOffset];
        ushort rawButtons = (ushort)(report[ReportLayout.ButtonsOffset] |
                                     (report[ReportLayout.ButtonsOffset + 1] << 8));
        ButtonState buttons = DecodeButtons(rawButtons);

        bool hasAccel = id is InputReport.ButtonsAccel or InputReport.ButtonsAccelIr12
            or InputReport.ButtonsAccelExt16 or InputReport.ButtonsAccelIr10Ext6;

        RawAccel accel = RawAccel.Zero;
        if (hasAccel && report.Length >= ReportLayout.AccelOffset + ReportLayout.AccelLength)
        {
            accel = DecodeAccel(report, rawButtons);
        }

        int irCount = 0;
        bool hasIr = false;
        switch (id)
        {
            case InputReport.ButtonsAccelIr12:
                hasIr = true;
                irCount = IrCamera.ParseExtended(
                    Slice(report, ReportLayout.Ir12Offset, ReportLayout.Ir12Length), irPoints);
                break;
            case InputReport.ButtonsAccelIr10Ext6:
                hasIr = true;
                irCount = IrCamera.ParseBasic(
                    Slice(report, ReportLayout.Ir10AfterAccelOffset, ReportLayout.Ir10Length), irPoints);
                break;
            case InputReport.ButtonsIr10Ext9:
                hasIr = true;
                irCount = IrCamera.ParseBasic(
                    Slice(report, ReportLayout.Ir10NoAccelOffset, ReportLayout.Ir10Length), irPoints);
                break;
        }

        return new ParsedReport
        {
            ReportId = id,
            Buttons = buttons,
            Accel = accel,
            HasAccel = hasAccel,
            HasIr = hasIr,
            IrCount = irCount,
        };
    }

    /// <summary>Decodes the two core button bytes, masking off the accelerometer low bits.</summary>
    /// <param name="rawButtons">Little-endian button field.</param>
    /// <returns>Button flags.</returns>
    public static ButtonState DecodeButtons(ushort rawButtons) =>
        (ButtonState)(rawButtons & ButtonBits.ButtonMask);

    // FIX: the accelerometer is 10-bit, but only its top 8 bits live in bytes 3-5. The low bits
    // are stuffed into the unused bits of the two button bytes, and v1 read the accel bytes
    // alone. That quantised every axis to 8 bits, so a slow tilt moved in visible steps and the
    // orientation filter had a noise floor it could not smooth away. Recombine them here:
    //   X bits 1-0  <- button byte 1, bits 6-5   (full 2 bits)
    //   Y bit  1    <- button byte 2, bit 5      (bit 0 is not transmitted)
    //   Z bit  1    <- button byte 2, bit 6      (bit 0 is not transmitted)
    // Y and Z therefore resolve to 9 bits, X to 10. Shifting the high byte up by 2 keeps all
    // three axes on one 0..1023 scale so calibration constants apply uniformly.
    private static RawAccel DecodeAccel(ReadOnlySpan<byte> report, ushort rawButtons)
    {
        int xLow = (rawButtons >> 5) & 0x03;
        int yLow = (rawButtons >> 12) & 0x02;
        int zLow = (rawButtons >> 13) & 0x02;

        return new RawAccel(
            (report[ReportLayout.AccelOffset + 0] << 2) | xLow,
            (report[ReportLayout.AccelOffset + 1] << 2) | yLow,
            (report[ReportLayout.AccelOffset + 2] << 2) | zLow);
    }

    /// <summary>Battery level 0..1 from a 0x20 status report.</summary>
    /// <param name="report">Status report bytes.</param>
    /// <returns>Level 0..1, or NaN if the report is malformed.</returns>
    public static float ParseBatteryLevel(ReadOnlySpan<byte> report)
    {
        if (report.Length <= StatusFlags.BatteryOffset ||
            report[ReportLayout.ReportIdOffset] != InputReport.Status)
        {
            return float.NaN;
        }

        return Math.Clamp(report[StatusFlags.BatteryOffset] / (float)StatusFlags.BatteryFull, 0f, 1f);
    }

    /// <summary>Flags byte from a 0x20 status report, or zero if not a status report.</summary>
    /// <param name="report">Status report bytes.</param>
    /// <returns>The raw flags byte.</returns>
    public static byte ParseStatusFlags(ReadOnlySpan<byte> report) =>
        report.Length > StatusFlags.FlagsOffset &&
        report[ReportLayout.ReportIdOffset] == InputReport.Status
            ? report[StatusFlags.FlagsOffset]
            : (byte)0;

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> report, int offset, int length) =>
        report.Length >= offset + length ? report.Slice(offset, length) : default;
}
