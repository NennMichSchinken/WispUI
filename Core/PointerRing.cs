using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using WispUI.Style;

namespace WispUI.Core;

/// <summary>
/// The mouse ring as part of the pointer itself (Florian, 2026-12-28).
/// <para>
/// A ring drawn into the game's picture is as old as that picture is when it reaches the
/// screen, and on a busy graphics card that is several frames: it trails the pointer, which
/// Windows draws on its own. So the ring goes where the pointer is. Whenever the game hands
/// Windows one of its pointers, Windows gets the same one with the ring round it.
/// </para>
/// <para>
/// 🔴 Only the game's own calls pass through here (its import table, not Windows' function),
/// the game's pointers themselves are never touched, and everything is put back when this is
/// switched off. Where the pointer is not the game's — over another plugin's window, while the
/// camera is turned — <see cref="OnScreen"/> says no and the ring is drawn the old way.
/// </para>
/// </summary>
internal sealed class PointerRing : IDisposable
{
    /// <summary>The game has sixteen shapes. Twice that, and then no more are made.</summary>
    private const int MaxShapes = 32;

    private delegate nint SetCursorCall(nint pointer);

    private readonly object m_lock = new();
    private readonly nint[] m_plain = new nint[MaxShapes];
    private readonly nint[] m_ringed = new nint[MaxShapes];
    private int m_count;

    /// <summary>Ours that could not be given back where we stood; the game's next call does it.</summary>
    private readonly List<nint> m_retired = new();

    private Hook<SetCursorCall>? m_hook;
    private bool m_failed;

    /// <summary>What the game last asked for, and on which thread: a pointer belongs to one.</summary>
    private nint m_last;
    private uint m_thread;

    private bool m_on;
    private float m_size;
    private float m_line;
    private uint m_colour;
    private int m_pointerSize;

    /// <summary>Once per game tick: on or off, and what the ring looks like.</summary>
    public void Settle(bool on, float size, float line, uint colour)
    {
        on &= !m_failed;
        int pointerSize = on ? NativeUi.PointerSize() : 0;
        if (on == m_on && (!on || (size == m_size && line == m_line && colour == m_colour && pointerSize == m_pointerSize)))
        {
            return;
        }

        lock (m_lock)
        {
            m_on = on;
            m_size = size;
            m_line = line;
            m_colour = colour;
            m_pointerSize = pointerSize;
            if (this.PutBack() && on)
            {
                // At once, so a slider shows what it does while the mouse holds still.
                SetCursor(this.Ringed(m_last));
            }
        }

        try
        {
            if (on)
            {
                m_hook ??= Services.Interop.HookFromImport<SetCursorCall>(null, "user32.dll", "SetCursor", 0u, this.OnSetCursor);
                m_hook.Enable();
            }
            else
            {
                m_hook?.Disable();
            }
        }
        catch (Exception e)
        {
            // The drawn ring takes over by itself.
            Services.Log.Warning(e, "The mouse ring could not be put into the pointer; it is drawn instead.");
            m_failed = true;
            m_on = false;
        }
    }

    /// <summary>Whether the pointer on the screen right now is wearing the ring.</summary>
    public bool OnScreen()
    {
        if (!m_on)
        {
            return false;
        }

        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && (info.Flags & Showing) != 0 && info.Pointer != 0 && this.IndexOf(m_ringed, info.Pointer) >= 0;
    }

    public void Dispose()
    {
        lock (m_lock)
        {
            m_hook?.Disable();
            m_hook?.Dispose();
            m_hook = null;
            m_on = false;
            this.PutBack();
        }
    }

    private nint OnSetCursor(nint pointer)
    {
        lock (m_lock)
        {
            Hook<SetCursorCall>? hook = m_hook;

            // Somebody who asked Windows for the pointer and hands it back means the plain one.
            pointer = this.Plain(pointer);
            m_last = pointer;
            m_thread = GetCurrentThreadId();

            // 🔴 The game called us: an exception must not leave here, or it goes down with it.
            nint shown;
            try
            {
                shown = this.Ringed(pointer);
            }
            catch (Exception e)
            {
                Services.Log.Warning(e, "The mouse ring could not be put into the pointer; it is drawn instead.");
                m_failed = true;
                m_on = false;
                shown = pointer;
            }

            nint before = this.Plain(hook is null || hook.IsDisposed ? SetCursor(shown) : hook.Original(shown));

            for (int i = 0; i < m_retired.Count; i++)
            {
                PointerArt.Release(m_retired[i]);
            }

            m_retired.Clear();
            return before;
        }
    }

    private nint Plain(nint pointer)
    {
        int at = this.IndexOf(m_ringed, pointer);
        return at < 0 ? pointer : m_plain[at];
    }

    /// <summary>The same pointer with the ring, made the first time it is asked for.</summary>
    private nint Ringed(nint pointer)
    {
        if (pointer == 0 || !m_on)
        {
            return pointer;
        }

        int at = this.IndexOf(m_plain, pointer);
        if (at < 0)
        {
            if (m_count == MaxShapes)
            {
                return pointer;
            }

            at = m_count;
            m_plain[at] = pointer;

            // Zero for one that cannot wear it, remembered so it is not tried again.
            m_ringed[at] = PointerArt.WithRing(pointer, m_size, m_line, m_colour);
            m_count++;
        }

        return m_ringed[at] == 0 ? pointer : m_ringed[at];
    }

    private int IndexOf(nint[] list, nint pointer)
    {
        for (int i = 0; i < m_count; i++)
        {
            if (list[i] == pointer && pointer != 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The game's own pointer back on the screen, and ours given back to Windows. 🔴 One still
    /// in use must not be destroyed, and only the thread that set it can change it; from any
    /// other they wait for the game's next call, or for Windows when there is none.
    /// </summary>
    /// <returns>Whether one of ours was on the screen.</returns>
    private bool PutBack()
    {
        bool free = m_thread == 0u || m_thread == GetCurrentThreadId();
        bool worn = free && this.IndexOf(m_ringed, GetCursor()) >= 0;
        if (worn)
        {
            SetCursor(m_last);
        }

        for (int i = 0; i < m_count; i++)
        {
            if (m_ringed[i] != 0 && free)
            {
                PointerArt.Release(m_ringed[i]);
            }
            else if (m_ringed[i] != 0)
            {
                m_retired.Add(m_ringed[i]);
            }

            m_plain[i] = 0;
            m_ringed[i] = 0;
        }

        m_count = 0;
        return worn;
    }

    private const int Showing = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public int Flags;
        public nint Pointer;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    private static extern nint GetCursor();

    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint pointer);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
