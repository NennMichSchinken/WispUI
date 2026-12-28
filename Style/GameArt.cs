using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using WispUI.Core;

namespace WispUI.Style;

/// <summary>
/// The game's own art for tabs, buttons, tick boxes, sliders, lists and icons, borrowed from
/// the running game's files and drawn in the colour theme the windows wear.
/// <para>
/// 🔴 Why not drawn: three drawn versions of the tabs missed their shape (Florian,
/// 2026-10-27), and the rule from the cast bar holds — after three tries at a shape, take the
/// game's graphic. The art is opaque and drawn untinted, so nothing here runs into ImGui's
/// darken-only tinting; the one tint is <see cref="Tokens.Col.PickTint"/>.
/// </para>
/// <para>
/// Every cut is in the 1× coordinates the game's parts lists use; the files are the
/// <c>_hr1</c> versions at twice that, which <see cref="HiRes"/> accounts for. Every theme has
/// the same sheets at the same size in a folder of its own, so one cut serves all eight. Paths
/// and cuts: API notes, addenda 2026-10-27 and 2026-12-28.
/// </para>
/// </summary>
internal static class GameArt
{
    /// <summary>The <c>_hr1</c> files are twice the size the parts lists are written in.</summary>
    private const float HiRes = 2f;

    private const string BaseFolder = "ui/uld/";
    private const string FileEnd = "_hr1.tex";

    /// <summary>The sheets in use, in the order of <see cref="SheetNames"/>.</summary>
    internal enum Sheet
    {
        Tab,
        Button,
        Check,
        Slider,
        DropDown,
        List,
        Toggle,
        Close,
        Line,
        Gradation,
        System,
        Circle,
        ActionBar,
    }

    private static readonly string[] SheetNames =
    {
        "TabButtonA",
        "ButtonA",
        "CheckBoxA",
        "SliderGaugeHorizontalA",
        "DropDownA",
        "ListB",
        "ToggleButton",
        "WindowA_Button",
        "WindowA_Line",
        "WindowA_Gradation",
        "ConfigSystem",
        "CircleButtons",
        "ActionBar",
    };

    /// <summary>Where each sheet is in the theme in use. Rebuilt on a theme change, never per frame.</summary>
    private static readonly string[] Paths = PathsFor(WindowSkin.Dark, false);

    /// <summary>One cut of one sheet, and how much of each end must not stretch.</summary>
    internal readonly record struct Part(Sheet Sheet, float U, float V, float W, float H, float Cap);

    public static readonly Part TabOff = new(Sheet.Tab, 0f, 0f, 88f, 26f, 16f);
    public static readonly Part TabOn = new(Sheet.Tab, 0f, 26f, 88f, 26f, 16f);
    public static readonly Part Button = new(Sheet.Button, 0f, 0f, 100f, 28f, 16f);
    public static readonly Part CheckBox = new(Sheet.Check, 0f, 0f, 16f, 16f, 0f);
    public static readonly Part CheckMark = new(Sheet.Check, 16f, 0f, 16f, 16f, 0f);
    public static readonly Part SliderKnob = new(Sheet.Slider, 1f, 1f, 14f, 15f, 0f);
    public static readonly Part SliderTrack = new(Sheet.Slider, 16f, 0f, 40f, 8f, 8f);
    public static readonly Part SliderFill = new(Sheet.Slider, 16f, 8f, 40f, 7f, 8f);
    public static readonly Part DropDown = new(Sheet.DropDown, 0f, 0f, 44f, 23f, 16f);
    public static readonly Part Close = new(Sheet.Close, 0f, 0f, 28f, 28f, 0f);

    /// <summary>The line that closes a title bar or a head, running out at both ends.</summary>
    public static readonly Part Line = new(Sheet.Line, 0f, 0f, 32f, 4f, 12f);

    /// <summary>The background of an open list.</summary>
    public static readonly Part List = new(Sheet.List, 2f, 0f, 28f, 30f, 9f);

    /// <summary>The light that rises through a see-through window. Clear themes only.</summary>
    public static readonly Part Gradation = new(Sheet.Gradation, 6f, 2f, 24f, 24f, 0f);

