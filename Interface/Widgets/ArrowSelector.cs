using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using WispUI.Core;
using WispUI.Localization;
using WispUI.Style;

namespace WispUI.Interface.Widgets;

/// <summary>Draws an item's live preview into the face of a selector, or into a popup row.</summary>
internal delegate void ArrowPreview<in T>(ImDrawListPtr dl, T item, Vector2 min, Vector2 max);

/// <summary>
/// How one selector behaves. A settings object rather than a row of boolean parameters,
/// so a call site reads as a description of the control instead of a puzzle.
/// </summary>
internal sealed class ArrowSelectorOptions<T>
{
    /// <summary>
    /// The name of an item. It must return a string that already exists — a formatter that
    /// builds one would allocate on every frame of every selector on screen.
    /// </summary>
    public required Func<T, string> Label { get; init; }

    /// <summary>
    /// Paints the item itself into the face. Where a choice has a visual result — a bar
    /// fill, a font, a shape — this preview is the actual point of the control, and the
    /// name beside it is only the label for what you already see.
    /// </summary>
    public ArrowPreview<T>? DrawPreview { get; init; }

    /// <summary>Clicking the face opens the full list. Worth it for long lists, noise for three entries.</summary>
    public bool EnablePopupList { get; init; }

    /// <summary>A search box above that list. Independent of the list itself.</summary>
    public bool EnableSearch { get; init; }

    /// <summary>The "2 / 9" on the right, which says where in the list you are without opening it.</summary>
    public bool ShowCounter { get; init; } = true;

    /// <summary>
    /// Off by default: an arrow that stops, greyed out, tells you where you are in the list,
    /// which is worth more than saving a few clicks on the way round.
    /// </summary>
    public bool WrapAround { get; init; }

    /// <summary>
    /// Drops the two arrows and leaves the face on its own, as a plain dropdown.
    /// <para>
    /// For a list nobody walks one step at a time. Arrows are what makes this control worth
    /// having when the choices are few and each one is worth seeing on the way past — nine
    /// bar styles, three colour modes. Against a job's whole action list they are furniture
    /// that suggests a way of using it nobody would (Florian, 2026-09-12).
    /// </para>
    /// </summary>
    public bool HideArrows { get; init; }

    /// <summary>
    /// Drops the box as well: no edge, no filled face, just what the item looks like and what
    /// it is called, with the whole strip clickable.
    /// <para>
    /// For a list that reads as a list rather than as a form. On a bindings row the left-hand
    /// side is a statement of what the binding does, and a field drawn round it would make the
    /// row look like two settings side by side instead of one thing with a key beside it
    /// (Florian, 2026-09-12).
    /// </para>
    /// </summary>
    public bool Flat { get; init; }

    /// <summary>
    /// How large the preview is drawn, or null for the default strip.
    /// <para>
    /// The default is wide and short, which is the right shape for what previews were built
    /// for — a bar fill, a texture, a gradient. An icon is square, and stretched into that
    /// strip it comes out smeared (Florian, 2026-09-12). The shape belongs to what is being
    /// previewed, so the caller says.
    /// </para>
    /// </summary>
    public Vector2? PreviewSize { get; init; }

    /// <summary>
    /// What the face says while nothing has been chosen, or null if this control always has
    /// an answer.
    /// <para>
    /// Most selectors do always have one — a bar style, a font, an anchor. A row added to a
    /// list does not: it is added precisely in order to choose, and starting it on the first
    /// entry of the list puts a real spell in front of somebody who has not picked one yet
    /// (Florian, 2026-09-19). Setting this makes index -1 a legal state rather than an error
    /// to be corrected.
    /// </para>
    /// </summary>
    public string? Placeholder { get; init; }

    /// <summary>
    /// Whether an item is still on offer, or null to offer all of them.
    /// <para>
    /// For a list of rows that each pick one thing: a choice already made by another row is
    /// no longer worth showing, and a list that keeps shrinking as it fills is easier to read
    /// than one that never changes (Florian, 2026-09-19). Only the open list is affected —
    /// the face still draws whatever the row holds, because a row must be able to show a
    /// choice this predicate would now hide.
    /// </para>
    /// </summary>
    public Func<T, bool>? Available { get; init; }

