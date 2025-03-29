// src/MotionInput/Wiimote/WiimoteReports.cs
namespace MotionInput.Wiimote;

/// <summary>Output report IDs sent to the remote.</summary>
public static class OutputReport
{
    /// <summary>Set player LEDs and rumble. 1 payload byte.</summary>
    public const byte Leds = 0x11;

    /// <summary>Set data reporting mode. 2 payload bytes: flags, mode.</summary>
    public const byte ReportMode = 0x12;

    /// <summary>IR camera enable, stage 1 (power to the camera block).</summary>
    public const byte IrEnable = 0x13;

    /// <summary>Speaker enable.</summary>
    public const byte SpeakerEnable = 0x14;

    /// <summary>Request a status report (0x20).</summary>
    public const byte StatusRequest = 0x15;

    /// <summary>Write to memory or a register. 21 payload bytes.</summary>
    public const byte WriteMemory = 0x16;

    /// <summary>Read from memory or a register. 6 payload bytes.</summary>
    public const byte ReadMemory = 0x17;

    /// <summary>Speaker data.</summary>
    public const byte SpeakerData = 0x18;

    /// <summary>Speaker mute.</summary>
    public const byte SpeakerMute = 0x19;

    /// <summary>IR camera enable, stage 2 (the second of the two required enables).</summary>
    public const byte IrEnable2 = 0x1A;
}

/// <summary>Input report IDs received from the remote.</summary>
public static class InputReport
{
    /// <summary>Status: buttons, flags, battery. Sent on request and on extension changes.</summary>
    public const byte Status = 0x20;

    /// <summary>Result of a memory read.</summary>
    public const byte ReadData = 0x21;

    /// <summary>Acknowledgement of an output report.</summary>
    public const byte Acknowledge = 0x22;

    /// <summary>Buttons only.</summary>
    public const byte Buttons = 0x30;

    /// <summary>Buttons and accelerometer.</summary>
    public const byte ButtonsAccel = 0x31;

    /// <summary>Buttons and 8 extension bytes.</summary>
    public const byte ButtonsExt8 = 0x32;

    /// <summary>Buttons, accelerometer, 12 IR bytes (extended IR, 4 points with size).</summary>
    public const byte ButtonsAccelIr12 = 0x33;

    /// <summary>Buttons and 19 extension bytes.</summary>
    public const byte ButtonsExt19 = 0x34;

    /// <summary>Buttons, accelerometer, 16 extension bytes.</summary>
    public const byte ButtonsAccelExt16 = 0x35;

    /// <summary>Buttons, 10 IR bytes (basic IR), 9 extension bytes.</summary>
    public const byte ButtonsIr10Ext9 = 0x36;

    /// <summary>Buttons, accelerometer, 10 IR bytes (basic IR), 6 extension bytes.</summary>
    public const byte ButtonsAccelIr10Ext6 = 0x37;

    /// <summary>Interleaved mode A.</summary>
    public const byte Interleaved0 = 0x3E;

    /// <summary>Interleaved mode B.</summary>
    public const byte Interleaved1 = 0x3F;
}

/// <summary>
/// Byte offsets within an input report buffer, counting the report ID at index 0.
/// Every data report 0x30-0x37 starts with the same two button bytes.
/// </summary>
public static class ReportLayout
{
    /// <summary>Index of the report ID byte.</summary>
    public const int ReportIdOffset = 0;

    /// <summary>Index of the first of the two core button bytes.</summary>
    public const int ButtonsOffset = 1;

    /// <summary>Length of the core button field.</summary>
    public const int ButtonsLength = 2;

    /// <summary>Index of the first accelerometer byte in reports that carry accel.</summary>
    public const int AccelOffset = 3;

    /// <summary>Length of the accelerometer high-byte field (X, Y, Z).</summary>
    public const int AccelLength = 3;

    /// <summary>IR data offset in 0x33 (extended, 12 bytes).</summary>
    public const int Ir12Offset = 6;

    /// <summary>IR field length in 0x33.</summary>
    public const int Ir12Length = 12;

    /// <summary>IR data offset in 0x37 (basic, 10 bytes, after accel).</summary>
    public const int Ir10AfterAccelOffset = 6;

    /// <summary>IR data offset in 0x36 (basic, 10 bytes, no accel).</summary>
    public const int Ir10NoAccelOffset = 3;

    /// <summary>IR field length in basic mode.</summary>
    public const int Ir10Length = 10;

    /// <summary>Largest input report the remote emits.</summary>
    public const int MaxReportLength = 22;

    /// <summary>Byte count of an output report buffer.</summary>
    public const int OutputReportLength = 22;
}

/// <summary>
/// Core button bit positions inside the two button bytes, as they appear on the wire.
/// Byte 1 is the low byte, byte 2 the high byte, so the field reads as a little-endian ushort.
/// </summary>
public static class ButtonBits
{
    /// <summary>D-pad left, low byte.</summary>
    public const ushort Left = 0x0001;

    /// <summary>D-pad right, low byte.</summary>
    public const ushort Right = 0x0002;

    /// <summary>D-pad down, low byte.</summary>
    public const ushort Down = 0x0004;