    // The round buttons of the game's windows, and the action bar's padlock.
    public static readonly Part IconSettings = new(Sheet.Circle, 3.5f, 3.5f, 21f, 22f, 0f);
    public static readonly Part IconSwap = new(Sheet.Circle, 59.5f, 3.5f, 21f, 22f, 0f);
    public static readonly Part IconList = new(Sheet.Circle, 3.5f, 31.5f, 21f, 22f, 0f);
    public static readonly Part IconReset = new(Sheet.Circle, 59.5f, 87.5f, 21f, 22f, 0f);
    public static readonly Part LockOpen = new(Sheet.ActionBar, 49f, 1.5f, 18f, 21.5f, 0f);
    public static readonly Part Lock = new(Sheet.ActionBar, 69f, 3.5f, 18f, 19.5f, 0f);

    // The toggle face: a pair with a seam for a strip of choices, and a tile that stands alone.
    // The gold state sits 32 further down the sheet for the pair, 32 further right for the tile.
    private static readonly Part PairLeft = new(Sheet.Toggle, 1f, 1.5f, 23f, 28f, 6f);
    private static readonly Part PairRight = new(Sheet.Toggle, 24.5f, 1.5f, 24.5f, 28f, 6f);
    private static readonly Part Tile = new(Sheet.Toggle, 171.5f, 1.5f, 29f, 28f, 6f);
    private const float ToggleStep = 32f;

    /// <summary>The golden line between a menu and its page, 8 wide, both ends pointed.</summary>
    private static readonly Part GoldLine = new(Sheet.System, 56f, 0f, 8f, 28f, 10f);

    /// <summary>The drop-down's arrow, which points down in the file.</summary>
    private static readonly Part ArrowDown = new(Sheet.DropDown, 44f, 0f, 12f, 12f, 0f);

    /// <summary>Points every cut at one theme's sheets. Called on the tick, on a change only.</summary>
    public static void Use(int theme) => PathsFor(theme, true).CopyTo(Paths, 0);

    /// <summary>The folder a theme keeps its window art in.</summary>
    public static string FolderFor(int theme) =>
        theme == WindowSkin.Dark ? BaseFolder : BaseFolder + "img0" + (char)('0' + theme) + "/";

    private static string[] PathsFor(int theme, bool check)
    {
        string folder = FolderFor(theme);
        var paths = new string[SheetNames.Length];

        for (int i = 0; i < paths.Length; i++)
        {
            string path = folder + SheetNames[i] + FileEnd;

            // A theme leaves out the sheets it does not change (the padlock, a golden line),
            // and the game takes those from the first folder too.
            paths[i] = !check || theme == WindowSkin.Dark || Services.Data.FileExists(path)
                ? path
                : BaseFolder + SheetNames[i] + FileEnd;
        }

        return paths;
    }

    /// <summary>Draws a cut whole, scaled to the box. False when the file is not loaded yet.</summary>
    public static bool Image(ImDrawListPtr dl, in Part part, Vector2 min, Vector2 max, uint tint = 0xFFFFFFFFu)
    {
        if (!Load(part, out ImTextureID handle, out Vector2 size))
        {
            return false;
        }

        dl.AddImage(handle, min, max, Uv(part.U, part.V, size), Uv(part.U + part.W, part.V + part.H, size), tint);
        return true;
    }

    /// <summary>
    /// Draws a cut at its own proportions in the middle of a square, as large as fits — the
    /// icons, which are not quite square themselves.
    /// </summary>
    public static bool Icon(ImDrawListPtr dl, in Part part, Vector2 min, float side, uint tint = 0xFFFFFFFFu)
    {
        float fit = side / MathF.Max(part.W, part.H);
        float width = MathF.Round(part.W * fit);
        float height = MathF.Round(part.H * fit);
        Vector2 at = new(
            MathF.Round(min.X + ((side - width) * 0.5f)),
            MathF.Round(min.Y + ((side - height) * 0.5f)));
        return Image(dl, part, at, at + new Vector2(width, height), tint);
    }

