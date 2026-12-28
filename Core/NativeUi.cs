using System;
using System.Numerics;
using Dalamud.Game.NativeWrapper;
using WispUI.Style;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;

namespace WispUI.Core;

/// <summary>
/// Everything WispUI says to the game's own interface, in one place.
/// <para>
/// This is the only file in the suite that reaches into the game's structures, and it stays
/// that way on purpose: when a patch moves one of them, the fix is here and nowhere else
/// (CLAUDE.md §7.7). Every call checks for nothing rather than trusting a pointer, because a
/// structure that has moved gives a null, not an exception.
/// </para>
/// </summary>
internal static class NativeUi
{
    /// <summary>
    /// Whether anything of ours wants the game to keep drawing its own pointer this frame,
    /// and what we last told Dalamud.
    /// <para>
    /// One switch, shared by everything running in the game, so it gets exactly one writer.
    /// The settings window and the party frames both sit under the mouse at times, and two
    /// of them writing it directly is how a pointer gets left the way the last one wanted it.
    /// </para>
    /// </summary>
    private static bool s_gameCursorWanted;
    private static bool s_gameCursorHeld;

    /// <summary>
    /// Says, while drawing, that the pointer over this thing should stay the game's own.
    /// Anything the mouse can be over says it; the frame settles it once at the end.
    /// </summary>
    public static void KeepGameCursor() => s_gameCursorWanted = true;

    /// <summary>
    /// Called once at the end of the frame, after everything has had its say. Writes only on
    /// a change, so the common case costs a comparison.
    /// </summary>
    public static void SettleCursor()
    {
        bool ours = s_gameCursorWanted;
        s_gameCursorWanted = false;

        if (ours != s_gameCursorHeld)
        {
            s_gameCursorHeld = ours;

            // Off while it is ours: with it on, Dalamud holds the game's pointer back and puts
            // a Windows one in its place, and the shape we set would never reach the screen.
            Services.PluginInterface.UiBuilder.OverrideGameCursor = !ours;
        }

        if (ours)
        {
            // The shape comes last, after every window and every HUD element has had its say,
            // so it is what the thing under the mouse asked for on this frame rather than on
            // the one before. The game picks its own shape earlier, which is what makes this
            // the later word.
            FollowCursor(ImGui.GetMouseCursor());
        }
    }

    /// <summary>
    /// Hands the pointer back for good. Called when the plugin goes away: the switch is shared
    /// by everything in the game and must never be left lying the way we wanted it.
    /// </summary>
    public static void ReleaseCursor()
    {
        s_gameCursorWanted = false;

        if (s_gameCursorHeld)
        {
            s_gameCursorHeld = false;
            Services.PluginInterface.UiBuilder.OverrideGameCursor = true;
        }
    }

    /// <summary>
    /// Sets the game's own pointer to match what ImGui asked for this frame.
    /// <para>
    /// The game keeps a cursor with a set of shapes — an arrow, a hand for something
    /// clickable, a bar for text — and picks one each frame from whatever is under the mouse.
    /// Rather than paint a pointer of our own beside it, we set its shape: the pointer over a
    /// WispUI button is then the same pointer the player sees everywhere else in the game,
    /// which is the whole reason to do it this way (Florian, 2026-09-12).
    /// </para>
    /// <para>
    /// Called after everything has drawn, so it carries what the control under the mouse asked
    /// for rather than what the frame before wanted. The game chooses its own shape earlier in
    /// the frame, which is what makes this the later word.
    /// </para>
    /// </summary>
    public static unsafe void FollowCursor(ImGuiMouseCursor cursor)
    {
        AtkStage* stage = AtkStage.Instance();
        if (stage is null)
        {
            return;
        }

        stage->AtkCursor.SetCursorType(Shape(cursor), true);
    }

    /// <summary>
    /// Whether the game is showing its pointer at all — off after a while of no movement if the
    /// player asked for that; anything drawn round the pointer should go with it.
    /// <para>
    /// 🔴 Turning the camera with a held mouse button does NOT clear <c>IsVisible</c> (seen
    /// in-game 2026-10-16: the ring stayed). Florian is fine with that, so nothing else is
    /// asked. True when the stage cannot be read, so a ring is shown rather than lost.
    /// </para>
    /// </summary>
    public static unsafe bool GameCursorShown()
    {
        AtkStage* stage = AtkStage.Instance();
        if (stage is null)
        {
            return true;
        }

        return stage->AtkCursor.IsVisible && !stage->AtkCursor.IsAutoHidden;
    }

    /// <summary>
    /// Where the pointer is right now, in ImGui's coordinates — asked of Windows at the moment
    /// of drawing rather than taken from ImGui.
    /// <para>
    /// 🔴 ImGui's mouse position comes from the window messages the game pumps at the START of
    /// its frame, and ImGui draws at the END of it, right before the frame is presented. The
    /// pointer itself is drawn by Windows and never waits for a frame. Anything drawn round it
    /// from ImGui's position therefore trails it by the game's frame time plus the GPU queue
    /// (Florian, 2026-10-16: the ring "swings after" the pointer). Asking Windows here takes
    /// away the first part. The second part is the display path and no plugin can take it away.
    /// </para>
    /// <para>
    /// The same conversion Dalamud's own input handler makes: client coordinates for a single
    /// viewport, screen coordinates when multi-monitor windows are on.
    /// </para>
    /// </summary>
    /// <returns>False when Windows could not say, and the caller should keep ImGui's.</returns>
    public static bool CursorNow(out Vector2 position)
    {
        position = default;
        if (!GetCursorPos(out Point point))
        {
            return false;
        }

        if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0)
        {
            nint window = Services.PluginInterface.UiBuilder.WindowHandlePtr;
            if (window == 0 || !ScreenToClient(window, ref point))
            {
                return false;
            }
        }

