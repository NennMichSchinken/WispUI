using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Lumina.Data.Files;
using WispUI.Core;

namespace WispUI.Style;

/// <summary>
/// The game's own window: its surface, its dark edge and shadow, and the gold (or, in the
/// Clear themes, the glow) it wears while it has the focus.
/// <para>
/// Four pictures make one window. The corners are one file; the other three repeat, because
/// they carry the grain of the surface and a stretched grain is a smear. The files name the
/// focused window <c>BgSelected</c> and the one in the background <c>BgNormal</c>.
/// </para>
/// <para>
/// In the three opaque themes the focused pictures hold the whole surface again, so the gold
/// alone does not exist as a file. It is worked out here, once per theme and in the background:
/// whatever is the same in both is surface, what differs is the edge. That is what lets the
/// combat meter wear the edge over a surface the player has made see-through. The pictures are
/// read from the running game and kept in memory only.
/// </para>
/// </summary>
internal static class WindowArt
{
    private const int Pieces = 4;
    private const int Corner = 0;
    private const int Across = 1;
    private const int Down = 2;
    private const int Middle = 3;

    private const string NormalName = "WindowA_BgNormal_";
    private const string SelectedName = "WindowA_BgSelected_";

    private static readonly string[] PieceNames = { "Corner_hr1.tex", "H_hr1.tex", "V_hr1.tex", "HV_hr1.tex" };

    // The cuts, in the game's 1× pixels: how much of each side is corner or edge and does not
    // repeat, and how far one repeat runs.
    private const float SideCut = 16f;
    private const float TopCut = 64f;
    private const float BottomCut = 32f;
    private const float SheetWidth = 32f;
    private const float SheetHeight = 96f;
    private const float Repeat = 32f;

    // The pictures reach past the window: a hair on three sides, the shadow's length below.
    private const float Outset = 2f;
    private const float OutsetBottom = 10f;

    /// <summary>
    /// The Dark surface is #313031 in the file and #232223 in the game (MEASURED), the gold is
    /// not darkened. Why the game does that is open; the difference is this factor.
    /// </summary>
    private const float DarkSurface = 0.714f;

    /// <summary>How far two pixels may be apart and still be the same surface: the files are compressed.</summary>
    private const int SameWithin = 8;

    /// <summary>The themes whose edge has to be worked out: the opaque ones, 0 to 2.</summary>
    private const int Opaque = WindowSkin.ClearBlue;

    private static readonly string[] NormalPaths = new string[Pieces];
    private static readonly string[] SelectedPaths = new string[Pieces];

    private static readonly Built?[] Ready = new Built?[Opaque];
    private static readonly bool[] Asked = new bool[Opaque];
    private static readonly object Gate = new();
    private static CancellationTokenSource? s_cancel;

    /// <summary>What was worked out for one theme. The surface only where it differs from the file.</summary>
    private sealed class Built
    {
        public readonly IDalamudTextureWrap?[] Surface = new IDalamudTextureWrap?[Pieces];
        public readonly IDalamudTextureWrap?[] Edge = new IDalamudTextureWrap?[Pieces];

        public void Dispose()
        {
            for (int i = 0; i < Pieces; i++)
            {
                Surface[i]?.Dispose();
                Edge[i]?.Dispose();
            }
        }
    }

    private enum Layer
    {
        Surface,
        Edge,
    }

    /// <summary>Points at one theme and, for an opaque one, starts working out its edge.</summary>
    public static void Use(int theme)
    {
        string folder = GameArt.FolderFor(theme);

        for (int i = 0; i < Pieces; i++)
        {
            NormalPaths[i] = folder + NormalName + PieceNames[i];
            SelectedPaths[i] = folder + SelectedName + PieceNames[i];
        }

        if (theme >= Opaque || Asked[theme])
        {
            return;
        }

        Asked[theme] = true;
        s_cancel ??= new CancellationTokenSource();
        CancellationToken stop = s_cancel.Token;
        string[] normal = (string[])NormalPaths.Clone();
        string[] selected = (string[])SelectedPaths.Clone();
        _ = Task.Run(() => BuildAsync(theme, normal, selected, stop), stop);
    }

