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
    public const int Width = 128;
    public const int Height = 64;

    /// <summary>One shape's side, how far the first sits from the corner, and from the first to the second.</summary>
    public const int Side = 24;
    public const int Margin = 4;
    public const int Step = 32;

    /// <summary>The part of a side that keeps its size when the shape is stretched.</summary>
    public const int Corner = 8;

    /// <summary>
    /// The same two shapes once more, running out to the right: how wide they are in the
    /// picture and how far down they sit.
    /// </summary>
    public const int FadeSide = 48;
    public const int FadeStep = 56;
    public const int FadeTop = 36;

    /// <summary>How wide a row's mark is drawn, which decides where on it a stretched pixel ends up.</summary>
    private const float DrawnWidth = 349f;

    /// <summary>
    /// How strong the game's own party list background is along its length, from the middle on,
    /// at even steps (read off its art, 2026-12-28): whole for two fifths, then slowly, then
    /// quickly gone. The mark runs out the same way, so the two end together.
    /// </summary>
    private static readonly float[] s_fade = [1f, 0.97f, 0.93f, 0.89f, 0.85f, 0.81f, 0.74f, 0.61f, 0.45f, 0.29f, 0.15f, 0.03f, 0f];

    private const float FadeStart = 0.42f;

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

            for (int x = 0; x < FadeSide; x++)
            {
                // The middle is stretched, the two ends are not. The shape itself is the same
                // all along the middle, so any of its columns will do there.
                bool left = x < Corner;
                bool right = x >= FadeSide - Corner;
                int column = left ? x : right ? x - (FadeSide - Side) : Side / 2;
                float drawn = left ? x + 0.5f
                    : right ? DrawnWidth - FadeSide + x + 0.5f
                    : Corner + ((x + 0.5f - Corner) / (FadeSide - (2f * Corner)) * (DrawnWidth - (2f * Corner)));

                float fade = Fade(drawn / DrawnWidth);
                float outer = Cover(column, y, 0f);
                float inner = Cover(column, y, Edge);
                Put(pixels, Margin + x, FadeTop + y, (outer - inner) * fade);
                Put(pixels, Margin + FadeStep + x, FadeTop + y, inner * fade);
            }
        }

        return pixels;
    }

    /// <summary>How much is left of a mark that runs out, this far along it (0 to 1).</summary>
    public static float Fade(float along)
    {
        float at = Math.Clamp((along - FadeStart) / (1f - FadeStart), 0f, 1f) * (s_fade.Length - 1);
        int step = Math.Min((int)at, s_fade.Length - 2);
        return s_fade[step] + ((s_fade[step + 1] - s_fade[step]) * (at - step));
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