    /// <summary>
    /// Draws a cut stretched to any width, the way the game stretches it: both ends at their
    /// own width (scaled to the height the box is drawn at), only the middle pulled long.
    /// False when the file is not loaded yet, so the caller can fall back to drawing.
    /// </summary>
    public static bool Stretched(ImDrawListPtr dl, in Part part, Vector2 min, Vector2 max, uint tint = 0xFFFFFFFFu)
    {
        if (!Load(part, out ImTextureID handle, out Vector2 size))
        {
            return false;
        }

        float height = max.Y - min.Y;
        float cap = part.Cap * (height / part.H);

        // A box too narrow for both ends gives each end half of it rather than overlapping.
        cap = MathF.Min(MathF.Round(cap), MathF.Floor((max.X - min.X) * 0.5f));

        float top = part.V;
        float bottom = part.V + part.H;
        float leftEnd = part.U + part.Cap;
        float rightStart = part.U + part.W - part.Cap;

        float x1 = min.X + cap;
        float x2 = max.X - cap;

        dl.AddImage(handle, min, new Vector2(x1, max.Y), Uv(part.U, top, size), Uv(leftEnd, bottom, size), tint);
        dl.AddImage(handle, new Vector2(x1, min.Y), new Vector2(x2, max.Y), Uv(leftEnd, top, size), Uv(rightStart, bottom, size), tint);
        dl.AddImage(handle, new Vector2(x2, min.Y), max, Uv(rightStart, top, size), Uv(part.U + part.W, bottom, size), tint);
        return true;
    }

