using System;

namespace WispUI.Style;

/// <summary>
/// The mark round a party row as a picture: its two pixel edge and the area inside, side by
/// side, white, to be coloured where it is drawn. The game's own party list has a framed
/// highlight as well, but its line is one soft pixel; this is the shape the settings preview
/// draws, which is the one Florian picked (2026-12-28).
/// </summary>
internal static class MarkShape
{
    public const int Width = 64;
    public const int Height = 32;

    /// <summary>One shape's side, how far the first sits from the corner, and from the first to the second.</summary>
    public const int Side = 24;
    public const int Margin = 4;
    public const int Step = 32;

    /// <summary>The part of a side that keeps its size when the shape is stretched.</summary>
    public const int Corner = 8;

    private const float Radius = 6f;
    private const float Edge = 2f;

    /// <summary>The picture, four bytes a pixel.</summary>
    public static byte[] Pixels()
    {
        byte[] pixels = new byte[Width * Height * 4];

        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                float outer = Cover(x, y, 0f);
                float inner = Cover(x, y, Edge);
                Put(pixels, Margin + x, Margin + y, outer - inner);
                Put(pixels, Margin + Step + x, Margin + y, inner);
            }
        }

        return pixels;
    }

    private static void Put(byte[] pixels, int x, int y, float alpha)
    {
        int at = ((y * Width) + x) * 4;
        pixels[at] = byte.MaxValue;
        pixels[at + 1] = byte.MaxValue;
        pixels[at + 2] = byte.MaxValue;
        pixels[at + 3] = (byte)MathF.Round(Math.Clamp(alpha, 0f, 1f) * 255f);
    }

    /// <summary>How much of a pixel lies inside the rounded square drawn this far in.</summary>
    private static float Cover(int x, int y, float inset)
    {
        float half = (Side * 0.5f) - inset;
        float radius = Radius - inset;
        float dx = MathF.Max(0f, MathF.Abs(x + 0.5f - (Side * 0.5f)) - (half - radius));
        float dy = MathF.Max(0f, MathF.Abs(y + 0.5f - (Side * 0.5f)) - (half - radius));

        return Math.Clamp(radius - MathF.Sqrt((dx * dx) + (dy * dy)) + 0.5f, 0f, 1f);
    }
}
