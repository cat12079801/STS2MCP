using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed class EventDeckEntryHookCheck
    {
        private static readonly ConcurrentDictionary<(Type Type, bool CanReject, bool NotificationOnly), EventCardHookOverride[]> OverrideCache = new();
        private readonly List<Dictionary<string, object?>> _issues = [];
        private readonly List<Dictionary<string, object?>> _effects = [];
        private readonly HashSet<(EventCardHookTarget Target, string Method, string Verdict, string Reason)> _evidence = [];

        public void Fail(string field) => AddEventCardHookIssue(_issues, "inspection_failed", field);

        public void InspectRoster(EventModel localEvent, Player owner, bool canReject)
        {
            var seen = new HashSet<AbstractModel>(ReferenceEqualityComparer.Instance);
            foreach (var listener in ReadEventCardHookRoster(localEvent, owner, _issues, () => owner.Creature.CombatState == null))
            {
                bool verified = seen.Add(listener.Instance) && listener.OwnerVerified && listener.Target.ModelId != null;
                Inspect(listener.Instance, listener.Target, verified, ReferenceEquals(listener.Owner, owner),
                    canReject, notificationOnly: false);
            }
        }

        public List<CardModel> ReadCandidates(IEnumerable<CardModel> population, Player owner, bool mayAlreadyBeInDeck = false)
        {
            var cards = new List<CardModel>();
            try { cards.AddRange(population); }
            finally
            {
                foreach (var card in cards) InspectCandidate(card, owner, mayAlreadyBeInDeck);
            }
            return cards;
        }

        public void InspectTrialAddition(Dictionary<string, object?> targets, Player owner)
        {
            // NondescriptInnocent adds Doubt before the selector; it can listen to
            // later entries and can itself be selected as a transformation origin.
            if (targets.GetValueOrDefault(EventPendingAdditionsKey) is not List<Dictionary<string, object?>> { Count: 1 } pending ||
                pending[0].GetValueOrDefault("eligible") is not bool eligible)
                throw new InvalidOperationException("The addition before Trial's transformation is unavailable.");
            var doubt = ModelDb.GetById<CardModel>(ModelDb.GetId(typeof(Doubt)));
            if (doubt.GetType() != typeof(Doubt) || !Equals(pending[0].GetValueOrDefault("card_id"), PublicEventHookModelId(doubt)))
                throw new InvalidOperationException("The addition before Trial's transformation does not match Doubt.");
            InspectCandidate(doubt, owner, mayAlreadyBeInDeck: true);
            if (!eligible) return;

            var origin = doubt.ToMutable();
            origin.Owner = owner;
            ReadCandidates(CardFactory.GetDefaultTransformationOptions(origin, isInCombat: false), owner, mayAlreadyBeInDeck: true);
        }

        public void InspectMuseumOffer(EventModel localEvent, EventOption shownOption, Player owner)
        {
            // ViewDisplay exposes OfferedRelic through the option's name and tips.
            // TakeRelic obtains it before adding the curse. Only these three exact
            // canonical types have a verified acquisition path here.
            var relic = ReadDeclaredStateField<RelicModel>(localEvent, typeof(MuseumOfTorture), "_offeredRelic");
            RequireDisplayedRelicName(shownOption.Description, "Relic", relic);
            RequireRelicTips(shownOption, relic);
            var target = new EventCardHookTarget("relic_offer", PublicEventHookModelId(relic), owner.NetId.ToString(), null);
            bool verified = target.ModelId != null && relic.IsCanonical &&
                relic is ObsidianVice or Thumbscrew or TormentousCollar;
            Inspect(relic, target, verified, localOwner: false, canReject: true, notificationOnly: false);
        }

        private void InspectCandidate(CardModel card, Player owner, bool mayAlreadyBeInDeck)
        {
            string ownerId = owner.NetId.ToString();
            string? id = null;
            try
            {
                id = PublicEventHookModelId(card);
                Inspect(card, new("candidate_card", id, ownerId, null), id != null,
                    localOwner: true, canReject: false, notificationOnly: !mayAlreadyBeInDeck);
            }
            catch (Exception)
            {
                AddEventCardHookIssue(_issues, "inspection_failed", "candidate_card", ownerId: ownerId);
            }
            if (card == null) return;
            try
            {
                if (card.Enchantment is not { } enchantment) return;
                string? enchantmentId = PublicEventHookModelId(enchantment);
                bool verified = id != null && enchantmentId != null && enchantment.HasCard && ReferenceEquals(enchantment.Card, card);
                Inspect(enchantment, new("candidate_enchantment", enchantmentId, ownerId, null), verified,
                    localOwner: true, canReject: false, notificationOnly: !mayAlreadyBeInDeck);
            }
            catch (Exception)
            {
                AddEventCardHookIssue(_issues, "inspection_failed", "candidate_enchantment", modelId: id, ownerId: ownerId);
            }
        }

        private void Inspect(AbstractModel model, EventCardHookTarget target, bool verified,
            bool localOwner, bool canReject, bool notificationOnly)
        {
            if (!verified) AddEventCardHookIssue(_issues, "inspection_failed", target.Kind, target.Position, target.ModelId, target.OwnerId);
            try
            {
                var type = model.GetType();
                var overrides = OverrideCache.GetOrAdd((type, canReject, notificationOnly), static key =>
                    ReadEventCardHookOverrides(key.Type, EventCardRewardHooks.Where(hook => hook.Stage == EventCardHookStage.Acquisition &&
                        (!key.NotificationOnly || IsEntryNotification(hook.Method)) &&
                        (key.CanReject || hook.Method is not (nameof(AbstractModel.ShouldAddToDeck) or nameof(AbstractModel.AfterAddToDeckPrevented))))));
                foreach (var entry in overrides)
                {
                    string method = entry.Hook.Method;
                    var (verdict, reason) = !verified ? ("unresolved", "unidentified_target") :
                        type != entry.Declarer ? ("unresolved", "unsupported_override") :
                        Classify(model, target.Kind, method, localOwner);
                    if (_evidence.Add((target, method, verdict, reason)))
                        _effects.Add(EventCardHookEffect(target, method, "on_acquire", verdict, reason));
                }
            }
            catch (Exception)
            {
                if (verified) AddEventCardHookIssue(_issues, "inspection_failed", target.Kind, target.Position, target.ModelId, target.OwnerId);
            }
        }

        private static bool IsEntryNotification(string method)
            => method is nameof(AbstractModel.AfterCardChangedPiles) or nameof(AbstractModel.AfterCardChangedPilesLate);

        private static (string Verdict, string Reason) Classify(AbstractModel model, string kind, string method, bool localOwner)
        {
            // SpoilsMap.AfterCardChangedPiles returns immediately for a different
            // instance. A newly added SpoilsMap can receive its own notification.
            if (kind == "deck_card" && model is SpoilsMap && method == nameof(AbstractModel.AfterCardChangedPiles))
                return ("inactive", "different_card");
            if (IsEntryNotification(method) && kind is "candidate_card" or "candidate_enchantment")
                return ("unresolved", "candidate_notification");
            string reason = (kind == "relic" && localOwner, method, model) switch
            {
                (true, nameof(AbstractModel.AfterCardChangedPiles), BookOfFiveRings) => "heal_on_acquire",
                (true, nameof(AbstractModel.AfterCardChangedPiles), LuckyFysh) => "gold_on_acquire",
                (true, nameof(AbstractModel.AfterCardChangedPiles), BingBong) => "duplicate_on_acquire",
                (true, nameof(AbstractModel.AfterCardChangedPiles), DarkstonePeriapt) => "curse_max_hp",
                (true, nameof(AbstractModel.TryModifyCardBeingAddedToDeck), MoltenEgg or ToxicEgg or FrozenEgg) => "egg_upgrade",
                (true, nameof(AbstractModel.TryModifyCardBeingAddedToDeck), FresnelLens) => "enchantment",
                _ => "unsupported_override"
            };
            return ("unresolved", reason);
        }

        public void Finish(Dictionary<string, object?> inputs, Dictionary<string, string> reasons, string path)
        {
            var issues = _issues.DistinctBy(row => (row["target_kind"], row["model_id"], row["owner_id"], row["position"], row["code"])).ToList();
            var blocking = _effects.Where(row => !Equals(row["verdict"], "inactive")).ToList();
            bool clear = issues.Count == 0 && blocking.Count == 0;
            inputs["hook_check"] = EventCardHookCheck(issues);
            inputs["hook_effects"] = _effects;
            inputs["hooks_clear"] = clear;
            if (clear) return;

            // Preserve the legacy reason only when the known local relics account
            // for all blocking evidence. Older clients match this exact text.
            if (issues.Count == 0 && blocking.All(row => row["reason_code"] is "heal_on_acquire" or "gold_on_acquire" or
                "duplicate_on_acquire" or "curse_max_hp" or "egg_upgrade" or "enchantment"))
            {
                reasons[path] = "An active model or external subscriber can change deck addition.";
                return;
            }
            var details = issues.Select(row => $"{DescribeEventCardHookTarget(row)}: {row["code"]}")
                .Concat(blocking.Select(row => $"{DescribeEventCardHookTarget(row)}.{row["method"]}: {row["reason_code"]}"));
            reasons[path] = "Deck addition has unverified hooks. " + string.Join("; ", details);
        }
    }
}
