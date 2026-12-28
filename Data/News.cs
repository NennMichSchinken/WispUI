using WispUI.Interface;

namespace WispUI.Data;

/// <summary>What a line of release notes is about, which decides the word in front of it.</summary>
internal enum NewsKind
{
    New = 0,
    Changed = 1,
    Fixed = 2,
}

/// <summary>
/// One line of a release's notes, and optionally where the setting behind it lives.
/// <para>
/// 🔴 A jump target is OPTIONAL and most fixes have none. A row that looks clickable and
/// lands nowhere reads as broken, so a row without a target draws no path, no chevron and
/// no hover — it is a sentence, and it says so.
/// </para>
/// </summary>
internal readonly struct NewsEntry
{
    public NewsEntry(NewsKind kind, string text, Screen screen = Screen.Global, int tab = -1, string? group = null)
    {
        this.Kind = kind;
        this.Text = text;
        this.Screen = screen;
        this.Tab = tab;
        this.Group = group;
    }

    public NewsKind Kind { get; }

    /// <summary>One plain sentence. No marketing, and never two.</summary>
    public string Text { get; }

    public Screen Screen { get; }

    /// <summary>Which tab of that screen, or -1 for a line that jumps nowhere.</summary>
    public int Tab { get; }

    /// <summary>
    /// The settings group to land on, as its own id — the same string the screen passes to
    /// <c>Chrome.BeginGroup</c>. Null lands on the tab and lights nothing up.
    /// </summary>
    public string? Group { get; }

    public bool Jumps => this.Tab >= 0;
}

/// <summary>One release, and the lines it brought.</summary>
internal readonly struct NewsRelease
{
    public NewsRelease(string version, string date, string summary, NewsEntry[] entries)
    {
        this.Version = version;
        this.Date = date;
        this.Summary = summary;
        this.Entries = entries;
    }

    /// <summary>The released tag, without a leading v.</summary>
    public string Version { get; }

    /// <summary>When it went out, as the player's calendar reads it.</summary>
    public string Date { get; }

    /// <summary>The one line the card in the navigation shows. Short — the card does not grow.</summary>
    public string Summary { get; }

    public NewsEntry[] Entries { get; }
}

/// <summary>
/// What is new, as the window shows it.
/// <para>
/// 🔴 WRITTEN BY HAND FOR EVERY RELEASE, and it is a permanent release step rather than a
/// one-off. Three files carry a release and all three need the new version: this one for
/// the window, <c>CHANGELOG.md</c> for the release page (the release workflow copies this
/// version's section from it and fails if there is none), and <c>repo.json</c>, whose
/// version and one-line changelog are what the plugin installer shows (the workflow fails
/// if its version does not match the build). The version itself lives in
/// <c>WispUI.csproj</c>. Missing this file is not a build error, which is exactly why it
/// is written down here.
/// </para>
/// <para>
/// Rules that keep the screen honest, learned from the sister project:
/// </para>
/// <list type="bullet">
/// <item>Newest release first. Nothing sorts this; the order it is written in is the order
/// it is shown in.</item>
/// <item>🔴 <b>An entry says what the PLAYER can now do, never what we built.</b> No file
/// name, no "renderer", no "allocation", no "draw path". Somebody reads this screen once,
/// quickly, while wanting to get back into the game — a sentence they have to decode is a
/// sentence they skip, and then the release might as well not have said anything (Florian,
/// 2026-09-20). <c>Changed</c> and <c>Fixed</c> describe what used to be annoying, not what
/// was wrong in the code.</item>
/// <item>One plain sentence per entry. A line that needs two sentences is two entries, or
/// it is a thing nobody needed to be told.</item>
/// <item>A jump target only where there is a setting behind the line. Bug fixes usually
/// carry none.</item>
/// <item>English, like every other string. The locale layer picks them up with the rest.</item>
/// </list>
/// </summary>
internal static class News
{
    /// <summary>Tab numbers on the party frames screen, named so a note is readable.</summary>
    private const int GlobalBase = 0;
    private const int GlobalColours = 1;

    private const int TrackerBase = 0;
    private const int TrackerLayout = 1;

    private const int PartyBase = 0;
    // Base and Bindings only since the party frames went (2026-10-29). Lines from before that
    // which led to a frame setting lead nowhere now: the setting is gone, the line stays as
    // what that release brought.
    private const int PartyBindings = 1;

    private const int QuickDispelBase = 0;
    private const int QualityOfLifeBase = 0;

