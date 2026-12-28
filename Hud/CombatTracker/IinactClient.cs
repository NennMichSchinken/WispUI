using System;
using System.Collections.Generic;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;
using WispUI.Core;
using WispUI.Data;

namespace WispUI.Hud.CombatTracker;

/// <summary>
/// The line to IINACT: subscribes over Dalamud IPC, takes each "CombatData" push, and keeps
/// the fight in progress plus the ones already finished. Every network log line comes in on
/// the same subscription ("LogLine") and goes to <see cref="CombatLog"/>, which the meter's
/// details are built from.
/// <para>
/// Carried over from HamMeter, which is our own published plugin — so this is a move, not a
/// reimplementation, and the rule against copying foreign plugins does not apply. The IPC
/// handshake is the part of that plugin worth the most and the part nobody should have to
/// work out twice.
/// </para>
/// <para>
/// 🔴 The subscription endpoint carries OUR name, not the old plugin's. Both can be installed
/// at the same time — the old one is only retired once this module ships (spec §5) — and two
/// plugins registering the same IPC name is a collision, not a shared channel.
/// </para>
/// <para>
/// ⚠️ IINACT pushes on a background thread while the renderer reads on the frame thread, so
/// every field below is touched under the lock. Nothing here is called from a draw path:
/// the module takes one reading per frame in its collect step, the way the party snapshot
/// does (CLAUDE.md §7.2).
/// </para>
/// </summary>
internal sealed class IinactClient : IDisposable
{
    private const string SubscriptionEndpoint = "WispUI.SubscriptionReceiver";
    private const string ListeningEndpoint = "IINACT.Server.Listening";
    private const string SubscribeEndpoint = "IINACT.CreateSubscriber";
    private const string UnsubscribeEndpoint = "IINACT.Unsubscribe";
    private const string ProviderEditEndpoint = "IINACT.IpcProvider." + SubscriptionEndpoint;
    private const string SubscriptionMessage = "{\"call\":\"subscribe\",\"events\":[\"CombatData\",\"LogLine\"]}";
    internal const int MaxHistory = 50;

    private readonly ICallGateProvider<JObject, bool> m_receiver;

    private CombatEvent? m_lastCommitted;

    // Whether IINACT has reported a running fight since the last one was filed. A finished
    // fight is repeated every second, and this is what tells the repeat from another fight
    // with the same enemy and the same length, which used to be dropped as one (2026-12-28).
    private bool m_sawActive;

    // When the last push came in, and how long the running fight was then.
    private long m_lastPushMs;
    private double m_activeSeconds = -1d;
    private float m_activeDamage;
    private bool m_suppressing;
    private float m_suppressRefDamage;
    private CombatEvent? m_combined;
    private int m_combinedCount = -1;

    // IINACT pushes data on a background thread while the UI reads it on the render
    // thread, so every access to the fields below must go through this lock.
    private readonly object m_sync = new();
    private CombatEvent? m_current;
    private readonly List<CombatEvent> m_past = new();

    public bool Connected { get; private set; }

    /// <summary>The log lines, read into fights. Each fight IINACT reports carries its own (<see cref="CombatEvent.Log"/>).</summary>
    public CombatLog Log { get; } = new();

    public CombatEvent? Current
    {
        get
        {
            lock (m_sync)
            {
                return m_current;
            }
        }
    }

    public int PastCount
    {
        get
        {
            lock (m_sync)
            {
                return m_past.Count;
            }
        }
    }

    /// <summary>Where a finished fight stands in the history now, or -1 once it has dropped out.</summary>
    public int IndexOfPast(CombatEvent fight)
    {
        lock (m_sync)
        {
            return m_past.IndexOf(fight);
        }
    }

    public CombatEvent? GetPast(int index)
    {
        lock (m_sync)
        {
            return index >= 0 && index < m_past.Count ? m_past[index] : null;
        }
    }

    public List<CombatEvent> SnapshotPast()
    {
        lock (m_sync)
        {
            return new List<CombatEvent>(m_past);
        }
    }