        position = new Vector2(point.X, point.Y);
        return true;
    }

    private struct Point
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ScreenToClient(nint window, ref Point point);

    /// <summary>
    /// One member of the game's own party list, as far as the frames need to care.
    /// <para>
    /// Two numbers, and they are not the same number. <see cref="Row"/> is where the game
    /// draws this member — the order the player set up in their own settings, sorted by role
    /// or not. <see cref="HudIndex"/> is where they sit in the agent's own array, which always
    /// begins with the local player whatever the list looks like on screen.
    /// </para>
    /// </summary>
    internal struct HudPartyMemberInfo
    {
        public uint EntityId;

        /// <summary>Survives the member not being loaded, which an entity id does not.</summary>
        public ulong ContentId;

        /// <summary>Place in the agent's array. The number the context menu call asks for.</summary>
        public int HudIndex;

        /// <summary>Which row of the game's own party list this member is drawn on, from zero.</summary>
        public int Row;
    }

    /// <summary>As many members as the agent keeps room for. A full party plus trust slots.</summary>
    public const int HudPartyCapacity = 10;

    /// <summary>
    /// Reads the game's own party list order — who it shows, and in which row.
    /// <para>
    /// 🔴 This is why WispUI has no sorting option of its own. FFXIV already lets the player
    /// sort their party list by role and order the jobs inside each role
    /// (<c>PartyListSortTypeTank</c> and friends, plus the role sort window). Reading the
    /// finished order instead of the settings behind it means the frames follow every one of
    /// those choices without a single switch of ours, and can never disagree with the list
    /// they replace (Florian, 2026-09-13: "dann sparen wir uns die Option").
    /// </para>
    /// <para>
    /// 🔴 The agent's array is not the display order. Its own remark says the local player is
    /// always first in it and their real place is in <c>Index</c> — so the row is read from
    /// there, and the array position is kept only because that is what the context menu call
    /// wants.
    /// </para>
    /// </summary>
    /// <returns>How many entries of <paramref name="into"/> were filled. Zero means the game
    /// has nothing to say right now, and the caller should fall back to the party list's own
    /// order rather than draw nothing.</returns>
    public static unsafe int ReadPartyOrder(Span<HudPartyMemberInfo> into)
    {
        AgentHUD* hud = AgentHUD.Instance();
        if (hud is null)
        {
            return 0;
        }

        int count = hud->PartyMemberCount;
        Span<HudPartyMember> members = hud->PartyMembers;

        if (count > members.Length)
        {
            count = members.Length;
        }

        if (count > into.Length)
        {
            count = into.Length;
        }

        for (int i = 0; i < count; i++)
        {
            ref HudPartyMember member = ref members[i];

            into[i].EntityId = member.EntityId;
            into[i].ContentId = member.ContentId;
            into[i].HudIndex = i;
            into[i].Row = member.Index;
        }

        return count < 0 ? 0 : count;
    }

    /// <summary>
    /// The world object for somebody, by entity id, or zero when the game has not loaded them.
    /// <para>
    /// 🔴 This is what makes an effect's remaining time run smoothly. The copy of somebody's
    /// effects that lives on the party structure is refreshed from the network, so the seconds
    /// on it arrive in steps; the object in the world counts its own down every frame. Same
    /// numbers, one of them is just stale between packets (Florian, 2026-09-22: "the sweep is
    /// laggy and jumps, and the time left does not run down cleanly").
    /// </para>
    /// <para>
    /// The game's own binary search over its entity-id-sorted list, not a walk of the object
    /// table: this runs once per member per frame, and Dalamud's search both walks linearly
    /// and wraps what it finds in a fresh object (CLAUDE.md §7.1).
    /// </para>
    /// </summary>
    public static unsafe nint FindByEntityId(uint entityId)
    {
        if (entityId == 0 || entityId == NoObject)
        {
            return 0;
        }

        var manager = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance();

        if (manager is null)
        {
            return 0;
        }

        return (nint)manager->Objects.GetObjectByEntityId(entityId);
    }

    /// <summary>
    /// Who a pet or summon belongs to, or zero — not loaded, or nobody's. For the meter's
    /// details, which fold a pet's skills into its owner's (the log line only names the pet).
    /// </summary>
    public static unsafe uint OwnerOf(uint entityId)
    {
        nint found = FindByEntityId(entityId);
        return found == 0 ? 0u : ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)found)->OwnerId;
    }

    /// <summary>One status effect on somebody, straight out of the game's own array.</summary>
    internal struct StatusEntry
    {
        public uint StatusId;

        /// <summary>Stacks for an effect that has them, strength for one that does not.</summary>
        public ushort Param;

        /// <summary>Seconds left, or zero for an effect that does not run out.</summary>
        public float Remaining;

        /// <summary>Who put it there. Zero when the game is not saying.</summary>
        public ulong SourceId;
    }

    /// <summary>As many effects as the game keeps room for on one person.</summary>
    public const int StatusCapacity = 60;

    /// <summary>
    /// Reads the effects on a party member, without allocating.
    /// <para>
    /// 🔴 This is why it is here rather than through Dalamud's own wrapper.
    /// <c>IPartyMember.Statuses</c> builds a new list object on every access, and its indexer
    /// hands back an interface, which boxes the struct behind it. Eight members with a dozen
    /// effects each, sixty times a second, is a few hundred objects a frame for data the game
    /// already has lying in a flat array — exactly the churn CLAUDE.md §7.1 exists to stop.
    /// </para>
    /// </summary>
    /// <param name="member">A party member's address, as Dalamud reports it.</param>
    public static unsafe int ReadMemberStatuses(nint member, Span<StatusEntry> into)
    {
        if (member == 0)
        {
            return 0;
        }

        var party = (FFXIVClientStructs.FFXIV.Client.Game.Group.PartyMember*)member;
        return ReadStatuses(&party->StatusManager, into);
    }

    /// <summary>
    /// The same, for a character in the world — which is where the effects on the player come
    /// from while they are alone and there is no party list to read.
    /// </summary>
    public static unsafe int ReadCharacterStatuses(nint character, Span<StatusEntry> into)
    {
        if (character == 0)
        {
            return 0;
        }

        // 🔴 Through the game's own accessor, NOT the StatusManager field on the struct. The
        // two do not point at the same thing: reading the field gave three effects where the
        // game had thirty (Florian, 2026-09-13). Dalamud asks the same way, which is what made
        // the disagreement visible at all.
        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)character;
        return ReadStatuses(chara->GetStatusManager(), into);
    }

    /// <summary>
    /// Everything a frame needs about one party member, read straight out of the game's own
    /// structure. Everything but the name, which is only wanted when a slot changes hands.
    /// </summary>
    internal struct MemberFacts
    {
        public ulong ContentId;
        public uint EntityId;
        public uint Hp;
        public uint MaxHp;
        public uint Mp;
        public uint MaxMp;
        public uint Territory;
        public uint ClassJob;
        public byte Shield;
    }

    /// <summary>
    /// One party member's numbers, without allocating anything.
    /// <para>
    /// 🔴 The reason this exists rather than <c>IPartyList[i]</c>. Dalamud's indexer answers
    /// with <c>new PartyMember(...)</c> — a fresh object on <em>every</em> access. A party of
    /// eight read once a frame is eight objects a frame, several hundred a second, for
    /// numbers the game already has lying in a flat structure. It is the same trap as
    /// <c>IPartyMember.Statuses</c> above, and it is invisible at the call site, which is
    /// what makes it worth naming here.
    /// </para>
    /// <para>
    /// The address comes from <c>IPartyList.GetPartyMemberAddress</c>, which is the same
    /// pointer the indexer would have wrapped, handed over without the wrapper.
    /// </para>
    /// </summary>
    /// <returns>False for an empty slot, in which case nothing is written.</returns>
    public static unsafe bool ReadMember(nint address, out MemberFacts facts)
    {
        facts = default;

        if (address == 0)
        {
            return false;
        }

        var member = (FFXIVClientStructs.FFXIV.Client.Game.Group.PartyMember*)address;

        facts.ContentId = member->ContentId;
        facts.EntityId = member->EntityId;
        facts.Hp = member->CurrentHP;
        facts.MaxHp = member->MaxHP;
        facts.Mp = member->CurrentMP;
        facts.MaxMp = member->MaxMP;
        facts.Territory = member->TerritoryType;
        facts.ClassJob = member->ClassJob;
        facts.Shield = member->DamageShield;

        return true;
    }

    /// <summary>
    /// A party member's name. Its own call, because building a string allocates and the
    /// caller only wants one when the slot has changed hands.
    /// <para>
    /// The override is asked first: the game puts one there for a player whose real name it
    /// will not show, and the native list draws that instead.
    /// </para>
    /// </summary>
    public static unsafe string MemberName(nint address)
    {
        if (address == 0)
        {
            return string.Empty;
        }

        var member = (FFXIVClientStructs.FFXIV.Client.Game.Group.PartyMember*)address;

        if (member->NameOverride is not null)
        {
            return member->NameOverride->ToString();
        }

        return member->NameString;
    }

    /// <summary>
    /// How much of a shield sits on a party member, as a percentage of their maximum health.
    /// <para>
    /// A single byte the game keeps beside their job and level, and the same number its own
    /// party list draws its shield segment from — so no arithmetic of ours can disagree with
    /// what the native list shows. Zero means no shield.
    /// </para>
    /// <para>
    /// ⚠️ It is a PERCENTAGE, not an amount of health. Multiplying it by maximum health to get
    /// a figure in hit points would be inventing precision the byte does not carry.
    /// </para>
    /// </summary>
    /// <param name="member">A party member's address, as Dalamud reports it.</param>
    public static unsafe byte MemberShield(nint member)
    {
        if (member == 0)
        {
            return 0;
        }

        var party = (FFXIVClientStructs.FFXIV.Client.Game.Group.PartyMember*)member;
        return party->DamageShield;
    }

    /// <summary>
    /// The same, for a character in the world — the solo case, where there is no party list to
    /// read and the player is still the one person a frame is about.
    /// <para>
    /// The game stores it in the same shape and the same place relative to job and level, so
    /// the two read alike and the renderer never has to know which one it got.
    /// </para>
    /// </summary>
    public static unsafe byte CharacterShield(nint character)
    {
        if (character == 0)
        {
            return 0;
        }

        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)character;
        return chara->ShieldValue;
    }

    /// <summary>How many raid marker slots the game keeps.</summary>
    public const int MarkerSlots = 17;

    /// <summary>
    /// Reads who currently carries each raid marker, into a reused span.
    /// <para>
    /// The game stores it the other way round from the way a frame asks: the array is indexed
    /// by MARKER, and each entry holds the object carrying it. So it is read once per frame and
    /// each frame then searches it, rather than every frame asking the game separately —
    /// seventeen comparisons per member is nothing, seventeen reads of game memory is not.
    /// </para>
    /// <para>
    /// Entries are object ids, which for a player is their entity id. Anybody not loaded has
    /// no entity id worth matching on, but they also cannot be carrying a marker we could see,
    /// so the two gaps line up and neither needs handling.
    /// </para>
    /// </summary>
    /// <returns>How many slots were filled in. Zero when the game has nothing to say.</returns>
    public static unsafe int ReadMarkers(Span<uint> into)
    {
        var controller = FFXIVClientStructs.FFXIV.Client.Game.UI.MarkingController.Instance();

        if (controller == null)
        {
            return 0;
        }

        int count = Math.Min(into.Length, MarkerSlots);
        Span<FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId> markers = controller->Markers;

        for (int i = 0; i < count; i++)
        {
            uint id = markers[i].ObjectId;

            // 🔴 An empty slot is not zero. The game writes 0xE0000000 there — its own word for
            // "no object", used the same way all over the client — and a check for zero alone
            // reports all seventeen slots as taken. Worse than a wrong number: the diagnostic
            // then looks the id up in the object table, where it matches the first unloaded
            // thing it finds, and prints a confident name for a marker nobody placed. That is
            // exactly the shape of the bad diagnostic from session 9 (Florian, 2026-09-18,
            // whose seventeen empty slots all came back as the same minion).
            into[i] = id == NoObject ? 0u : id;
        }

        return count;
    }

    /// <summary>
    /// The client's own value for "no object", which is not zero. VERIFIED in the game
    /// structures, where it is the default for every optional object reference.
    /// </summary>
    private const uint NoObject = 0xE0000000u;

    private static unsafe int ReadStatuses(
        FFXIVClientStructs.FFXIV.Client.Game.StatusManager* manager,
        Span<StatusEntry> into)
    {
        if (manager is null)
        {
            return 0;
        }

        Span<FFXIVClientStructs.FFXIV.Client.Game.Status> statuses = manager->Status;

        // 🔴 The whole array, not the first NumValidStatuses of it. That count is not a dense
        // bound — the array holds gaps, so stopping at the count drops whatever sits past the
        // last gap. Sixty comparisons of a number is nothing; a silently short list is not.
        int count = 0;

        for (int i = 0; i < statuses.Length && count < into.Length; i++)
        {
            ref FFXIVClientStructs.FFXIV.Client.Game.Status status = ref statuses[i];

            // The array holds empty slots among the full ones — a cleared effect leaves its
            // place behind rather than shuffling the rest along.
            if (status.StatusId == 0)
            {
                continue;
            }

            into[count].StatusId = status.StatusId;
            into[count].Param = status.Param;

            // Negative on an effect that does not run out. Zero reads better everywhere else.
            into[count].Remaining = status.RemainingTime < 0f ? 0f : status.RemainingTime;
            into[count].SourceId = status.SourceObject;

            count++;
        }

        return count;
    }

    /// <summary>
    /// What job the game's own party list is drawing on one of its rows, or zero.
    /// <para>
    /// 🔴 The place a party member's job survives them not being loaded. Dalamud's party list
    /// reports job zero for anybody in another zone — but the game's own list still shows
    /// their icon, so the fact is there, just not where the obvious field is. It is on the
    /// addon, as the icon id it is about to draw (Florian, 2026-09-13: two members elsewhere
    /// drew grey while the native list beside them showed a White Mage and a Dark Knight).
    /// </para>
    /// <para>
    /// Job icons run in sets of a hundred from 62000, so the job is the icon's last two
    /// digits whichever set the list happens to be using.
    /// </para>
    /// </summary>
    /// <param name="row">The row the member is drawn on, counting from zero.</param>
    public static unsafe uint PartyListJob(int row)
    {
        if (row < 0)
        {
            return 0;
        }

        var addon = (FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList*)Services.GameGui.GetAddonByName("_PartyList", 1).Address;

        if (addon is null)
        {
            return 0;
        }

        Span<uint> icons = addon->PartyClassJobIconId;

        if (row >= icons.Length)
        {
            return 0;
        }

        uint icon = icons[row];

        // Nothing drawn on that row, or an icon from somewhere else entirely.
        return icon < 62000u ? 0u : icon % 100u;
    }

    /// <summary>
    /// One of the game's own windows, as it stands on the screen right now.
    /// </summary>
    internal readonly struct NativeWindow
    {
        public readonly string Name;

        /// <summary>Which of the game's thirteen depth layers it was found in, counting from one.</summary>
        public readonly int Layer;

        /// <summary>
        /// Where it sits in that layer's own list, counting from zero — including the entries
        /// that were skipped for being invisible, so the number means a position in the game's
        /// list and not a position in ours.
        /// <para>
        /// This is the part that matters. MEASURED 2026-09-18: the layer does not separate a
        /// window from a HUD element at all — the character sheet, the chat log, every hotbar
        /// and <c>_PartyList</c> were all in layer five together. Whatever decides that the
        /// character sheet covers the party list is inside one layer, which leaves the order
        /// of the list itself.
        /// </para>
        /// </summary>
        public readonly int Slot;

        public readonly Vector2 Min;

        public readonly Vector2 Max;

        public NativeWindow(string name, int layer, int slot, Vector2 min, Vector2 max)
        {
            this.Name = name;
            this.Layer = layer;
            this.Slot = slot;
            this.Min = min;
            this.Max = max;
        }
    }

    /// <summary>
    /// Walks the game's depth layers and writes down every window that is on screen, with the
    /// layer it lives in and the box it covers.
    /// <para>
    /// The game keeps its interface in thirteen numbered lists and draws them in order, which
    /// is the only statement anywhere about what sits over what. Reading it is the difference
    /// between "our frames go under the inventory" and a hand-written list of addon names that
    /// is wrong the first time somebody opens a window we did not think of.
    /// </para>
    /// <para>
    /// ⚠️ NOT a draw-path call. It walks up to thirteen lists of up to 256 entries and builds
    /// strings; it exists for <c>/wisp status</c>, so the layer question can be settled with
    /// numbers off a real screen rather than by argument.
    /// </para>
    /// </summary>
    /// <returns>How many were written, which may be fewer than found if the buffer runs out.</returns>
    public static unsafe int ReadNativeWindows(Span<NativeWindow> into)
    {
        var manager = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();

        if (manager == null)
        {
            return 0;
        }

        int written = 0;

        // The thirteen lists are separate fields rather than an array, so they are visited by
        // name. Tedious and honest: an array cast over them would be one wrong offset away
        // from reading whatever follows.
        for (int layer = 1; layer <= 13 && written < into.Length; layer++)
        {
            AtkUnitList* list = layer switch
            {
                1 => &manager->DepthLayerOneList,
                2 => &manager->DepthLayerTwoList,
                3 => &manager->DepthLayerThreeList,
                4 => &manager->DepthLayerFourList,
                5 => &manager->DepthLayerFiveList,
                6 => &manager->DepthLayerSixList,
                7 => &manager->DepthLayerSevenList,
                8 => &manager->DepthLayerEightList,
                9 => &manager->DepthLayerNineList,
                10 => &manager->DepthLayerTenList,
                11 => &manager->DepthLayerElevenList,
                12 => &manager->DepthLayerTwelveList,
                _ => &manager->DepthLayerThirteenList,
            };

            Span<Pointer<AtkUnitBase>> entries = list->Entries;
            int count = Math.Min((int)list->Count, entries.Length);

            for (int i = 0; i < count && written < into.Length; i++)
            {
                AtkUnitBase* unit = entries[i].Value;

                if (unit is null || !unit->IsVisible || unit->RootNode is null)
                {
                    continue;
                }

                // The window's own box, which is not the root node's: a window with a collision
                // node reports that instead, and that is the part the player can actually hit.
                FFXIVClientStructs.FFXIV.Common.Math.Bounds bounds;
                unit->GetWindowBounds(&bounds);

                float width = bounds.Width;
                float height = bounds.Height;

                // Built but empty, or collapsed to nothing. It covers no pixels either way.
                if (width <= 1f || height <= 1f)
                {
                    continue;
                }

                into[written++] = new NativeWindow(
                    unit->NameString,
                    layer,
                    i,
                    new Vector2(bounds.Pos1.X, bounds.Pos1.Y),
                    new Vector2(bounds.Pos2.X, bounds.Pos2.Y));
            }
        }

        return written;
    }

    /// <summary>
    /// How far inside the menu's own window the hole is cut, per side.
    /// <para>
    /// 🔴 Inside, never flush. A game window is larger than the panel you can see — there is
    /// border and shadow in its node tree that it does not paint over. Cutting the hole to the
    /// window's full size therefore left a gap all the way round the menu, which read as a
    /// frame drawn around it (Florian, 2026-09-12).
    /// </para>
    /// <para>
    /// Erring inwards is the safe direction: too small a hole leaves a sliver of frame along
    /// the menu's edge, too large a one leaves a visible hole in the world. The first is hard
    /// to notice, the second is what was reported.
    /// </para>
    /// </summary>
    private const float MenuInset = 6f;

    // Objects in the world still light up behind the window — a postbox under the pointer is
    // highlighted even though the pointer is really on a settings row.
    //
    // Tried and dropped: UIInputData.FilterUICursorInputs, the call the game makes on itself
    // wherever its own panels cover the view. In-game it changed nothing here (2026-09-12), so
    // it went rather than staying on as an unproven poke into the game's memory every tick.
    // Clicks are held back by Dalamud already, which leaves a highlight and nothing more.
    // Whatever paints it is not that input path, and finding out means going after the
    // targeting system — too much to reach for over a highlight Florian called liveable.

    // --- who the game's own interface is pointing at -------------------------

    /// <summary>
    /// Whoever the pointer is on in the game's own interface — a row of its party list, the
    /// target bar — as a game object id, or zero for nobody.
    /// <para>
    /// The game keeps this itself, for the &lt;mouseover&gt; macro placeholder:
    /// <c>PronounModule.UiMouseOverTarget</c> (verified in ClientStructs, offset 0x290). It is
    /// what lets mouseover casting work on the game's party list in Legacy mode, where there
    /// is no frame of ours to say who is under the pointer (Florian, 2026-09-25).
    /// </para>
    /// <para>
    /// Read at the moment it is used, inside the game's own call to use an action — never
    /// kept, because the object behind it can be gone a frame later.
    /// </para>
    /// </summary>
    public static unsafe ulong UiMouseOverId()
    {
        var pronouns = FFXIVClientStructs.FFXIV.Client.UI.Misc.PronounModule.Instance();

        if (pronouns is null)
        {
            return 0ul;
        }

        GameObject* over = pronouns->UiMouseOverTarget;

        return over is null ? 0ul : (ulong)over->GetGameObjectId();
    }

    // --- the player's own job --------------------------------------------------

    /// <summary>
    /// The job and level being played, from the game's own record of the player.
    /// <para>
    /// Here rather than through <c>Services.Objects.LocalPlayer</c>, which wraps the player
    /// in a new object on every access — fine once on a click, not once a frame (§7.1).
    /// Zero while the record is not loaded, which is also what a login screen says.
    /// </para>
    /// </summary>
    public static unsafe uint LocalJob(out int level)
    {
        var state = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();

        if (state is null || !state->IsLoaded)
        {
            level = 0;
            return 0u;
        }

        level = state->CurrentLevel;
        return state->CurrentClassJobId;
    }

    // --- the player's own cast ------------------------------------------------

    /// <summary>
    /// The player's cast right now: how far in, how long in all, and whether the server has
    /// already taken it.
    /// <para>
    /// 🔴 "Taken" is the game's own statement, not an estimate. The cast info carries the
    /// sequence number of the cast the player started and, separately, the sequence number of
    /// the last cast the server answered. Once the two agree the result is on its way and the
    /// cast can no longer be cancelled by moving — that moment IS the start of the slide
    /// window, whatever the player's latency. MEASURED 2026-09-25: on a 1.97 s cast it came
    /// with 0.40 s left — a tenth of a second after the nominal half-second window opened.
    /// </para>
    /// </summary>
    public static unsafe bool ReadOwnCast(out float elapsed, out float total, out bool taken) =>
        ReadOwnCast(out elapsed, out total, out taken, out _, out _);

    /// <summary>The same, with which cast it is.</summary>
    /// <param name="sequence">The number the game gave this cast, or 0 for one the server never answers.</param>
    /// <param name="action">The action's id, or 0 for anything else that fills the bar: a mount, an item.</param>
    public static unsafe bool ReadOwnCast(out float elapsed, out float total, out bool taken, out uint sequence, out uint action)
    {
        sequence = 0u;
        action = 0u;
        elapsed = 0f;
        total = 0f;
        taken = false;

        var player = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.GetLocalPlayer();
        if (player == null)
        {
            return false;
        }

        var cast = &player->CastInfo;

        // Greater-than rather than not-equal, so a NaN is turned away as well.
        if (!cast->IsCasting || !(cast->TotalCastTime > 0f))
        {
            return false;
        }

        elapsed = cast->CurrentCastTime;
        total = cast->TotalCastTime;

        // Zero is what a cast the player did not start carries. Two zeroes agreeing would
        // say "taken" for a cast nobody sent.
        taken = cast->SourceSequence != 0u && cast->ResponseSourceSequence == cast->SourceSequence;
        sequence = cast->SourceSequence;
        action = cast->ActionType == (byte)FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action ? cast->ActionId : 0u;
        return true;
    }

    /// <summary>Whether the player is walking right now, as the game's own map keeps it.</summary>
    public static unsafe bool PlayerMoving()
    {
        var map = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        return map is not null && map->IsPlayerMoving;
    }

    /// <summary>How many frames a second the game says it draws.</summary>
    public static unsafe float FrameRate()
    {
        var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        return framework is null ? 0f : framework->FrameRate;
    }

    /// <summary>The cast bar's gauge: the container the background, the fill and its text hang under.</summary>
    private const uint CastGaugeNodeId = 9u;

    /// <summary>The gauge's fill, a nine-grid. Its parts list is where the art is read from.</summary>
    private const uint CastFillNodeId = 11u;

    /// <summary>Which part of the fill's list is the gauge art — the first, as in the game's own list.</summary>
    private const int CastArtPart = 0;

    // --- the slide window as nodes in the game's cast bar ----------------------
    //
    // 🔴 The one place WispUI adds something to the game's own interface (Florian,
    // 2026-09-25). Drawn over the bar by ImGui, the window could only be tinted darker than
    // its colour — ImGui multiplies, the game's renderer can also add — and it sat on top of
    // every game window. Nodes of the game's own draw exactly like the bar they sit in.
    //
    // Two of them, both wearing the gauge's own art:
    //   · the FRAME — the gauge's rim piece (part 0): red while the cast can still be lost,
    //     green once the server has taken it;
    //   · the FILL — the gauge's fill piece: only once the cast is taken, laid over the
    //     game's pink fill so the moment reads at a glance (Florian, 2026-09-25: the frame
    //     alone turned green round a bar that stayed pink).
    //
    // The price is ownership: the nodes are our memory inside the game's tree. Every function
    // below runs on the game's thread (the addon lifecycle, or the plugin's own disposal,
    // which Dalamud runs there), checks the window they belong to is still the live one before
    // touching anything, and the nodes always come out before that window is torn down.

    /// <summary>Our nodes' ids: "WISP" and "WISQ" in ASCII, far outside the cast bar's own.</summary>
    private const uint SlideFrameNodeId = 0x57495350u;

    private const uint SlideFillNodeId = 0x57495351u;

    /// <summary>Our nodes, and the cast bar window they were put into. Null while there are none.</summary>
    private static unsafe AtkNineGridNode* s_slideFrame;

    private static unsafe AtkNineGridNode* s_slideFill;

    private static nint s_slideAddon;

    /// <summary>
    /// Puts the slide window into the cast bar, or keeps the one there up to date: where it
    /// starts, which colour it wears, whether it shows. Called right before the cast bar draws.
    /// </summary>
    /// <param name="addonAddress">The cast bar window the lifecycle handed us.</param>
    /// <param name="show">False hides the nodes without removing them — between casts, say.</param>
    /// <param name="start">Where the window starts, as a share of the bar.</param>
    /// <param name="taken">Whether the server has taken the cast: the fill shows only then.</param>
    /// <param name="frameColour">The frame's colour, as ImGui packs one: alpha, blue, green, red.</param>
    /// <param name="fillColour">The fill's colour, same packing. Its alpha is the fill's opacity.</param>
    public static unsafe void UpdateSlideWindow(nint addonAddress, bool show, float start, bool taken, uint frameColour, uint fillColour)
    {
        var addon = (AtkUnitBase*)addonAddress;
        if (addon is null)
        {
            return;
        }

        // Nodes that belong to a window which no longer exists went down with it, or will.
        // Forgotten, never touched: the memory is not ours to reach into any more.
        if (s_slideFrame != null && s_slideAddon != addonAddress)
        {
            s_slideFrame = null;
            s_slideFill = null;
            s_slideAddon = 0;
        }

        if (s_slideFrame == null)
        {
            if (!show)
            {
                return;
            }

            CreateSlideNodes(addon);

            if (s_slideFrame == null)
            {
                return;
            }
        }

        AtkResNode* gauge = s_slideFrame->AtkResNode.ParentNode;
        if (!show || gauge == null)
        {
            s_slideFrame->AtkResNode.NodeFlags &= ~NodeFlags.Visible;
            s_slideFill->AtkResNode.NodeFlags &= ~NodeFlags.Visible;
            return;
        }

        // Placed so the game's fill reaches the frame at the slide point; it ends with the bar.
        float width = gauge->Width;
        float left = MathF.Min((width * start) - Tokens.Metric.SlideArtLeadIn, width - s_slideFrame->LeftOffset - s_slideFrame->RightOffset);

        // Never further left than the bar's own rim, which is the same art starting at zero.
        left = MathF.Max(0f, left);
        ushort nodeWidth = (ushort)MathF.Max(0f, MathF.Round(width - left));

        PlaceSlideNode(s_slideFrame, left, nodeWidth, gauge->Height, frameColour, true);
        PlaceSlideNode(s_slideFill, left, nodeWidth, gauge->Height, fillColour, taken);
    }

    /// <summary>
    /// One node's place and colour.
    /// <para>
    /// 🔴 Multiply at zero, add at the colour: the art's own pixels count for nothing and its
    /// shape is filled with exactly the colour. With multiply at the colour too, the rim's gold
    /// came through and a red frame came out orange (Florian, 2026-09-25).
    /// </para>
    /// </summary>
    private static unsafe void PlaceSlideNode(AtkNineGridNode* nineGrid, float left, ushort width, ushort height, uint colour, bool visible)
    {
        AtkResNode* node = &nineGrid->AtkResNode;

        if (!visible)
        {
            node->NodeFlags &= ~NodeFlags.Visible;
            return;
        }

        node->SetPositionFloat(left, 0f);
        node->SetWidth(width);
        node->SetHeight(height);

        node->MultiplyRed = 0;
        node->MultiplyGreen = 0;
        node->MultiplyBlue = 0;
        node->AddRed = (short)(colour & 0xFFu);
        node->AddGreen = (short)((colour >> 8) & 0xFFu);
        node->AddBlue = (short)((colour >> 16) & 0xFFu);
        node->Color.A = (byte)((colour >> 24) & 0xFFu);
        node->NodeFlags |= NodeFlags.Visible;

        // Tells the renderer the node has changed and must be drawn anew.
        node->DrawFlags |= 1u;
    }

    /// <summary>
    /// The two nodes, hung in the gauge as its last children — the fill first, the frame
    /// after it, so the frame draws over the fill and both over the game's own fill. Nothing
    /// if the cast bar is not the shape we measured.
    /// </summary>
    private static unsafe void CreateSlideNodes(AtkUnitBase* addon)
    {
        AtkResNode* gauge = addon->GetNodeById(CastGaugeNodeId);
        var fill = (AtkNineGridNode*)addon->GetNodeById(CastFillNodeId);

        if (gauge is null || fill is null || fill->AtkResNode.Type != NodeType.NineGrid || fill->PartsList is null)
        {
            return;
        }

        AtkNineGridNode* overlay = NewNineGridLike(fill, SlideFillNodeId, fill->PartId);
        AtkNineGridNode* frame = NewNineGridLike(fill, SlideFrameNodeId, (uint)CastArtPart);

        if (overlay is null || frame is null)
        {
            FreeNineGrid(overlay);
            FreeNineGrid(frame);
            return;
        }

        LinkLast(gauge, &overlay->AtkResNode);
        LinkLast(gauge, &frame->AtkResNode);
        addon->UldManager.UpdateDrawNodeList();

        s_slideFill = overlay;
        s_slideFrame = frame;
        s_slideAddon = (nint)addon;
    }

    /// <summary>
    /// A new, unlinked nine-grid wearing one piece of another nine-grid's art: the cast bar's
    /// gauge fill for the slide window, a party row's target glow for the Legacy marks.
    /// </summary>
    private static unsafe AtkNineGridNode* NewNineGridLike(AtkNineGridNode* fill, uint id, uint part)
    {
        var node = FFXIVClientStructs.FFXIV.Client.System.Memory.IMemorySpace.GetUISpace()->Create<AtkNineGridNode>();
        if (node is null)
        {
            return null;
        }

        AtkResNode* res = &node->AtkResNode;
        res->Type = NodeType.NineGrid;
        res->NodeId = id;
        res->NodeFlags = NodeFlags.AnchorTop | NodeFlags.AnchorLeft | NodeFlags.Enabled;
        res->DrawFlags = fill->AtkResNode.DrawFlags | 1u;
        res->Priority = fill->AtkResNode.Priority;
        res->ScaleX = 1f;
        res->ScaleY = 1f;
        res->Color.R = 255;
        res->Color.G = 255;
        res->Color.B = 255;
        res->Color.A = 255;

        // The source's own art: its parts list is borrowed, never owned — it belongs to the
        // game's window and goes when that window goes, which is also when our nodes go.
        node->PartsList = fill->PartsList;
        node->PartId = part < fill->PartsList->PartCount ? part : fill->PartId;
        node->TopOffset = fill->TopOffset;
        node->BottomOffset = fill->BottomOffset;
        node->LeftOffset = fill->LeftOffset;
        node->RightOffset = fill->RightOffset;
        node->BlendMode = fill->BlendMode;
        node->PartsTypeRenderType = fill->PartsTypeRenderType;
        return node;
    }

    /// <summary>
    /// Hangs a node as the last of a parent's children, which is drawn last: over the rest.
    /// The chain runs from the parent's ChildNode along PrevSiblingNode.
    /// </summary>
    private static unsafe void LinkLast(AtkResNode* parent, AtkResNode* node)
    {
        node->ParentNode = parent;

        if (parent->ChildNode == null)
        {
            parent->ChildNode = node;
            return;
        }

        AtkResNode* last = parent->ChildNode;
        while (last->PrevSiblingNode != null)
        {
            last = last->PrevSiblingNode;
        }

        last->PrevSiblingNode = node;
        node->NextSiblingNode = last;
    }

    /// <summary>Hangs a node in the same parent as another one, drawn right after it.</summary>
    private static unsafe void LinkAfter(AtkResNode* earlier, AtkResNode* node)
    {
        AtkResNode* later = earlier->PrevSiblingNode;

        node->ParentNode = earlier->ParentNode;
        node->NextSiblingNode = earlier;
        node->PrevSiblingNode = later;
        earlier->PrevSiblingNode = node;

        if (later != null)
        {
            later->NextSiblingNode = node;
        }
    }

    /// <summary>Takes a node out of its parent's child chain. Nothing happens to the node itself.</summary>
    private static unsafe void Unlink(AtkResNode* node)
    {
        AtkResNode* parent = node->ParentNode;
        AtkResNode* earlier = node->NextSiblingNode;
        AtkResNode* later = node->PrevSiblingNode;

        if (parent != null && parent->ChildNode == node)
        {
            parent->ChildNode = later;
        }

        if (earlier != null)
        {
            earlier->PrevSiblingNode = later;
        }

        if (later != null)
        {
            later->NextSiblingNode = earlier;
        }

        node->ParentNode = null;
        node->PrevSiblingNode = null;
        node->NextSiblingNode = null;
    }

    /// <summary>
    /// Destroys an unlinked node without freeing it, then gives the memory back to the space
    /// it came from — the parts list it points at is the cast bar's and must not go with it.
    /// </summary>
    private static unsafe void FreeNineGrid(AtkNineGridNode* node)
    {
        if (node is null)
        {
            return;
        }

        node->AtkResNode.Destroy(false);
        FFXIVClientStructs.FFXIV.Client.System.Memory.IMemorySpace.Free(node, (ulong)sizeof(AtkNineGridNode));
    }

    /// <summary>
    /// Takes the slide window out of the cast bar and frees it. Safe to call at any time on
    /// the game's thread: with no nodes it does nothing, and nodes whose window is no longer
    /// the live cast bar are forgotten rather than touched.
    /// </summary>
    public static unsafe void RemoveSlideWindow()
    {
        if (s_slideFrame == null)
        {
            return;
        }

        var addon = (AtkUnitBase*)Services.GameGui.GetAddonByName("_CastBar", 1).Address;
        AtkNineGridNode* frame = s_slideFrame;
        AtkNineGridNode* overlay = s_slideFill;
        nint owner = s_slideAddon;
        s_slideFrame = null;
        s_slideFill = null;
        s_slideAddon = 0;

        if (addon is null || (nint)addon != owner)
        {
            return;
        }

        Unlink(&frame->AtkResNode);
        Unlink(&overlay->AtkResNode);
        addon->UldManager.UpdateDrawNodeList();

        FreeNineGrid(frame);
        FreeNineGrid(overlay);
    }

    /// <summary>
    /// The cast bar is about to be torn down: our nodes come out first, so the game never
    /// frees memory that is ours, and we never keep a pointer into a window that is gone.
    /// </summary>
    public static unsafe void ForgetSlideWindow(nint addonAddress)
    {
        if (s_slideFrame != null && s_slideAddon == addonAddress)
        {
            RemoveSlideWindow();
        }
    }

    // --- Legacy marks: nodes in the game's own party list ----------------------
    //
    // One node per row, wearing that row's own target glow — the frame the game lights up
    // round whoever is targeted — tinted in the cleanse or raise colour (Florian, 2026-09-25,
    // variant D: an outline round the row and a light wash). The same ownership rules as the
    // slide window: game thread only, checked against the live window, out before the
    // window is torn down.
    //
    // 🔴 A row of the party list is a COMPONENT with its own node tree. The mark hangs in
    // that tree, so it is the component's draw list that has to be rebuilt after linking —
    // not the window's.
    //
    // 🔴 Beside the glow's container, never inside it. The container belongs to the game's
    // own highlight, and a mark inside it is hidden along with it on every row that is
    // neither targeted nor hovered — which is nearly every row, nearly always.

    /// <summary>
    /// The rows a party list can show: eight for players, then seven for the companions of
    /// Duty Support and Trust. The game keeps the two in separate blocks; here they are one
    /// run, companions from <see cref="PlayerRows"/> on.
    /// </summary>
    public const int PartyRows = PlayerRows + 7;

    /// <summary>How many of <see cref="PartyRows"/> belong to players.</summary>
    public const int PlayerRows = 8;

    /// <summary>Where a row's entity id and its effects sit in the numbers the list is drawn from.</summary>
    private const int RowNumberStatusCount = 16;
    private const int RowNumberDispellable = 27;

    /// <summary>
    /// Who stands on each row of the game's own party list, by entity id; zero for an empty
    /// row and for somebody the game has not loaded.
    /// <para>
    /// 🔴 Read from the numbers the list itself is drawn from, so a mark cannot land on the
    /// wrong row: Dalamud's party list is empty with NPC companions and in a cross-world party
    /// outside a duty, while this one always says what is on the screen.
    /// </para>
    /// </summary>
    /// <returns>False when the game has no party list data, in which case every row is zero.</returns>
    public static unsafe bool ReadPartyRows(Span<uint> into)
    {
        into.Clear();

        if (into.Length < PartyRows || AtkStage.Instance() is null)
        {
            return false;
        }

        var numbers = FFXIVClientStructs.FFXIV.Client.UI.Arrays.PartyListNumberArray.Instance();
        if (numbers is null)
        {
            return false;
        }

        // At least one: alone, the first row is the player, whatever the count says.
        int players = Math.Clamp(numbers->PartyListCount, 1, PlayerRows);
        int companions = Math.Clamp(numbers->TrustCount, 0, PartyRows - PlayerRows);

        for (int row = 0; row < players; row++)
        {
            into[row] = RealId(numbers->PartyMembers[row].EntityId);
        }

        for (int row = 0; row < companions; row++)
        {
            into[PlayerRows + row] = RealId(numbers->TrustMembers[row].EntityId);
        }

        return true;
    }

    private static uint RealId(uint entityId) => entityId == NoObject ? 0u : entityId;

    /// <summary>
    /// The numbers of a player or a party companion standing in the world, in the same shape a
    /// party member's come in. False for anything that is neither: a pet or a chocobo has a row
    /// in the list too, and nothing here is about them.
    /// </summary>
    public static unsafe bool ReadWorldMember(nint address, out MemberFacts facts)
    {
        facts = default;

        if (address == 0)
        {
            return false;
        }

        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)address;
        var kind = chara->GameObject.ObjectKind;
        bool companion = kind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.BattleNpc
            && chara->GameObject.SubKind == (byte)FFXIVClientStructs.FFXIV.Client.Game.Object.BattleNpcSubKind.NpcPartyMember;

        if (kind != FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc && !companion)
        {
            return false;
        }

        facts.EntityId = chara->GameObject.EntityId;
        facts.Hp = chara->CharacterData.Health;
        facts.MaxHp = chara->CharacterData.MaxHealth;
        facts.Mp = chara->CharacterData.Mana;
        facts.MaxMp = chara->CharacterData.MaxMana;
        facts.ClassJob = chara->CharacterData.ClassJob;
        facts.Shield = chara->CharacterData.ShieldValue;

        return true;
    }

    /// <summary>The name of somebody in the world. Allocates, so only asked when a slot changes hands.</summary>
    public static unsafe string WorldName(nint address) =>
        address == 0 ? string.Empty : ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)address)->NameString;

    /// <summary>One row of the list, whichever of the game's two blocks it sits in.</summary>
    private static unsafe FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList.PartyListMemberStruct* PartyRow(
        FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList* list,
        int row)
    {
        ref var member = ref row < PlayerRows
            ? ref list->PartyMembers[row]
            : ref list->TrustMembers[row - PlayerRows];

        return (FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList.PartyListMemberStruct*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref member);
    }

    private const uint PartyMarkNodeId = 0x57495360u;

    private const uint PartyEdgeNodeId = PartyMarkNodeId + 0x20u;

    // Where the mark lies, seen from the game's own highlight on that row: far enough left to
    // take the job icon in, and as tall as the row's contents (measured off the list's own
    // layout and a screenshot, 2026-12-28). The highlight itself ends in a soft rim.
    private const float PartyMarkLeft = -33f;
    private const float PartyMarkTop = -2f;
    private const float PartyMarkBottom = 41f;
    private const float PartyMarkRightIn = 4f;

    /// <summary>Our mark on each row — its fill and its edge — and the party list window they were put into.</summary>
    private static readonly nint[] s_partyMarks = new nint[PartyRows];
    private static readonly nint[] s_partyEdges = new nint[PartyRows];

    /// <summary>
    /// The parts list of the mark's own picture, made once and kept until the game closes.
    /// 🔴 Never given back, on purpose: a frame the game has not finished may still draw from
    /// the texture, and eight kilobytes are cheaper than a crash on unload.
    /// </summary>
    private static nint s_markArt;
    private static bool s_markArtFailed;

    private static nint s_partyMarksAddon;

    /// <summary>
    /// Lays the marks on the party list, one per row, or keeps them up to date. Called right
    /// before the party list draws.
    /// </summary>
    /// <param name="addonAddress">The party list window the lifecycle handed us.</param>
    /// <param name="colours">
    /// Per row, in the order of <see cref="ReadPartyRows"/>: the mark's colour as ImGui packs
    /// one, its alpha the strength; zero for no mark on that row.
    /// </param>
    /// <param name="fades">Per row: whether the mark runs out to the right, like the list's own background.</param>
    public static unsafe void UpdatePartyMarks(nint addonAddress, ReadOnlySpan<uint> colours, ReadOnlySpan<bool> fades)
    {
        var list = (FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList*)addonAddress;
        if (list is null)
        {
            return;
        }

        // Marks that belong to a window which no longer exists went down with it, or will.
        if (s_partyMarksAddon != 0 && s_partyMarksAddon != addonAddress)
        {
            Array.Clear(s_partyMarks);
            Array.Clear(s_partyEdges);
            s_partyMarksAddon = 0;
        }

        for (int row = 0; row < PartyRows; row++)
        {
            var member = PartyRow(list, row);
            AtkNineGridNode* glow = member->TargetGlow;
            var mark = (AtkNineGridNode*)s_partyMarks[row];
            var edge = (AtkNineGridNode*)s_partyEdges[row];
            uint colour = row < colours.Length ? colours[row] : 0u;

            if (glow is null || member->PartyMemberComponent is null)
            {
                continue;
            }

            // The game's highlight container, and what it hangs in: the row itself.
            AtkResNode* container = glow->AtkResNode.ParentNode;
            if (container is null || container->ParentNode is null)
            {
                continue;
            }

            if (mark is null)
            {
                if (colour == 0u || glow->PartsList is null)
                {
                    continue;
                }

                AtkUldPartsList* art = MarkArt();
                if (art is null)
                {
                    return;
                }

                mark = NewMarkPiece(glow, PartyMarkNodeId + (uint)row, art, 1u);
                edge = NewMarkPiece(glow, PartyEdgeNodeId + (uint)row, art, 0u);
                if (mark is null || edge is null)
                {
                    FreeNineGrid(mark);
                    FreeNineGrid(edge);
                    continue;
                }

                // Right after the container, so the mark is drawn where the game's own
                // highlight is: behind the name, the bars and the icons.
                LinkAfter(container, &mark->AtkResNode);
                LinkAfter(&mark->AtkResNode, &edge->AtkResNode);
                member->PartyMemberComponent->UldManager.UpdateDrawNodeList();
                s_partyMarks[row] = (nint)mark;
                s_partyEdges[row] = (nint)edge;
                s_partyMarksAddon = addonAddress;
            }

            if (colour == 0u)
            {
                mark->AtkResNode.NodeFlags &= ~NodeFlags.Visible;
                edge->AtkResNode.NodeFlags &= ~NodeFlags.Visible;
                continue;
            }

            // Hung on the game's own highlight, so it follows the list's layout and scale.
            float left = container->X + glow->AtkResNode.X + PartyMarkLeft;
            float top = container->Y + glow->AtkResNode.Y + PartyMarkTop;
            float width = glow->AtkResNode.Width - PartyMarkLeft - PartyMarkRightIn;
            const float height = PartyMarkBottom - PartyMarkTop;

            // The edge always whole, the fill as strong as the player set it — the same two
            // rules the settings preview is drawn by.
            float strength = ((colour >> 24) & 0xFFu) * Tokens.Metric.LegacyWash;
            uint shape = row < fades.Length && fades[row] ? 2u : 0u;
            edge->PartId = shape;
            mark->PartId = shape + 1u;
            PlaceMarkPiece(mark, left, top, width, height, colour, (byte)MathF.Round(strength));
            PlaceMarkPiece(edge, left, top, width, height, colour, byte.MaxValue);
        }
    }

    private static unsafe AtkNineGridNode* NewMarkPiece(AtkNineGridNode* glow, uint id, AtkUldPartsList* art, uint part)
    {
        AtkNineGridNode* node = NewNineGridLike(glow, id, glow->PartId);
        if (node is null)
        {
            return null;
        }

        node->PartsList = art;
        node->PartId = part;
        node->TopOffset = MarkShape.Corner;
        node->BottomOffset = MarkShape.Corner;
        node->LeftOffset = MarkShape.Corner;
        node->RightOffset = MarkShape.Corner;
        return node;
    }

    private static unsafe void PlaceMarkPiece(AtkNineGridNode* piece, float x, float y, float width, float height, uint colour, byte alpha)
    {
        AtkResNode* node = &piece->AtkResNode;
        node->SetPositionFloat(x, y);
        node->SetWidth((ushort)width);
        node->SetHeight((ushort)height);

        // Add only, as on the cast bar: the picture is a shape, filled with exactly our colour.
        node->MultiplyRed = 0;
        node->MultiplyGreen = 0;
        node->MultiplyBlue = 0;
        node->AddRed = (short)(colour & 0xFFu);
        node->AddGreen = (short)((colour >> 8) & 0xFFu);
        node->AddBlue = (short)((colour >> 16) & 0xFFu);
        node->Color.A = alpha;
        node->NodeFlags |= NodeFlags.Visible;
        node->DrawFlags |= 1u;
    }

    /// <summary>
    /// The mark's own picture, in the form the game's nodes take their art: a parts list with
    /// the edge first and the fill second, then the same two running out to the right. Null
    /// when it could not be made, said once.
    /// </summary>
    private static unsafe AtkUldPartsList* MarkArt()
    {
        if (s_markArt != 0 || s_markArtFailed)
        {
            return (AtkUldPartsList*)s_markArt;
        }

        try
        {
            nint texture = Services.Textures.ConvertToKernelTexture(
                Services.Textures.CreateFromRaw(
                    Dalamud.Interface.Textures.RawImageSpecification.Rgba32(MarkShape.Width, MarkShape.Height),
                    MarkShape.Pixels(),
                    "WispUI party mark"));

            if (texture == 0)
            {
                throw new InvalidOperationException("The game made no texture.");
            }

            var asset = (AtkUldAsset*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(AtkUldAsset));
            var parts = (AtkUldPart*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(4, (nuint)sizeof(AtkUldPart));
            var list = (AtkUldPartsList*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(AtkUldPartsList));

            asset->Id = 1u;
            asset->AtkTexture.Ctor();
            asset->AtkTexture.KernelTexture = (FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture*)texture;
            asset->AtkTexture.TextureType = TextureType.KernelTexture;

            for (int i = 0; i < 4; i++)
            {
                bool fade = i >= 2;
                parts[i].UldAsset = asset;
                parts[i].U = (ushort)(MarkShape.Margin + ((i & 1) * (fade ? MarkShape.FadeStep : MarkShape.Step)));
                parts[i].V = fade ? (ushort)MarkShape.FadeTop : (ushort)MarkShape.Margin;
                parts[i].Width = fade ? (ushort)MarkShape.FadeSide : (ushort)MarkShape.Side;
                parts[i].Height = MarkShape.Side;
            }

            list->Id = 1u;
            list->PartCount = 4u;
            list->Parts = parts;
            s_markArt = (nint)list;
        }
        catch (Exception e)
        {
            s_markArtFailed = true;
            Services.Log.Warning(e, "The party list marks could not be made; the list stays unmarked.");
        }

        return (AtkUldPartsList*)s_markArt;
    }

    /// <summary>
    /// Takes every mark out of the party list and frees it. Safe to call at any time on the
    /// game's thread; marks whose window is no longer the live list are forgotten, not touched.
    /// </summary>
    public static unsafe void RemovePartyMarks()
    {
        if (s_partyMarksAddon == 0)
        {
            return;
        }

        var list = (FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList*)Services.GameGui.GetAddonByName("_PartyList", 1).Address;
        nint owner = s_partyMarksAddon;
        s_partyMarksAddon = 0;

        if (list is null || (nint)list != owner)
        {
            Array.Clear(s_partyMarks);
            Array.Clear(s_partyEdges);
            return;
        }

        for (int row = 0; row < PartyRows; row++)
        {
            var mark = (AtkNineGridNode*)s_partyMarks[row];
            var edge = (AtkNineGridNode*)s_partyEdges[row];
            s_partyMarks[row] = 0;
            s_partyEdges[row] = 0;

            // Made and taken out together, so one without the other does not happen.
            if (mark is null || edge is null)
            {
                continue;
            }

            Unlink(&edge->AtkResNode);
            Unlink(&mark->AtkResNode);

            AtkComponentBase* component = PartyRow(list, row)->PartyMemberComponent;
            if (component is not null)
            {
                component->UldManager.UpdateDrawNodeList();
            }

            FreeNineGrid(edge);
            FreeNineGrid(mark);
        }
    }

    /// <summary>The party list is about to be torn down: our marks come out first.</summary>
    public static void ForgetPartyMarks(nint addonAddress)
    {
        if (s_partyMarksAddon != 0 && s_partyMarksAddon == addonAddress)
        {
            RemovePartyMarks();
        }
    }

    /// <summary>
    /// Writes each row of the party list to the log: who the game says is on it, which effects
    /// the game itself calls removable, and whether our mark is really on the screen.
    /// ⚠️ A diagnostic for <c>/wisp status</c>, builds strings. No names, only ids.
    /// </summary>
    public static unsafe void DumpPartyRows()
    {
        var list = (FFXIVClientStructs.FFXIV.Client.UI.AddonPartyList*)Services.GameGui.GetAddonByName("_PartyList", 1).Address;
        var numbers = FFXIVClientStructs.FFXIV.Client.UI.Arrays.PartyListNumberArray.Instance();
        if (list is null || numbers is null || AgentHUD.Instance() is null)
        {
            Services.Log.Information("[party] no party list window or no data for it.");
            return;
        }

        Services.Log.Information(
            "[party] players {0}, companions {1}, cross-world {2}, list shown {3}; Dalamud counts {4}, the HUD agent {5}.",
            numbers->PartyListCount,
            numbers->TrustCount,
            numbers->IsCrossRealmParty,
            list->AtkUnitBase.IsVisible,
            Services.Party.Length,
            AgentHUD.Instance()->PartyMemberCount);

        Span<uint> rows = stackalloc uint[PartyRows];
        ReadPartyRows(rows);
        var effects = new StatusEntry[StatusCapacity];

        for (int row = 0; row < PartyRows; row++)
        {
            if (rows[row] == 0u)
            {
                continue;
            }

            Span<int> data = row < PlayerRows
                ? numbers->PartyMembers[row].Data
                : numbers->TrustMembers[row - PlayerRows].Data;
            int listed = Math.Clamp(data[RowNumberStatusCount], 0, 10);
            int removable = 0;

            for (int i = 0; i < listed; i++)
            {
                removable += data[RowNumberDispellable + i] != 0 ? 1 : 0;
            }

            nint world = FindByEntityId(rows[row]);
            int count = ReadCharacterStatuses(world, effects);
            int ours = 0;

            for (int i = 0; i < count; i++)
            {
                ours += Data.StatusData.Of(effects[i].StatusId).CanDispel ? 1 : 0;
            }

            AtkNineGridNode* glow = PartyRow(list, row)->TargetGlow;
            AtkResNode* container = glow is null ? null : glow->AtkResNode.ParentNode;
            var mark = (AtkNineGridNode*)s_partyMarks[row];

            Services.Log.Information(
                "[party] row {0}: entity {1:X} loaded {2} | effects: list {3} (removable {4}), world {5} (removable {6}) | highlight container shown {7} | mark made {8}, on screen {9}",
                row,
                rows[row],
                world != 0,
                listed,
                removable,
                count,
                ours,
                container is not null && (container->NodeFlags & NodeFlags.Visible) != 0,
                mark is not null,
                mark is not null && ShownOnScreen(&mark->AtkResNode));
        }
    }

    /// <summary>Visible only if it and every node above it are.</summary>
    private static unsafe bool ShownOnScreen(AtkResNode* node)
    {
        for (AtkResNode* n = node; n != null; n = n->ParentNode)
        {
            if ((n->NodeFlags & NodeFlags.Visible) == 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// How big one of a node's own pixels is on the screen: its scale times the scale of
    /// everything above it, the window's own scale included (that sits on the root node).
    /// </summary>
    private static unsafe void ScreenScale(AtkResNode* node, out float x, out float y)
    {
        x = 1f;
        y = 1f;

        for (AtkResNode* n = node; n != null; n = n->ParentNode)
        {
            x *= n->ScaleX;
            y *= n->ScaleY;
        }
    }

    /// <summary>
    /// Writes every node of the cast bar window to the log, with the cast beside it.
    /// <para>
    /// ⚠️ A diagnostic, not a draw-path call: it builds strings. Only reached from
    /// <c>/wisp status</c>. Kept because a patch that rebuilds the cast bar moves
    /// <see cref="CastGaugeNodeId"/> and <see cref="CastFillNodeId"/>, and this is how they
    /// were measured the first time.
    /// </para>
    /// </summary>
    public static unsafe void DumpCastBar()
    {
        bool casting = ReadOwnCast(out float elapsed, out float total, out bool taken);
        Services.Log.Information(
            "[cast] casting={0} elapsed={1:0.000} total={2:0.000} taken={3}",
            casting,
            elapsed,
            total,
            taken);

        var addon = (AtkUnitBase*)Services.GameGui.GetAddonByName("_CastBar", 1).Address;
        if (addon is null)
        {
            Services.Log.Information("[cast] no _CastBar window.");
            return;
        }

        Services.Log.Information(
            "[cast] window visible={0} scale={1:0.000} nodes={2}",
            addon->IsVisible,
            addon->Scale,
            addon->UldManager.NodeListCount);

        for (int i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            AtkResNode* node = addon->UldManager.NodeList[i];
            if (node is null)
            {
                continue;
            }

            ScreenScale(node, out float scaleX, out float scaleY);
            Services.Log.Information(
                "[cast] node id={0} type={1} shown={2} screen=({3:0.0},{4:0.0}) size={5}x{6} scale=({7:0.000},{8:0.000}) parent={9}",
                node->NodeId,
                (int)node->Type,
                ShownOnScreen(node),
                node->ScreenX,
                node->ScreenY,
                node->Width,
                node->Height,
                scaleX,
                scaleY,
                node->ParentNode == null ? 0u : node->ParentNode->NodeId);
        }

        // Which pieces the fill's art list holds, and which one the game's fill wears — the
        // slide window's frame and fill are two of them.
        var fill = (AtkNineGridNode*)addon->GetNodeById(CastFillNodeId);
        if (fill is not null && fill->AtkResNode.Type == NodeType.NineGrid && fill->PartsList is not null)
        {
            Services.Log.Information(
                "[cast] fill wears part {0} of {1}; multiply=({2},{3},{4}) add=({5},{6},{7})",
                fill->PartId,
                fill->PartsList->PartCount,
                fill->AtkResNode.MultiplyRed,
                fill->AtkResNode.MultiplyGreen,
                fill->AtkResNode.MultiplyBlue,
                fill->AtkResNode.AddRed,
                fill->AtkResNode.AddGreen,
                fill->AtkResNode.AddBlue);
        }
    }

    /// <summary>
    /// The colour theme set in the game's own options, or -1 while the interface is not up.
    /// Dark is 0 and Clear Blue is 3 (measured), the same order as the UIColor sheet's columns.
    /// </summary>
    public static unsafe int ColourTheme()
    {
        AtkStage* stage = AtkStage.Instance();
        return stage is null || stage->AtkUIColorHolder is null ? -1 : stage->AtkUIColorHolder->ActiveColorThemeType;
    }

    // The game windows the Clear Blue style takes its art from. The character configuration
    // is two windows (measured 2026-10-27): the frame with tabs and buttons, and the page
    // inside it, which holds the check boxes, sliders, drop-downs and scroll bar.
    // DumpWindowArt also lists every open window, so a wrong name shows up as "not open"
    // next to the right one.
    private static readonly string[] ArtWindows = ["ConfigCharacter", "ConfigCharaOpeGeneral", "Character", "SystemMenu"];

    /// <summary>
    /// Writes which game texture every image and nine-grid of a few open game windows wears,
    /// and which cut of it. The Clear Blue style draws the game's own tabs, buttons and check
    /// boxes rather than approximating them (three drawn tabs missed the shape), and the paths
    /// come off the running window, so they are already resolved to the active colour theme.
    /// <para>⚠️ A diagnostic for <c>/wisp status</c>, builds strings.</para>
    /// </summary>
    public static unsafe void DumpWindowArt()
    {
        AtkStage* stage = AtkStage.Instance();
        Services.Log.Information(
            "[art] colour theme = {0}",
            stage is null || stage->AtkUIColorHolder is null ? -1 : stage->AtkUIColorHolder->ActiveColorThemeType);

        var manager = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
        if (manager is not null)
        {
            var open = new System.Text.StringBuilder();
            Span<Pointer<AtkUnitBase>> entries = manager->AllLoadedUnitsList.Entries;
            int count = Math.Min((int)manager->AllLoadedUnitsList.Count, entries.Length);

            for (int i = 0; i < count; i++)
            {
                AtkUnitBase* unit = entries[i].Value;
                if (unit is not null && unit->IsVisible)
                {
                    open.Append(unit->NameString).Append(' ');
                }
            }

            Services.Log.Information("[art] open windows: {0}", open.ToString());
        }

        // A parts list is shared by every node that uses it; each one is written out whole
        // once, because the tab and button states the node is not wearing right now are cuts
        // of the same list.
        var seen = new System.Collections.Generic.HashSet<nint>();

        foreach (string name in ArtWindows)
        {
            var unit = (AtkUnitBase*)Services.GameGui.GetAddonByName(name, 1).Address;
            if (unit is null || !unit->IsVisible)
            {
                Services.Log.Information("[art] {0}: not open", name);
                continue;
            }

            DumpArt(name, &unit->UldManager, 0, seen);
        }
    }

    private static unsafe void DumpArt(string path, AtkUldManager* uld, int depth, System.Collections.Generic.HashSet<nint> seen)
    {
        // Components nest (a tab bar holds tabs); four levels is far deeper than any window goes.
        if (depth > 4 || uld->NodeList is null)
        {
            return;
        }

        for (int i = 0; i < uld->NodeListCount; i++)
        {
            AtkResNode* node = uld->NodeList[i];
            if (node is null)
            {
                continue;
            }

            if ((int)node->Type >= 1000)
            {
                AtkComponentBase* component = ((AtkComponentNode*)node)->Component;
                if (component is null)
                {
                    continue;
                }

                AtkUldManager* inner = &component->UldManager;
                string kind = inner->BaseType == AtkUldManagerBaseType.Component && inner->Objects is not null
                    ? ((AtkUldComponentInfo*)inner->Objects)->ComponentType.ToString()
                    : "?";
                DumpArt($"{path}/{node->NodeId}:{kind}", inner, depth + 1, seen);
                continue;
            }

            AtkUldPartsList* parts;
            uint partId;
            string slices = string.Empty;

            if (node->Type == NodeType.Image)
            {
                var image = (AtkImageNode*)node;
                parts = image->PartsList;
                partId = image->PartId;
            }
            else if (node->Type == NodeType.NineGrid)
            {
                var grid = (AtkNineGridNode*)node;
                parts = grid->PartsList;
                partId = grid->PartId;
                slices = $" slices l{grid->LeftOffset} t{grid->TopOffset} r{grid->RightOffset} b{grid->BottomOffset}";
            }
            else
            {
                continue;
            }

            if (parts is null || parts->Parts is null || partId >= parts->PartCount)
            {
                continue;
            }

            AtkUldPart* part = &parts->Parts[partId];
            Services.Log.Information(
                "[art] {0}/{1} {2} size {3}x{4} shown={5} part {6} of list {7}: uv ({8},{9}) {10}x{11}{12} tex {13}",
                path,
                node->NodeId,
                node->Type,
                node->Width,
                node->Height,
                ShownOnScreen(node),
                partId,
                parts->Id,
                part->U,
                part->V,
                part->Width,
                part->Height,
                slices,
                TexturePath(part->UldAsset));

            if (seen.Add((nint)parts))
            {
                for (uint p = 0; p < parts->PartCount; p++)
                {
                    AtkUldPart* each = &parts->Parts[p];
                    Services.Log.Information(
                        "[art]   list {0} part {1}: uv ({2},{3}) {4}x{5} tex {6}",
                        parts->Id,
                        p,
                        each->U,
                        each->V,
                        each->Width,
                        each->Height,
                        TexturePath(each->UldAsset));
                }
            }
        }
    }

    private static unsafe string TexturePath(AtkUldAsset* asset)
    {
        if (asset is null)
        {
            return "-";
        }

        AtkTexture* texture = &asset->AtkTexture;
        if (texture->TextureType != TextureType.Resource
            || texture->Resource is null
            || texture->Resource->TexFileResourceHandle is null)
        {
            return $"(type {texture->TextureType})";
        }

        return texture->Resource->TexFileResourceHandle->FileName.ToString();
    }

    private static AtkCursor.CursorType Shape(ImGuiMouseCursor cursor) => cursor switch
    {
        // The game's own word for the pointing hand it shows over anything you can click.
        ImGuiMouseCursor.Hand => AtkCursor.CursorType.Clickable,
        ImGuiMouseCursor.TextInput => AtkCursor.CursorType.TextInput,
        ImGuiMouseCursor.ResizeEw => AtkCursor.CursorType.ResizeWE,
        ImGuiMouseCursor.ResizeNs => AtkCursor.CursorType.ResizeNS,
        ImGuiMouseCursor.ResizeNesw => AtkCursor.CursorType.ResizeNESW,
        ImGuiMouseCursor.ResizeNwse => AtkCursor.CursorType.ResizeNWSE,
        ImGuiMouseCursor.ResizeAll => AtkCursor.CursorType.Grab,
        ImGuiMouseCursor.NotAllowed => AtkCursor.CursorType.NoAccess,
        _ => AtkCursor.CursorType.Arrow,
    };
}
