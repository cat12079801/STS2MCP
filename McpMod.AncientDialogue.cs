using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachAncientDialogueState(Dictionary<string, object?> state,
        List<Dictionary<string, object?>> options, IReadOnlyList<NEventOptionButton> buttons,
        NAncientEventLayout layout, NClickableControl? hitbox, NEventRoom uiRoom, EventRoom room,
        RunState run, Player? player, bool inDialogue)
    {
        try
        {
            if (player == null || !ReferenceEquals(player.RunState, run) ||
                RunManager.Instance.IsChangingRooms || !ReferenceEquals(run.CurrentRoom, room) ||
                !IsNodeVisible(layout))
                return;
            var localEvent = room.LocalMutableEvent;
            if (localEvent is not { IsFinished: false } || !ReferenceEquals(localEvent.Owner, player) ||
                !ReferenceEquals(localEvent.CanonicalInstance, room.CanonicalEvent) ||
                !ReferenceEquals(localEvent.Node, layout) || !ReferenceEquals(uiRoom.Layout, layout))
                return;

            var layoutType = typeof(NAncientEventLayout);
            int count = ReadDeclaredStateField<List<AncientDialogueLine>>(layout, layoutType, "_dialogue").Count;
            if (count < 2)
                return;

            int line = ReadDeclaredStateField<int>(layout, layoutType, "_currentDialogueLine");
            bool canContinue = line < count - 1;
            if (line < 0 || line >= count || hitbox == null || inDialogue != canContinue ||
                hitbox.Visible != canContinue || hitbox.IsEnabled != canContinue ||
                (canContinue && !IsNodeVisible(hitbox)))
            {
                Warn("event.dialogue_line_index", "The current line and the dialogue hitbox do not match.");
                return;
            }
            state["dialogue_line_index"] = line;
        }
        catch (Exception ex)
        {
            Warn("event.dialogue_line_index", ex);
            return;
        }

        for (int index = 0; index < options.Count; index++)
        {
            options[index]["input_ready"] = false;
            if (inDialogue)
                continue;

            var button = buttons[index];
            try
            {
                if (!IsNodeVisible(button) || !button.IsEnabled || button.MouseFilter != Control.MouseFilterEnum.Stop ||
                    button.Option is not { IsLocked: false, WasChosen: false, IsProceed: false } ||
                    !layout.OptionButtons.Any(candidate => ReferenceEquals(candidate, button)) ||
                    ReadDeclaredStateProperty<int>(button, typeof(NEventOptionButton), "Index") != index)
                    continue;

                string path = "event_room";
                options[index]["input_ready"] =
                    ReadCurrentEventOption(index, button, room, run, player, ref path, skipChosenPage: true) != null;
            }
            catch (Exception ex) { Warn($"event.options[{index}].input_ready", ex); }
        }
    }
}