    public static readonly NewsRelease[] Releases =
    {
        new(
            "0.3.0",
            "2026-12-28",
            "The game's own look, and a meter that counts it all.",
            new NewsEntry[]
            {
                new(
                    NewsKind.New,
                    "The settings window and the meter look like the game's own, in all eight colour themes.",
                    Screen.Global,
                    GlobalBase,
                    "##wisp-global-interface"),
                new(
                    NewsKind.New,
                    "Click a bar in the meter for that player's top skills, or open Details for every skill and a chart of the fight.",
                    Screen.CombatTracker,
                    TrackerBase,
                    "##wisp-ct-bars"),
                new(
                    NewsKind.New,
                    "OLED care: the meter darkens when nothing happens and moves by a pixel a minute against burn-in.",
                    Screen.CombatTracker,
                    TrackerLayout,
                    "##wisp-ct-look"),
                new(
                    NewsKind.New,
                    "FPS and ping next to the clock.",
                    Screen.QualityOfLife,
                    QualityOfLifeBase,
                    "##wisp-qol-stats"),
                new(
                    NewsKind.Changed,
                    "WispUI's own party frames are gone, and the marks now live on the game's party list only.",
                    Screen.PartyFrames,
                    PartyBase),
                new(
                    NewsKind.Changed,
                    "The cleanse and raise marks frame the whole row and fade to the right like the list itself.",
                    Screen.PartyFrames,
                    PartyBase,
                    "##wisp-pf-cleansegroup"),
                new(
                    NewsKind.Changed,
                    "The mouse ring no longer lags behind the pointer.",
                    Screen.QualityOfLife,
                    QualityOfLifeBase,
                    "##wisp-qol-ring"),
                new(
                    NewsKind.Changed,
                    "The cast bar shows no mark on casts you can walk through, on mounts and on items.",
                    Screen.QualityOfLife,
                    QualityOfLifeBase,
                    "##wisp-qol-slidecast"),
                new(
                    NewsKind.Changed,
                    "Text is sharp in the game's own font, which is the new default.",
                    Screen.Global,
                    GlobalBase,
                    "##wisp-global-lettering"),
                new(
                    NewsKind.Changed,
                    "The nine bar styles are redrawn, so you can tell them apart.",
                    Screen.CombatTracker,
                    TrackerBase,
                    "##wisp-ct-bars"),
                new(
                    NewsKind.Fixed,
                    "The meter missed second hits, heals from attacks and most PvP skills."),
                new(
                    NewsKind.Fixed,
                    "A fight could go missing when the next one started right after it."),
                new(
                    NewsKind.Fixed,
                    "The cleanse and raise marks did not show up on every row."),
                new(
                    NewsKind.Fixed,
                    "The Defaults button did nothing."),
            }),
        new(
            "0.2.1",
            "2026-10-28",
            "A ring round the mouse, and the Clear Blue look.",
            new NewsEntry[]
            {
                new(
                    NewsKind.New,
                    "A ring round the mouse pointer, so you always find it.",
                    Screen.QualityOfLife,
                    QualityOfLifeBase,
                    "##wisp-qol-ring"),
                new(
                    NewsKind.New,
                    "With Clear Blue set in the game, this window and the meter turn blue to match.",
                    Screen.Global,
                    GlobalBase,
                    "##wisp-global-interface"),
            }),
        new(
            "0.2.0",
            "2026-10-01",
            "Quick Dispel, the game's party list, and a slidecast.",
            new NewsEntry[]
            {
                new(
                    NewsKind.New,
                    "Keep the game's own party list and add the cleanse and raise marks to it.",
                    Screen.PartyFrames,
                    PartyBase),
                new(
                    NewsKind.New,
                    "Mouseover casting also works on the game's own party list.",
                    Screen.PartyFrames,
                    PartyBindings,
                    "##wisp-pf-mogroup"),
                new(
                    NewsKind.New,
                    "Quick Dispel: a square per party member that lights up when they need a cleanse.",
                    Screen.QuickDispel,
                    QuickDispelBase,
                    "##wisp-qd-squares"),
                new(
                    NewsKind.New,
                    "Click a square to cleanse that member without changing your target.",
                    Screen.QuickDispel,
                    QuickDispelBase,
                    "##wisp-qd-squares"),
                new(
                    NewsKind.New,
                    "The cast bar shows when you can start moving without losing the cast.",
                    Screen.QualityOfLife,
                    QualityOfLifeBase,
                    "##wisp-qol-slidecast"),
                new(
                    NewsKind.Changed,
                    "A click on a frame selects, a right click opens the game's menu, other buttons do nothing."),
                new(
                    NewsKind.Changed,
                    "Mouseover casting and Quick Dispel clicks are off in PvP."),
            }),
        new(
            "0.1.1",
            "2026-09-25",
            "Fixes a crash when switching settings pages.",
            new NewsEntry[]
            {
                new(
                    NewsKind.Fixed,
                    "A crash when leaving the party frames settings and coming back with the frames turned off."),
            }),
        new(
            "0.1.0",
            "2026-09-24",
            // 🔴 Two lines in the navigation card, and the card clips rather than grows.
            // Roughly sixty characters fit — past that a sentence loses its end, which
            // reads as a defect even though it is the intended cap.
            "Party frames, a damage meter, and profiles per job.",
            new NewsEntry[]
            {
                new(
                    NewsKind.New,
                    "Party frames you can size yourself, instead of the game's thin bars."),
                new(
                    NewsKind.New,
                    "Different settings for every job, switched over when you change job.",
                    Screen.Profile,
                    0,
                    "##wisp-profile-list"),
                new(
                    NewsKind.New,
                    "Send your whole setup to a friend as one line of text.",
                    Screen.Profile,
                    0,
                    "##wisp-profile-share"),
                new(
                    NewsKind.New,
                    "See your frames while you change them, without needing a party."),
                new(
                    NewsKind.New,
                    "A damage meter in the same look, fed by IINACT.",
                    Screen.CombatTracker,
                    TrackerBase,
                    "##wisp-ct-bars"),
                new(
                    NewsKind.New,
                    "Pick your own colour for every job and role.",
                    Screen.Global,
                    GlobalColours,
                    "##wisp-global-roles"),
                new(
                    NewsKind.New,
                    "Nine looks for the health bar and five for shields."),
                new(
                    NewsKind.New,
                    "Choose which spells go to whoever you point at, one spell at a time.",
                    Screen.PartyFrames,
                    PartyBindings,
                    "##wisp-pf-mogroup"),
                new(
                    NewsKind.New,
                    "A mark on anyone who needs cleansing, and on anyone being raised.",
                    Screen.PartyFrames,
                    PartyBase,
                    "##wisp-pf-cleansegroup"),
                new(
                    NewsKind.New,
                    "Effect icons in three rows: debuffs, yours, and everyone else's."),
                new(
                    NewsKind.New,
                    "Debuffs keep their place until they run out, and new ones line up behind."),
                // No setting behind it, so no jump: the ring is always there, like the
                // game's own party list marks its target.
                new(
                    NewsKind.New,
                    "A thin ring around the frame of whoever you have targeted."),
                new(
                    NewsKind.New,
                    "The frames use the party order you already set in the game."),
                // 🔴 This line pointed at a group on the party frames until the lettering
                // moved to Global, and then it pointed at nothing — the jump just did
                // nothing, silently, because a target that is never drawn is
                // indistinguishable from one that has not been drawn YET (the wait has a
                // frame budget and then gives up). Caught by reading the notes before a
                // pull request, not by the build. **Moving a group means checking whether
                // a note leads to it.**
                new(
                    NewsKind.New,
                    "Six fonts, three weights, and a folder for your own.",
                    Screen.Global,
                    -1,
                    "##wisp-global-lettering"),
                new(
                    NewsKind.Changed,
                    "The frames are lighter on your frame rate."),
                new(
                    NewsKind.Fixed,
                    "A rare crash when somebody left the party while you pointed at them."),
            }),
    };