    /// <summary>D-pad up, low byte.</summary>
    public const ushort Up = 0x0008;

    /// <summary>Plus, low byte.</summary>
    public const ushort Plus = 0x0010;

    /// <summary>Two, high byte.</summary>
    public const ushort Two = 0x0100;

    /// <summary>One, high byte.</summary>
    public const ushort One = 0x0200;

    /// <summary>B, high byte.</summary>
    public const ushort B = 0x0400;

    /// <summary>A, high byte.</summary>
    public const ushort A = 0x0800;

    /// <summary>Minus, high byte.</summary>
    public const ushort Minus = 0x1000;

    /// <summary>Home, high byte.</summary>
    public const ushort Home = 0x8000;

    /// <summary>
    /// Bits inside the button field that are not buttons. In accel-bearing modes these carry
    /// the two low bits of each accelerometer axis.
    /// </summary>
    /// <remarks>Low byte bits 5-6 hold X bits 0-1; high byte bit 5 holds Y bit 1 and bit 6
    /// holds Z bit 1. Y and Z bit 0 are not transmitted.</remarks>
    public const ushort AccelLowBitsMask = 0x0060 | 0x6000;

    /// <summary>Mask of real button bits.</summary>
    public const ushort ButtonMask = unchecked((ushort)~AccelLowBitsMask);
}

/// <summary>Bit flags in the first payload byte of a 0x12 report mode command.</summary>
public static class ReportModeFlags
{
    /// <summary>Rumble. Low bit of every output report.</summary>
    public const byte Rumble = 0x01;

    /// <summary>Send reports continuously rather than only on change.</summary>
    public const byte Continuous = 0x04;
}

/// <summary>Bits in the 0x11 LED report payload.</summary>
public static class LedBits
{
    /// <summary>Player 1 LED.</summary>
    public const byte Led1 = 0x10;

    /// <summary>Player 2 LED.</summary>
    public const byte Led2 = 0x20;

    /// <summary>Player 3 LED.</summary>
    public const byte Led3 = 0x40;

    /// <summary>Player 4 LED.</summary>
    public const byte Led4 = 0x80;

    /// <summary>Shift from a 0..3 player index to its LED bit.</summary>
    public const int Shift = 4;
}

/// <summary>Bits in the flags byte of a 0x20 status report.</summary>
public static class StatusFlags
{
    /// <summary>Battery is nearly flat.</summary>
    public const byte BatteryLow = 0x01;

    /// <summary>An extension is plugged into the port.</summary>
    public const byte ExtensionConnected = 0x02;

    /// <summary>Speaker is enabled.</summary>
    public const byte SpeakerEnabled = 0x04;

    /// <summary>IR camera is enabled.</summary>
    public const byte IrEnabled = 0x08;

    /// <summary>Byte offset of the flags byte in a status report.</summary>
    public const int FlagsOffset = 3;

    /// <summary>Byte offset of the raw battery level in a status report.</summary>
    public const int BatteryOffset = 6;

    /// <summary>Raw battery value corresponding to a full charge.</summary>
    public const byte BatteryFull = 0xC0;
}

/// <summary>Register and EEPROM addresses used by the init sequences.</summary>
public static class MemoryMap
{
    /// <summary>Address-space selector: EEPROM.</summary>
    public const byte SpaceEeprom = 0x00;

    /// <summary>Address-space selector: control registers.</summary>
    public const byte SpaceRegister = 0x04;

    /// <summary>Accelerometer calibration block in EEPROM. 7 bytes, checksum in the last.</summary>
    public const int AccelCalibrationAddress = 0x0016;

    /// <summary>Length of the accelerometer calibration block.</summary>
    public const int AccelCalibrationLength = 7;

    /// <summary>Mirror of the calibration block, used to cross-check a bad read.</summary>
    public const int AccelCalibrationMirror = 0x0020;

    /// <summary>Base of the IR camera register block.</summary>
    public const int IrRegisterBase = 0xB00000;

    /// <summary>IR sensitivity block 1 (9 bytes at 0xB00000).</summary>
    public const int IrSensitivityBlock1 = 0xB00000;

    /// <summary>IR sensitivity block 2 (2 bytes at 0xB0001A).</summary>
    public const int IrSensitivityBlock2 = 0xB0001A;

    /// <summary>IR output data format register.</summary>
    public const int IrModeRegister = 0xB00033;

    /// <summary>IR enable register, written 0x08 before and 0x08 after the sensitivity blocks.</summary>
    public const int IrEnableRegister = 0xB00030;

    /// <summary>Extension register base.</summary>
    public const int ExtensionRegisterBase = 0xA40000;

    /// <summary>MotionPlus register base, before activation.</summary>
    public const int MotionPlusRegisterBase = 0xA60000;
}

/// <summary>Values for the IR output data format register.</summary>
public static class IrMode
{
    /// <summary>Basic: 10 bytes, 4 points, position only.</summary>
    public const byte Basic = 0x01;

    /// <summary>Extended: 12 bytes, 4 points, position and size.</summary>
    public const byte Extended = 0x03;

    /// <summary>Full: 36 bytes across interleaved reports.</summary>
    public const byte Full = 0x05;
}