    /// <summary>Lets go of everything worked out here. Called once, when the plugin unloads.</summary>
    public static void Release()
    {
        lock (Gate)
        {
            s_cancel?.Cancel();
            // Cancelled and left: a load on its way out still holds the token.
            s_cancel = null;

            for (int i = 0; i < Opaque; i++)
            {
                Ready[i]?.Dispose();
                Ready[i] = null;
                Asked[i] = false;
            }
        }
    }

    /// <summary>
    /// A whole window: surface, and the edge while it has the focus. False while the pictures
    /// are not loaded yet, so the caller can lay down a flat surface for those frames.
    /// </summary>
    public static bool Window(ImDrawListPtr dl, Vector2 origin, Vector2 size, bool focused)
    {
        float unit = Tokens.Scale;

        if (WindowSkin.Clear)
        {
            // The Clear windows let the game through and ours never do, so something dark
            // stands in for the world behind them.
            Vector2 inset = new(Tokens.Px(Outset), Tokens.Px(Outset));
            Vector2 min = origin + inset;
            Vector2 max = origin + size - inset;
            dl.AddRectFilled(min, max, Tokens.Col.ClearBacking);

            if (!Draw(dl, Layer.Surface, origin, size, unit, true))
            {
                return false;
            }

            GameArt.Image(dl, GameArt.Gradation, min, max);
        }
        else if (!Draw(dl, Layer.Surface, origin, size, unit, true))
        {
            return false;
        }

        if (focused)
        {
            Draw(dl, Layer.Edge, origin, size, unit, true);
        }

        return true;
    }

    /// <summary>
    /// The edge alone, round a surface somebody else has drawn — the combat meter, which has an
    /// opacity of its own and stands in screen pixels rather than in the suite scale.
    /// </summary>
    public static void Rim(ImDrawListPtr dl, Vector2 origin, Vector2 size) =>
        Draw(dl, Layer.Edge, origin, size, 1f, false);

    /// <summary>
    /// The nine parts of one layer. Every part of the grain repeats at its own size: the
    /// sampler wraps on both axes, so a texture coordinate past 1 starts the picture again.
    /// </summary>
    private static bool Draw(ImDrawListPtr dl, Layer layer, Vector2 origin, Vector2 size, float unit, bool middle)
    {
        if (!Piece(layer, Corner, out ImTextureID corner)
            || !Piece(layer, Across, out ImTextureID across)
            || !Piece(layer, Down, out ImTextureID down)
            || !Piece(layer, Middle, out ImTextureID fill))
        {
            return false;
        }

        float out1 = MathF.Round(Outset * unit);
        Vector2 min = new(MathF.Round(origin.X) - out1, MathF.Round(origin.Y) - out1);
        Vector2 max = new(
            MathF.Round(origin.X + size.X) + out1,
            MathF.Round(origin.Y + size.Y) + MathF.Round(OutsetBottom * unit));

        // A box lower than the two cuts together shows less of each picture, it does not
        // squash them: the cut moves, the scale stays.
        float side = MathF.Min(MathF.Round(SideCut * unit), MathF.Floor((max.X - min.X) * 0.5f));
        float half = MathF.Floor((max.Y - min.Y) * 0.5f);
        float top = MathF.Min(MathF.Round(TopCut * unit), half);
        float bottom = MathF.Min(MathF.Round(BottomCut * unit), half);

        float x1 = min.X + side;
        float x2 = max.X - side;
        float y1 = min.Y + top;
        float y2 = max.Y - bottom;

        float uSide = side / (SheetWidth * unit);
        float vTop = top / (SheetHeight * unit);
        float vBottom = 1f - (bottom / (SheetHeight * unit));
        float uAcross = (x2 - x1) / (Repeat * unit);
        float vDown = (y2 - y1) / (Repeat * unit);

        // Past the window on every side, so its own clip rectangle has to be left for this.
        dl.PushClipRect(min, max, false);

        dl.AddImage(corner, min, new Vector2(x1, y1), Vector2.Zero, new Vector2(uSide, vTop));
        dl.AddImage(corner, new Vector2(x2, min.Y), new Vector2(max.X, y1), new Vector2(1f - uSide, 0f), new Vector2(1f, vTop));
        dl.AddImage(corner, new Vector2(min.X, y2), new Vector2(x1, max.Y), new Vector2(0f, vBottom), new Vector2(uSide, 1f));
        dl.AddImage(corner, new Vector2(x2, y2), max, new Vector2(1f - uSide, vBottom), Vector2.One);

        dl.AddImage(across, new Vector2(x1, min.Y), new Vector2(x2, y1), Vector2.Zero, new Vector2(uAcross, vTop));
        dl.AddImage(across, new Vector2(x1, y2), new Vector2(x2, max.Y), new Vector2(0f, vBottom), new Vector2(uAcross, 1f));

        if (y2 > y1)
        {
            dl.AddImage(down, new Vector2(min.X, y1), new Vector2(x1, y2), Vector2.Zero, new Vector2(uSide, vDown));
            dl.AddImage(down, new Vector2(x2, y1), new Vector2(max.X, y2), new Vector2(1f - uSide, 0f), new Vector2(1f, vDown));

            if (middle)
            {
                dl.AddImage(fill, new Vector2(x1, y1), new Vector2(x2, y2), Vector2.Zero, new Vector2(uAcross, vDown));
            }
        }

        dl.PopClipRect();
        return true;
    }