    /// <summary>
    /// Sorts every release's lines so that, inside one kind, the lines about the same
    /// module and tab stand together.
    /// <para>
    /// 🔴 Once, at load, never per frame — and by sorting rather than by asking whoever
    /// writes the notes to keep them in order. A note is written at release time by
    /// somebody thinking about the release, not about the sort order, and a rule nobody
    /// is reminded of is a rule that lasts one release (Florian, 2026-09-20, wanting all
    /// the party frame lines together).
    /// </para>
    /// <para>
    /// Written out rather than handed to Array.Sort: that one is not stable, so two lines
    /// about the same tab would swap places for no reason anybody could see. At a dozen
    /// entries an insertion sort is both shorter and correct.
    /// </para>
    /// </summary>
    static News()
    {
        for (int r = 0; r < Releases.Length; r++)
        {
            NewsEntry[] entries = Releases[r].Entries;

            for (int i = 1; i < entries.Length; i++)
            {
                NewsEntry moving = entries[i];
                int at = i;

                while (at > 0 && Before(moving, entries[at - 1]))
                {
                    entries[at] = entries[at - 1];
                    at--;
                }

                entries[at] = moving;
            }
        }
    }

    /// <summary>
    /// Whether one line sorts ahead of another. Kind first, because that is the heading it
    /// lands under; then the module, then the tab. Equal on all three means neither is
    /// before the other, and the order they were written in stands.
    /// </summary>
    private static bool Before(NewsEntry a, NewsEntry b)
    {
        if (a.Kind != b.Kind)
        {
            return a.Kind < b.Kind;
        }

        // A line that goes nowhere sorts last within its kind: it has no module to stand
        // with, and leading with one would break up the runs that have.
        if (a.Jumps != b.Jumps)
        {
            return a.Jumps;
        }

        // By the screen's own order, which is the order of the navigation rail. A reader who
        // has the window open already knows that order, and a second one invented here would
        // only be a second thing to learn.
        if (a.Screen != b.Screen)
        {
            return a.Screen < b.Screen;
        }

        return a.Tab < b.Tab;
    }

    /// <summary>The release at the top of the list, which is the one the card talks about.</summary>
    public static NewsRelease Latest => Releases[0];

    /// <summary>
    /// Whether there is a release the player has not looked at. Compared by string rather
    /// than parsed: a version is a name here, and a name either matches or it does not.
    /// </summary>
    public static bool HasUnseen(string? seenVersion) =>
        Releases.Length > 0 && !string.Equals(seenVersion, Latest.Version, System.StringComparison.Ordinal);
}
