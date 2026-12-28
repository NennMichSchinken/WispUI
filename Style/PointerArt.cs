using System;
using System.Runtime.InteropServices;

namespace WispUI.Style;

/// <summary>
/// Makes a Windows pointer out of another one: the same picture, the same hot spot, with a ring
/// round it. Windows draws a pointer by itself, on top of whatever the game has got done, so a
/// ring that is part of it can never trail behind.
/// </summary>
internal static class PointerArt
{
    /// <summary>The largest side a graphics card draws as a pointer of its own.</summary>
    private const int LargestSide = 256;

    /// <summary>A new pointer, to be given back with <see cref="Release"/>, or 0 when this one cannot wear a ring.</summary>
    public static nint WithRing(nint pointer, float size, float line, uint colour)
    {
        if (!GetIconInfo(pointer, out IconInfo info))
        {
            return 0;
        }

        try
        {
            // A pointer without colours turns what is under it inside out, which a picture
            // with see-through parts cannot do. Those keep their own look.
            if (info.Colour == 0 || !ReadPixels(info.Colour, out uint[] picture, out int width, out int height))
            {
                return 0;
            }

            if (!HasAlpha(picture))
            {
                ApplyMask(info.Mask, picture, width, height);
            }

            int hotX = (int)info.HotX;
            int hotY = (int)info.HotY;
            int reach = (int)MathF.Ceiling(size * 0.5f) + 1;
            reach = Math.Max(reach, Math.Max(Math.Max(hotX, width - hotX), Math.Max(hotY, height - hotY)));
            int side = reach * 2;
            if (side > LargestSide)
            {
                return 0;
            }

            uint[] canvas = new uint[side * side];
            DrawRing(canvas, side, size, line, colour);
            LayOver(canvas, side, picture, width, height, reach - hotX, reach - hotY);
            return Make(canvas, side, reach);
        }
        finally
        {
            Drop(info.Colour);
            Drop(info.Mask);
        }
    }

    public static void Release(nint pointer) => DestroyCursor(pointer);

