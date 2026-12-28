using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace WispUI.Data;

/// <summary>What one line of a skill list counts: an ability, or every tick over time together.</summary>
internal enum SkillKind
{
    Ability,
    DamageOverTime,
    HealOverTime,
}

/// <summary>One skill of one combatant in one fight.</summary>
internal sealed class SkillTotals
{
    public uint ActionId;
    public SkillKind Kind;
    public bool Heal;

    /// <summary>As the log line names it, in the client's language. Empty for a tick row.</summary>
    public string Name = string.Empty;

    public long Amount;
    public int Hits;
    public int Crits;
    public int DirectHits;
    public int CritDirectHits;
    public long MaxHit;
    public long OverHeal;
}

/// <summary>Everything one combatant did in one fight, by skill and by second.</summary>
internal sealed class ActorLog
{
    public uint Id;
    public string Name = string.Empty;
    public readonly Dictionary<uint, SkillTotals> Skills = new();
    public readonly List<float> Damage = new();
    public readonly List<float> Healing = new();

    /// <summary>A battle NPC: a pet, a summon — or an ally, which never resolves to an owner.</summary>
    public bool IsNpc => CombatLog.IsNpc(this.Id);
}

/// <summary>One fight as the log lines told it, matched to one of IINACT's encounters.</summary>
internal sealed class FightLog
{
    public FightLog(long startMs)
    {
        this.StartMs = startMs;
    }

    public long StartMs { get; }

    public readonly Dictionary<uint, ActorLog> Actors = new();

    /// <summary>The enemy with the most health that the party hit: the one the boss line follows.</summary>
    public uint BossId;
    public long BossMaxHp;
    public string BossName = string.Empty;

    /// <summary>The boss's health per second, as a share of its maximum.</summary>
    public readonly List<float> BossHp = new();
}

/// <summary>One hit or heal off a log line, until it is known which fight it belongs to.</summary>
internal readonly struct Hit
{
    public long At { get; init; }
    public uint Source { get; init; }
    public string? SourceName { get; init; }
    public uint Key { get; init; }
    public uint ActionId { get; init; }
    public string? ActionName { get; init; }
    public SkillKind Kind { get; init; }
    public bool Heal { get; init; }
    public long Amount { get; init; }
    public long OverHeal { get; init; }
    public bool Crit { get; init; }
    public bool Direct { get; init; }

    /// <summary>The battle NPC that was hit, for the boss line, or 0.</summary>
    public uint Enemy { get; init; }
    public string? EnemyName { get; init; }
    public long EnemyHp { get; init; }
    public long EnemyMaxHp { get; init; }
}

/// <summary>
/// Reads IINACT's network log lines into fights: per combatant, per skill, per second — what
/// the meter's details show and what IINACT's own fight data does not carry.
/// <para>
/// The line format (checked against a live dump, 2026-10-29, numbers matched against the
/// target's health): 21/22 = ability (2 source id, 3 name, 4 action id, 5 action name, 6
/// target id, 8–23 eight pairs of effect flags and value, 24/25 target HP before the hit and
/// its maximum); 24 = a tick (2 target, 4 "DoT"/"HoT", 6 amount, 7/8 target HP, 17 source);
/// 03 = a combatant appears (6 owner). Ids starting with 1 are players, with 4 battle NPCs.
/// A line can carry several hits and heals; 34/35 are the health of whoever used the ability.
/// The tick line names no skill — the game sends its status id as 0 — so ticks are one row.
/// </para>
/// <para>
/// ⚠️ Runs on IINACT's thread, many lines a second in a pull. Everything here is touched under
/// <see cref="Sync"/>, which the meter takes when it builds its details (about once a second),
/// never in a draw.
/// </para>
/// </summary>
internal sealed class CombatLog
{
    // Effect types in the low byte of a flag word.
    private const uint EffectDamage = 0x03;
    private const uint EffectHeal = 0x04;
    private const uint EffectBlocked = 0x05;
    private const uint EffectParried = 0x06;

    // Damage: crit and direct hit in the second byte. Heal: crit in the third byte (a crit
    // Cure III came as 200004). All three checked in live dumps, 2026-10-29.
    private const uint DamageCrit = 0x2000;
    private const uint DamageDirect = 0x4000;
    private const uint HealCrit = 0x200000;

    /// <summary>A damage value with this bit in its third byte carries a fourth byte above the first two.</summary>
    private const uint BigDamage = 0x4000;

    /// <summary>A value with this bit lands on whoever used the ability, not on its target.</summary>
    private const uint OnSource = 0x8000;