    public IinactClient()
    {
        m_receiver = Services.PluginInterface.GetIpcProvider<JObject, bool>(SubscriptionEndpoint);
        m_receiver.RegisterFunc(this.ReceiveMessage);
    }

    public void Connect()
    {
        if (this.Connected)
        {
            return;
        }

        try
        {
            bool listening = Services.PluginInterface.GetIpcSubscriber<bool>(ListeningEndpoint).InvokeFunc();
            if (!listening)
            {
                return;
            }

            Services.PluginInterface.GetIpcSubscriber<string, bool>(SubscribeEndpoint).InvokeFunc(SubscriptionEndpoint);
            Services.PluginInterface
                .GetIpcSubscriber<JObject, bool>(ProviderEditEndpoint)
                .InvokeAction(JObject.Parse(SubscriptionMessage));

            this.Connected = true;
            Services.Log.Information("Combat tracker: connected to IINACT.");
        }
        catch (Exception)
        {
            // Half a subscription is taken back: the first call can work and the second fail,
            // and nothing later would, since Disconnect only ends a line that stands.
            this.Connected = false;
            Unsubscribe();
        }
    }

    private static void Unsubscribe()
    {
        try
        {
            Services.PluginInterface.GetIpcSubscriber<string, bool>(UnsubscribeEndpoint).InvokeFunc(SubscriptionEndpoint);
        }
        catch (Exception)
        {
            // IINACT is gone already, and the subscription with it.
        }
    }

