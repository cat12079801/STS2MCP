using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachCrystalSphereStandardSolo(Dictionary<string, object?> state,
        IReadOnlyList<Dictionary<string, object?>> options, IReadOnlyList<NEventOptionButton> buttons,
        NEventRoom uiRoom, EventRoom room, RunState run, Player? player)
    {
        const string uncover = "CRYSTAL_SPHERE.pages.INITIAL.options.UNCOVER_FUTURE";
        const string payment = "CRYSTAL_SPHERE.pages.INITIAL.options.PAYMENT_PLAN";
        const string field = "standard_solo";

        string path = "buttons";
        try
        {
            if (buttons.Count != 2 || RunManager.Instance.IsChangingRooms)
                return;
            foreach (var button in buttons)
            {
                if (!IsNodeVisible(button) || !button.IsEnabled || button.Option.IsLocked ||
                    button.Option.WasChosen || button.Option.IsProceed)
                    return;
            }

            if ((buttons[0].Option.TextKey, buttons[1].Option.TextKey) is not ((uncover, payment) or (payment, uncover)))
                return;

            // Some covering screens leave the room's buttons visible in the scene tree.
            path = "screen";
            if (!ActiveScreenContext.Instance.IsCurrent(uiRoom))
                return;

            for (int i = 0; i < buttons.Count; i++)
            {
                // Published keys already match the local, current page. Blitz skips key
                // publication, so verify the same identity without changing its option rows.
                if (options[i].GetValueOrDefault(EventOptionTextKey) is string)
                    continue;
                path = "event_room";
                if (ReadCurrentEventOption(i, buttons[i], room, run, player, ref path, skipChosenPage: true) == null)
                    return;
            }

            path = "run.modifiers";
            var modifiers = run.Modifiers ?? throw new InvalidOperationException("Run modifiers are unavailable.");
            path = "run.players";
            var players = run.Players ?? throw new InvalidOperationException("Run players are unavailable.");
            path = "net_service";
            var netType = RunManager.Instance.NetService?.Type
                ?? throw new InvalidOperationException("Run network service is unavailable.");

            path = "run";
            state[field] = run.GameMode == GameMode.Standard && !run.IsCustomGame && modifiers.Count == 0
                && players.Count == 1 && ReferenceEquals(players[0], player) && netType == NetGameType.Singleplayer;
        }
        catch (Exception ex)
        {
            Warn($"event.{field}.{path}", ex);
        }
    }
}
