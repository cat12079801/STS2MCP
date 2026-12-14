using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static Player? ReadDeckEffectSelectionPlayer(NCardGridSelectionScreen screen, RunState run, Player? player,
        Dictionary<string, object?> decision, out string? unavailable)
    {
        unavailable = null;
        if (run.GameMode == GameMode.Blitz) return null;

        var room = run.CurrentRoom;
        var eventRoom = room as EventRoom;
        var canonical = eventRoom?.CanonicalEvent;
        EventDeckOption[] eventOptions = canonical != null
            ? EventDeckOptions.GetValueOrDefault(canonical.GetType()) ?? [] : [];
        const string upgrade = nameof(CardSelectCmd.FromDeckForUpgrade);
        const string remove = nameof(CardSelectCmd.FromDeckForRemoval);
        const string transform = nameof(CardSelectCmd.FromDeckForTransformation);
        const string generic = nameof(CardSelectCmd.FromDeckGeneric);
        bool RemovalSelector() => decision.GetValueOrDefault("selector") is remove
            || (decision.GetValueOrDefault("selector") is generic
                && decision.GetValueOrDefault("outer_selectors") is List<string> outer && outer.Contains(remove));

        bool ScreenMatches(EventDeckOption option) => option.Effect switch
        {
            "upgrade" => screen is NDeckUpgradeSelectScreen,
            "transform" when option.ResultCardId == null => screen is NDeckTransformSelectScreen,
            _ => screen is NDeckCardSelectScreen
        };

        bool shop = room is MerchantRoom && screen is NDeckCardSelectScreen;
        bool smith = room is RestSiteRoom && screen is NDeckUpgradeSelectScreen;
        var opener = decision.GetValueOrDefault("opener") as Dictionary<string, object?>;
        // The Ancient rooms can also open other grids. Only a record for the
        // matching relic opts those screens into the deck-position contract.
        bool tooth = canonical is Pael && screen is NDeckCardSelectScreen
            && IsPickupRelicOpener(opener, nameof(PaelsTooth), "PAELS_TOOTH");
        bool cookie = canonical is Tezcatara && screen is NDeckUpgradeSelectScreen
            && IsPickupRelicOpener(opener, nameof(YummyCookie), "YUMMY_COOKIE");
        if (!shop && !smith && !tooth && !cookie && !eventOptions.Any(ScreenMatches))
            return null;

        unavailable = "The screen has no matching local, out-of-combat deck selection context.";
        if (RunManager.Instance.IsChangingRooms || player == null || !ReferenceEquals(player.RunState, run)
            || decision.GetValueOrDefault("known") is not true || decision.GetValueOrDefault("screen") is not "deck"
            || decision.GetValueOrDefault("in_combat") is not false
            || !Equals(decision.GetValueOrDefault("chooser_player_id"), player.NetId.ToString())
            || opener == null)
            return null;

        if (shop)
        {
            bool mirror = IsPickupRelicOpener(opener, nameof(DollysMirror), "DOLLYS_MIRROR")
                && opener.GetValueOrDefault("method") is nameof(RelicModel.AfterObtained)
                && decision.GetValueOrDefault("selector") is generic && !RemovalSelector();
            if (!mirror && !IsShopRemovalSelection(decision, player.NetId.ToString()))
                return null;
        }
        else if (smith)
        {
            if (opener.GetValueOrDefault("kind") is not "rest_site_option"
                || opener.GetValueOrDefault("model_type") is not nameof(SmithRestSiteOption)
                || opener.GetValueOrDefault("method") is not nameof(SmithRestSiteOption.OnSelect)
                || decision.GetValueOrDefault("selector") is not upgrade)
                return null;
        }
        else
        {
            try
            {
                EventModel? localEvent = eventRoom!.LocalMutableEvent;
                if (localEvent == null || localEvent.IsFinished || !ReferenceEquals(localEvent.CanonicalInstance, canonical)
                    || !ReferenceEquals(localEvent.Owner, player))
                    return null;
                if (tooth || cookie)
                {
                    if (opener.GetValueOrDefault("method") is not nameof(RelicModel.AfterObtained)
                        || (tooth ? !RemovalSelector() : decision.GetValueOrDefault("selector") is not upgrade))
                        return null;
                }
                else if (opener.GetValueOrDefault("kind") is not "event"
                    || !Equals(opener.GetValueOrDefault("model_type"), canonical!.GetType().Name)
                    || !Equals(opener.GetValueOrDefault("model_id"), canonical.Id.Entry)
                    || !eventOptions.Any(option => ScreenMatches(option)
                        && Equals(opener.GetValueOrDefault("method"), option.Method)
                        && (option.Effect switch
                        {
                            "upgrade" => decision.GetValueOrDefault("selector") is upgrade,
                            "remove" => RemovalSelector(),
                            "transform" when option.ResultCardId == null => decision.GetValueOrDefault("selector") is transform,
                            _ => decision.GetValueOrDefault("selector") is generic && !RemovalSelector()
                        })))
                    return null;
            }
            catch (Exception ex)
            {
                unavailable = $"Could not identify the local event: {ex.GetType().Name}: {ex.Message}";
                return null;
            }
        }
        unavailable = null;
        return player;
    }

    private static bool IsPickupRelicOpener(Dictionary<string, object?>? opener, string type, string id)
        => opener?.GetValueOrDefault("kind") is "relic"
            && Equals(opener.GetValueOrDefault("model_type"), type)
            && Equals(opener.GetValueOrDefault("model_id"), id);
}