    /// <summary>The ring, its centre on the hot spot, soft by a pixel at both edges.</summary>
    private static void DrawRing(uint[] canvas, int side, float size, float line, uint colour)
    {
        float outer = size * 0.5f;
        float inner = MathF.Max(0f, outer - line);
        float centre = side * 0.5f;
        float strength = ((colour >> 24) & 0xFFu) / 255f;

        // ImGui packs red lowest, a Windows picture blue.
        uint rgb = ((colour & 0xFFu) << 16) | (colour & 0xFF00u) | ((colour >> 16) & 0xFFu);

        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                float dx = x + 0.5f - centre;
                float dy = y + 0.5f - centre;
                float distance = MathF.Sqrt((dx * dx) + (dy * dy));
                float cover = Math.Clamp(outer - distance + 0.5f, 0f, 1f) - Math.Clamp(inner - distance + 0.5f, 0f, 1f);
                uint alpha = (uint)MathF.Round(cover * strength * 255f);
                if (alpha != 0u)
                {
                    canvas[(y * side) + x] = (alpha << 24) | rgb;
                }
            }
        }
    }

    /// <summary>The pointer's own picture over the ring.</summary>
    private static void LayOver(uint[] canvas, int side, uint[] picture, int width, int height, int left, int top)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                uint over = picture[(y * width) + x];
                float a = (over >> 24) / 255f;
                if (a <= 0f)
                {
                    continue;
                }

                ref uint under = ref canvas[((top + y) * side) + left + x];
                float b = (under >> 24) / 255f * (1f - a);
                float all = a + b;
                uint mixed = (uint)MathF.Round(all * 255f) << 24;
                for (int shift = 0; shift < 24; shift += 8)
                {
                    float channel = ((((over >> shift) & 0xFFu) * a) + (((under >> shift) & 0xFFu) * b)) / all;
                    mixed |= (uint)MathF.Round(channel) << shift;
                }

                under = mixed;
            }
        }
    }

    private static bool HasAlpha(uint[] picture)
    {
        foreach (uint pixel in picture)
        {
            if (pixel >> 24 != 0u)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An old picture says in a second one, black on white, which pixels belong to it.</summary>
    private static void ApplyMask(nint mask, uint[] picture, int width, int height)
    {
        if (mask == 0 || !ReadPixels(mask, out uint[] shape, out int maskWidth, out int maskHeight) || maskWidth != width || maskHeight < height)
        {
            return;
        }

        for (int i = 0; i < picture.Length; i++)
        {
            picture[i] = (shape[i] & 0xFFFFFFu) == 0u ? picture[i] | 0xFF000000u : 0u;
        }
    }

    private static bool ReadPixels(nint bitmap, out uint[] pixels, out int width, out int height)
    {
        pixels = [];
        width = 0;
        height = 0;
        if (GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out Bitmap shape) == 0
            || shape.Width is <= 0 or > LargestSide
            || shape.Height is <= 0 or > LargestSide * 2)
        {
            return false;
        }

        width = shape.Width;
        height = shape.Height;
        pixels = new uint[width * height];
        BitmapHeader header = HeaderFor(width, height);
        nint screen = GetDC(0);
        try
        {
            return GetDIBits(screen, bitmap, 0u, (uint)height, pixels, ref header, 0u) == height;
        }
        finally
        {
            _ = ReleaseDC(0, screen);
        }
    }

    private static nint Make(uint[] canvas, int side, int hot)
    {
        BitmapHeader header = HeaderFor(side, side);
        nint colour = CreateDIBSection(0, ref header, 0u, out nint bits, 0, 0u);
        if (colour == 0 || bits == 0)
        {
            Drop(colour);
            return 0;
        }

        // Which pixels are free of the picture, one bit each, for whoever still asks.
        int stride = ((side + 15) / 16) * 2;
        byte[] free = new byte[stride * side];
        for (int i = 0; i < canvas.Length; i++)
        {
            if (canvas[i] >> 24 == 0u)
            {
                free[((i / side) * stride) + ((i % side) / 8)] |= (byte)(0x80 >> ((i % side) % 8));
            }
        }

        nint mask = CreateBitmap(side, side, 1u, 1u, free);
        try
        {
            Marshal.Copy(MemoryMarshal.Cast<uint, int>(canvas).ToArray(), 0, bits, canvas.Length);
            var info = new IconInfo { IsIcon = 0, HotX = (uint)hot, HotY = (uint)hot, Mask = mask, Colour = colour };
            return mask == 0 ? 0 : CreateIconIndirect(ref info);
        }
        finally
        {
            // Windows has made copies of both.
            Drop(colour);
            Drop(mask);
        }
    }

    /// <summary>Four bytes a pixel, first line on top.</summary>
    private static BitmapHeader HeaderFor(int width, int height) => new()
    {
        Size = 40u,
        Width = width,
        Height = -height,
        Planes = 1,
        BitCount = 32,
    };

    private static void Drop(nint bitmap)
    {
        if (bitmap != 0)
        {
            DeleteObject(bitmap);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public uint HotX;
        public uint HotY;
        public nint Mask;
        public nint Colour;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int PixelsX;
        public int PixelsY;
        public uint ColoursUsed;
        public uint ColoursImportant;

        /// <summary>Room for the colour table Windows may write behind the header.</summary>
        public ulong Table0;
        public ulong Table1;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(nint icon, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern nint CreateIconIndirect(ref IconInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyCursor(nint cursor);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint context);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(nint handle, int size, out Bitmap bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint context, nint bitmap, uint first, uint lines, [Out] uint[] bits, ref BitmapHeader header, uint usage);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint context, ref BitmapHeader header, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint CreateBitmap(int width, int height, uint planes, uint bitCount, byte[] bits);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);
}
