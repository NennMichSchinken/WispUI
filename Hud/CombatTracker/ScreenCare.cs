using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace WispUI.Hud.CombatTracker;

/// <summary>
/// Keeps the meter from burning into an OLED screen (Florian, 2026-12-28): out of combat
/// and outside a duty it goes dark by itself, and all the time it wanders by a pixel a
/// minute, so neither its light nor its sharp edges stay on the same pixels for an evening.
/// <para>
/// 🔴 Nothing in here may jump. The dark comes over seconds and goes again over most
/// of one, along a curve that is flat at both ends, and turning round half-way carries on
/// from the brightness it had — a meter that flashes awake is worse than one that stays lit.
/// </para>
/// </summary>
internal sealed class ScreenCare
{
    /// <summary>How long nothing has to happen before it starts to darken.</summary>
    private const float WaitSeconds = 10f;

    private const float DarkenSeconds = 6f;
    private const float WakeSeconds = 0.8f;

    /// <summary>
    /// The colour value at rest. The light a pixel gives off falls faster than its value, so
    /// this is about a seventh of the light while the numbers are still readable.
    /// </summary>
    private const float RestLevel = 0.4f;

    /// <summary>A frame that took longer counts as this, so a loading hitch is not a jump.</summary>
    private const float LongestFrame = 0.03f;

    private const long StepMs = 60_000;

    /// <summary>How far it wanders to either side, in screen pixels.</summary>
    private const int Reach = 4;

    private float m_idle;
    private float m_rest;

    /// <summary>What every colour is multiplied by in this frame: 1 is untouched.</summary>
    public float Level { get; private set; } = 1f;

    /// <summary>Moves the brightness on by one frame.</summary>
    public void Advance(bool enabled, bool awake, float delta)
    {
        delta = Math.Clamp(delta, 0f, LongestFrame);

        if (!enabled || awake)
        {
            m_idle = 0f;
            m_rest = MathF.Max(0f, m_rest - (delta / WakeSeconds));
        }
        else if (m_idle < WaitSeconds)
        {
            m_idle += delta;
        }
        else
        {
            m_rest = MathF.Min(1f, m_rest + (delta / DarkenSeconds));
        }

        float eased = m_rest * m_rest * (3f - (2f * m_rest));
        this.Level = 1f - (eased * (1f - RestLevel));
    }

    /// <summary>
    /// How far from its place the meter stands right now, in whole pixels. Two walks of
    /// different length, so it takes hours until a spot comes round again.
    /// </summary>
    public static Vector2 Wander(long nowMs)
    {
        long step = nowMs / StepMs;
        return new Vector2(Walk(step, Reach), Walk(step / 2, Reach - 1));
    }

    /// <summary>Back and forth between -reach and +reach, one at a time, starting in the middle.</summary>
    internal static int Walk(long step, int reach)
    {
        int period = reach * 4;
        int at = (int)((step + reach) % period);
        return at <= reach * 2 ? at - reach : (reach * 3) - at;
    }

    /// <summary>
    /// Darkens everything a draw list holds so far. The colours themselves, not a dark sheet
    /// on top: the shape, the rim and how much of the world shows through stay as they are.
    /// </summary>
    public unsafe void Darken(ImDrawListPtr dl)
    {
        if (this.Level >= 1f)
        {
            return;
        }

        uint level = (uint)(this.Level * 256f);
        int count = dl.VtxBuffer.Size;
        ImDrawVert* vertex = dl.VtxBuffer.Data;

        for (int i = 0; i < count; i++, vertex++)
        {
            uint colour = vertex->Col;
            uint redBlue = (((colour & 0x00FF00FFu) * level) >> 8) & 0x00FF00FFu;
            uint green = (((colour & 0x0000FF00u) * level) >> 8) & 0x0000FF00u;
            vertex->Col = (colour & 0xFF000000u) | redBlue | green;
        }
    }
}