    private static bool Piece(Layer layer, int piece, out ImTextureID handle)
    {
        int theme = WindowSkin.Theme;

        if (theme < Opaque)
        {
            Built? built = Volatile.Read(ref Ready[theme]);
            IDalamudTextureWrap? own = layer == Layer.Edge ? built?.Edge[piece] : built?.Surface[piece];

            if (own is not null)
            {
                handle = own.Handle;
                return true;
            }

            // The edge has no file of its own here, and neither has the Dark surface.
            if (layer == Layer.Edge || theme == WindowSkin.Dark)
            {
                handle = default;
                return false;
            }
        }

        return Data.Icons.Game(layer == Layer.Edge ? SelectedPaths[piece] : NormalPaths[piece], out handle, out _);
    }

    private static async Task BuildAsync(int theme, string[] normalPaths, string[] selectedPaths, CancellationToken stop)
    {
        var built = new Built();

        try
        {
            for (int i = 0; i < Pieces; i++)
            {
                TexFile normalFile = await Services.Data.GetFileAsync<TexFile>(normalPaths[i], stop).ConfigureAwait(false);
                TexFile selectedFile = await Services.Data.GetFileAsync<TexFile>(selectedPaths[i], stop).ConfigureAwait(false);

                // Copies, blue green red alpha: the file's own bytes stay as they are.
                byte[] normal = (byte[])normalFile.ImageData.Clone();
                byte[] selected = (byte[])selectedFile.ImageData.Clone();
                Split(normal, selected, theme == WindowSkin.Dark);

                built.Edge[i] = await Upload(selectedFile, selected, stop).ConfigureAwait(false);

                if (theme == WindowSkin.Dark)
                {
                    built.Surface[i] = await Upload(normalFile, normal, stop).ConfigureAwait(false);
                }
            }

            lock (Gate)
            {
                stop.ThrowIfCancellationRequested();
                Volatile.Write(ref Ready[theme], built);
            }
        }
        catch (Exception e)
        {
            built.Dispose();

            if (e is not OperationCanceledException)
            {
                Services.Log.Warning(e, "The window art of theme {0} could not be read; the window stays plain.", theme);
            }
        }
    }

    private static Task<IDalamudTextureWrap> Upload(TexFile file, byte[] pixels, CancellationToken stop) =>
        Services.Textures.CreateFromRawAsync(
            RawImageSpecification.Bgra32(file.Header.Width, file.Header.Height),
            pixels,
            "WispUI window",
            stop);

    /// <summary>Takes the surface out of the focused picture, and darkens it where the game does.</summary>
    private static void Split(byte[] normal, byte[] selected, bool darken)
    {
        int length = Math.Min(normal.Length, selected.Length);

        for (int i = 0; i + 3 < length; i += 4)
        {
            bool same = true;

            for (int c = 0; c < 4; c++)
            {
                same &= Math.Abs(normal[i + c] - selected[i + c]) <= SameWithin;
            }

            // Solid in the unfocused picture is what the game darkens; the gold lies outside it.
            if (darken && normal[i + 3] == byte.MaxValue)
            {
                for (int c = 0; c < 3; c++)
                {
                    normal[i + c] = (byte)MathF.Round(normal[i + c] * DarkSurface);
                    selected[i + c] = (byte)MathF.Round(selected[i + c] * DarkSurface);
                }
            }

            if (same)
            {
                selected[i + 3] = 0;
            }
        }
    }
}
