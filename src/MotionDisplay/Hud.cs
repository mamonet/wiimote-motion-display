// src/MotionDisplay/Hud.cs
using System.Text;
using Microsoft.Xna.Framework;
using MotionInput;
using MotionInput.Gestures;

namespace MotionDisplay;

/// <summary>
/// Live readout of what the input layer is reporting: connection, battery, how many IR points are
/// visible, orientation, and the last gesture. This is a state display for bring-up and demoing,
/// not a benchmark: it shows what the device says right now and does not claim any measured
/// latency, jitter, or accuracy figure.
/// </summary>
/// <remarks>
/// Text is drawn from a built-in 5x7 block font rather than a <c>SpriteFont</c>, so the project
/// still needs no content pipeline assets.
/// </remarks>
public sealed class Hud(Primitives primitives)
{
    private const int GlyphW = 5;
    private const int GlyphH = 7;

    private readonly Primitives _prim = primitives;
    private readonly StringBuilder _sb = new(96);

    /// <summary>Text scale in pixels per glyph pixel.</summary>
    public float Scale { get; set; } = 2f;

    /// <summary>Text colour.</summary>
    public Color Foreground { get; set; } = new(210, 230, 240);

    /// <summary>Panel background.</summary>
    public Color Background { get; set; } = new(0, 0, 0, 150);

    /// <summary>Colour for the disconnected line.</summary>
    public Color Warning { get; set; } = new(255, 140, 110);

    /// <summary>True when the panel is drawn.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Draws the panel. Call inside an active batch.</summary>
    /// <param name="source">Source being displayed.</param>
    /// <param name="state">Snapshot sampled this frame.</param>
    /// <param name="lastGesture">Most recent gesture, or None.</param>
    /// <param name="objectCount">Objects on the canvas.</param>
    /// <param name="origin">Top-left of the panel in pixels.</param>
    public void Draw(IMotionSource source, in MotionState state, GestureKind lastGesture,
        int objectCount, Vector2 origin)
    {
        if (!Visible)
        {
            return;
        }

        float lineH = (GlyphH + 3) * Scale;
        var lines = new List<(string Text, Color Color)>(8);

        lines.Add((source.Name.ToUpperInvariant(), Foreground));
        lines.Add((source.IsConnected ? "LINK  CONNECTED" : "LINK  NO DEVICE",
            source.IsConnected ? Foreground : Warning));

        // Absent capabilities read as "N/A", never as a fabricated zero.
        lines.Add(($"BATT  {FormatBattery(source, state)}", Foreground));
        lines.Add(($"IR    {CountVisible(state)}/{MotionLimits.MaxIrPoints} VISIBLE", Foreground));
        lines.Add(($"PTR   {FormatPointer(state)}", Foreground));
        lines.Add(($"ATT   {FormatOrientation(state)}", Foreground));
        lines.Add(($"ACC   {FormatAccel(state)}", Foreground));
        lines.Add(($"GEST  {lastGesture.ToString().ToUpperInvariant()}", Foreground));
        lines.Add(($"OBJ   {objectCount}", Foreground));

        float width = 0f;
        foreach ((string text, _) in lines)
        {
            width = MathF.Max(width, MeasureWidth(text));
        }

        float pad = 8f * Scale * 0.5f;
        _prim.FillRect(new RectangleF(origin.X - pad, origin.Y - pad,
            width + pad * 2f, lines.Count * lineH + pad * 2f), Background);

        var pen = origin;
        foreach ((string text, Color color) in lines)
        {
            DrawText(text, pen, color);
            pen.Y += lineH;
        }
    }

    /// <summary>Draws a string in the block font. Call inside an active batch.</summary>
    /// <param name="text">Text; unmapped characters render blank.</param>
    /// <param name="position">Top-left in pixels.</param>
    /// <param name="color">Tint.</param>
    public void DrawText(string text, Vector2 position, Color color)
    {
        float x = position.X;
        foreach (char c in text)
        {
            DrawGlyph(c, new Vector2(x, position.Y), color);
            x += (GlyphW + 1) * Scale;
        }
    }

    /// <summary>Width of a string in pixels at the current scale.</summary>
    /// <param name="text">Text to measure.</param>
    public float MeasureWidth(string text) => text.Length * (GlyphW + 1) * Scale;