    /// <summary>
    /// What an item does, shown under its name while the pointer rests on it in the open
    /// list, or null for a list whose names say everything.
    /// <para>
    /// Asked only for the row under the pointer, so the text may be fetched on the first ask
    /// and kept — which is how the callers do it, rather than reading a sheet for a list
    /// nobody has opened.
    /// </para>
    /// </summary>
    public Func<T, string>? Describe { get; init; }
}

/// <summary>
/// The one selection control in the suite: <c>◀ preview + name ▶</c>, with the full list a
/// click away on the face. Bar textures, fonts, shapes, fill directions and colour schemes
/// all use this same class — a second selection widget would be a rule break, not a style
/// choice, because an improvement here has to reach every one of them.
/// <para>
/// One instance per control, held by the screen. Ids and the counter caption are built in
/// the constructor and reused, so drawing allocates nothing; the popup, which only exists
/// while it is open, is the one place that builds strings.
/// </para>
/// </summary>
internal sealed class ArrowSelector<T>
{
    private readonly IReadOnlyList<T> m_items;
    private readonly ArrowSelectorOptions<T> m_options;

    private readonly string m_idPrev;
    private readonly string m_idNext;
    private readonly string m_idFace;
    private readonly string m_idPopup;
    private readonly string m_idSearch;
    private readonly string m_idList;
    private readonly string m_idRow;

    // "3 / 9" is rebuilt only when it actually reads differently.
    private string m_counter = string.Empty;
    private int m_counterFor = -1;

    /// <summary>
    /// Which drawing of this selector has its list open, as ImGui's own resolved id, or zero
    /// for none.
    /// <para>
    /// 🔴 Not a boolean, because one selector object is drawn many times in a frame: every
    /// row of a list shares the instance and is told apart only by the id pushed around it.
    /// A boolean said "a list is open" without saying whose, so the next row down asked ImGui
    /// for a popup under a different id, was told there was none, and wrote the flag back to
    /// false — the list opened and shut inside one frame. It held together only while exactly
    /// one row in the window used a picker, which was true of the bindings list and stopped
    /// being true the moment a second list of spells arrived (2026-09-19).
    /// </para>
    /// </summary>
    private uint m_openId;

    /// <summary>
    /// Set by <see cref="RequestOpen"/> and consumed by the next drawing, which is what makes
    /// "open the list for the row that is about to appear" expressible: the row does not
    /// exist yet when the button that made it was pressed.
    /// </summary>
    private bool m_openRequested;

    private bool m_focusSearch;
    private string m_query = string.Empty;

    public ArrowSelector(string id, IReadOnlyList<T> items, ArrowSelectorOptions<T> options)
    {
        m_items = items;
        m_options = options;

        // Built once. The ids have to be stable and unique, and string work in the draw path
        // is exactly what the performance rules forbid.
        m_idPrev = id + "-prev";
        m_idNext = id + "-next";
        m_idFace = id + "-face";
        m_idPopup = id + "-pop";
        m_idSearch = id + "-search";
        m_idList = id + "-list";
        m_idRow = id + "-row";
    }

    /// <summary>How tall the control is. The caller advances by this plus a rhythm token.</summary>
    public static float Height => Tokens.Metric.FieldControlHeight;

    /// <summary>
    /// Opens the list on the next drawing of this selector, as though its face had been
    /// clicked. For a row added by a button: the row it belongs to is drawn the frame after
    /// the press, so there is nothing to click yet when the press happens.
    /// </summary>
    public void RequestOpen() => m_openRequested = true;

