using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachArchitectInputReadiness(List<Dictionary<string, object?>> options,
        IReadOnlyList<NEventOptionButton> buttons, NEventRoom uiRoom, EventRoom eventRoom, RunState run, Player? player)
    {
        try
        {
            if (run.GameMode != GameMode.Standard || run.IsCustomGame || run.Players.Count != 1 ||
                RunManager.Instance.NetService?.Type != NetGameType.Singleplayer)
                return;
        }
        catch (Exception ex)
        {
            foreach (var option in options)
                option["input_ready"] = false;
            Warn("event.options.input_ready", ex);
            return;
        }

        for (int index = 0; index < options.Count; index++)
        {
            options[index]["input_ready"] = false;
            var button = buttons[index];
            try
            {
                if (!IsNodeVisible(button) || !button.IsEnabled ||
                    button.Option is not { IsLocked: false, WasChosen: false } ||
                    (_headlessRun == null && (uiRoom.Layout is not { } layout ||
                    !layout.OptionButtons.Any(candidate => ReferenceEquals(candidate, button)))) ||
                    ReadDeclaredStateProperty<int>(button, typeof(NEventOptionButton), "Index") != index)
                    continue;

                // The shared reader verifies the room, owner, event and option identities.
                // It reads the initialized options without calling the lazy CurrentOptions getter.
                string path = "event_room";
                options[index]["input_ready"] =
                    ReadCurrentEventOption(index, button, eventRoom, run, player, ref path, skipChosenPage: true) != null;
            }
            catch (Exception ex) { Warn($"event.options[{index}].input_ready", ex); }
        }
    }
}
