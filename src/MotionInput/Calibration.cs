// src/MotionInput/Calibration.cs
using MotionInput.Wiimote;

namespace MotionInput;

/// <summary>
/// Per-axis accelerometer zero-G point and 1G span, read from the remote's EEPROM calibration
/// block. Every unit is trimmed differently at the factory; using nominal numbers leaves a
/// standing tilt of several degrees, which the orientation filter cannot distinguish from a
/// real lean.
/// </summary>
public sealed class AccelCalibration
{
    /// <summary>Nominal zero-G count on the 0..1023 scale for an untrimmed part.</summary>
    public const int NominalZeroG = 512;

    /// <summary>Nominal counts per g for an untrimmed part.</summary>
    public const int NominalOneG = 152;

    private AccelCalibration(Vec3 zeroG, Vec3 oneG, bool fromEeprom)
    {
        ZeroG = zeroG;
        OneG = oneG;
        IsFromEeprom = fromEeprom;
    }

    /// <summary>Raw count reading zero acceleration, per axis.</summary>
    public Vec3 ZeroG { get; }

    /// <summary>Raw counts corresponding to one g, per axis. Never zero.</summary>
    public Vec3 OneG { get; }

    /// <summary>False when the EEPROM read failed and nominal values are in use.</summary>
    public bool IsFromEeprom { get; }

    /// <summary>Factory defaults, used when the EEPROM read fails or checksums badly.</summary>
    public static AccelCalibration Nominal { get; } = new(
        new Vec3(NominalZeroG, NominalZeroG, NominalZeroG),
        new Vec3(NominalOneG, NominalOneG, NominalOneG),
        fromEeprom: false);

    /// <summary>
    /// Decodes the 7-byte EEPROM calibration block at
    /// <see cref="MemoryMap.AccelCalibrationAddress"/>.
    /// </summary>
    /// <param name="block">The 7 bytes read from EEPROM.</param>
    /// <returns>Decoded calibration, or <see cref="Nominal"/> if the block is unusable.</returns>
    /// <remarks>
    /// Layout: bytes 0-2 are the zero-G high bytes for X, Y, Z; byte 3 packs their low 2 bits
    /// (X in 5-4, Y in 3-2, Z in 1-0). Bytes 4-6 repeat that for the 1G reference, with the low
    /// bits in byte 7 of the 8-byte read. With a 7-byte read the low bits of the 1G values are
    /// unavailable, so they are taken as zero; the resulting error is under one part in 600.
    /// </remarks>
    public static AccelCalibration FromEeprom(ReadOnlySpan<byte> block)
    {
        if (block.Length < MemoryMap.AccelCalibrationLength) return Nominal;

        int zx = (block[0] << 2) | ((block[3] >> 4) & 0x03);
        int zy = (block[1] << 2) | ((block[3] >> 2) & 0x03);
        int zz = (block[2] << 2) | (block[3] & 0x03);

        int gx = (block[4] << 2) - zx;
        int gy = (block[5] << 2) - zy;
        int gz = (block[6] << 2) - zz;

        // An unwritten or half-read block comes back all 0x00 or all 0xFF and produces a zero
        // or negative span. Reject rather than divide by it.
        if (!Plausible(zx) || !Plausible(zy) || !Plausible(zz) ||
            !PlausibleSpan(gx) || !PlausibleSpan(gy) || !PlausibleSpan(gz))
        {
            return Nominal;
        }

        return new AccelCalibration(new Vec3(zx, zy, zz), new Vec3(gx, gy, gz), fromEeprom: true);
    }

    /// <summary>Converts raw counts to g, gravity included.</summary>
    /// <param name="raw">Raw counts from the parser.</param>
    /// <returns>Acceleration in g.</returns>
    public Vec3 ToG(RawAccel raw) => new(
        (raw.X - ZeroG.X) / OneG.X,
        (raw.Y - ZeroG.Y) / OneG.Y,
        (raw.Z - ZeroG.Z) / OneG.Z);

    private static bool Plausible(int zero) => zero is > 128 and < 896;

    private static bool PlausibleSpan(int span) => span is > 48 and < 400;
}
