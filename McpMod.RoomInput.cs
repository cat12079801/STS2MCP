using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly ConditionalWeakTable<Control, string> RoomInputIds = new();

    private sealed record RoomInputObservation(string? RoomId = null, bool? Foreground = null,
        string? Reason = "room_unreadable", Dictionary<int, NClickableControl>? Options = null,
        NClickableControl? Dialogue = null, NProceedButton? Proceed = null)
    {
        internal NClickableControl? OptionAt(int index) => Options?.GetValueOrDefault(index);

        internal Dictionary<string, object?> ToState() => new()
        {
            ["room_id"] = RoomId,
            ["foreground"] = Foreground,
            ["reason"] = Reason,
            ["option_indices"] = Options?.Keys.ToArray() ?? [],
            ["can_advance_dialogue"] = Dialogue != null,
            ["can_proceed"] = Proceed != null
        };
    }

    private static bool UsesRoomInput(IRunState run, AbstractRoom? room) =>
        (room is EventRoom { CanonicalEvent: Darv } or RestSiteRoom) && IsStandardSoloRoomInput(run);

    private static bool IsStandardSoloRoomInput(IRunState run) =>
        run.GameMode == GameMode.Standard && !run.IsCustomGame && run.Players.Count == 1 &&
        RunManager.Instance.NetService?.Type == NetGameType.Singleplayer;

    private static string GetRoomInputId(Control ui) => RoomInputIds.GetValue(ui, static _ => Guid.NewGuid().ToString("N"));

    private static Control? FindRoomInputNode(IRunState run, AbstractRoom room, Player? player)
    {
        if (player == null || !ReferenceEquals(player.RunState, run) ||
            !ReferenceEquals(LocalContext.GetMe(run), player) || !ReferenceEquals(run.CurrentRoom, room))
            return null;

        var runNode = NRun.Instance;
        if (room is EventRoom { CanonicalEvent: Darv } eventRoom && runNode?.EventRoom is { } eventUi
            && IsInputNodeReady(eventUi) && eventUi.Layout is NAncientEventLayout layout
            && IsInputNodeReady(layout) && IsDescendantOf(layout, eventUi)
            && eventRoom.LocalMutableEvent is Darv darv && ReferenceEquals(darv.Owner, player)
            && ReferenceEquals(darv.CanonicalInstance, eventRoom.CanonicalEvent) && ReferenceEquals(darv.Node, layout))
            return eventUi;

        if (room is RestSiteRoom && runNode?.RestSiteRoom is { } restUi && IsInputNodeReady(restUi)
            && ReferenceEquals(ReadDeclaredStateField<RestSiteRoom>(restUi, typeof(NRestSiteRoom), "_room"), room))
            return restUi;

        return null;
    }

    private static Dictionary<string, object?>? ReadPandorasBoxReturnRoom(Player? player)
    {
        try
        {
            if (player?.RunState is not { } run || run.CurrentRoom is not { } room || !UsesRoomInput(run, room)
                || RunManager.Instance.IsChangingRooms || FindRoomInputNode(run, room, player) is not { } ui)
                return null;

            return new() { ["kind"] = room is EventRoom ? "darv" : "rest_site", ["room_id"] = GetRoomInputId(ui) };
        }
        catch (Exception ex)
        {
            Warn("overlay.pandoras_box.return_room", ex);
            return null;
        }
    }

    private static RoomInputObservation? ObserveCurrentDarvInput()
    {
        var run = RunManager.Instance.DebugOnlyGetState();
        return run?.CurrentRoom is EventRoom { CanonicalEvent: Darv } room
            ? ObserveRoomInput(run, room, LocalContext.GetMe(run)) : null;
    }

    // GET and the click paths run here on the game thread. No UI methods that reveal or enable controls are called.
    private static RoomInputObservation? ObserveRoomInput(IRunState run, AbstractRoom? room, Player? player)
    {
        if (room == null || !UsesRoomInput(run, room))
            return null;

        var observation = new RoomInputObservation();
        try
        {
            if (RunManager.Instance.IsChangingRooms)
                return observation with { Reason = "room_changing" };
            if (FindRoomInputNode(run, room, player) is not { } ui)
                return observation;

            observation = observation with { RoomId = GetRoomInputId(ui) };
            if (ui is NRestSiteRoom restUi &&
                ReadDeclaredStateField<bool>(restUi, typeof(NRestSiteRoom), "_roomExiting"))
                return observation with { Reason = "room_changing" };

            var active = ActiveScreenContext.Instance.GetCurrentScreen();
            var inspect = NGame.Instance?.InspectCardScreen;
            string? cover = ReadInputCoverReason();
            if (cover == "input_context_unreadable")
                return observation with { Reason = cover };
            if (cover == null && inspect != null && ReferenceEquals(active, inspect))
                cover = "inspect";
            if (cover == null && GetRunCapstoneContainer()?.CurrentCapstoneScreen is { } capstone
                && ReferenceEquals(active, capstone))
                cover = "capstone";
            if (cover == null && IsMapScreenOpenOrVisible())
                cover = "map";
            if (cover == null && active != null && !ReferenceEquals(active, ui))
                cover = ReferenceEquals(NOverlayStack.Instance?.Peek(), active) ? "overlay" : "other_screen";
            if (cover == null && ReadActiveHotkeyBlock() is { } block && !IsDescendantOf(ui, block))
                cover = "hotkey_block";
            if (cover != null)
                return observation with { Foreground = false, Reason = cover };
            if (!ReferenceEquals(active, ui) || !IsActiveInputNode(ui))
                return observation;

            var options = new Dictionary<int, NClickableControl>();
            NClickableControl? dialogue = null;
            NProceedButton? proceed = null;
            if (ui is NEventRoom eventUi && room is EventRoom eventRoom)
                dialogue = ReadDarvControls(eventUi, eventRoom.LocalMutableEvent, options);
            else if (ui is NRestSiteRoom restSiteUi && room is RestSiteRoom restRoom)
                proceed = ReadRestSiteControls(restSiteUi, restRoom, options);

            return observation with
            {
                Foreground = true,
                Reason = options.Count > 0 || dialogue != null || proceed != null ? null : "no_input",
                Options = options,
                Dialogue = dialogue,
                Proceed = proceed
            };
        }
        catch (Exception ex)
        {
            Warn("room_input", ex);
            return observation;
        }
    }

    private static NClickableControl? ReadDarvControls(NEventRoom ui, EventModel darv,
        Dictionary<int, NClickableControl> options)
    {
        if (ui.Layout is not NAncientEventLayout layout || !IsActiveInputNode(layout))
            return null;

        var hitbox = layout.GetNodeOrNull<NClickableControl>("%DialogueHitbox");
        if (hitbox == null)
            throw new InvalidOperationException("DARV dialogue hitbox is unavailable.");

        var lines = ReadDeclaredStateField<List<AncientDialogueLine>>(layout, typeof(NAncientEventLayout), "_dialogue");
        int line = ReadDeclaredStateField<int>(layout, typeof(NAncientEventLayout), "_currentDialogueLine");
        if (line < 0 || (lines.Count > 0 && line >= lines.Count))
            throw new InvalidOperationException("DARV dialogue line is out of range.");
        bool inDialogue = line < lines.Count - 1;
        if (inDialogue || hitbox.Visible || hitbox.IsEnabled)
            return inDialogue && !darv.IsFinished && IsRoomControlReady(hitbox, layout) ? hitbox : null;

        // Use the same positions as the existing state rows and POST. The button's own index is
        // what OnRelease sends to EventSynchronizer. CurrentOptions would initialize an absent list.
        var buttons = FindAll<NEventOptionButton>(ui);
        var layoutButtons = layout.OptionButtons.ToArray();
        var current = darv.IsFinished ? [] :
            ReadDeclaredStateField<List<EventOption>>(darv, typeof(EventModel), "_currentOptions", static () => []);
        if (current.Any(option => option.WasChosen))
            return null;

        for (int index = 0; index < buttons.Count; index++)
        {
            var button = buttons[index];
            if (!IsRoomControlReady(button, layout) || button.MouseFilter != Control.MouseFilterEnum.Stop
                || !ReferenceEquals(button.Event, darv) || !layoutButtons.Any(candidate => ReferenceEquals(candidate, button))
                || button.Option is not { IsLocked: false, WasChosen: false } option || option.IsProceed != darv.IsFinished
                || ReadDeclaredStateProperty<int>(button, typeof(NEventOptionButton), "Index") != index)
                continue;

            if (darv.IsFinished ? index == 0 : index < current.Count && ReferenceEquals(current[index], option))
                options.Add(index, button);
        }
        return null;
    }

    private static NProceedButton? ReadRestSiteControls(NRestSiteRoom ui, RestSiteRoom room,
        Dictionary<int, NClickableControl> options)
    {
        // RestSiteRoom.Options is the synchronizer's local player's list. The UI lookup uses
        // RestSiteOption.Equals (owner and ID), so also require the current model instance.
        var localOptions = room.Options;
        var seen = new HashSet<RestSiteOption>();
        for (int index = 0; index < localOptions.Count; index++)
        {
            var option = localOptions[index];
            // SelectOption uses IndexOf with model equality to resolve the release.
            if (seen.Add(option) && option.IsEnabled && FindRestSiteButton(ui, option) is { } button && IsRoomControlReady(button, ui)
                && button.MouseFilter == Control.MouseFilterEnum.Stop && ReferenceEquals(button.Option, option)
                && !ReadDeclaredStateField<bool>(button, typeof(NRestSiteButton), "_isUnclickable"))
                options.Add(index, button);
        }

        var proceed = ui.ProceedButton;
        return IsRoomControlReady(proceed, ui) ? proceed : null;
    }

    private static bool IsRoomControlReady(NClickableControl? button, Control owner) =>
        button != null && IsActiveInputNode(button) && IsDescendantOf(button, owner)
        && button.IsEnabled && button.MouseFilter != Control.MouseFilterEnum.Ignore;

    private static Dictionary<string, object?> RoomInputUnavailable(RoomInputObservation input) =>
        Error($"Room input is unavailable ({input.Reason ?? "control_unavailable"}). Re-read state.");
}