    /// <summary>Keys for the two tick rows, outside any action id.</summary>
    internal const uint KeyDamageOverTime = 0x7FFF_FFF0;
    internal const uint KeyHealOverTime = 0xFFFF_FFF0;

    /// <summary>Above every action id, to keep a skill's heal apart from its damage.</summary>
    private const uint HealKeyBit = 0x8000_0000;

    /// <summary>Two hours. A fight longer than that keeps its numbers, not its curve.</summary>
    private const int MaxSeconds = 7200;

    /// <summary>
    /// How far before its reported start a new fight still takes hits, in milliseconds: the
    /// reported length is in whole seconds and a line takes a moment to arrive.
    /// </summary>
    private const long StartSlackMs = 2_000;

    /// <summary>
    /// How many hits wait at most. A full Frontline brings a few thousand in the half minute
    /// IINACT can stay silent; past that nobody is asking for them.
    /// </summary>
    private const int MaxWaiting = 8_000;

    /// <summary>
    /// What has come in since IINACT last reported. A line cannot be put down to a fight when
    /// it arrives: IINACT ends one and starts the next between two reports, and says nothing
    /// at all while no ally has done anything yet. Counted on arrival, half a minute of a new
    /// fight went to the old one and was then thrown away (2026-12-28).
    /// </summary>
    private readonly List<Hit> m_waiting = new();

    private FightLog? m_open;

    public object Sync { get; } = new();

    /// <summary>Pet → owner, from the log's own lines or from the game's objects. Kept across fights.</summary>
    public Dictionary<uint, uint> Owners { get; } = new();

    public static bool IsPlayer(uint id) => (id >> 28) == 1;

    public static bool IsNpc(uint id) => (id >> 28) == 4;

    /// <summary>The fight in progress, if a line has opened one. Read under <see cref="Sync"/>.</summary>
    public FightLog? Open => m_open;

    /// <summary>Takes one line. Called on IINACT's thread.</summary>
    public void Feed(JArray line)
    {
        if (line.Count == 0)
        {
            return;
        }

        string? type = (string?)line[0];

        lock (this.Sync)
        {
            switch (type)
            {
                case "21":
                case "22":
                    this.Ability(line);
                    break;
                case "24":
                    this.Tick(line);
                    break;
                case "03":
                    this.Appear(line);
                    break;
            }
        }
    }

    /// <summary>
    /// The log for a fight IINACT reports as running, <paramref name="seconds"/> long, with
    /// everything that waited counted into it. When <paramref name="fresh"/> says this is
    /// another fight than the last one reported, what came before its start still goes to
    /// the old one.
    /// </summary>
    public FightLog ForActive(double seconds, bool fresh)
    {
        lock (this.Sync)
        {
            if (m_open is null || fresh)
            {
                this.StartNew(seconds);
            }

            this.CountWaiting(m_waiting.Count);
            return m_open!;
        }
    }

    private void StartNew(double seconds)
    {
        // IINACT's length runs from the first hit to the last, so it is laid back from the
        // last hit and not from now.
        long last = Environment.TickCount64;

        for (int i = m_waiting.Count - 1; i >= 0; i--)
        {
            if (!m_waiting[i].Heal)
            {
                last = m_waiting[i].At;
                break;
            }
        }

        long earliest = last - (long)(seconds * 1000d) - StartSlackMs;
        int first = 0;

        // The fight starts on a hit. A heal or a tick of one before it is not part of it.
        while (first < m_waiting.Count && (m_waiting[first].Heal || m_waiting[first].At < earliest))
        {
            first++;
        }

        if (m_open is not null)
        {
            this.CountWaiting(first);
        }
        else
        {
            m_waiting.RemoveRange(0, first);
        }

        m_open = new FightLog(m_waiting.Count > 0 ? m_waiting[0].At : last - (long)(seconds * 1000d));
    }

    /// <summary>Counts the first <paramref name="count"/> waiting hits into the open fight.</summary>
    private void CountWaiting(int count)
    {
        for (int i = 0; i < count; i++)
        {
            this.Count(m_waiting[i]);
        }

        m_waiting.RemoveRange(0, count);
    }

    private void Wait(in Hit hit)
    {
        if (m_waiting.Count >= MaxWaiting)
        {
            m_waiting.RemoveRange(0, MaxWaiting / 2);
        }

        m_waiting.Add(hit);
    }

    /// <summary>Closes the fight in progress, for IINACT has closed its encounter.</summary>
    public FightLog? Close()
    {
        lock (this.Sync)
        {
            if (m_open is null)
            {
                return null;
            }

            this.CountWaiting(m_waiting.Count);
            FightLog closed = m_open;
            m_open = null;
            return closed;
        }
    }

