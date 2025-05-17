// src/MotionInput/Wiimote/IrCamera.cs
namespace MotionInput.Wiimote;

/// <summary>Sensitivity presets for the IR camera. Higher levels see dimmer or further sources
/// but pick up more reflections and sunlight.</summary>
public enum IrSensitivity
{
    /// <summary>Conservative. Least noise, shortest range.</summary>
    Level1,
    /// <summary>Wii default. The one to use unless there is a reason not to.</summary>
    Level3,
    /// <summary>Long range, more false blobs.</summary>
    Level5,
}

/// <summary>
/// IR camera bring-up and blob extraction. The camera does not stream until it is enabled by a
/// fixed sequence of writes; the order matters and skipping the settling delays gives an
/// apparently working camera that reports nothing.
/// </summary>
public static class IrCamera
{
    /// <summary>Camera horizontal resolution in reported units.</summary>
    public const int Width = 1024;

    /// <summary>Camera vertical resolution in reported units.</summary>
    public const int Height = 768;

    /// <summary>Value written to 0xB00030 to open, then to close, the register block.</summary>
    public const byte EnableRegisterValue = 0x08;

    /// <summary>Milliseconds to settle between init writes.</summary>
    public const int SettleDelayMs = 50;

    // Block 1 goes to 0xB00000 (9 bytes), block 2 to 0xB0001A (2 bytes). These are the values
    // the console writes; the last two bytes of block 1 and both of block 2 are the actual
    // sensitivity knobs, the rest is fixed setup.
    private static ReadOnlySpan<byte> Sens1Block1 =>
        [0x02, 0x00, 0x00, 0x71, 0x01, 0x00, 0x64, 0x00, 0xFE];

    private static ReadOnlySpan<byte> Sens1Block2 => [0xFD, 0x05];

    private static ReadOnlySpan<byte> Sens3Block1 =>
        [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x90, 0x00, 0x41];

    private static ReadOnlySpan<byte> Sens3Block2 => [0x40, 0x00];

    private static ReadOnlySpan<byte> Sens5Block1 =>
        [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x90, 0x00, 0x41];

    private static ReadOnlySpan<byte> Sens5Block2 => [0x40, 0x00];

    /// <summary>Nine-byte sensitivity block written to 0xB00000.</summary>
    /// <param name="level">Preset to use.</param>
    /// <returns>The block bytes.</returns>
    public static ReadOnlySpan<byte> SensitivityBlock1(IrSensitivity level) => level switch
    {
        IrSensitivity.Level1 => Sens1Block1,
        IrSensitivity.Level5 => Sens5Block1,
        _ => Sens3Block1,
    };

    /// <summary>Two-byte sensitivity block written to 0xB0001A.</summary>
    /// <param name="level">Preset to use.</param>
    /// <returns>The block bytes.</returns>
    public static ReadOnlySpan<byte> SensitivityBlock2(IrSensitivity level) => level switch
    {
        IrSensitivity.Level1 => Sens1Block2,
        IrSensitivity.Level5 => Sens5Block2,
        _ => Sens3Block2,
    };

    /// <summary>One step of the documented IR enable sequence.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Address">Register address for a register write.</param>
    /// <param name="Value">Single byte value, for single-byte writes.</param>
    public readonly record struct InitStep(IrInitStepKind Kind, int Address, byte Value);

    /// <summary>Step types in the IR enable sequence.</summary>
    public enum IrInitStepKind
    {
        /// <summary>Output report 0x13, camera power.</summary>
        OutputIrEnable,
        /// <summary>Output report 0x1A, camera clock.</summary>
        OutputIrEnable2,
        /// <summary>Write a single byte to a register.</summary>
        WriteRegisterByte,
        /// <summary>Write sensitivity block 1 to 0xB00000.</summary>
        WriteSensitivityBlock1,
        /// <summary>Write sensitivity block 2 to 0xB0001A.</summary>
        WriteSensitivityBlock2,
        /// <summary>Write the output data format to 0xB00033.</summary>
        WriteMode,
    }

