using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using WispUI.Core;
using WispUI.Localization;
using WispUI.Style;

namespace WispUI.Hud.QualityOfLife;

/// <summary>
/// The slide window on the game's own cast bar: the last stretch of a cast, during which the
/// player can already move and the cast still goes through.
/// <para>
/// Drawn ON the game's bar rather than as a bar of our own. The game's cast bar is fine; what
/// it does not say is when moving stops costing the cast, and that is all this adds.
/// </para>
/// <para>
/// Two states (Florian, 2026-09-25, variant C of three): one colour while the cast is still
/// the player's to lose, another the moment the server has taken it. The switch is the game's
/// own statement (see <see cref="NativeUi.ReadOwnCast"/>), so it comes earlier on a good
/// connection and later on a bad one — which a fixed half-second mark cannot say.
/// </para>
/// <para>
/// Only casts that standing still matters for wear it (Florian, 2026-12-28, after a machinist's
/// shot that is fired on the run stayed red to the end). A mount or an item gets none either:
/// the server never says when it has taken one, and no mark is better than a wrong one.
/// </para>
/// <para>
/// 🔴 The window is a node inside the game's own cast bar, wearing the bar's own gauge art
/// (Florian, 2026-09-25). Three drawn rectangles each missed the rounded rim; the art drawn
/// by ImGui fitted but could only be tinted darker than its colour. A node is drawn by the
/// game's renderer, which can also add colour, and it sits in the game's layers like the bar.
/// All of that lives in <see cref="NativeUi.UpdateSlideWindow"/>; this class only decides
/// what the node should say, right before the cast bar draws.
/// </para>
/// </summary>
internal sealed class SlidecastElement : HudElement, IDisposable
{
    private const string CastBarAddon = "_CastBar";

    /// <summary>
    /// The two player skills with a cast that are made to be fired while walking, both PvP:
    /// Powerful Shot and Blast Charge. The only ranged weaponskills with a cast time in the
    /// game's data (looked up 2026-12-28); anything new is caught by <see cref="WalkedThrough"/>.
    /// </summary>
    private const uint PowerfulShot = 29391u;
    private const uint BlastCharge = 29402u;

    /// <summary>How much of a new measurement goes into where the window starts.</summary>
    private const float LeadShare = 0.3f;

    private readonly Configuration m_config;

    // The cast on the bar: which one, whether it is worth a window, and since when it has been
    // walked through.
    private uint m_sequence;
    private float m_elapsed;
    private bool m_unanswerable;
    private bool m_wasTaken;
    private bool m_walked;
    private float m_walkFrom = -1f;

    /// <summary>
    /// How long before the end the server's word has been arriving, over the last casts. The
    /// rule is half a second, but the word needs its way here, so a window drawn at half a
    /// second stayed red for its first tenth. Kept for a whole cast: it never moves during one.
    /// </summary>
    private float m_measured = Tokens.Metric.SlideSeconds;
    private float m_lead = Tokens.Metric.SlideSeconds;