    public void Clear()
    {
        lock (this.Sync)
        {
            m_open = null;
            m_waiting.Clear();
        }
    }

    /// <summary>
    /// One ability line. All eight effects are read, not only the first: a double shot lands
    /// two hits in one line, and an attack that heals carries the hit and the heal side by
    /// side. Stopping at the first lost every second hit and every such heal (2026-12-28,
    /// found by comparing recorded fights with IINACT's own totals).
    /// </summary>
    private void Ability(JArray line)
    {
        if (line.Count < 26)
        {
            return;
        }

        uint source = Hex(line[2]);
        uint target = Hex(line[6]);

        if (!(IsPlayer(source) || IsNpc(source)))
        {
            return;
        }

        long now = Environment.TickCount64;
        uint actionId = Hex(line[4]);

        for (int pair = 0; pair < 8; pair++)
        {
            uint flags = Hex(line[8 + (pair * 2)]);
            uint effect = flags & 0xFF;

            if (effect is not (EffectDamage or EffectHeal or EffectBlocked or EffectParried))
            {
                continue;
            }

            uint value = Hex(line[9 + (pair * 2)]);
            long amount = Amount(value);

            if (effect == EffectHeal)
            {
                // A heal that comes with an attack lands on the attacker, not on the target.
                bool onSelf = (value & OnSource) != 0;

                if (!IsPlayer(onSelf ? source : target))
                {
                    continue;
                }

                long hurtHp = onSelf ? (line.Count > 35 ? Dec(line[34]) : 0) : Dec(line[24]);
                long hurtMax = onSelf ? (line.Count > 35 ? Dec(line[35]) : 0) : Dec(line[25]);
                this.Wait(new Hit
                {
                    At = now,
                    Source = source,
                    SourceName = (string?)line[3],
                    Key = actionId | HealKeyBit,
                    ActionId = actionId,
                    ActionName = (string?)line[5],
                    Kind = SkillKind.Ability,
                    Heal = true,
                    Amount = amount,
                    Crit = (flags & HealCrit) != 0,
                    OverHeal = Overheal(amount, hurtHp, hurtMax),
                });
                continue;
            }

            // Damage marked as landing on the attacker is counted too, as IINACT does: leaving
            // it out put the skills below the meter's own total.
            if (!this.CountsAsDamage(source, target))
            {
                continue;
            }

            bool onEnemy = IsNpc(target) && (value & OnSource) == 0;
            this.Wait(new Hit
            {
                At = now,
                Source = source,
                SourceName = (string?)line[3],
                Key = actionId,
                ActionId = actionId,
                ActionName = (string?)line[5],
                Kind = SkillKind.Ability,
                Amount = amount,
                Crit = (flags & DamageCrit) != 0,
                Direct = (flags & DamageDirect) != 0,
                Enemy = onEnemy ? target : 0u,
                EnemyName = onEnemy ? (string?)line[7] : null,
                EnemyHp = Dec(line[24]) - amount,
                EnemyMaxHp = Dec(line[25]),
            });
        }
    }

    /// <summary>
    /// Whether a hit is one the meter's players dealt. Anything on a battle NPC is; on a
    /// player only what another player did, which is PvP. An enemy hitting a player is damage
    /// taken. 🔴 An owner does not make it a pet: enemies called for one player carry that
    /// player as owner, so an owned one counts against players in PvP areas only.
    /// </summary>
    private bool CountsAsDamage(uint source, uint target)
    {
        if (source == target)
        {
            return false;
        }

        return IsNpc(target) || (IsPlayer(target) && (IsPlayer(source) || (this.Pvp && this.Owners.ContainsKey(source))));
    }

    /// <summary>Whether this is a PvP area. Set from the framework tick, read by the line thread.</summary>
    public volatile bool Pvp;

    private void Tick(JArray line)
    {
        if (line.Count < 19)
        {
            return;
        }

        uint target = Hex(line[2]);
        uint source = Hex(line[17]);
        long amount = Hex(line[6]);
        long hp = Dec(line[7]);
        long maxHp = Dec(line[8]);
        bool heal = string.Equals((string?)line[4], "HoT", StringComparison.Ordinal);

        if (!(IsPlayer(source) || IsNpc(source)))
        {
            return;
        }

        if (heal)
        {
            if (!IsPlayer(target))
            {
                return;
            }

            this.Wait(new Hit
            {
                At = Environment.TickCount64,
                Source = source,
                SourceName = (string?)line[18],
                Key = KeyHealOverTime,
                Kind = SkillKind.HealOverTime,
                Heal = true,
                Amount = amount,
                OverHeal = Overheal(amount, hp, maxHp),
            });
            return;
        }

        if (!this.CountsAsDamage(source, target))
        {
            return;
        }

        this.Wait(new Hit
        {
            At = Environment.TickCount64,
            Source = source,
            SourceName = (string?)line[18],
            Key = KeyDamageOverTime,
            Kind = SkillKind.DamageOverTime,
            Amount = amount,
            Enemy = IsNpc(target) ? target : 0u,
            EnemyName = (string?)line[3],
            EnemyHp = hp - amount,
            EnemyMaxHp = maxHp,
        });
    }