    /// <summary>
    /// Draws the control and reports whether the selection changed this frame. A change is
    /// live at once; writing it to disk is the caller's job, and is debounced.
    /// </summary>
    public bool Draw(ref int index, float x, float y, float width)
    {
        float height = Tokens.Metric.FieldControlHeight;
        float arrow = Tokens.Metric.SelectorArrow;
        ImDrawListPtr dl = ImGui.GetWindowDrawList();

        int count = m_items.Count;
        if (count == 0)
        {
            DrawEmpty(dl, x, y, width, height);
            return false;
        }

        // Nothing chosen yet, where that is a state this control has. Left alone: -1 is what
        // the caller stored and what it expects back until somebody picks something.
        bool unset = m_options.Placeholder is not null && index < 0;

        // A stored index can outlive the list it pointed into — a texture removed, a list
        // shortened by an update. Fall back to the first entry and say so, rather than throw
        // in the draw path.
        if (!unset && (index < 0 || index >= count))
        {
            Services.Log.Warning($"Selector {m_idFace} had index {index} for {count} items; fell back to the first.");
            index = 0;
        }

        bool wrap = m_options.WrapAround;

        // Unset sits before the first entry, so the left arrow has nowhere to go and the
        // right one steps onto entry zero — the same reading as anywhere else in the list.
        bool atStart = !wrap && index <= 0;
        bool atEnd = !wrap && index == count - 1;

        bool bare = m_options.HideArrows;
        bool changed = false;

        // One object from end to end, in the game's own drop-down art: an arrow at each end to
        // step through the list, the value between them to open it.
        bool art = !m_options.Flat && GameArt.Stretched(dl, GameArt.DropDown, new Vector2(x, y), new Vector2(x + width, y + height));

        if (!m_options.Flat && !art)
        {
            dl.AddRectFilled(new Vector2(x, y), new Vector2(x + width, y + height), Tokens.Col.Control, Tokens.Radius.Control);
        }

        if (!bare)
        {
            if (this.Arrow(dl, m_idPrev, x, y, arrow, height, true, !atStart, Strings.SelectorAtStart))
            {
                index = Step(index, -1, count, wrap);
                changed = true;
            }

            if (this.Arrow(dl, m_idNext, x + width - arrow, y, arrow, height, false, !atEnd, Strings.SelectorAtEnd))
            {
                index = Step(index, 1, count, wrap);
                changed = true;
            }
        }

        float faceX = bare ? x : x + arrow;
        float faceWidth = bare ? width : width - (arrow * 2f);
        bool faceClicked = this.DrawFace(dl, index, count, faceX, y, faceWidth, height, out bool focused);

        // The arrow keys do what the arrow buttons do, as long as the control has the focus.
        if (focused)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow) && !atStart)
            {
                index = Step(index, -1, count, wrap);
                changed = true;
            }
            else if (ImGui.IsKeyPressed(ImGuiKey.RightArrow) && !atEnd)
            {
                index = Step(index, 1, count, wrap);
                changed = true;
            }
        }

        // The id this drawing of the selector resolves to, which is the popup's own id under
        // whatever the caller has pushed around it.
        uint popupId = ImGui.GetID(m_idPopup);

        // Asked for from outside, and taken by whichever drawing comes first — which is the
        // caller's job to arrange, by asking immediately before the row it means.
        bool opening = m_openRequested;
        m_openRequested = false;

        if ((faceClicked || opening) && m_options.EnablePopupList)
        {
            m_openId = popupId;
            m_focusSearch = m_options.EnableSearch;
            m_query = string.Empty;
            ImGui.OpenPopup(m_idPopup);
        }

        if (m_openId == popupId)
        {
            changed |= this.DrawPopup(ref index, x, y + height + Tokens.Metric.PopupGap, width);
        }

        return changed;
    }

    private static int Step(int index, int by, int count, bool wrap) =>
        wrap ? ((index + by) % count + count) % count : Math.Clamp(index + by, 0, count - 1);

    /// <summary>
    /// An empty list draws a disabled control and says so. The list being empty is a state,
    /// not a failure, and it must never take the window down with it.
    /// </summary>
    private static void DrawEmpty(ImDrawListPtr dl, float x, float y, float width, float height)
    {
        Vector2 min = new(x, y);
        Vector2 max = new(x + width, y + height);
        float alpha = Tokens.Col.DisabledAlpha;

        if (!GameArt.Stretched(dl, GameArt.DropDown, min, max, Tokens.Col.Faded(0xFFFFFFFFu, alpha)))
        {
            dl.AddRectFilled(min, max, Tokens.Col.Faded(Tokens.Col.Control, alpha), Tokens.Radius.Control);
        }

        Chrome.ArtText(
            dl,
            Ink.Role.Body,
            new Vector2(
                x + (Tokens.Metric.SelectorPaddingX * 2f),
                Chrome.CenterY(y, height, Ink.Role.Body) - Tokens.Metric.FieldTextLift),
            Tokens.Col.InkOnArtRest,
            Tokens.Col.ArtInkEdge,
            Strings.SelectorEmpty);
    }

    /// <summary>
    /// One arrow button: the game's own arrow, turned on its side. The triangle that stands in
    /// until the file is loaded is drawn rather than typed, so it never depends on a glyph
    /// being in the game font.
    /// </summary>
    private bool Arrow(
        ImDrawListPtr dl,
        string id,
        float x,
        float y,
        float width,
        float height,
        bool pointsLeft,
        bool enabled,
        string disabledReason)
    {
        Vector2 min = new(x, y);
        Vector2 max = new(x + width, y + height);

        ImGui.SetCursorScreenPos(min);
        ImGui.InvisibleButton(id, new Vector2(width, height));
        bool hovered = ImGui.IsItemHovered();
        Chrome.ShowHand(hovered && enabled);
        bool clicked = enabled && ImGui.IsItemClicked();

        if (hovered && enabled)
        {
            Veil(dl, min, max);
        }

        // The end of the field is round, so the middle of what is left lies a little inwards.
        float inward = pointsLeft ? Tokens.Space.Xs : -Tokens.Space.Xs;
        Vector2 centre = new(
            MathF.Round(x + (width * 0.5f) + inward),
            MathF.Round(y + (height * 0.5f)) - Tokens.Metric.FieldTextLift);
        uint ink = Tokens.Col.Faded(Tokens.Col.InkOnArt, enabled ? 1f : Tokens.Col.DisabledAlpha);

        if (GameArt.Arrow(dl, centre, Tokens.Metric.SelectorArrowSide, pointsLeft, ink))
        {
            if (!enabled)
            {
                Chrome.TooltipOnHover(disabledReason);
            }

            return clicked;
        }

        float glyph = Tokens.Metric.SelectorGlyph;
        float cx = centre.X;
        float cy = centre.Y;
        float half = MathF.Round(glyph * 0.5f);

        if (pointsLeft)
        {
            dl.AddTriangleFilled(
                new Vector2(cx - half, cy),
                new Vector2(cx + half, cy - glyph),
                new Vector2(cx + half, cy + glyph),
                ink);
        }
        else
        {
            dl.AddTriangleFilled(
                new Vector2(cx + half, cy),
                new Vector2(cx - half, cy + glyph),
                new Vector2(cx - half, cy - glyph),
                ink);
        }

        if (!enabled)
        {
            Chrome.TooltipOnHover(disabledReason);
        }

        return clicked;
    }

    /// <summary>
    /// The middle of the control: preview, name, counter. Lettered in white on the game's art,
    /// and in the window's own ink where the control is flat and has none behind it.
    /// </summary>
    private bool DrawFace(
        ImDrawListPtr dl,
        int index,
        int count,
        float x,
        float y,
        float width,
        float height,
        out bool focused)
    {
        Vector2 min = new(x, y);
        Vector2 max = new(x + width, y + height);

        ImGui.SetCursorScreenPos(min);
        ImGui.InvisibleButton(m_idFace, new Vector2(width, height));
        bool hovered = ImGui.IsItemHovered();
        Chrome.ShowHand(hovered && m_options.EnablePopupList);
        bool clicked = ImGui.IsItemClicked();
        focused = ImGui.IsItemFocused();

        bool openable = m_options.EnablePopupList;

        bool flat = m_options.Flat;
        float lift = flat ? 0f : Tokens.Metric.FieldTextLift;
        uint edge = flat ? 0u : Tokens.Col.ArtInkEdge;

        if (!flat && hovered && openable)
        {
            Veil(dl, min, max);
        }

        bool unset = index < 0;
        T item = unset ? default! : m_items[index];
        float pad = Tokens.Metric.SelectorPaddingX;
        float left = x + pad;
        float right = max.X - pad;

        if (m_options.DrawPreview is not null)
        {
            Vector2 swatch = m_options.PreviewSize ?? Tokens.Metric.SelectorSwatch;
            float swatchTop = MathF.Round(y + ((height - swatch.Y) * 0.5f)) - lift;
            Vector2 swatchMin = new(left, swatchTop);
            Vector2 swatchMax = new(left + swatch.X, swatchTop + swatch.Y);

            if (unset)
            {
                // An empty square where the picture will be, so a row waiting to be filled
                // in starts its text on the same column as the rows above it.
                dl.AddRectFilled(swatchMin, swatchMax, Tokens.Col.Control2, Tokens.Radius.Control);
            }
            else
            {
                m_options.DrawPreview(dl, item, swatchMin, swatchMax);
            }

            left = swatchMax.X + Tokens.Space.Md;
        }

        if (m_options.ShowCounter && !unset)
        {
            string counter = this.Counter(index, count);
            float counterWidth = Ink.Measure(Ink.Role.Small, counter).X;
            Chrome.ArtText(
                dl,
                Ink.Role.Small,
                new Vector2(MathF.Round(right - counterWidth), Chrome.CenterY(y, height, Ink.Role.Small) - lift),
                flat ? Tokens.Col.InkFaint : Tokens.Col.InkOnArtRest,
                edge,
                counter);
            right -= counterWidth + Tokens.Space.Md;
        }

        // Clipped rather than shortened with an ellipsis: building a shortened string would
        // mean allocating one per frame for a case that barely comes up.
        if (right > left)
        {
            dl.PushClipRect(new Vector2(left, min.Y), new Vector2(right, max.Y), true);
            uint ink = flat
                ? (unset ? Tokens.Col.InkFaint : Tokens.Col.Ink)
                : (unset ? Tokens.Col.InkOnArtRest : Tokens.Col.InkOnArt);
            Chrome.ArtText(
                dl,
                Ink.Role.Body,
                new Vector2(left, Chrome.CenterY(y, height, Ink.Role.Body) - lift),
                ink,
                edge,
                unset ? m_options.Placeholder! : m_options.Label(item));
            dl.PopClipRect();
        }

        // On the row itself as well as in the open list (Florian, 2026-09-19). A list you
        // have filled in is the one you come back to, and having to open a picker to be
        // reminded what the spell in it does would be the wrong way round.
        if (hovered && !unset)
        {
            this.Explain(item);
        }

        return clicked;
    }

    /// <summary>What the part of the field under the pointer lightens by, kept off the picture's own edge.</summary>
    private static void Veil(ImDrawListPtr dl, Vector2 min, Vector2 max)
    {
        Vector2 inset = new(Tokens.Px(2f), Tokens.Metric.ButtonVeilInset);
        dl.AddRectFilled(min + inset, max - inset, Tokens.Col.HoverVeil, Tokens.Radius.Strip);
    }

    private string Counter(int index, int count)
    {
        if (index != m_counterFor)
        {
            m_counterFor = index;
            m_counter = (index + 1).ToString(CultureInfo.InvariantCulture)
                + " / "
                + count.ToString(CultureInfo.InvariantCulture);
        }

        return m_counter;
    }

    /// <summary>
    /// The full list, for when you know what you want and the arrows are the long way round.
    /// It is an ImGui popup rather than something drawn in place, so it is not clipped by
    /// the scrolling settings area and closes on a click outside or on escape by itself.
    /// </summary>
    private bool DrawPopup(ref int index, float x, float y, float width)
    {
        float pad = Tokens.Metric.PopupListPadding;
        float rowHeight = Tokens.Metric.PopupRowHeight;

        // 🔴 Never wider than the list needs, whatever the control under it is. On a bindings
        // row the name takes most of the row, and a popup that matched it was a column of
        // short names in a very wide box (Florian, 2026-09-12). It still may not be narrower
        // than the control, or it would look like it belongs to something else.
        float popupWidth = MathF.Min(width, Tokens.Metric.PopupMaxWidth);

        ImGui.SetNextWindowPos(new Vector2(x, y));
        ImGui.SetNextWindowSize(new Vector2(popupWidth, 0f));

        // A popup takes its rounding and its border from the popup style vars, not from the
        // window ones — setting WindowBorderSize here leaves it with no border at all.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad));
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, Tokens.Radius.Control);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, Tokens.Radius.Control);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, Tokens.Line(1f));
        ImGui.PushStyleVar(
            ImGuiStyleVar.FramePadding,
            new Vector2(Tokens.Space.Md, MathF.Round((Tokens.Metric.PopupSearchHeight - Ink.LineHeight(Ink.Role.Body)) * 0.5f)));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0f, Tokens.Space.Sm));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, 0u);
        ImGui.PushStyleColor(ImGuiCol.Border, Tokens.Col.ControlEdge);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Tokens.Col.FieldOnDark);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, 0u);
        ImGui.PushStyleColor(ImGuiCol.Text, Tokens.Col.ListInk);

        bool changed = false;
        Ink.Push(Ink.Role.Body);

        if (ImGui.BeginPopup(m_idPopup))
        {
            DrawListArt(pad);

            // Escape is handled by the window, which cannot close a popup from the outside.
            if (Chrome.ClosePopupRequested)
            {
                ImGui.CloseCurrentPopup();
            }

            if (m_options.EnableSearch)
            {
                if (m_focusSearch)
                {
                    ImGui.SetKeyboardFocusHere();
                    m_focusSearch = false;
                }

                ImGui.SetNextItemWidth(-1f);
                ImGui.InputTextWithHint(m_idSearch, Strings.SearchHint, ref m_query, 64);
            }

            int matches = this.CountMatches();
            float listHeight = Math.Max(1, Math.Min(matches, Tokens.Metric.PopupRows)) * rowHeight;

            // The rows stand edge to edge, their own height is all the air they get: a gap on
            // top of it made the last of nine rows fall out of a list measured for nine.
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

            if (ImGui.BeginChild(m_idList, new Vector2(0f, listHeight)))
            {
                if (matches == 0)
                {
                    ImGui.SetCursorPos(new Vector2(Tokens.Space.Sm, Tokens.Space.Sm));
                    Ink.Push(Ink.Role.Small);
                    ImGui.PushStyleColor(ImGuiCol.Text, Tokens.Col.ListInk);

                    // Two different nothings. Nothing typed and nothing shown means the
                    // caller has taken every item off offer, which is not a failed search.
                    ImGui.TextUnformatted(m_query.Length == 0 ? Strings.SelectorEmpty : Strings.SearchNoMatch);
                    ImGui.PopStyleColor();
                    Ink.Pop(Ink.Role.Small);
                }
                else
                {
                    for (int i = 0; i < m_items.Count; i++)
                    {
                        if (!this.Matches(m_items[i]))
                        {
                            continue;
                        }

                        if (this.DrawRow(i, index, rowHeight))
                        {
                            index = i;
                            changed = true;
                            m_openId = 0u;
                            ImGui.CloseCurrentPopup();
                        }
                    }
                }
            }

            ImGui.EndChild();
            ImGui.PopStyleVar();
            ImGui.EndPopup();
        }
        else
        {
            // Clicked away or dismissed with escape — ImGui has already closed it.
            m_openId = 0u;
        }

        Ink.Pop(Ink.Role.Body);
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(7);
        return changed;
    }

    /// <summary>The game's own list background, behind everything the popup is about to hold.</summary>
    private static void DrawListArt(float corner)
    {
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        Vector2 min = ImGui.GetWindowPos();
        Vector2 max = min + ImGui.GetWindowSize();
        float line = Tokens.Px(2f);

        // The popup clips to inside its own padding, and the frame lies in that padding.
        dl.PushClipRect(min, max, false);

        // The picture lets a little through, so the window's surface goes under it: a list
        // shows the game's grain, never the controls it covers.
        dl.AddRectFilled(min + new Vector2(line, line), max - new Vector2(line, line), Tokens.Col.Panel, Tokens.Radius.Strip);

        if (!GameArt.Framed(dl, GameArt.List, min, max, corner))
        {
            dl.AddRect(min, max, Tokens.Col.PopupEdge, Tokens.Radius.Strip, ImDrawFlags.RoundCornersAll, Tokens.Line(1f));
        }

        dl.PopClipRect();
    }

    private bool DrawRow(int i, int selected, float rowHeight)
    {
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        Vector2 min = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        Vector2 max = new(min.X + width, min.Y + rowHeight);

        ImGui.PushID(i);
        ImGui.InvisibleButton(m_idRow, new Vector2(width, rowHeight));
        bool hovered = ImGui.IsItemHovered();
        Chrome.ShowHand(hovered);
        bool clicked = ImGui.IsItemClicked();
        ImGui.PopID();

        bool isSelected = i == selected;
        if (isSelected || hovered)
        {
            float air = Tokens.Line(1f);
            Chrome.Strip(dl, new Vector2(min.X, min.Y + air), new Vector2(max.X, max.Y - air), isSelected);
        }

        T item = m_items[i];
        float left = min.X + Tokens.Space.Md;
        if (m_options.DrawPreview is not null)
        {
            Vector2 swatch = m_options.PreviewSize ?? Tokens.Metric.PopupSwatch;
            float top = MathF.Round(min.Y + ((rowHeight - swatch.Y) * 0.5f));
            m_options.DrawPreview(dl, item, new Vector2(left, top), new Vector2(left + swatch.X, top + swatch.Y));
            left += swatch.X + Tokens.Space.Md;
        }

        uint ink = isSelected ? Tokens.Col.StripInk : Tokens.Col.ListInk;
        Ink.Draw(
            dl,
            Ink.Role.Body,
            new Vector2(left, Chrome.CenterY(min.Y, rowHeight, Ink.Role.Body)),
            ink,
            m_options.Label(item));

        if (hovered)
        {
            this.Explain(item);
        }

        return clicked;
    }

    /// <summary>
    /// The tooltip for whatever the pointer is on: what the item is called, and what it does
    /// underneath. Nothing at all when the list has no descriptions or this item has no text,
    /// rather than a box with a heading and a blank.
    /// </summary>
    private void Explain(T item)
    {
        if (m_options.Describe is null)
        {
            return;
        }

        string text = m_options.Describe(item);

        if (text.Length > 0)
        {
            Chrome.Tooltip(m_options.Label(item), text);
        }
    }

    private int CountMatches()
    {
        if (m_query.Length == 0 && m_options.Available is null)
        {
            return m_items.Count;
        }

        int matches = 0;
        for (int i = 0; i < m_items.Count; i++)
        {
            if (this.Matches(m_items[i]))
            {
                matches++;
            }
        }

        return matches;
    }

    /// <summary>
    /// Whether an item is shown in the open list: what the caller still offers, narrowed by
    /// what has been typed.
    /// </summary>
    private bool Matches(T item) =>
        (m_options.Available is null || m_options.Available(item))
        && (m_query.Length == 0
            || m_options.Label(item).Contains(m_query, StringComparison.OrdinalIgnoreCase));
}
