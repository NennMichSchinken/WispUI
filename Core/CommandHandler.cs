using System;
using Dalamud.Game.Command;
using WispUI.Interface;
using WispUI.Localization;

namespace WispUI.Core;

/// <summary>Owns the slash commands and hands them back cleanly on unload.</summary>
internal sealed class CommandHandler : IDisposable
{
    /// <summary>How long "/wisp test" lights the cleanse marks and squares.</summary>
    private const int TestSeconds = 15;

    private readonly ConfigWindow m_window;

    public CommandHandler(ConfigWindow window)
    {
        m_window = window;

        Services.Commands.AddHandler(Strings.Command, new CommandInfo(this.OnCommand)
        {
            HelpMessage = Strings.CommandHelp,
        });
    }

    public void Dispose()
    {
        Services.Commands.RemoveHandler(Strings.Command);
    }

    private void OnCommand(string command, string arguments)
    {
        // One argument, and it is a diagnostic rather than a feature: "/wisp status" writes
        // what the game's own data says about the party and about every effect on the player
        // and on the target.
        //
        // 🔴 The question it was written for is settled — the sheet CANNOT tell a mitigation
        // from any other benefit (measured 2026-09-18, see DumpPlayerStatuses). It stays
        // anyway, because asking the running game beat guessing three times over. Reach for
        // this before assuming anything about live data (CLAUDE.md: after three tries the
        // assumption is wrong, not the attempt).
        if (arguments.Trim().Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            Data.StatusData.DumpPlayerStatuses();

            // The cast bar's nodes, for when a patch moves the one the slide window sits on.
            NativeUi.DumpCastBar();

            // Who the party list shows, what is removable on them, and where our marks are.
            NativeUi.DumpPartyRows();

            // The art of a few open game windows, which the Clear Blue style is drawn from.
            NativeUi.DumpWindowArt();

            // What IINACT really sends: one CombatData push and a sample of log lines.
            Hud.CombatTracker.IinactClient.RequestDump();
            return;
        }

        // Pretends for a few seconds that everybody carries something removable, through the
        // same path a real effect takes. Removable effects are rare enough that a broken mark
        // went unnoticed for three months.
        if (arguments.Trim().Equals("test", StringComparison.OrdinalIgnoreCase))
        {
            Hud.PartyFrames.PartySnapshot.TestDispels(TestSeconds);
            return;
        }

        m_window.Toggle();
    }
}