    public SlidecastElement(Configuration config)
    {
        m_config = config;

        // The game's thread, right before the cast bar draws — the only time the node may be
        // touched — and right before the cast bar is torn down, when it must come out.
        Services.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, CastBarAddon, this.OnCastBarDraw);
        Services.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, CastBarAddon, this.OnCastBarGone);
    }

    public override string Name => Strings.GroupSlidecast;

    public override bool Enabled => m_config.QualityOfLife.SlidecastEnabled;

    /// <summary>Nothing for the HUD pass: the game draws the window as part of its own bar.</summary>
    public override bool HasAnythingToDraw => false;

    public override void Collect()
    {
    }

    public override void Draw(ImDrawListPtr dl)
    {
    }

    /// <summary>
    /// Unhooks and takes the node out. Dalamud disposes a plugin on the game's thread, which
    /// is the thread the node may be touched on; anywhere else it is left to the game.
    /// </summary>
    public void Dispose()
    {
        Services.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, CastBarAddon, this.OnCastBarDraw);
        Services.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, CastBarAddon, this.OnCastBarGone);

        if (Services.Framework.IsInFrameworkUpdateThread)
        {
            NativeUi.RemoveSlideWindow();
        }
    }

    private void OnCastBarDraw(AddonEvent type, AddonArgs args)
    {
        // Switched off: the node comes out rather than hiding, so a player who never wants
        // it has nothing of ours in the game's tree.
        if (!this.Enabled)
        {
            NativeUi.RemoveSlideWindow();
            return;
        }

        bool casting = NativeUi.ReadOwnCast(out float elapsed, out float total, out bool taken, out uint sequence, out uint action);
        float left = total - elapsed;

        if (!casting)
        {
            m_sequence = 0u;
        }
        else
        {
            this.Follow(sequence, elapsed, left, ref taken);
            casting = sequence != 0u
                && action is not (0u or PowerfulShot or BlastCharge)
                && !m_unanswerable
                && !m_walked;
        }

        Configuration.QualityOfLifeConfig cfg = m_config.QualityOfLife;

        NativeUi.UpdateSlideWindow(
            args.Addon.Address,
            casting,
            SlideStart(total, m_lead),
            taken && cfg.SlidecastFill,
            taken ? cfg.SlidecastReadyColour : cfg.SlidecastWaitColour,
            Tokens.Col.Faded(cfg.SlidecastReadyColour, Tokens.Metric.SlideReadyAlpha));
    }

    private void OnCastBarGone(AddonEvent type, AddonArgs args) => NativeUi.ForgetSlideWindow(args.Addon.Address);

    /// <summary>
    /// Where the window starts, as a share of the bar. A cast shorter than the window is all
    /// window, and that is true: it can be moved out of from the start.
    /// </summary>
    private static float SlideStart(float total, float lead) =>
        total > 0f ? MathF.Max(0f, 1f - (lead / total)) : 1f;

    /// <summary>Keeps up with the cast on the bar: whether it can be judged, and what it teaches.</summary>
    private void Follow(uint sequence, float elapsed, float left, ref bool taken)
    {
        // A lower time than before is a new cast too, even one that kept the old number.
        bool fresh = sequence != m_sequence || elapsed < m_elapsed;
        m_elapsed = elapsed;

        if (fresh)
        {
            m_sequence = sequence;
            m_lead = m_measured;
            m_wasTaken = false;
            m_walked = false;
            m_walkFrom = -1f;

            // Taken before it has properly begun: the numbers are left over from the cast
            // before, so this one will not get an answer of its own.
            m_unanswerable = taken && left > Tokens.Metric.SlideEarliest;
        }

        taken &= left <= Tokens.Metric.SlideEarliest;

        if (taken && !m_wasTaken && !m_unanswerable)
        {
            m_measured += (Math.Clamp(left, 0f, Tokens.Metric.SlideSeconds) - m_measured) * LeadShare;
        }

        m_wasTaken = taken;
        // Not in the last stretch: setting off a moment early on a slow line is not proof of
        // anything, and the mark would be gone just when it should turn.
        m_walked |= this.WalkedThrough(elapsed) && left > Tokens.Metric.SlideEarliest;
    }

    /// <summary>
    /// Whether the player has been walking for a moment and the cast is still running. Then
    /// this one allows it, whatever it is, and there is nothing to warn about. A moment,
    /// because the last step before standing still reaches into the start of most casts.
    /// </summary>
    private bool WalkedThrough(float elapsed)
    {
        if (!NativeUi.PlayerMoving())
        {
            m_walkFrom = -1f;
            return false;
        }

        if (m_walkFrom < 0f)
        {
            m_walkFrom = elapsed;
        }

        return elapsed - m_walkFrom >= Tokens.Metric.SlideWalkSeconds;
    }
}
