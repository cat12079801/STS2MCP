using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.ValueProps;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string EntropicBrewId = "ENTROPIC_BREW";

    private static bool HasEntropicBrew(Player owner)
        => owner.PotionSlots.Any(potion => potion?.Id.Entry == EntropicBrewId);

    // 各項目の式・ゲーム側の出典と参照版は docs/raw-full.md に記載。
    // Read engine history on every snapshot; never accumulate counts in the MOD.
    // BuildPlayerState refreshes the shared UID registry before serializing any cards.
    private static Dictionary<string, object?> BuildCombatHistoryState(Player owner)
    {
        var reasons = new Dictionary<string, string>();
        var state = new Dictionary<string, object?> { ["unavailable_reasons"] = reasons };

        ICombatState CurrentCombat() => owner.Creature.CombatState
            ?? throw new InvalidOperationException("Owner combat state is unavailable");

        Read("turn_number", () => (owner.PlayerCombatState
            ?? throw new InvalidOperationException("PlayerCombatState is unavailable")).TurnNumber);
        Read("card_plays_started_this_turn", () =>
        {
            var combat = CurrentCombat();
            return SummarizeCardPlays(CombatManager.Instance.History.CardPlaysStarted
                .Where(e => e.HappenedThisTurn(combat) && e.CardPlay.Player == owner).Select(e => e.CardPlay));
        });
        Read("card_plays_finished_this_turn", () =>
        {
            var combat = CurrentCombat();
            return SummarizeCardPlays(CombatManager.Instance.History.CardPlaysFinished
                .Where(e => e.HappenedThisTurn(combat) && e.CardPlay.Player == owner).Select(e => e.CardPlay));
        });
        // GoldAxe.CanonicalVars: CalculatedDamage の倍率は CombatManager.Instance.History.CardPlaysFinished.Count()。
        // 戦闘全体・全員分（Player で絞らない）。完了（CardModel.OnPlayWrapper の CardPlayFinished）だけを数える。
        Read("card_plays_finished_this_combat", () => CombatManager.Instance.History.CardPlaysFinished.Count());
        Read("any_manual_cards_played_this_turn", () =>
        {
            var combat = CurrentCombat();
            // v0.114.0 PaelsEye.AnyCardsPlayedThisTurn の履歴条件をそのまま読む。
            // WhisperingEarring 所持時の初手番の例外はレリック側の条件。
            return CombatManager.Instance.History.CardPlaysFinished
                .Any(e => e.Actor == owner.Creature && e.HappenedThisTurn(combat) && !e.CardPlay.IsAutoPlay);
        });
        Read("card_plays_finished_this_turn_card_uids", () =>
        {
            var combat = CurrentCombat();
            // Like Bolas/ThrummingHatchet, match card identity, not the playing Player.
            return CombatManager.Instance.History.CardPlaysFinished
                .Where(e => e.HappenedThisTurn(combat))
                .Select(e => GetStableCardUid(e.CardPlay.Card)).ToList();
        });
        Read("card_play_events_this_turn", () =>
        {
            var combat = CurrentCombat();
            // Targets that died and left combat keep the id they were first seen with.
            RefreshEntityIdRegistry(combat);
            // History order as recorded by CardModel.OnPlayWrapper: a parent's start,
            // its auto-played children, then the parent's finish. Never re-sort.
            var events = new List<Dictionary<string, object?>>();
            foreach (var entry in CombatManager.Instance.History.Entries)
            {
                string phase;
                CardPlay play;
                if (entry is CardPlayStartedEntry started) { phase = "started"; play = started.CardPlay; }
                else if (entry is CardPlayFinishedEntry finished) { phase = "finished"; play = finished.CardPlay; }
                else continue;
                // Same owner/turn condition as card_plays_started/finished_this_turn.
                if (!entry.HappenedThisTurn(combat) || play.Player != owner) continue;
                events.Add(BuildCardPlayEvent(phase, play));
            }
            return events;
        });
        Read("card_resolution_events", () => BuildCardResolutionEvents(owner, CurrentCombat()));
        const string potionUsesKey = "potion_uses";
        try
        {
            var uses = CombatManager.Instance.History.Entries.OfType<PotionUsedEntry>()
                .Where(entry => ReferenceEquals(entry.Actor, owner.Creature)).ToList();
            if (HasEntropicBrew(owner) || uses.Any(entry => entry.Potion.Id.Entry == EntropicBrewId))
                Read(potionUsesKey, () => BuildPotionUseRows(uses, CurrentCombat()));
        }
        catch (Exception ex)
        {
            // A failed read cannot prove that the conditional field is irrelevant.
            RecordInternalStateFailure(state, potionUsesKey, ex, "player.combat_history");
            state[potionUsesKey] = null;
        }
        Read("last_player_turn_card_uids", () =>
        {
            _ = owner.PlayerCombatState ?? throw new InvalidOperationException("PlayerCombatState is unavailable");
            _ = CurrentCombat();
            // Bolas/ThrummingHatchet test card identity, not CardPlay.Player. Keep
            // other players' plays too: ownership can change after a card is played.
            return CombatManager.Instance.History.CardPlaysFinished
                .Where(e => e.HappenedLastPlayerTurn(owner))
                .Select(e => GetStableCardUid(e.CardPlay.Card)).ToList();
        });
        Read("cards_exhausted_this_turn", () =>
        {
            var combat = CurrentCombat();
            return CombatManager.Instance.History.Entries.OfType<CardExhaustedEntry>()
                .Count(e => e.HappenedThisTurn(combat) && e.Actor == owner.Creature);
        });
        Read("bound_afflictions_this_turn", () =>
        {
            var combat = CurrentCombat();
            // ChainsOfBindingPower.AfterCardDrawn counts affliction events, not
            // cards still carrying Bound or currently remaining in hand.
            return CombatManager.Instance.History.Entries.OfType<CardAfflictedEntry>()
                .Count(e => e.HappenedThisTurn(combat) && e.Actor == owner.Creature && e.Affliction is Bound);
        });
        Read("unblocked_damage_events_this_turn", () =>
        {
            var combat = CurrentCombat();
            return CombatManager.Instance.History.Entries.OfType<DamageReceivedEntry>()
                .Count(e => e.HappenedThisTurn(combat) && e.Receiver == owner.Creature && e.Result.UnblockedDamage > 0);
        });
        Read("unblocked_damage_events_this_combat", () => CombatManager.Instance.History.Entries
            .OfType<DamageReceivedEntry>().Count(e => e.Receiver == owner.Creature && e.Result.UnblockedDamage > 0));
        Read("energy_spent_this_turn", () =>
        {
            var combat = CurrentCombat();
            return CombatManager.Instance.History.Entries.OfType<EnergySpentEntry>()
                .Where(e => e.HappenedThisTurn(combat) && e.Actor?.Player == owner).Sum(e => e.Amount);
        });
        Read("unfinished_energy_spent_by_uid_this_turn", () => BuildUnfinishedEnergySpent(owner, CurrentCombat()));
        Read("stars_gained_this_turn", () =>
        {
            var combat = CurrentCombat();
            return CombatManager.Instance.History.Entries.OfType<StarsModifiedEntry>()
                .Where(e => e.HappenedThisTurn(combat) && e.Amount > 0 && e.Actor == owner.Creature).Sum(e => e.Amount);
        });
        Read("ethereal_plays_finished_this_combat", () =>
            CombatManager.Instance.History.CardPlaysFinished.Count(e => e.CardPlay.Player == owner && e.WasEthereal));
        // Voltaic.CanonicalVars: Count(e => e.Actor.Player == card.Owner && e.Orb is LightningOrb), whole combat.
        // OrbCmd.Channel records the entry once the orb is in the queue. Every orb type, so {} is a known none.
        Read("orbs_channeled_this_combat", () => CombatManager.Instance.History.Entries.OfType<OrbChanneledEntry>()
            .Where(e => e.Actor?.Player == owner)
            .GroupBy(e => e.Orb.Id.Entry, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count()));
        Read("osty_attacks_this_turn", () =>
        {
            var combat = CurrentCombat();
            var osty = owner.Osty;
            return osty == null ? 0 : CombatManager.Instance.History.Entries.OfType<CreatureAttackedEntry>()
                .Count(e => e.Actor == osty && e.HappenedThisTurn(combat));
        });
        // v0.115.0: melodies are held between MelodyCmd.LoseAll resets (MelodiesLostEntry), not "played this turn".
        ReadMelody("has_wah_melody", MelodyCmd.HasWahMelody);
        ReadMelody("has_cho_melody", MelodyCmd.HasChoMelody);
        ReadMelody("has_ki_melody", MelodyCmd.HasKiMelody);
        Read("block_gains_this_turn", () => CardBlockGains(CurrentCombat()).Count());
        // UnmovablePower.ModifyBlockMultiplicative with cardPlay=null (next play).
        Read("card_plays_with_block_gains_this_turn",
            () => CardBlockGains(CurrentCombat()).DistinctBy(e => e.CardPlay).Count());
        return state;

        IEnumerable<BlockGainedEntry> CardBlockGains(ICombatState combat) =>
            CombatManager.Instance.History.Entries.OfType<BlockGainedEntry>()
                .Where(e => e.HappenedThisTurn(combat) && e.CardPlay != null
                    && e.CardPlay.Player.Creature == owner.Creature && e.Props.IsCardOrMonsterMove());

        void ReadMelody(string key, Func<Player, bool> played) => Read(key, () =>
        {
            _ = CurrentCombat();
            return played(owner);
        });

        void Read(string key, Func<object?> read)
        {
            try { state[key] = read() ?? throw new InvalidOperationException("History value is null"); }
            catch (Exception ex)
            {
                state[key] = null;
                reasons[key] = $"{ex.GetType().Name}: {ex.Message}";
                Warn($"player.combat_history.{key}", ex);
            }
        }
    }

    // HelixDrill.CanonicalVars: 札個体ごとに最後の開始を選び、CardPlay の実参照で完了を照合する。
    // 最後の開始が完了していれば、より古い未完了 play は拾わない。
    private static Dictionary<string, int> BuildUnfinishedEnergySpent(Player owner, ICombatState combat)
    {
        var lastStarts = new Dictionary<CardModel, CardPlay>(ReferenceEqualityComparer.Instance);
        var finishes = new HashSet<CardPlay>(ReferenceEqualityComparer.Instance);
        foreach (var entry in CombatManager.Instance.History.Entries)
        {
            if (entry is not (CardPlayStartedEntry or CardPlayFinishedEntry)
                || !entry.HappenedThisTurn(combat) || entry.Actor?.Player != owner) continue;
            if (entry is CardPlayStartedEntry started)
                lastStarts[started.CardPlay.Card] = started.CardPlay;
            else if (entry is CardPlayFinishedEntry finished)
                finishes.Add(finished.CardPlay);
        }
        return lastStarts.Values.Where(play => !finishes.Contains(play))
            .ToDictionary(play => GetStableCardUid(play.Card), play => play.Resources.EnergySpent);
    }

    private static List<Dictionary<string, object?>> BuildPotionUseRows(
        List<PotionUsedEntry> entries, ICombatState combat)
    {
        RefreshEntityIdRegistry(combat);
        return entries.Select(entry => new Dictionary<string, object?>
        {
            ["potion_id"] = entry.Potion.Id.Entry is { Length: > 0 } id
                ? id : throw new InvalidOperationException("PotionUsedEntry has no potion id"),
            ["target_entity_id"] = PotionHistoryTargetId(entry.Target)
        }).ToList();
    }

    private static string? PotionHistoryTargetId(Creature? target)
    {
        if (target == null) return null;
        if (target.Player is { } player) return PotionPlayerTargetId(player.NetId.ToString());
        var combatId = target.CombatId ?? throw new InvalidOperationException("PotionUsedEntry target has no CombatId");
        if (!target.IsEnemy) return $"combat:{combatId}";
        if (target.Monster == null) throw new InvalidOperationException("PotionUsedEntry enemy has no monster model");
        return GetStableEntityId(target);
    }

    // The whole combat's draw / play / generated entries in History order, across the end of a turn, the
    // enemy turn and the next turn's start (sts2#1088), with the owner's auto-play reservations
    // (AutoPlayReservations) placed after the History entries that existed when each was recorded. Every
    // row is fixed once recorded (entry with its turn, CardPlay, reservation record and the combat's uid / entity id
    // registries never change), so a later snapshot's array starts with an earlier one's. Never re-sort,
    // dedupe or summarize. Any unreadable row throws so the caller reports the whole array as unknown.
    internal static List<Dictionary<string, object?>> BuildCardResolutionEvents(Player owner, ICombatState combat)
    {
        RefreshEntityIdRegistry(combat);
        AutoPlayReservations.ThrowIfUnavailable();
        var entries = CombatManager.Instance.History.Entries.ToList();
        var reservations = AutoPlayReservations.RowsOf(owner);
        if (reservations.Any(r => r.Position < 0 || r.Position > entries.Count))
            throw new InvalidOperationException(
                $"auto-play reservation recorded after History entry {reservations.Max(r => r.Position)} but History has {entries.Count}");
        var events = new List<Dictionary<string, object?>>();
        var startedRow = new Dictionary<CardPlay, int>(ReferenceEqualityComparer.Instance);
        int next = 0;
        for (int i = 0; i <= entries.Count; i++)
        {
            for (; next < reservations.Count && reservations[next].Position == i; next++)
            {
                var reservation = BuildReservationEvent(reservations[next], startedRow);
                AttachRowTurn(reservation, reservations[next].Point);
                events.Add(reservation);
            }
            if (i == entries.Count) break;
            var row = BuildCardResolutionEvent(entries[i], owner);
            if (row == null) continue;
            AttachEntryTurn(row, entries[i], owner);
            if (entries[i] is CardPlayStartedEntry started) startedRow[started.CardPlay] = events.Count;
            events.Add(row);
        }
        if (next != reservations.Count)
            throw new InvalidOperationException("auto-play reservations are not in History order");
        return events;
    }

    // The turn the row was recorded in, as CombatHistoryEntry keeps it: HappenedThisTurn compares exactly the round,
    // the side and every player's TurnNumber with the current ones (DeathMarch, IterationPower). The entry's own
    // members are private and never change; the round alone does not tell an extra turn apart.
    private static void AttachEntryTurn(Dictionary<string, object?> row, CombatHistoryEntry entry, Player owner)
    {
        var turnNumbers = ReadDeclaredStateField<Dictionary<ulong, int>>(entry, typeof(CombatHistoryEntry), "_playerTurnNumbers");
        if (!turnNumbers.TryGetValue(owner.NetId, out int turnNumber))
            throw new InvalidOperationException($"{entry.GetType().Name} has no turn number of the owner");
        AttachRowTurn(row, new HistoryPoint(0, turnNumber,
            ReadDeclaredStateProperty<int>(entry, typeof(CombatHistoryEntry), "RoundNumber"),
            FormatCombatSide(ReadDeclaredStateProperty<CombatSide>(entry, typeof(CombatHistoryEntry), "CurrentSide"))));
    }

    private static void AttachRowTurn(Dictionary<string, object?> row, HistoryPoint point)
    {
        row["turn_number"] = point.TurnNumber;
        row["round"] = point.Round;
        row["side"] = point.Side;
    }

    // Same spelling as battle.turn and combat_log[].side.
    private static string FormatCombatSide(CombatSide side) => side.ToString().ToLowerInvariant();

    // One reservation row: the call (auto_play_reservation), a card the call moved from the draw pile to
    // the Play pile (auto_play_reserved), or the call's loop handing a reserved card to CardCmd.AutoPlay
    // (auto_play_dispatch). Only cards already moved to the Play pile (on screen, face up) are named.
    private static Dictionary<string, object?> BuildReservationEvent(AutoPlayReservationRow row,
        Dictionary<CardPlay, int> startedRow)
    {
        var call = row.Call;
        if (row.Kind != AutoPlayReservations.KindReservation)
            return new Dictionary<string, object?>
            {
                ["kind"] = row.Kind,
                ["call_id"] = call.CallId,
                ["reserve_index"] = row.ReserveIndex ?? throw new InvalidOperationException("reservation row without index"),
                ["uid"] = GetStableCardUid(row.Card ?? throw new InvalidOperationException("reservation row without card"))
            };
        Dictionary<string, object?>? parent = null;
        if (call.ParentKind != null)
        {
            parent = new Dictionary<string, object?>
            {
                // Only IAmInvincible's own hook calls with its card on top of the draw pile: even the kind would
                // name the top card when its move fails, so the row says nothing about the parent but the reason.
                ["kind"] = call.ParentInDrawPile ? null : call.ParentKind,
                // A card still in the draw pile (IAmInvincible's own hook) is not named before it moves.
                ["model_id"] = call.ParentInDrawPile ? null : call.ParentModelId,
                ["uid"] = call.ParentCard == null || call.ParentInDrawPile ? null : GetStableCardUid(call.ParentCard),
                ["hidden_reason"] = call.ParentInDrawPile ? "draw_pile" : null
            };
        }
        return new Dictionary<string, object?>
        {
            ["kind"] = row.Kind,
            ["call_id"] = call.CallId,
            ["parent_call_id"] = call.ParentCallId,
            ["parent"] = parent,
            // The parent's play in this array (its started row comes before the call). Null when the parent is
            // not a card being played, or the play belongs to another player's array.
            ["parent_play_started_index"] = call.ParentPlay != null && startedRow.TryGetValue(call.ParentPlay, out int at)
                ? at : null,
            ["requested_count"] = call.RequestedCount,
            ["position"] = call.Position,
            ["force_exhaust"] = call.ForceExhaust
        };
    }

    // One row of card_resolution_events, or null for an entry that is not the owner's draw, play
    // or generated card. Draws and generated cards belong to the owner whose pile the card entered:
    // their entries record Actor = Card.Owner.Creature when created (CardDrawnEntry /
    // CardGeneratedEntry constructors), so an enemy's Burn sits in its target player's stream with
    // creator=null. Plays use CardPlay.Player like card_play_events_this_turn.
    private static Dictionary<string, object?>? BuildCardResolutionEvent(CombatHistoryEntry entry, Player owner)
    {
        switch (entry)
        {
            case CardDrawnEntry drawn when drawn.Actor == owner.Creature:
                return new Dictionary<string, object?>
                {
                    ["kind"] = "draw",
                    ["uid"] = GetStableCardUid(drawn.Card),
                    ["from_hand_draw"] = drawn.FromHandDraw
                };
            case CardGeneratedEntry generated when generated.Actor == owner.Creature:
                return new Dictionary<string, object?>
                {
                    ["kind"] = "generated",
                    ["card_id"] = generated.Card.Id.Entry,
                    ["uid"] = GetStableCardUid(generated.Card),
                    // Player? Creator: null when no player made it (an enemy move, a status effect).
                    ["creator"] = generated.Creator == null ? null
                        : generated.Creator == owner ? "owner" : "other_player"
                };
            case CardPlayStartedEntry started when started.CardPlay.Player == owner:
                return WithKind(BuildCardPlayEvent("started", started.CardPlay), started.CardPlay);
            case CardPlayFinishedEntry finished when finished.CardPlay.Player == owner:
                return WithKind(BuildCardPlayEvent("finished", finished.CardPlay), finished.CardPlay);
            default:
                return null;
        }

        static Dictionary<string, object?> WithKind(Dictionary<string, object?> play, CardPlay cardPlay)
        {
            var row = new Dictionary<string, object?> { ["kind"] = "play" };
            foreach (var (key, value) in play) row[key] = value;
            // The auto_play_dispatch this play belongs to (a card reserved by AutoPlayFromDrawPile), else null.
            row["reservation"] = AutoPlayReservations.TagOf(cardPlay) is { } tag
                ? new Dictionary<string, object?> { ["call_id"] = tag.CallId, ["reserve_index"] = tag.ReserveIndex }
                : null;
            return row;
        }
    }

    // One CardPlay as the engine recorded it (CardPlay.IsAutoPlay/Target/PlayIndex/PlayCount/Resources).
    // Any unreadable value throws so the whole array becomes null: never a guessed target.
    private static Dictionary<string, object?> BuildCardPlayEvent(string phase, CardPlay play)
    {
        Dictionary<string, object?>? target = null;
        if (play.Target is { } creature)
        {
            uint combatId = creature.CombatId
                ?? throw new InvalidOperationException("CardPlay.Target has no CombatId");
            target = new Dictionary<string, object?>
            {
                ["combat_id"] = combatId,
                // Non-enemy targets (allies/self) have no entity_id in battle.enemies.
                ["entity_id"] = creature.IsEnemy ? GetStableEntityId(creature) : null
            };
        }
        return new Dictionary<string, object?>
        {
            ["phase"] = phase,
            ["uid"] = GetStableCardUid(play.Card),
            ["is_auto_play"] = play.IsAutoPlay,
            // CardModel.CreateDupe の複製。HistoryCourse は複製を飛ばして前の手番の最後のアタックを選ぶ。
            ["is_dupe"] = play.Card.IsDupe,
            ["target"] = target,
            ["play_index"] = play.PlayIndex,
            ["play_count"] = play.PlayCount,
            // The cost the play counts as: paid for a manual play (PlayCardAction), the card's cost for an auto-play
            // that pays nothing (CardCmd.AutoPlay). FeralPower.AfterApplied counts this turn's Attacks where it is 0.
            ["energy_value"] = play.Resources.EnergyValue
        };
    }

    private static Dictionary<string, object?> SummarizeCardPlays(IEnumerable<CardPlay> plays)
    {
        var byType = Enum.GetValues<CardType>().ToDictionary(type => type.ToString(), _ => 0);
        int total = 0;
        foreach (var play in plays)
        {
            string type = play.Card.Type.ToString();
            byType[type] = byType.GetValueOrDefault(type) + 1;
            total++;
        }
        return new Dictionary<string, object?> { ["total"] = total, ["by_type"] = byType };
    }
}