    /// <summary>
    /// The enable sequence in order. Caller performs each step and waits
    /// <see cref="SettleDelayMs"/> between them.
    /// </summary>
    /// <param name="mode">IR output format, from <see cref="IrMode"/>.</param>
    /// <returns>Steps to execute in order.</returns>
    public static InitStep[] BuildInitSequence(byte mode) =>
    [
        // 1. Power the camera, 2. clock it. Both are required and both are their own report.
        new(IrInitStepKind.OutputIrEnable, 0, 0x04),
        new(IrInitStepKind.OutputIrEnable2, 0, 0x04),
        // 3. Open the register block.
        new(IrInitStepKind.WriteRegisterByte, MemoryMap.IrEnableRegister, EnableRegisterValue),
        // 4-5. Sensitivity.
        new(IrInitStepKind.WriteSensitivityBlock1, MemoryMap.IrSensitivityBlock1, 0),
        new(IrInitStepKind.WriteSensitivityBlock2, MemoryMap.IrSensitivityBlock2, 0),
        // 6. Output format.
        new(IrInitStepKind.WriteMode, MemoryMap.IrModeRegister, mode),
        // 7. Re-write the enable register to latch the configuration. Omitting this is the
        // usual reason a camera powers up but never reports a blob.
        new(IrInitStepKind.WriteRegisterByte, MemoryMap.IrEnableRegister, EnableRegisterValue),
    ];

    /// <summary>
    /// Extracts blobs from a basic-mode IR field (10 bytes, 4 points, no size). Points are
    /// packed in pairs: two 8-bit high bytes then one byte holding both points' high 2 bits.
    /// </summary>
    /// <param name="ir">The 10 IR bytes.</param>
    /// <param name="points">Destination, at least 4 entries.</param>
    /// <returns>Number of visible blobs.</returns>
    public static int ParseBasic(ReadOnlySpan<byte> ir, Span<IrPoint> points)
    {
        if (ir.Length < ReportLayout.Ir10Length || points.Length < MotionLimits.MaxIrPoints)
        {
            return 0;
        }

        int visible = 0;
        for (int pair = 0; pair < 2; pair++)
        {
            int b = pair * 5;
            byte packed = ir[b + 2];

            int x0 = ir[b + 0] | ((packed & 0x30) << 4);
            int y0 = ir[b + 1] | ((packed & 0xC0) << 2);
            int x1 = ir[b + 3] | ((packed & 0x03) << 8);
            int y1 = ir[b + 4] | ((packed & 0x0C) << 6);

            points[pair * 2 + 0] = MakePoint(x0, y0, 0);
            points[pair * 2 + 1] = MakePoint(x1, y1, 0);

            if (points[pair * 2 + 0].Visible) visible++;
            if (points[pair * 2 + 1].Visible) visible++;
        }

        return visible;
    }

    /// <summary>
    /// Extracts blobs from an extended-mode IR field (12 bytes, 4 points of 3 bytes each,
    /// with blob size in the low nibble of the third byte).
    /// </summary>
    /// <param name="ir">The 12 IR bytes.</param>
    /// <param name="points">Destination, at least 4 entries.</param>
    /// <returns>Number of visible blobs.</returns>
    public static int ParseExtended(ReadOnlySpan<byte> ir, Span<IrPoint> points)
    {
        if (ir.Length < ReportLayout.Ir12Length || points.Length < MotionLimits.MaxIrPoints)
        {
            return 0;
        }

        int visible = 0;
        for (int i = 0; i < MotionLimits.MaxIrPoints; i++)
        {
            int b = i * 3;
            byte packed = ir[b + 2];

            int x = ir[b + 0] | ((packed & 0x30) << 4);
            int y = ir[b + 1] | ((packed & 0xC0) << 2);
            int size = packed & 0x0F;

            points[i] = MakePoint(x, y, size);
            if (points[i].Visible) visible++;
        }

        return visible;
    }

    // An empty slot reads as all ones (x == 1023 with y == 1023), not as zero.
    private static IrPoint MakePoint(int x, int y, int size) =>
        x >= Width - 1 && y >= Height - 1 ? IrPoint.None : new IrPoint(x, y, size, true);
}
