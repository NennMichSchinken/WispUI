using WispUI.Core;

namespace WispUI.Style;

/// <summary>The choice under Global, in the order its segments sit.</summary>
internal enum WindowStyle
{
    /// <summary>Whatever colour theme is set in the game's own options.</summary>
    Game = 0,

    Grey = 1,

    ClearBlue = 2,
}

/// <summary>
/// Which of the game's eight colour themes the windows wear right now. Settled once a tick,
/// never in the draw path: the palette swap rewrites every window colour, and a swap halfway
/// through a frame would draw one half of the window in each theme.
/// <para>
/// The rule every window follows (Florian, 2026-12-28): the shape is the same in every theme,
/// the colour always comes from the theme set in the game.
/// </para>
/// <para>
/// Only the windows — the settings window and the combat meter. Colours on the world (bars,
/// marks, HUD text) never follow it.
/// </para>
/// </summary>
internal static class WindowSkin
{
    // The game's own numbers, which are also the columns of the UIColor sheet and the number
    // in the art folder's name. Dark and Clear Blue were read off the running game with
    // /wisp status (2026-10-27); the others follow from the folders.
    public const int Dark = 0;
    public const int Light = 1;
    public const int ClassicFF = 2;
    public const int ClearBlue = 3;
    public const int ClearWhite = 4;
    public const int ClearGreen = 5;
    public const int ClearGrey = 6;
    public const int ClearPink = 7;

    public const int Themes = 8;

    private static bool s_settled;

    /// <summary>The theme in use, one of the numbers above.</summary>
    public static int Theme { get; private set; } = Dark;

    /// <summary>The five see-through themes: square windows, a glow for an edge.</summary>
    public static bool Clear => Theme >= ClearBlue;

    /// <summary>Whether the game rounds this theme's windows and lists. The others are square.</summary>
    public static bool Rounded => Theme is Dark or Light;

    /// <summary>
    /// Works out the theme from the setting (and, when it says so, the game's own) and swaps
    /// art and palette if it changed. Cheap enough for every tick: one byte read, one compare.
    /// </summary>
    public static void Settle(int setting)
    {
        int theme = (WindowStyle)setting switch
        {
            WindowStyle.Grey => Dark,
            WindowStyle.ClearBlue => ClearBlue,
            _ => NativeUi.ColourTheme(),
        };

        // Not up yet, or a theme a later patch adds: grey, the one that was measured first.
        if (theme is < 0 or >= Themes)
        {
            theme = Dark;
        }

        if (s_settled && theme == Theme)
        {
            return;
        }

        // Settled only once all of it is through, so a swap that broke off is tried again.
        s_settled = false;
        Theme = theme;
        GameArt.Use(theme);
        WindowArt.Use(theme);
        Tokens.Col.ApplySkin(theme);
        s_settled = true;
    }
}
