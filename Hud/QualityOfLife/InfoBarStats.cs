using System;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Gui.Dtr;
using WispUI.Core;
using WispUI.Localization;

namespace WispUI.Hud.QualityOfLife;

/// <summary>
/// Frame rate and ping in the server info bar, beside the entry that opens WispUI (Florian,
/// 2026-12-28: one entry instead of two plugins).
/// <para>
/// The frame rate is the game's own number. The game keeps none for the ping while playing, so
/// the ping is an ordinary one, sent to the server the game is already connected to and to
/// nothing else. It is sent off the game's thread, every few seconds, and only while shown.
/// </para>
/// </summary>
internal sealed class InfoBarStats : IDisposable
{
    private const long TextMs = 1000L;
    private const long PingMs = 5000L;
    private const int AnswerMs = 2000;

    /// <summary>The ports the game's world servers listen on.</summary>
    private const int FirstPort = 54992;
    private const int LastPort = 55551;

    private const int NoAnswer = -1;

    private readonly Configuration m_config;
    private readonly Action m_open;
    private readonly CancellationTokenSource m_stop = new();

    private IDtrBarEntry? m_entry;
    private bool m_failed;
    private long m_nextText;
    private long m_nextPing;
    private int m_shownFps = -1;
    private int m_shownPing = -1;
    private int m_shownParts = -1;

    /// <summary>Written by the ping's own thread, read by the tick.</summary>
    private volatile int m_ping = NoAnswer;
    private volatile bool m_pinging;

    public InfoBarStats(Configuration config, Action open)
    {
        m_config = config;
        m_open = open;
    }

    /// <summary>Once per game tick; does something once a second.</summary>
    public void Tick()
    {
        Configuration.QualityOfLifeConfig cfg = m_config.QualityOfLife;
        if (!cfg.StatsEnabled || (!cfg.StatsFps && !cfg.StatsPing))
        {
            this.RemoveEntry();
            return;
        }

        long now = Environment.TickCount64;
        if (now < m_nextText || m_failed)
        {
            return;
        }

        m_nextText = now + TextMs;

        if (cfg.StatsPing && now >= m_nextPing && !m_pinging && Services.ClientState.IsLoggedIn)
        {
            m_nextPing = now + PingMs;
            m_pinging = true;
            _ = Task.Run(this.AskServer);
        }

        this.Show(cfg);
    }

    public void Dispose()
    {
        // Not disposed itself: an answer may still be on its way and look at it.
        m_stop.Cancel();
        this.RemoveEntry();
    }

    private void Show(Configuration.QualityOfLifeConfig cfg)
    {
        int fps = cfg.StatsFps ? (int)MathF.Round(NativeUi.FrameRate()) : 0;
        int ping = cfg.StatsPing ? m_ping : 0;
        int parts = (cfg.StatsFps ? 1 : 0) | (cfg.StatsPing ? 2 : 0);

        if (m_entry is not null && fps == m_shownFps && ping == m_shownPing && parts == m_shownParts)
        {
            return;
        }

        try
        {
            if (m_entry is null)
            {
                m_entry = Services.DtrBar.Get(Strings.InfoBarStatsName);
                m_entry.Tooltip = Strings.InfoBarStatsTooltip;
                m_entry.OnClick = _ => m_open();
            }

            string pingText = ping == NoAnswer
                ? Strings.InfoBarNoPing
                : ping.ToString(CultureInfo.InvariantCulture) + Strings.InfoBarPingUnit;
            string fpsText = fps.ToString(CultureInfo.InvariantCulture) + Strings.InfoBarFpsUnit;

            m_entry.Text = parts switch
            {
                1 => fpsText,
                2 => pingText,
                _ => fpsText + Strings.InfoBarBetween + pingText,
            };
            m_entry.Shown = true;
            m_shownFps = fps;
            m_shownPing = ping;
            m_shownParts = parts;
        }
        catch (Exception e)
        {
            // A convenience, like the other entry: without it everything else carries on.
            Services.Log.Warning(e, "Could not show frame rate and ping in the server info bar.");
            m_failed = true;
            this.RemoveEntry();
        }
    }

    private void RemoveEntry()
    {
        m_entry?.Remove();
        m_entry = null;
    }

    private async Task AskServer()
    {
        try
        {
            IPAddress? server = GameServer();
            if (server is null)
            {
                m_ping = NoAnswer;
                return;
            }

            using var ping = new Ping();
            PingReply reply = await ping
                .SendPingAsync(server, TimeSpan.FromMilliseconds(AnswerMs), null, null, m_stop.Token)
                .ConfigureAwait(false);
            m_ping = reply.Status == IPStatus.Success ? (int)Math.Min(reply.RoundtripTime, 9999L) : NoAnswer;
        }
        catch (Exception e) when (e is PingException or SocketException or OperationCanceledException or NetworkInformationException or InvalidOperationException)
        {
            m_ping = NoAnswer;
        }
        finally
        {
            m_pinging = false;
        }
    }

    // --- which server the game is connected to ---------------------------------

    private const uint OwnerPidConnections = 4u;
    private const uint Established = 5u;

    [StructLayout(LayoutKind.Sequential)]
    private struct Connection
    {
        public uint State;
        public uint LocalAddress;
        public uint LocalPort;
        public uint RemoteAddress;
        public uint RemotePort;
        public uint Process;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(nint table, ref uint size, [MarshalAs(UnmanagedType.Bool)] bool order, uint family, uint kind, uint reserved);

    /// <summary>The far end of the game's own connection, from Windows' list of them. Null while there is none.</summary>
    private static IPAddress? GameServer()
    {
        uint size = 0u;
        _ = GetExtendedTcpTable(0, ref size, false, (uint)AddressFamily.InterNetwork, OwnerPidConnections, 0u);
        if (size == 0u)
        {
            return null;
        }

        // Room for a few connections opened between the two calls.
        size += (uint)(Marshal.SizeOf<Connection>() * 16);
        nint table = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetExtendedTcpTable(table, ref size, false, (uint)AddressFamily.InterNetwork, OwnerPidConnections, 0u) != 0u)
            {
                return null;
            }

            int count = Marshal.ReadInt32(table);
            nint at = table + sizeof(int);
            for (int i = 0; i < count; i++, at += Marshal.SizeOf<Connection>())
            {
                Connection connection = Marshal.PtrToStructure<Connection>(at);

                // The port comes in network order, in the lower two bytes.
                int port = (int)(((connection.RemotePort & 0xFFu) << 8) | ((connection.RemotePort >> 8) & 0xFFu));
                if (connection.Process == (uint)Environment.ProcessId
                    && connection.State == Established
                    && port is >= FirstPort and <= LastPort)
                {
                    var address = new IPAddress(connection.RemoteAddress);
                    if (!IPAddress.IsLoopback(address))
                    {
                        return address;
                    }
                }
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(table);
        }
    }
}