    /// <summary>Whether IINACT answers at all, without subscribing to anything.</summary>
    public static bool Answers()
    {
        try
        {
            return Services.PluginInterface.GetIpcSubscriber<bool>(ListeningEndpoint).InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Ends the subscription, so nothing of a fight is read any more. Asked every tick while
    /// the tracker is off; without a line it does nothing.
    /// </summary>
    public void Disconnect()
    {
        if (!this.Connected)
        {
            return;
        }

        this.Connected = false;
        Unsubscribe();

        // A fight cut off half way would stand there as still running for good.
        lock (m_sync)
        {
            if (m_current is { Active: true })
            {
                m_current = null;
            }
        }

        this.Log.Close();
    }

    private bool ReceiveMessage(JObject data)
    {
        try
        {
            // Every network log line arrives here too, many per second in a pull, so it is
            // told apart before anything is deserialised.
            if (data.TryGetValue("type", out JToken? kind) && (string?)kind == "LogLine")
            {
                if (s_dumpLinesUntil != 0)
                {
                    SampleLogLine(data);
                }

                if (data["line"] is JArray line)
                {
                    this.Log.Feed(line);
                }

                return true;
            }

            if (s_dumpCombat)
            {
                s_dumpCombat = false;
                DumpCombatKeys(data);
            }

            CombatEvent? ev = data.ToObject<CombatEvent>();
            if (ev?.Encounter is null || ev.Combatants is null || ev.Combatants.Count == 0)
            {
                return true;
            }

            // All shared-state access happens under the lock (the UI reads these
            // same fields on the render thread).
            lock (m_sync)
            {
                if (m_suppressing)
                {
                    float dmg = Num.Parse(ev.Encounter.DamageRaw);
                    if (dmg + 1f < m_suppressRefDamage)
                    {
                        m_suppressing = false;
                    }
                    else
                    {
                        if (dmg > m_suppressRefDamage)
                        {
                            m_suppressRefDamage = dmg;
                        }

                        return true;
                    }
                }

                // The log lines of the same fight ride along: the open log while IINACT says the
                // fight runs, closed with it when IINACT closes it. A finished fight IINACT
                // repeats is the same one, and keeps the log it was closed with.
                long now = Environment.TickCount64;

                if (ev.Active)
                {
                    double seconds = Num.Parse(ev.Encounter.DurationSecondsRaw);
                    seconds = seconds > 0 ? seconds : CombatEvent.ParseDuration(ev.Encounter.Duration);
                    float damage = Num.Parse(ev.Encounter.DamageRaw);
                    bool fresh = StartedSince(seconds, m_activeSeconds, now - m_lastPushMs, damage + 1f < m_activeDamage);

                    // The last fight ended and this one began between two pushes, so IINACT
                    // never said "over". What it said last is filed as the finished fight.
                    if (fresh && m_current is { Active: true })
                    {
                        this.File(Finished(m_current));
                    }

                    ev.Log = this.Log.ForActive(seconds, fresh);
                    m_sawActive = true;
                    m_activeSeconds = seconds;
                    m_activeDamage = damage;
                }
                else if (!m_sawActive && ev.SameAs(m_lastCommitted))
                {
                    ev.Log = m_lastCommitted!.Log;
                }
                else
                {
                    ev.Log = this.Log.Close();
                    this.File(ev);
                    m_sawActive = false;
                    m_activeSeconds = -1d;
                }

                m_lastPushMs = now;
                m_current = ev;
            }

            return true;
        }
        catch (Exception ex)
        {
            Services.Log.Error(ex, "Combat tracker: could not read a combat push.");
            return false;
        }
    }

    /// <summary>Puts a finished fight into the history. Under the lock.</summary>
    private void File(CombatEvent fight)
    {
        m_past.Add(fight);
        m_lastCommitted = fight;
        m_combined = null;

        while (m_past.Count > MaxHistory)
        {
            m_past.RemoveAt(0);
        }
    }

    /// <summary>
    /// Whether a running fight is another one than the push before showed: shorter than that,
    /// and young enough to have started since. Shorter alone is not enough — IINACT shortens a
    /// fight that goes on when it takes somebody out of it again. After a long silence the new
    /// one can already be as long as the old one was; then less damage gives it away.
    /// </summary>
    internal static bool StartedSince(double seconds, double before, long sincePushMs, bool lessDamage) =>
        seconds <= (sincePushMs / 1000d) + 1d
        && (seconds + 1d < before || (lessDamage && before >= 0d && sincePushMs >= LongSilenceMs));

    /// <summary>IINACT reports every second; this much without a word is a gap a fight can hide in.</summary>
    private const long LongSilenceMs = 5_000;

    /// <summary>The last push of a fight, closed. IINACT names a fight only when it ends it, so the name comes from the log.</summary>
    private static CombatEvent Finished(CombatEvent last)
    {
        string name = last.Log?.BossName ?? string.Empty;

        if (name.Length > 0 && last.Encounter is not null)
        {
            last.Encounter.Title = name;
        }

        last.IsActive = "false";
        return last;
    }

    public CombatEvent? GetOverall()
    {
        lock (m_sync)
        {
            if (m_past.Count == 0)
            {
                return m_current;
            }

            if (m_combined is null || m_combinedCount != m_past.Count)
            {
                m_combined = CombatEvent.BuildOverall(m_past);
                m_combinedCount = m_past.Count;
            }

            return m_combined;
        }
    }

    /// <summary>
    /// Drops the line to IINACT after it went away, so the next start is subscribed to afresh
    /// rather than trusted to still be listening.
    /// </summary>
    public void Forget() => this.Connected = false;

    public void ClearData()
    {
        lock (m_sync)
        {
            // Start (or refresh) suppression based on what's currently showing. If nothing
            // is showing (e.g. a second reset while already cleared), keep the existing
            // suppression instead of turning it off.
            if (m_current?.Encounter is not null)
            {
                float refDamage = Num.Parse(m_current.Encounter.DamageRaw);
                if (refDamage > 0f)
                {
                    m_suppressing = true;
                    m_suppressRefDamage = refDamage;
                }
            }

            m_current = null;
            m_past.Clear();
            this.Log.Clear();
            m_lastCommitted = null;
            m_sawActive = false;
            m_activeSeconds = -1d;
            m_combined = null;
            m_combinedCount = -1;
        }
    }

    // ---- Diagnostic: "/wisp status" ------------------------------------------------------
    //
    // Asks the running IINACT what it actually sends, before the meter details are built on
    // it: the keys of one real CombatData push (are DirectHit / CritDirectHit / Parry / Block
    // there?) and a sample of the log lines the per-skill numbers will come from. Static,
    // because the command handler has no line to the meter, and a diagnostic is not worth
    // wiring one.

    private const int DumpSeconds = 40;

    // Line types worth seeing, and how many of each: 01 zone change, 03 add combatant (job,
    // owner of a pet), 04 remove combatant, 21/22 ability (single / multi target), 24 DoT/HoT
    // tick, 33 director (fight start / victory / wipe), 37 effect result (HP after a hit).
    // First run (2026-10-29, Dancer on a dummy) settled 21 and 37; 03 and 24 never came.
    private static readonly string[] DumpTypes = { "01", "03", "04", "21", "22", "24", "33", "37" };
    private static readonly int[] DumpBudget = { 3, 12, 4, 14, 6, 14, 6, 0 };

    private static volatile bool s_dumpCombat;
    private static long s_dumpLinesUntil;
    private static readonly int[] s_dumpLeft = new int[8];
    private static readonly Dictionary<string, int> s_dumpSeen = new();

    /// <summary>Starts a dump: the next CombatData push and <see cref="DumpSeconds"/> of log lines.</summary>
    public static void RequestDump()
    {
        lock (s_dumpSeen)
        {
            s_dumpSeen.Clear();
            Array.Copy(DumpBudget, s_dumpLeft, DumpBudget.Length);
        }

        s_dumpCombat = true;
        System.Threading.Interlocked.Exchange(ref s_dumpLinesUntil, Environment.TickCount64 + (DumpSeconds * 1000));
        Services.Log.Information(
            "Combat tracker dump: armed for {Seconds} s. Nothing below means IINACT sent nothing (not connected, or no fight).",
            DumpSeconds);
    }

    private static void DumpCombatKeys(JObject data)
    {
        if (data["Encounter"] is JObject encounter)
        {
            Services.Log.Information("Combat tracker dump: Encounter has {Count} keys.", encounter.Count);
            foreach (JProperty p in encounter.Properties())
            {
                Services.Log.Information("  Encounter.{Key} = {Value}", p.Name, p.Value.ToString());
            }
        }

        if (data["Combatant"] is not JObject combatants)
        {
            Services.Log.Information("Combat tracker dump: no Combatant block.");
            return;
        }

        int shown = 0;
        foreach (JProperty c in combatants.Properties())
        {
            if (c.Value is not JObject fields)
            {
                continue;
            }

            Services.Log.Information("Combat tracker dump: Combatant \"{Name}\" has {Count} keys.", c.Name, fields.Count);
            foreach (JProperty p in fields.Properties())
            {
                Services.Log.Information("  {Name}.{Key} = {Value}", c.Name, p.Name, p.Value.ToString());
            }

            if (++shown >= 2)
            {
                break;
            }
        }
    }

    private static void SampleLogLine(JObject data)
    {
        if (Environment.TickCount64 > System.Threading.Interlocked.Read(ref s_dumpLinesUntil))
        {
            System.Threading.Interlocked.Exchange(ref s_dumpLinesUntil, 0);
            lock (s_dumpSeen)
            {
                foreach (KeyValuePair<string, int> seen in s_dumpSeen)
                {
                    Services.Log.Information("Combat tracker dump: line type {Type} seen {Count}x.", seen.Key, seen.Value);
                }
            }

            Services.Log.Information("Combat tracker dump: done.");
            return;
        }

        string type = data["line"] is JArray line && line.Count > 0 ? (string?)line[0] ?? "?" : "?";
        bool show = false;

        lock (s_dumpSeen)
        {
            s_dumpSeen[type] = s_dumpSeen.TryGetValue(type, out int n) ? n + 1 : 1;

            int slot = Array.IndexOf(DumpTypes, type);
            if (slot >= 0 && s_dumpLeft[slot] > 0)
            {
                s_dumpLeft[slot]--;
                show = true;
            }
        }

        if (show)
        {
            Services.Log.Information("Combat tracker dump: line {Type}: {Raw}", type, (string?)data["rawLine"] ?? data.ToString(Newtonsoft.Json.Formatting.None));
        }
    }

    public void Dispose()
    {
        this.Disconnect();

        // Ours to take back: left registered, it keeps the unloaded plugin in memory.
        m_receiver.UnregisterFunc();
    }
}