    private void DrawGlyph(char c, Vector2 at, Color color)
    {
        ReadOnlySpan<byte> rows = BlockFont.Rows(c);
        if (rows.IsEmpty)
        {
            return;
        }

        for (int y = 0; y < GlyphH; y++)
        {
            byte row = rows[y];
            for (int x = 0; x < GlyphW; x++)
            {
                if ((row & (1 << (GlyphW - 1 - x))) == 0)
                {
                    continue;
                }

                _prim.FillRect(new RectangleF(at.X + x * Scale, at.Y + y * Scale, Scale, Scale), color);
            }
        }
    }

    private static int CountVisible(in MotionState state)
    {
        int n = 0;
        foreach (IrPoint p in state.IrPoints)
        {
            if (p.Visible)
            {
                n++;
            }
        }

        return n;
    }

    private static string FormatBattery(IMotionSource source, in MotionState state)
    {
        if ((source.Capabilities & MotionCapabilities.Battery) == 0 || float.IsNaN(state.Battery))
        {
            return "N/A";
        }

        return $"{state.Battery * 100f:F0}%";
    }

    private static string FormatPointer(in MotionState state) =>
        state.PointerValid && !float.IsNaN(state.PointerX)
            ? $"{state.PointerX:F3} {state.PointerY:F3}"
            : "LOST";

    private static string FormatOrientation(in MotionState state)
    {
        Orientation o = state.Orientation;
        return $"P{MathHelper.ToDegrees(o.Pitch),6:F1} R{MathHelper.ToDegrees(o.Roll),6:F1}";
    }

    private static string FormatAccel(in MotionState state)
    {
        Vec3 a = state.Acceleration;
        return $"{a.X,5:F2}{a.Y,6:F2}{a.Z,6:F2} |{a.Length,5:F2}|";
    }
}

/// <summary>
/// A 5x7 uppercase block font as bitmasks, one byte per row, bit 4 leftmost. Enough for the HUD
/// and it keeps the content pipeline out of the build.
/// </summary>
internal static class BlockFont
{
    private static readonly Dictionary<char, byte[]> Glyphs = Build();

    /// <summary>Row bitmasks for a character, or empty when unmapped.</summary>
    /// <param name="c">Character; lowercase is folded to uppercase.</param>
    public static ReadOnlySpan<byte> Rows(char c) =>
        Glyphs.TryGetValue(char.ToUpperInvariant(c), out byte[]? g) ? g : ReadOnlySpan<byte>.Empty;

    private static Dictionary<char, byte[]> Build() => new()
    {
        ['A'] = [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['B'] = [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
        ['C'] = [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
        ['D'] = [0x1E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x1E],
        ['E'] = [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
        ['F'] = [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
        ['G'] = [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F],
        ['H'] = [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['I'] = [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['J'] = [0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C],
        ['K'] = [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
        ['L'] = [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
        ['M'] = [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
        ['N'] = [0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11],
        ['O'] = [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        ['P'] = [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
        ['Q'] = [0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D],
        ['R'] = [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
        ['S'] = [0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E],
        ['T'] = [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        ['U'] = [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        ['V'] = [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
        ['W'] = [0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11],
        ['X'] = [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        ['Y'] = [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
        ['Z'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        ['0'] = [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        ['1'] = [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['2'] = [0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F],
        ['3'] = [0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E],
        ['4'] = [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        ['5'] = [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        ['6'] = [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        ['7'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        ['8'] = [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        ['9'] = [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        ['.'] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C],
        [','] = [0x00, 0x00, 0x00, 0x00, 0x0C, 0x04, 0x08],
        ['-'] = [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
        ['+'] = [0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00],
        ['/'] = [0x01, 0x01, 0x02, 0x04, 0x08, 0x10, 0x10],
        ['%'] = [0x19, 0x1A, 0x02, 0x04, 0x08, 0x0B, 0x13],
        [':'] = [0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00],
        ['|'] = [0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        ['('] = [0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02],
        [')'] = [0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08],
        ['?'] = [0x0E, 0x11, 0x01, 0x02, 0x04, 0x00, 0x04],
        ['!'] = [0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04],
        [' '] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
    };
}