    private void Appear(JArray line)
    {
        if (line.Count < 7)
        {
            return;
        }

        uint id = Hex(line[2]);
        uint owner = Hex(line[6]);

        if (IsNpc(id) && IsPlayer(owner))
        {
            this.Owners[id] = owner;
        }
    }

    /// <summary>Counts one hit or heal into the open fight.</summary>
    private void Count(in Hit hit)
    {
        FightLog fight = m_open!;

        if (!fight.Actors.TryGetValue(hit.Source, out ActorLog? actor))
        {
            actor = new ActorLog { Id = hit.Source, Name = hit.SourceName ?? string.Empty };
            fight.Actors[hit.Source] = actor;
        }
        else if (actor.Name.Length == 0 && hit.SourceName is { Length: > 0 } name)
        {
            // Now and then a line leaves the name out. When that was somebody's first, they
            // stayed nameless and their details empty for the whole fight (2026-12-28).
            actor.Name = name;
        }

        if (!actor.Skills.TryGetValue(hit.Key, out SkillTotals? skill))
        {
            skill = new SkillTotals { ActionId = hit.ActionId, Kind = hit.Kind, Heal = hit.Heal, Name = hit.ActionName ?? string.Empty };
            actor.Skills[hit.Key] = skill;
        }

        skill.Amount += hit.Amount;
        skill.OverHeal += hit.OverHeal;
        skill.Hits++;
        skill.MaxHit = Math.Max(skill.MaxHit, hit.Amount);

        if (hit.Crit && hit.Direct)
        {
            skill.CritDirectHits++;
        }

        if (hit.Crit)
        {
            skill.Crits++;
        }

        if (hit.Direct)
        {
            skill.DirectHits++;
        }

        long second = (hit.At - fight.StartMs) / 1000;

        if (second < 0 || second >= MaxSeconds)
        {
            return;
        }

        List<float> series = hit.Heal ? actor.Healing : actor.Damage;
        Grow(series, (int)second, 0f);
        series[(int)second] += hit.Amount;

        if (hit.Enemy != 0u)
        {
            Boss(fight, hit.Enemy, hit.EnemyName, hit.EnemyHp, hit.EnemyMaxHp, (int)second);
        }
    }

    private static void Boss(FightLog fight, uint target, string? name, long hpAfter, long maxHp, int second)
    {
        if (maxHp <= 0)
        {
            return;
        }

        // A bigger enemy takes the line over, and its curve starts from where it is now.
        if (maxHp > fight.BossMaxHp)
        {
            fight.BossId = target;
            fight.BossMaxHp = maxHp;
            fight.BossName = name ?? string.Empty;
            fight.BossHp.Clear();
        }

        if (target != fight.BossId)
        {
            return;
        }

        float share = Math.Clamp((float)hpAfter / maxHp, 0f, 1f);

        // Seconds without a hit on it keep the last reading, so the line steps rather than drops.
        float last = fight.BossHp.Count > 0 ? fight.BossHp[^1] : share;
        Grow(fight.BossHp, second, last);
        fight.BossHp[second] = share;
    }

    private static void Grow(List<float> series, int index, float fill)
    {
        while (series.Count <= index)
        {
            series.Add(fill);
        }
    }

    private static long Overheal(long amount, long hp, long maxHp) =>
        maxHp > 0 ? Math.Max(0, amount - Math.Max(0, maxHp - hp)) : 0;

    /// <summary>
    /// The amount in an effect's value word AABBCCDD: AABB, or DDAABB when CC carries the big
    /// flag. The small form checked against the target's health, the big one against a crit
    /// Glare III: 4F3C4001 = 0x014F3C = 85,820 (both 2026-10-29).
    /// </summary>
    private static long Amount(uint value)
    {
        uint a = (value >> 24) & 0xFF;
        uint b = (value >> 16) & 0xFF;
        uint d = value & 0xFF;

        return (value & BigDamage) != 0 ? (d << 16) | (a << 8) | b : (a << 8) | b;
    }

    private static uint Hex(JToken token) =>
        uint.TryParse((string?)token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? v : 0u;

    private static long Dec(JToken token) =>
        long.TryParse((string?)token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0L;
}