    /// <summary>
    /// Draws a cut as a frame round a box of any size: four corners at <paramref name="corner"/>
    /// pixels, edges pulled along, middle filled.
    /// </summary>
    public static bool Framed(ImDrawListPtr dl, in Part part, Vector2 min, Vector2 max, float corner, uint tint = 0xFFFFFFFFu)
    {
        if (!Load(part, out ImTextureID handle, out Vector2 size))
        {
            return false;
        }

        corner = MathF.Min(corner, MathF.Floor(MathF.Min(max.X - min.X, max.Y - min.Y) * 0.5f));

        Span<float> xs = stackalloc float[] { min.X, min.X + corner, max.X - corner, max.X };
        Span<float> ys = stackalloc float[] { min.Y, min.Y + corner, max.Y - corner, max.Y };
        Span<float> us = stackalloc float[] { part.U, part.U + part.Cap, part.U + part.W - part.Cap, part.U + part.W };
        Span<float> vs = stackalloc float[] { part.V, part.V + part.Cap, part.V + part.H - part.Cap, part.V + part.H };

        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                if (xs[x + 1] <= xs[x] || ys[y + 1] <= ys[y])
                {
                    continue;
                }

                dl.AddImage(
                    handle,
                    new Vector2(xs[x], ys[y]),
                    new Vector2(xs[x + 1], ys[y + 1]),
                    Uv(us[x], vs[y], size),
                    Uv(us[x + 1], vs[y + 1], size),
                    tint);
            }
        }

        return true;
    }

    /// <summary>
    /// One face of the game's toggle button, standing alone: the theme's colour, or the colour
    /// of something picked. <paramref name="unit"/> is what one of the game's pixels is worth.
    /// </summary>
    public static bool Face(ImDrawListPtr dl, Vector2 min, Vector2 max, bool picked, float unit, uint tint = 0xFFFFFFFFu)
    {
        bool gold = picked && !Tokens.Col.PickIsTinted;
        Part part = gold ? Tile with { U = Tile.U + ToggleStep } : Tile;
        return Framed(dl, part, min, max, MathF.Round(part.Cap * unit), picked ? Tokens.Col.Times(tint, Tokens.Col.PickTint) : tint);
    }

    /// <summary>
    /// One choice in a strip of them. Only the ends of the strip are rounded; between two
    /// choices runs the seam the game draws there.
    /// </summary>
    public static bool Segment(ImDrawListPtr dl, Vector2 min, Vector2 max, bool picked, bool first, bool last)
    {
        if (!Load(PairLeft, out ImTextureID handle, out Vector2 size))
        {
            return false;
        }

        uint tint = picked ? Tokens.Col.PickTint : 0xFFFFFFFFu;
        float v0 = PairLeft.V + (picked && !Tokens.Col.PickIsTinted ? ToggleStep : 0f);
        float v1 = v0 + PairLeft.H;
        float cap = MathF.Min(
            MathF.Round(PairLeft.Cap * ((max.Y - min.Y) / PairLeft.H)),
            MathF.Floor((max.X - min.X) * 0.5f));

        // The left end of the strip is the left piece's own, and so on: an inner choice takes
        // its left side from the right piece, where the seam is, and its right from the left.
        Part head = first ? PairLeft : PairRight;
        Part tail = last ? PairRight : PairLeft;
        float x1 = min.X + cap;
        float x2 = max.X - cap;
        float headEnd = head.U + head.Cap;
        float tailStart = tail.U + tail.W - tail.Cap;

        dl.AddImage(handle, min, new Vector2(x1, max.Y), Uv(head.U, v0, size), Uv(headEnd, v1, size), tint);
        dl.AddImage(
            handle,
            new Vector2(x1, min.Y),
            new Vector2(x2, max.Y),
            Uv(headEnd, v0, size),
            Uv(head.U + head.W - head.Cap, v1, size),
            tint);
        dl.AddImage(handle, new Vector2(x2, min.Y), max, Uv(tailStart, v0, size), Uv(tail.U + tail.W, v1, size), tint);
        return true;
    }

    /// <summary>The golden line, standing, centred on <paramref name="x"/>.</summary>
    public static void Divider(ImDrawListPtr dl, float x, float top, float bottom, float unit)
    {
        if (!Load(GoldLine, out ImTextureID handle, out Vector2 size))
        {
            return;
        }

        float half = MathF.Round(GoldLine.W * unit * 0.5f);
        float cap = MathF.Min(MathF.Round(GoldLine.Cap * unit), MathF.Floor((bottom - top) * 0.5f));
        float left = MathF.Round(x) - half;
        float right = MathF.Round(x) + half;
        float u0 = GoldLine.U;
        float u1 = GoldLine.U + GoldLine.W;
        float v1 = GoldLine.V + GoldLine.Cap;
        float v2 = GoldLine.V + GoldLine.H - GoldLine.Cap;

        dl.AddImage(handle, new Vector2(left, top), new Vector2(right, top + cap), Uv(u0, GoldLine.V, size), Uv(u1, v1, size));
        dl.AddImage(handle, new Vector2(left, top + cap), new Vector2(right, bottom - cap), Uv(u0, v1, size), Uv(u1, v2, size));
        dl.AddImage(handle, new Vector2(left, bottom - cap), new Vector2(right, bottom), Uv(u0, v2, size), Uv(u1, GoldLine.V + GoldLine.H, size));
    }

    /// <summary>The drop-down's arrow turned on its side, pointing left or right.</summary>
    public static bool Arrow(ImDrawListPtr dl, Vector2 centre, float side, bool pointsLeft, uint tint)
    {
        if (!Load(ArrowDown, out ImTextureID handle, out Vector2 size))
        {
            return false;
        }

        float half = MathF.Round(side * 0.5f);
        Vector2 min = centre - new Vector2(half, half);
        Vector2 max = centre + new Vector2(half, half);
        Vector2 a = Uv(ArrowDown.U, ArrowDown.V, size);
        Vector2 b = Uv(ArrowDown.U + ArrowDown.W, ArrowDown.V + ArrowDown.H, size);

        // The file's bottom edge is the tip, so it goes to the side the arrow points to.
        float tip = pointsLeft ? min.X : max.X;
        float back = pointsLeft ? max.X : min.X;

        dl.AddImageQuad(
            handle,
            new Vector2(back, min.Y),
            new Vector2(back, max.Y),
            new Vector2(tip, max.Y),
            new Vector2(tip, min.Y),
            a,
            new Vector2(b.X, a.Y),
            b,
            new Vector2(a.X, b.Y),
            tint);
        return true;
    }

    private static bool Load(in Part part, out ImTextureID handle, out Vector2 size) =>
        Data.Icons.Game(Paths[(int)part.Sheet], out handle, out size);

    /// <summary>A 1× part coordinate as a texture coordinate of the high-resolution file.</summary>
    private static Vector2 Uv(float u, float v, Vector2 size) => new(u * HiRes / size.X, v * HiRes / size.Y);
}
