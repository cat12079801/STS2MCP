using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer.Game;

namespace STS2_MCP;

[ModInitializer("Initialize")]
public static partial class McpMod
{
    // Keep in step with <Version> in STS2_MCP.csproj and "version" in mod_manifest.json.
    public const string Version = "0.4.0";

    /// <summary>
    /// Version of the state/action contract as semantic versioning, reported as `schema` on every
    /// state payload, on `GET /` and in the Markdown header.
    ///
    /// MAJOR: a backward-incompatible change - an existing field's meaning, type or shape changes,
    ///        a field, action, enum value or state_type is removed or renamed, or the structure
    ///        changes. A client requires only the MAJOR it was written against.
    /// MINOR: a backward-compatible addition - new fields, actions, optional parameters,
    ///        state_types, or new values of an existing enum-like field (resolving_reasons,
    ///        upgrade_preview.status, can_use_now_reason, ...). Clients detect added features by
    ///        field presence and by the existing unavailable_reasons / warnings conventions, not by
    ///        comparing versions, and treat an unknown value as unobserved, never as a known one.
    /// PATCH: a fix that does not change the contract - a value that was wrong per the documented
    ///        meaning becomes right, or a docs / formatting fix.
    ///
    /// Partial contracts with their own version (generation_pool.filter_version, the values of
    /// scenario_capabilities, the recorder's sts2-mod-record/N) are judged by that version; this
    /// still moves by the rules above for what changed. Canonical rules: docs/raw-full.md.
    ///
    /// 1.0.0 is exactly the contract of the deprecated integer schema_version 12.
    /// 1.1.0: battle.enemies[].combat_state covers GremlinMerc (has_spoken) and KinPriest (speech_used).
    /// 1.2.0: card, power, relic, player and battle rows carry internal_state from the generated allowlist
    /// (McpMod.StateAllowlist.Generated.cs, built from docs/state-inventory-classification.json).
    /// 1.3.0: every power row's internal_state carries applier_combat_id (PowerModel._applier) and
    /// target_combat_id (PowerModel._target), whatever the power's subclass.
    /// 1.4.0: every selection state (*_select) shown while a fight is in progress carries battle, built the
    /// same way as the fight's own screen (the grid card_select such as NCombatPileCardSelectScreen too).
    /// 1.5.0: the inputs of four colorless cards: player.combat_history.card_plays_finished_this_combat (GoldAxe),
    /// player.other_character_attack_generation_pool (Splash), player.transformation_options (EntropyPower) and
    /// choice_source on the in-combat hand_select / card_select screens (who opened the selection, the card play
    /// it belongs to, the listeners still to run; StratagemPower, EntropyPower, Splash).
    /// 1.6.0: player.combat_history.card_resolution_events, the owner's draw / play / generated entries of the
    /// whole combat in History order, across turn boundaries (sts2#1088).
    /// 1.7.0: battle.enemies[].hp_display_is_infinite, HpDisplayExtensions.IsInfinite over Creature.HpDisplay
    /// (HellraiserPower, HardenedShellPower's cap, WaterfallGiant's death continuation; sts2#1088).
    /// 1.8.0: card_resolution_events carries CardPileCmd.AutoPlayFromDrawPile's reservations (auto_play_reservation /
    /// auto_play_reserved / auto_play_dispatch rows; Cascade, Havoc, Mayhem) and each play row's reservation; a POST
    /// whose fight ended while it ran answers ended_combat with the stream as the fight ended (sts2#1113).
    /// 1.9.0: choice_source.await_chain, the async calls waiting on the open selection read from the live tasks: the Hook
    /// stage running models[0] (AfterPlayerTurnStart / AfterShuffle) with the list it took and the listeners after it,
    /// the shuffle and the draw (remaining draws, fromHandDraw) or auto-play reservation that shuffled, the turn start
    /// (SetupPlayerTurn, RunAutoPrePlayPhase) and their following steps (EntropyPower, StratagemPower; sts2#1115).
    /// 1.10.0: the public-missing rows of the event inventory (docs/event-inventory.md): battle.combat_log (the fight's
    /// notifications with their overriding listeners, history entries, pile moves, shuffles, card / creature / HP / block /
    /// energy / potion / power commands, Modify* results with their modifiers, flashes, turn phases and selection results,
    /// in order; ?combat_log_since=), decision_context on every selection screen (the entry point, who opened it, where in
    /// the combat_log, and choice_source), player.potion_generation_pool, energy_cost.x_value_if_played on hand cards and
    /// ended_combat.combat_log.
    /// 1.11.0: battle.enemies[].can_receive_powers, Creature.CanReceivePowers on every enemy row (the gate of
    /// PowerCmd.Apply: CombatState present and Hook.ShouldAllowHitting, with no IsDead check, unlike hittable;
    /// Queen.BurnBrightForMeMove, sts2#1175).
    /// 1.12.0: every combat card row's internal_state carries deck_version_id (CardModel._deckVersion: the deck card's
    /// model id for the copies Player.PopulateCombatState made, null for cards made during the fight), and the draw /
    /// discard / exhaust / play pile rows carry rarity (CardModel.Rarity, as on hand rows; ThievingHopper.ThieveryMove,
    /// sts2#1133).
    /// 1.13.0: Entropic Brew options, conditional slot usability, listeners and potion history (sts2#991),
    /// and modifier ids on runs with PaelsTooth (sts2#1214).
    /// 1.14.0: battle.attempt_identity and a shared choice_identity for the combat choose screen and its selection
    /// log row; choice_source.await_chain observes Hook.BeforeHandDraw's current stage and its remaining listeners.
    /// 1.15.0: combat history inputs for dynamic hit counts, saved and manual-play star X values, and arrow state
    /// (ordered slots and impalements for the player; sts2#1296).
    /// 1.16.0: live and dead Wuppy combat pets, including combat IDs and unfiltered power IDs (sts2#841).
    /// 1.17.0: deck targets for the six displayed Ancient relic options (sts2#1348).
    /// 1.18.0: colorless potion generation pool and pre-use choice potion listeners (sts2#1353).
    /// 1.19.0: local player combat ID in live fights with multiple allied creatures (sts2#1456).
    /// 1.20.0: pre-play run and combat listener multisets for an upgraded Jack of All Trades (sts2#1466).
    /// 2.0.0: targeted damage previews use game damage results, arrow slots use the two v0.114.0 states,
    /// and combat history also counts distinct block-producing card plays (sts2#1480).
    /// Melody flags follow MelodyCmd.PlayedThisTurn and count starts (CardPlaysStarted).
    /// Display upgrade_preview failures return null with a reason, and unavailable wiki upgrades carry
    /// preview_available=false with a reason. Happy Flower and Fake Happy Flower expose
    /// relics[].internal_state.grant_energy_this_turn. Wuppy added log rows include hp and max_hp.
    /// Combat log excludes preview-only ModifyHpLost rows. Markdown renames "resolved damage:" to "damage preview:".
    /// 2.1.0: battle.creature_activity reports attack and move activity for each live combat roster entry,
    /// including creatures pending death cleanup and in-combat selection screens (sts2#1491).
    /// 2.2.0: targeted hand previews expose the damage variable's two inputs before Block (sts2#1483).
    /// 2.3.0: Gambling Chip combat pile rows can carry successive upgrade previews (sts2#1528).
    /// 2.4.0: Toasty Mittens owners expose player.can_receive_powers in combat, and their hand selection
    /// can carry successive upgrade previews on the combat pile rows (sts2#1529).
    /// 2.5.0: pre-play listener counts, costs by parent UID and selection route for Abundance+ (sts2#1553).
    /// 2.6.0: pre-play Discovery observations and optional choose action identity guard (sts2#1559).
    /// 2.6.1: explicit diagnostic for duplicate non-melted Wuppy relics on the same owner (sts2#1396).
    /// 2.7.0: read and write the auto-combat overlay (sts2#1583).
    /// 2.7.1: stabilize and enlarge the auto-combat overlay in crowded fights (sts2#1597).
    /// 2.8.0: opt-in card model IDs on combat pile rows in passive scenario reads (sts2#1407).
    /// 2.9.0: common card info for stocked cards in the regular shop (sts2#1647).
    /// 2.9.1: event.body reads the current local event page (sts2#1697).
    /// 2.10.0: normal shop purchase lock, exit route, Foul Potion sale value and removal deck indices (sts2#1763).
    /// 2.10.1: proceed from shop purchase rewards and render shop transaction state in Markdown (sts2#1763).
    /// 2.11.0: matched relic selection context and origin, candidate completeness, and MaxHp for visible relic offers (sts2#1764).
    /// 2.12.0: explicit treasure opening, matched holder inputs and guarded treasure actions (sts2#1765).
    /// 2.13.0: matched Crystal Sphere board inputs and custom reward sessions (sts2#1767).
    /// 2.14.0: initial option keys and deck-bound enchantment targets for two events (sts2#1774).
    /// 2.15.0: selected character ID on the standard solo character-select screen (sts2#1787).
    /// 2.16.0: normal event enchantment candidates and open enchantment selections (sts2#1791).
    /// 2.17.0: singleplayer map route drawing from ordered map coordinates (sts2#1834).
    /// 2.18.0: local player's potion_reward_base_odds on map states (sts2#1835).
    /// </summary>
    /// 2.19.0: normal event deck effects, deck upgrade previews and selection indices (sts2#1847).
    /// 2.20.0: normal event random effect inputs (sts2#1852).
    /// 2.24.0: option keys on every normal event, will_kill_player and SlipperyBridge's shown removal (sts2#1879).
    /// 2.25.0: draw_map_potion_note / erase_map_potion_note write and erase a map node's potion reward percentage
    /// with the game's map pen and eraser; set_map_potion_labels and its MOD-drawn labels are removed (sts2#1876).
    /// MINOR: no state field changes; the removed action only drew the MOD's own labels. Removing an action is MAJOR
    /// by the rule, so this MINOR is an exception approved by the human (2026-12-09).
    /// 3.0.0: game v0.115.0. MAJOR because existing fields disappear or change meaning:
    /// player.combat_history.played_{wah,cho,ki}_this_turn are replaced by has_{wah,cho,ki}_melody
    /// (MelodyCmd.HasWah/Cho/KiMelody: this turn's plays after the latest MelodiesLostEntry); profile and compendium
    /// per-character total_wins / total_losses / fastest_win_time / best_win_streak / current_win_streak and the
    /// global fastest_victory / best_win_streak read the standard solo stats (CharacterStats.StandardStats) instead
    /// of the all-mode counters the game no longer keeps. Added: per-character highest_ascension_won.
    /// Damage previews pass DamagePreviewTiming.Immediate as the game's own card preview does.
    /// Wuppy's rest site revive animation (NWuppyReviveVfx) reports rest_site with the resolving reason rest_site_vfx
    /// instead of an unsupported overlay.
    /// 3.1.0: local potion reward base odds and reward context for live combat and its selections,
    /// plus a shared run instance ID for solo map and battle (sts2#1921).
    /// 3.2.0: bundle visibility, selectable indices, selected bundle identity and standard solo (sts2#1924).
    /// 3.3.0: Pandora's Box transformation results and guarded close (sts2#1925).
    /// 3.4.0: Ancient dialogue line index and blessing input readiness (sts2#1926).
    /// 3.5.0: Relic pickup deck targets, shop enchantment snapshots, and selection deck indices (sts2#1927).
    /// 3.6.0: Presented relic gains and exchanges on ordinary event options (sts2#1858).
    /// 3.7.0: Relic model IDs on relic hover tips (sts2#1889).
    /// 3.8.0: Live DARV and rest site inputs and Pandora's Box return room (sts2#1925).
    /// 3.9.0: Standard solo for the opening Crystal Sphere choices (sts2#1949).
    /// 3.10.0: Standard solo for the foreground Crystal Sphere and its matched inputs (sts2#1948).
    /// 3.11.0: Permanent deck and stolen card rows, Burning Pact continuation, and departed enemies (sts2#2105).
    /// 3.12.0: Fake merchant input observation and guarded purchase/proceed (sts2#2128).
    /// 3.13.0: Guarded potion preparation, claim and proceed on full rewards (sts2#2135).
    /// 3.14.0: Known top of the draw pile, dupe marks on card plays, and the per-card text values of permanent
    /// Mad Science and Guilty (sts2#2105).
    /// 3.14.1: The headless combat grid reports simple_select like the live screen (sts2#2206).
    /// 3.15.0: Return room of the reward lists opened by events and rest sites, and the outcome of the closed list (sts2#2136).
    /// 3.15.1: The headless fake merchant reports the same input fields as the live screen (sts2#2225).
    /// 3.15.2: Headless reward lists report and accept the full-belt potion preparation of 3.13.0 (sts2#2135).
    /// 3.16.0: Deck positions on the selections opened by the relics of Neow, Darv and Tanx, and the public results
    /// of their transform screens in card_select.pickup_transform (sts2#2245).
    /// 3.16.1: The headless single-card enchant preview prints the enchanted numbers like the live screen (sts2#2307).
    /// 3.17.0: Trial's nondescript innocent option lists the current deck's transform targets and their options,
    /// and the Doubt added before the selector opens in deck_effect_targets.pending_additions (sts2#2335).
    /// 3.18.0: The turn each card_resolution_events row was recorded in (turn_number, round, side), the card chosen by
    /// Nightmare (status[].selected_card), and orbs_channeled_this_combat in player.combat_history (sts2#2379).
    /// 3.18.1: Enchanted cards outside the combat piles, and their upgraded and downgraded previews, print the enchanted
    /// numbers whether or not the game has drawn them; the Mirror's candidates no longer go missing (sts2#2392).
    /// 3.19.0: Deck targets for Darv's Empty Cage and deck positions on the removal grid it opens (sts2#2425).
    /// 3.20.0: Registered UIDs and missing UID reasons for combat grid selection log rows (sts2#2477).
    /// 3.21.0: Trial's merchant innocent option lists the current deck's upgradable cards, and the Shame added before
    /// the selector opens in deck_effect_targets.pending_additions (sts2#2531). Deck targets for Vakuu's Preserved Fog
    /// and deck positions on the removal grid it opens (sts2#2532).
    /// 3.22.0: battle.combat_log's default window reaches back to the current player turn's first row (turn_first_seq;
    /// sts2#2538). energy_value on every card play row, and FeralPower's internal_state.zero_cost_attacks_played
    /// (sts2#2540). upgrade_preview on player.deck while an Ancient's blessings are offered (sts2#2545).
    /// 3.23.0: player.pets rows for every other registered pet (Pael's Legion, Byrdpip, Byrdine) in PlayerCombatState.Pets
    /// order, and combat_id on Osty's row (sts2#2580).
    /// 3.24.0: event.map exposes the first act's map during Neow's event (sts2#2731).
    /// 3.25.0: Neow's PreciseScissors and PrecariousShears offer deck targets and removal selection deck indices (sts2#2783).
    /// 3.26.0: event card rewards expose generation context and per-group hook effects (sts2#2946).
    /// 3.27.0: event card rewards expose finalized one-step upgrades for candidates matching the owner's active eggs (sts2#2948).
    /// 3.28.0: Cook exposes deck positions in its removal grid and removal inputs at the rest site (sts2#2294).
    /// 3.28.0: player.orbs[].internal_state exposes the Glass and Dark orb counters (sts2#2766).
    /// 3.28.0: event transformations and direct card additions expose per-target deck entry hook checks (sts2#3032).
    /// 3.29.0: stable standard single-player maps expose public event inputs in map.event_context (sts2#3118).
    public const string StateSchema = "3.29.0";

    /// <summary>
    /// Deprecated: the integer contract version, still reported as `schema_version` next to
    /// `schema`. It is frozen at 12 for clients and recorder metadata that still carry the legacy field.
    /// The history below is the history of this integer.
    ///
    /// It was bumped when an existing field or action changed meaning or disappeared, and (6 to 12)
    /// for additive contracts that the engine required as a whole and gated on the version.
    ///
    /// 2: battle.enemies is no longer "the living enemies". A corpse the game keeps in the
    ///    fight (a Decimillipede segment waiting to reattach) is now listed with
    ///    alive:false, so a client that treated every entry as a target has to filter on
    ///    the new `alive` field.
    ///
    /// 3: map.next_encounters is gone. It reported which monster / elite / event the act would
    ///    serve NEXT, read out of the pre-rolled RoomSet - information the game does not show
    ///    until the room is entered, so it let a client route around matchups no player could
    ///    see. map.encounters_seen replaces it with what this act has ALREADY served, which is
    ///    what the map's own hover tips show for travelled nodes.
    ///
    /// 4: card_select.cards and select_card indices cover all grid candidates in display
    ///    order, independent of scrolling; selected_outside_grid is removed.
    ///
    /// 5: combat rows (player.hand and the draw/discard/exhaust/play piles) always carry
    ///    upgrade_preview with a status (ready / not_upgradable / unavailable). It used to be a
    ///    hand-only display object present only when an upgrade card was in reach, and absent
    ///    for "cannot upgrade" and "failed" alike; ready now holds the clone's machine-readable
    ///    absolute values (sts2#1003). Out-of-combat previews keep their shape.
    ///
    /// 6: the enemy-move input contract (sts2#1018). battle.enemies[].move_state gains the move
    ///    log, the state machine's current/initial state, the first-move and spawn flags, the
    ///    terminal-move flag and the CreatureCmd.Stun handler; enemies gain slot_name; battle gains
    ///    enemy_move_context (ascension levels, Dread, game mode, encounter slots, assembly hash);
    ///    combat_state covers the enemies whose move branches/amounts read private counters; Ritual
    ///    rows carry was_just_applied_by_enemy. Existing fields keep their meaning. The bump is
    ///    deliberate although the change is additive: the planner treats these inputs as required
    ///    for every enemy and gates on the version instead of probing each field.
    ///
    /// 7: the card-effect input contract (sts2#1019). Every combat card row (hand, the four
    ///    piles, choose rows) and the ready combat upgrade_preview carry retain_this_turn,
    ///    single_turn_retain, sly_this_turn, single_turn_sly, base_replay_count,
    ///    extra_replay_this_turn and enchanted_replay_count (Mad Science rows also
    ///    tinker_time_rider); enchantment objects carry their dynamic_vars; The Bomb, Inferno,
    ///    Crimson Mantle and Panache status rows carry damage / self_damage / cards_left and
    ///    already_applied; in-combat selection rows (card_select, choose, hand_select, a
    ///    card_reward during combat) carry combat_instance (a pile uid, or the detached
    ///    candidate's own values). Existing fields keep their meaning. Like 6, the bump is
    ///    deliberate although additive: the engine requires these inputs on every row and gates
    ///    on the version.
    ///
    /// 8: the Dampen input contract (sts2#1031). DAMPEN_POWER status rows carry caster_combat_ids
    ///    (DampenPower.Data.casters as enemies[].combat_id) and downgraded_cards (Data's
    ///    card -> original upgrade level map, keyed by the combat uid registry; a card the
    ///    registry has not seen is reported per row, not given a new uid). Existing fields keep
    ///    their meaning. Like 6 and 7, the bump is deliberate although additive: the engine
    ///    requires these inputs and gates on the version.
    ///
    /// 9: the Rend input contract (sts2#1034). Every status row (player, enemy, pet; hidden and
    ///    minimal rows too) carries type_for_current_amount (PowerModel.TypeForCurrentAmount: a
    ///    negative Strength / Dexterity / Focus reads Debuff while its type stays Buff) and
    ///    is_temporary_power (the instance implements ITemporaryPower). The existing type keeps
    ///    its meaning (PowerModel.Type). Like 6 to 8, the bump is deliberate although additive:
    ///    the engine requires these inputs on every status row and gates on the version.
    ///
    /// 10: the verification-capture contract (sts2#1037). hand_select.cards[].index is the
    ///    NPlayerHand.ActiveHolders position combat_select_card presses (a holder without a card
    ///    leaves a gap instead of shifting later rows); rows gain uid and enabled; selected_cards is
    ///    always present (the hand's _selectedCards with uid; [] when none, null when unreadable);
    ///    hand_select gains min_select / max_select / peeking, and can_confirm requires the button to
    ///    be shown. combat_select_card and select_card take expected_uid; GET
    ///    ?passive=1&amp;scenario_setup_guard=1 adds scenario_setup_guard and the dev_console body takes
    ///    one; every state and GET / carry scenario_capabilities. Like 6 to 9, the bump is deliberate
    ///    although mostly additive; hand_select's index and selected_cards change meaning.
    ///
    /// 11: the potion can-use-now contract (sts2#1012). Every held player.potions[] row carries
    ///    can_use_now (the belt's use button as NPotionPopup.CanEnableUseButton and the holder decide it,
    ///    plus at least one legal destination), valid_target_entity_ids (enemy entity_ids, player:&lt;id&gt;
    ///    for a player, [] when no creature is named) and can_use_now_reason (null, a ban code, or
    ///    unobserved:&lt;stage&gt; with null in the other two). use_potion takes expected_potion_id, re-checked
    ///    right before the enqueue; scenario_capabilities.potion_availability is 1. A passive read no longer
    ///    closes the shop inventory to fill sellable_potions. Existing fields keep their meaning. Like 6 to
    ///    10, the bump is deliberate although additive: the engine requires the contract on every row and
    ///    gates on the version.
    ///
    /// 12: the power / relic amount input contract (sts2#1020). Every status row (player, enemy, pet; hidden
    ///    and minimal rows too) carries dynamic_vars: the power's own DynamicVars as { name -> BaseValue },
    ///    read from the private PowerModel._dynamicVars (StringVar left out; {} for a power without vars;
    ///    null with unavailable_reasons.dynamic_vars when the set is unreadable; a single unreadable var
    ///    is null with unavailable_reasons["dynamic_vars.&lt;name&gt;"]). Powers whose state lives in private
    ///    Data or fields (Rupture, Calamity, Strangle, Hellraiser, Automation, Dark Embrace,
    ///    Gigantification, Hardened Shell, Adaptable / Reattach / Illusion, Nemesis, Sloth, Tender, Beacon
    ///    of Hope, Swipe) carry per-type keys. Relics: combat_state gains the per-turn counts of Kunai,
    ///    Shuriken, Ornamental Fan, Kusarigama, Letter Opener and Pocketwatch and Orichalcum's
    ///    should_trigger; saved counters that outlive a combat are relics[].run_state, in and out of
    ///    combat. relics[].vars is read from RelicModel._dynamicVars and, when unreadable, is null with
    ///    unavailable_reasons.vars instead of being omitted (the one change of meaning). The per-type keys
    ///    (damage, self_damage, cards_left, block_base_value, stolen_gold) keep their meaning. The engine
    ///    reads amounts and counters only from these values and gates on the version.
    /// </summary>
    public const int StateSchemaVersion = 12;

    public const int DefaultPort = 15526;
    private const string ConfigFileName = "STS2_MCP.conf";

    /// <summary>
    /// How long an HTTP request waits for the game's main thread before giving up (503).
    ///
    /// A click-sized action resolves within the frame it is dequeued in, so this is never
    /// reached while the game renders; ten seconds only elapses when frames have stopped
    /// (scene load, hang, the OS pausing the app) and no wait would ever succeed.
    /// </summary>
    internal const int MainThreadTimeoutMs = 10_000;

    /// <summary>
    /// How many actions may sit in the main-thread queue before new requests are rejected (503).
    ///
    /// The queue is drained ten per frame, so a healthy game never accumulates this many:
    /// 32 pending items means nobody is draining it, and enqueueing more would only pile up
    /// stale actions that all fire at once when frames resume.
    /// </summary>
    internal const int MainThreadQueueLimit = 32;

    /// <summary>How often the settle wait re-reads the state, in ms. Roughly four frames at 60 fps.</summary>
    private const int SettlePollIntervalMs = 60;

    /// <summary>
    /// How many consecutive polls must look settled before the wait returns.
    ///
    /// One is not enough: a click takes effect on the next frame at the earliest, and between
    /// two queued actions the game looks idle for a single frame. Every client that polls this
    /// API converged on the same rule after shipping mid-resolution states to its caller.
    /// </summary>
    private const int SettleConsecutivePolls = 3;

    /// <summary>
    /// How long a completely unchanged state is waited on before the wait gives up.
    ///
    /// An action the game silently ignored (a button that was not there, a click the UI ate)
    /// never changes anything, so waiting the full timeout for it only stalls the caller.
    /// </summary>
    private const int SettleNoChangeGiveUpMs = 3_000;

    private const int SettleDefaultTimeoutMs = 10_000;
    private const int SettleMinTimeoutMs = 500;
    private const int SettleMaxTimeoutMs = 30_000;

    private static string? _buildCommit;
    private static bool _buildCommitResolved;

    /// <summary>
    /// The git revision this assembly was built from (the part after '+' in
    /// InformationalVersion), or null when the build could not determine one.
    /// Lets a bug report name the exact build rather than just "0.4.0".
    /// </summary>
    internal static string? BuildCommit
    {
        get
        {
            if (_buildCommitResolved)
                return _buildCommit;

            _buildCommitResolved = true;
            try
            {
                var informational = typeof(McpMod).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                    ?.InformationalVersion;
                int plus = informational?.IndexOf('+') ?? -1;
                if (plus >= 0 && plus + 1 < informational!.Length)
                    _buildCommit = informational[(plus + 1)..];
            }
            catch
            {
                // Reflection over assembly attributes can fail in a trimmed or odd host;
                // an unknown commit is not worth failing a state read over.
                _buildCommit = null;
            }

            return _buildCommit;
        }
    }

    /// <summary>Version with the build commit appended when known: "0.4.0+abc1234".</summary>
    internal static string VersionString =>
        BuildCommit is { Length: > 0 } commit ? $"{Version}+{commit}" : Version;

    private static HttpListener? _listener;
    private static int _serverPort = DefaultPort;
    private static Thread? _serverThread;
    private static readonly ConcurrentQueue<Action> _mainThreadQueue = new();
    // Indentation was ~32% of a typical in-combat state response (12,069 -> 8,178 bytes).
    // The main consumer is an LLM that pays per token, so compact is the default and
    // ?pretty=1 opts back in. Two immutable instances: JsonSerializerOptions must not be
    // mutated after first use, and requests are served concurrently on ThreadPool threads.
    internal static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static readonly JsonSerializerOptions _jsonOptionsPretty = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static int LoadPort()
    {
        try
        {
            string? modDir = Path.GetDirectoryName(
                System.Reflection.Assembly.GetExecutingAssembly().Location);
            if (modDir == null) return DefaultPort;

            string configPath = Path.Combine(modDir, ConfigFileName);
            if (!File.Exists(configPath))
            {
                try
                {
                    var defaultConfig = new Dictionary<string, object>
                    {
                        ["port"] = DefaultPort,
                        ["dev_console_enabled"] = false
                    };
                    // The config file is edited by hand, so it stays indented regardless of the API default.
                    string json = JsonSerializer.Serialize(defaultConfig, _jsonOptionsPretty);
                    File.WriteAllText(configPath, json);
                    GD.Print($"[STS2 MCP] Created default config at {configPath}");
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    GD.Print($"[STS2 MCP] No config found at {configPath}; using default port {DefaultPort}");
                }
                return DefaultPort;
            }

            string content = File.ReadAllText(configPath);
            using var doc = JsonDocument.Parse(content);
            ConfigureDevConsole(doc.RootElement);
            Recorder.CombatRecorder.Configure(doc.RootElement);
            if (doc.RootElement.TryGetProperty("port", out var portElem)
                && portElem.TryGetInt32(out int port)
                && port is > 0 and <= 65535)
            {
                return port;
            }

            GD.PrintErr($"[STS2 MCP] Invalid or missing 'port' in {configPath}, using default {DefaultPort}");
            return DefaultPort;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] Failed to load config: {ex.Message}, using default port {DefaultPort}");
            return DefaultPort;
        }
    }

    public static void Initialize()
    {
        if (_headlessCombat)
            throw new InvalidOperationException("HTTP is disabled in headless mode");
        try
        {
            // Optional settings UI patches should not block the HTTP bridge itself.
            TryApplyHarmonyPatches();
            InstallRewardTracking();
            InstallRewardPotionTracking();
            InstallCrystalSphereTracking();
            // Who opened a card selection (choice_source on the in-combat selection screens).
            InstallChoiceSourceTracking();
            // AutoPlayFromDrawPile's reservations in card_resolution_events, and the stream at the end of a fight.
            InstallAutoPlayReservationTracking();
            // battle.combat_log: the fight's events in order (hooks, history, pile moves, turn phases, selections).
            InstallCombatLogTracking();
            InstallDepartureTracking();
            InstallCardDamageInputTracking();
            // decision_context on every selection screen: the CardSelectCmd / RelicSelectCmd entry and who opened it.
            InstallDecisionContextTracking();
#if ANCIENT_DIALOGUE_VERIFICATION
            InstallAncientDialogueScenario();
#endif

            // Connect to main thread process frame for action execution
            var tree = (SceneTree)Engine.GetMainLoop();
            tree.Connect(SceneTree.SignalName.ProcessFrame, Callable.From(ProcessMainThreadQueue));
            LoadOverlayPreference();
            tree.Connect(SceneTree.SignalName.ProcessFrame, Callable.From(UpdateOverlayFrame));

            int port = LoadPort();
            _serverPort = port;

            // Combat recorder (docs/recording.md). After LoadPort, which reads its config keys.
            Recorder.CombatRecorder.StartIfConfigured();

            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();

            _serverThread = new Thread(ServerLoop)
            {
                IsBackground = true,
                Name = "STS2_MCP_Server"
            };
            _serverThread.Start();

            GD.Print($"[STS2 MCP] v{VersionString} server started on http://localhost:{port}/");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] Failed to start: {ex}");
        }
    }

    private static void TryApplyHarmonyPatches()
    {
        try
        {
            new Harmony("com.sts2mcp").PatchAll();
        }
        catch (Exception ex)
        {
            GD.Print(
                $"[STS2 MCP] Optional Harmony settings UI injection skipped: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void ProcessMainThreadQueue()
    {
        RewardObservation(RefreshRewardRun);
        int processed = 0;
        while (_mainThreadQueue.TryDequeue(out var action) && processed < 10)
        {
            try { action(); }
            catch (Exception ex) { GD.PrintErr($"[STS2 MCP] Main thread action error: {ex}"); }
            processed++;
        }
    }

    internal static Task<T> RunOnMainThread<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>();
        _mainThreadQueue.Enqueue(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    internal static Task RunOnMainThread(Action action)
    {
        var tcs = new TaskCompletionSource<bool>();
        _mainThreadQueue.Enqueue(() =>
        {
            try { action(); tcs.SetResult(true); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    /// <summary>Per-request flag telling a queued closure that its caller has stopped waiting.</summary>
    private sealed class MainThreadCancellation
    {
        // volatile: written on the HTTP thread, read on the game's main thread.
        internal volatile bool Cancelled;
    }

    /// <summary>
    /// Runs <paramref name="func"/> on the game's main thread and waits for it.
    ///
    /// Every blocking HTTP handler goes through here instead of waiting on the task forever:
    /// the queue is drained from Godot's ProcessFrame signal, so when frames stop (scene load,
    /// hang, the OS pausing the app, a modal the engine blocks on) a plain wait never returns.
    /// That held a ThreadPool thread per request, and - worse - every request queued meanwhile
    /// still ran once frames resumed, so an agent that retried `end_turn` five times got five
    /// end_turns.
    /// </summary>
    /// <exception cref="MainThreadUnavailableException">
    /// The queue is already backed up, or the main thread did not answer in time. In both cases
    /// the work was NOT performed, so the caller may retry.
    /// </exception>
    internal static T RunOnMainThreadBlocking<T>(Func<T> func, int timeoutMs = MainThreadTimeoutMs)
    {
        int pending = _mainThreadQueue.Count;
        if (pending >= MainThreadQueueLimit)
        {
            throw new MainThreadUnavailableException(
                $"main thread queue is full ({pending} pending); the game is not processing frames");
        }

        var cancellation = new MainThreadCancellation();
        var tcs = new TaskCompletionSource<T>();
        _mainThreadQueue.Enqueue(() =>
        {
            // The client already gave up on this request; running the action now would apply a
            // command the caller has since retried or abandoned.
            if (cancellation.Cancelled) return;

            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });

        bool completed;
        try
        {
            completed = tcs.Task.Wait(timeoutMs);
        }
        catch (AggregateException ex) when (ex.InnerException != null)
        {
            // Unwrap so callers' `catch (Exception ex)` keeps showing the action's own message.
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw; // unreachable; satisfies definite assignment
        }

        if (!completed)
        {
            // Unavoidable race: if the closure has already started running, setting this changes
            // nothing and the action completes anyway. A click-sized action resolves inside one
            // frame, so in practice a timeout means the closure never started.
            cancellation.Cancelled = true;
            throw new MainThreadUnavailableException(
                $"timed out after {timeoutMs} ms waiting for the game's main thread");
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    private static void ServerLoop()
    {
        while (_listener?.IsListening == true)
        {
            try
            {
                var context = _listener.GetContext();
                // Handle each request asynchronously so we don't block the listener
                ThreadPool.QueueUserWorkItem(_ => HandleRequest(context));
            }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
        }
    }

    private static void HandleRequest(HttpListenerContext context)
    {
        try
        {
            var request = context.Request;
            var response = context.Response;
            bool pretty = WantsPretty(request);
            // Reject before routing, reading a body, or touching/queueing game state.
            var rejection = HttpRequestPolicy.Validate(request.HttpMethod,
                request.Headers["Host"], request.Headers["Origin"] != null,
                request.Headers["Sec-Fetch-Site"] != null
                    || request.Headers["Sec-Fetch-Mode"] != null
                    || request.Headers["Sec-Fetch-Dest"] != null,
                request.Headers["Referer"] != null,
                request.ContentType, _serverPort);
            if (rejection is { } error)
            {
                SendError(response, error.StatusCode, error.Message, pretty);
                return;
            }

            string path = request.Url?.AbsolutePath ?? "/";

            if (path == "/")
            {
                // A dictionary, not an anonymous type: _jsonOptions drops null *properties*,
                // and "commit" has to stay present (as null) for clients that read it blindly.
                SendJson(response, new Dictionary<string, object?>
                {
                    ["message"] = $"Hello from STS2 MCP v{VersionString}",
                    ["status"] = "ok",
                    ["version"] = Version,
                    ["commit"] = BuildCommit,
                    ["schema"] = StateSchema,
                    ["schema_version"] = StateSchemaVersion, // deprecated, frozen at 12
                    ["scenario_capabilities"] = BuildScenarioCapabilities()
                }, pretty);
            }
            else if (path == "/api/v1/singleplayer")
            {
                // Hard-block singleplayer endpoint during multiplayer runs
                // to prevent calling the non-sync-safe end_turn path
                if (IsMultiplayerRun())
                {
                    SendError(response, 409,
                        "Multiplayer run is active. Use /api/v1/multiplayer instead.", pretty);
                    return;
                }

                if (request.HttpMethod == "GET")
                    HandleGetState(request, response);
                else if (request.HttpMethod == "POST")
                    HandlePostAction(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/multiplayer")
            {
                // Guard: reject multiplayer endpoint during singleplayer runs
                if (!IsMultiplayerRun())
                {
                    SendError(response, 409,
                        "Not in a multiplayer run. Use /api/v1/singleplayer instead.", pretty);
                    return;
                }

                if (request.HttpMethod == "GET")
                    HandleGetMultiplayerState(request, response);
                else if (request.HttpMethod == "POST")
                    HandlePostMultiplayerAction(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/overlay")
            {
                if (request.HttpMethod == "GET")
                    HandleGetOverlay(response, pretty);
                else if (request.HttpMethod == "POST")
                    HandlePostOverlay(request, response, pretty);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/profiles")
            {
                if (request.HttpMethod == "GET")
                    HandleGetProfiles(request, response);
                else if (request.HttpMethod == "POST")
                    HandlePostProfiles(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/profile")
            {
                if (request.HttpMethod == "GET")
                    HandleGetProfile(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/compendium")
            {
                if (request.HttpMethod == "GET")
                    HandleGetCompendium(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/record")
            {
                if (request.HttpMethod == "GET")
                    SendJson(response, Recorder.CombatRecorder.Status(), pretty);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/record/inspect")
            {
                if (request.HttpMethod == "GET")
                    HandleInspectReplay(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else if (path == "/api/v1/wiki")
            {
                if (request.HttpMethod == "GET")
                    HandleGetWiki(request, response);
                else
                    SendError(response, 405, "Method not allowed", pretty);
            }
            else
            {
                SendError(response, 404, "Not found", pretty);
            }
        }
        // Safety net for any blocking call reached outside a handler's own try/catch: a stalled
        // main thread must never be reported as an internal error.
        catch (MainThreadUnavailableException ex)
        {
            try { SendUnavailable(context.Response, ex.Message, WantsPretty(context.Request)); }
            catch { /* response may already be closed */ }
        }
        catch (Exception ex)
        {
            try
            {
                SendError(context.Response, 500, $"Internal error: {ex.Message}",
                    WantsPretty(context.Request));
            }
            catch { /* response may already be closed */ }
        }
    }

    // Called on HTTP thread (not main thread) as a best-effort guard.
    // The try/catch handles race conditions during run transitions.
    // Authoritative checks happen inside RunOnMainThread lambdas.
    internal static bool IsMultiplayerRun()
    {
        try
        {
            return MegaCrit.Sts2.Core.Runs.RunManager.Instance.IsInProgress
                && MegaCrit.Sts2.Core.Runs.RunManager.Instance.NetService.Type.IsMultiplayer();
        }
        catch { return false; }
    }

    private static void HandleGetMultiplayerState(HttpListenerRequest request, HttpListenerResponse response)
    {
        string format = request.QueryString["format"] ?? "json";
        bool pretty = WantsPretty(request);

        try
        {
            bool perf = ReadFlagParam(new Dictionary<string, JsonElement>(), request, "perf", false);
            var state = RunOnMainThreadBlocking(() => BuildStateMeasured(BuildMultiplayerGameState, perf));

            if (format == "markdown")
            {
                string md = FormatAsMarkdown(state);
                SendText(response, md, "text/markdown");
            }
            else
            {
                SendJson(response, state, pretty);
            }
        }
        catch (MainThreadUnavailableException ex)
        {
            try { SendUnavailable(response, ex.Message, pretty); }
            catch { /* response may be unusable */ }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] HandleGetMultiplayerState: {ex}");
            try
            {
                response.StatusCode = 500;
                SendJson(response, new Dictionary<string, object?>
                {
                    ["error"] = $"Failed to read multiplayer game state: {ex.Message}",
                    ["exception_type"] = ex.GetType().FullName,
                    ["stack_trace"] = ex.StackTrace
                }, pretty);
            }
            catch { /* response may be unusable */ }
        }
    }

    private static void HandlePostMultiplayerAction(HttpListenerRequest request, HttpListenerResponse response)
    {
        bool pretty = WantsPretty(request);
        string body;
        using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
            body = reader.ReadToEnd();

        Dictionary<string, JsonElement>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
        }
        catch
        {
            SendError(response, 400, "Invalid JSON", pretty);
            return;
        }

        if (parsed == null || !parsed.TryGetValue("action", out var actionElem))
        {
            SendError(response, 400, "Missing 'action' field", pretty);
            return;
        }

        string action = actionElem.GetString() ?? "";

        // Menu actions (FTUE/popup dismissal, game-over, character select, etc.) are
        // scene-tree-driven and equally valid in MP. Route them to the shared handler
        // so MP clients can dismiss blocking FTUE prompts without going through the
        // run-mode-specific dispatcher.
        if (action == "menu_select")
        {
            try
            {
                var option = parsed.TryGetValue("option", out var optElem) ? optElem.GetString() ?? "" : "";
                var seed = parsed.TryGetValue("seed", out var seedElem) ? seedElem.GetString() : null;
                int? ascension = ReadOptionalInt(parsed, "ascension");
                var result = RunOnMainThreadBlocking(() => ExecuteMenuSelect(option, seed, ascension));
                SendJson(response, EnsureStatus(result), pretty);
            }
            catch (MainThreadUnavailableException ex)
            {
                SendUnavailable(response, ex.Message, pretty);
            }
            catch (Exception ex)
            {
                SendError(response, 500, $"Menu action failed: {ex.Message}", pretty);
            }
            return;
        }

        try
        {
            var result = RunOnMainThreadBlocking(() => ExecuteMultiplayerAction(action, parsed));
            SendJson(response, EnsureStatus(result), pretty);
        }
        catch (MainThreadUnavailableException ex)
        {
            SendUnavailable(response, ex.Message, pretty);
        }
        catch (Exception ex)
        {
            SendError(response, 500, $"Multiplayer action failed: {ex.Message}", pretty);
        }
    }

    private static int? ReadOptionalInt(Dictionary<string, JsonElement> data, string key)
    {
        if (!data.TryGetValue(key, out var elem))
            return null;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out int number))
            return number;
        if (elem.ValueKind == JsonValueKind.String && int.TryParse(elem.GetString(), out int parsedNumber))
            return parsedNumber;
        return null;
    }

    private static void HandleGetState(HttpListenerRequest request, HttpListenerResponse response)
    {
        string format = request.QueryString["format"] ?? "json";
        bool pretty = WantsPretty(request);

        try
        {
            // ?passive=1: read without the UI side effects some screens have (auto-opening the
            // merchant inventory, force-clicking the fake merchant). A watcher that
            // polls the state while a human plays must not reopen what the human just closed.
            bool passive = ReadFlagParam(new Dictionary<string, JsonElement>(), request, "passive", false);
            // ?perf=1: add state_build_perf (build time, combat upgrade preview clones/time).
            bool perf = ReadFlagParam(new Dictionary<string, JsonElement>(), request, "perf", false);
            // ?passive=1&scenario_setup_guard=1: add the out-of-combat setup verdict, read in the
            // same frame as the state (sts2#1037). Verification only; never on a non-passive read.
            bool setupGuard = passive
                && ReadFlagParam(new Dictionary<string, JsonElement>(), request, ScenarioSetupGuardKey, false);
            string? scenarioCardIds = request.QueryString[ScenarioCardIdsKey];
            // ?combat_log_since=<seq>: battle.combat_log carries the rows from that seq on (default: the last window,
            // widened to the whole current player turn).
            long? combatLogSince = long.TryParse(request.QueryString["combat_log_since"], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out long since) ? since : null;
            var state = RunOnMainThreadBlocking(() =>
            {
                _passiveRead = passive;
                _combatLogSince = combatLogSince;
                try
                {
                    var built = BuildStateWithScenarioCardIds(passive, scenarioCardIds,
                        () => BuildStateMeasured(BuildGameState, perf));
                    if (setupGuard)
                    {
                        try { built[ScenarioSetupGuardKey] = BuildScenarioSetupGuard(built); }
                        catch (Exception ex)
                        {
                            built[ScenarioSetupGuardKey] = DecideScenarioSetupGuard(new ScenarioSetupGuardReads
                            {
                                Unreadable = { $"guard: {ex.GetType().Name}: {ex.Message}" }
                            });
                        }
                    }
                    return built;
                }
                finally { _passiveRead = false; _combatLogSince = null; }
            });

            if (format == "markdown")
            {
                try
                {
                    SendText(response, FormatAsMarkdown(state), "text/markdown");
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[STS2 MCP] FormatAsMarkdown failed, returning JSON: {ex}");
                    SendJson(response, state, pretty);
                }
            }
            else
            {
                SendJson(response, state, pretty);
            }
        }
        catch (MainThreadUnavailableException ex)
        {
            try { SendUnavailable(response, ex.Message, pretty); }
            catch { /* response may be unusable */ }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] HandleGetState: {ex}");
            try
            {
                response.StatusCode = 500;
                SendJson(response, new Dictionary<string, object?>
                {
                    ["error"] = $"Failed to read game state: {ex.Message}",
                    ["exception_type"] = ex.GetType().FullName,
                    ["stack_trace"] = ex.StackTrace
                }, pretty);
            }
            catch { /* response may be unusable */ }
        }
    }

    /// <summary>
    /// `true` / `1` / `"1"` / `"true"` / `"yes"` / `"on"` in the body, or the same in the query
    /// string (`?wait=1`, or a bare `?wait`). Anything else is false; a missing key is
    /// <paramref name="fallback"/>.
    /// </summary>
    private static bool ReadFlagParam(
        Dictionary<string, JsonElement> data, HttpListenerRequest request, string key, bool fallback)
    {
        if (data.TryGetValue(key, out var elem))
        {
            switch (elem.ValueKind)
            {
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: return elem.TryGetInt32(out int number) && number != 0;
                case JsonValueKind.String: return IsTruthyFlag(elem.GetString());
            }
        }

        string? query = request.QueryString[key];
        if (query != null)
            return IsTruthyFlag(query);

        // A valueless `?wait` is filed under the null key by HttpListener, not under "wait".
        string? valueless = request.QueryString[null];
        if (valueless != null && Array.IndexOf(valueless.Split(','), key) >= 0)
            return true;

        return fallback;
    }

    private static bool IsTruthyFlag(string? value)
    {
        if (value == null) return false;
        // `?wait=` with nothing after it still reads as "switch it on".
        if (value.Length == 0) return true;
        return value == "1"
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether the game has finished acting on whatever was last asked of it.</summary>
    /// <remarks>
    /// Kept free of game types on purpose: it reads only the dictionary a <c>BuildGameState</c>
    /// produced, so it can be reasoned about (and tested) without a running game.
    /// </remarks>
    internal static bool IsSettledState(Dictionary<string, object?> state)
    {
        if (state.TryGetValue("is_resolving", out var resolving) && resolving is true)
            return false;

        string? stateType = state.GetValueOrDefault("state_type") as string;
        if (stateType == "overlay" && state.GetValueOrDefault("overlay") is Dictionary<string, object?> overlay
            && overlay.GetValueOrDefault("screen_type") is "NSimpleCardsViewScreen")
            return overlay.GetValueOrDefault("pandoras_box") is Dictionary<string, object?> box
                && box.GetValueOrDefault("can_close") is true;

        if (stateType == "treasure")
            return state.GetValueOrDefault("treasure") is Dictionary<string, object?> treasure
                && treasure.GetValueOrDefault("phase") is "closed" or "offered" or "finished";

        if (stateType is "event" or "rest_site"
            && state.GetValueOrDefault(stateType) is Dictionary<string, object?> room
            && room.GetValueOrDefault("room_input") is Dictionary<string, object?> input)
            return input.GetValueOrDefault("foreground") is true
                && (input.GetValueOrDefault("option_indices") is int[] { Length: > 0 }
                    || input.GetValueOrDefault("can_advance_dialogue") is true
                    || input.GetValueOrDefault("can_proceed") is true);

        if (stateType is "monster" or "elite" or "boss")
        {
            // The enemies' turn drains the action queue in bursts, so `is_resolving` blinks false
            // between two enemy moves. Only the play phase means the caller may act again.
            if (state.GetValueOrDefault("battle") is not Dictionary<string, object?> battle)
                return false;
            if (battle.GetValueOrDefault("is_play_phase") is not true)
                return false;
        }

        return true;
    }

    /// <summary>
    /// A cheap digest of everything an action could plausibly move: screen, floor, round, the
    /// player's hp/block/energy, the cards in hand, the enemies' hp/block, and how many options
    /// the current screen offers. Used only to tell "the action did nothing" from "the action
    /// landed", so it does not have to be exhaustive - just stable between two idle reads.
    /// </summary>
    internal static string StateFingerprint(Dictionary<string, object?> state)
    {
        var sb = new StringBuilder();
        sb.Append(state.GetValueOrDefault("state_type")).Append('|');
        sb.Append(state.GetValueOrDefault("menu_screen")).Append('|');

        if (state.GetValueOrDefault("run") is Dictionary<string, object?> run)
            sb.Append(run.GetValueOrDefault("floor"));
        sb.Append('|');

        if (state.GetValueOrDefault("battle") is Dictionary<string, object?> battle)
        {
            sb.Append(battle.GetValueOrDefault("round"))
              .Append(',').Append(battle.GetValueOrDefault("turn"))
              .Append(',').Append(battle.GetValueOrDefault("is_play_phase"));
            if (battle.GetValueOrDefault("enemies") is List<Dictionary<string, object?>> enemies)
            {
                foreach (var enemy in enemies)
                {
                    sb.Append(';').Append(enemy.GetValueOrDefault("entity_id"))
                      .Append(':').Append(enemy.GetValueOrDefault("hp"))
                      .Append('/').Append(enemy.GetValueOrDefault("block"));
                }
            }
        }
        sb.Append('|');

        if (state.GetValueOrDefault("player") is Dictionary<string, object?> player)
        {
            sb.Append(player.GetValueOrDefault("hp"))
              .Append('/').Append(player.GetValueOrDefault("block"))
              .Append('/').Append(player.GetValueOrDefault("energy"));
            if (player.GetValueOrDefault("hand") is List<Dictionary<string, object?>> hand)
            {
                foreach (var card in hand)
                    sb.Append(';').Append(card.GetValueOrDefault("uid"));
            }
        }
        sb.Append('|');

        if (state.GetValueOrDefault("options") is System.Collections.ICollection options)
            sb.Append(options.Count);

        if (state.GetValueOrDefault("treasure") is Dictionary<string, object?> treasure)
            sb.Append('|').Append(treasure.GetValueOrDefault("phase"))
                .Append('|').Append(treasure.GetValueOrDefault("input_id"));

        if (state.GetValueOrDefault("crystal_sphere") is Dictionary<string, object?> sphere)
            sb.Append('|').Append(sphere.GetValueOrDefault("sphere_id"))
                .Append('|').Append(sphere.GetValueOrDefault("input_id"));

        if (state.GetValueOrDefault("overlay") is Dictionary<string, object?> overlay
            && overlay.GetValueOrDefault("pandoras_box") is Dictionary<string, object?> box)
            sb.Append('|').Append(box.GetValueOrDefault("input_id"))
                .Append('|').Append(box.GetValueOrDefault("can_close"));

        if (state.GetValueOrDefault("state_type") is string kind && kind is "event" or "rest_site"
            && state.GetValueOrDefault(kind) is Dictionary<string, object?> room
            && room.GetValueOrDefault("room_input") is Dictionary<string, object?> input)
        {
            sb.Append('|').Append(input.GetValueOrDefault("room_id"))
                .Append('|').Append(input.GetValueOrDefault("foreground"))
                .Append('|').Append(input.GetValueOrDefault("reason"))
                .Append('|').Append(input.GetValueOrDefault("can_advance_dialogue"))
                .Append('|').Append(input.GetValueOrDefault("can_proceed"))
                .Append('|').Append(room.GetValueOrDefault("dialogue_line_index"));
            if (input.GetValueOrDefault("option_indices") is int[] indices
                && room.GetValueOrDefault("options") is List<Dictionary<string, object?>> rows)
            {
                foreach (var row in rows)
                {
                    if (row.GetValueOrDefault("index") is not int index || Array.IndexOf(indices, index) < 0)
                        continue;
                    sb.Append('|').Append(index).Append(':').Append(row.GetValueOrDefault("id"))
                        .Append(':').Append(row.GetValueOrDefault("text_key"))
                        .Append(':').Append(row.GetValueOrDefault("is_proceed"));
                }
            }
        }

        return sb.ToString();
    }

    private static void HandlePostAction(HttpListenerRequest request, HttpListenerResponse response)
    {
        bool pretty = WantsPretty(request);
        string body;
        using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
            body = reader.ReadToEnd();

        Dictionary<string, JsonElement>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
        }
        catch
        {
            SendError(response, 400, "Invalid JSON", pretty);
            return;
        }

        if (parsed == null || !parsed.TryGetValue("action", out var actionElem))
        {
            SendError(response, 400, "Missing 'action' field", pretty);
            return;
        }

        string action = actionElem.GetString() ?? "";

        // The recorder's switch works with or without a run, and is not itself recorded.
        if (action == "set_recording")
        {
            try
            {
                if (!parsed.TryGetValue("enabled", out var en) || en.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    SendError(response, 400, "set_recording needs 'enabled': true or false", pretty);
                    return;
                }
                bool enabled = en.GetBoolean();
                SendJson(response, EnsureStatus(RunOnMainThreadBlocking(() => Recorder.CombatRecorder.SetRecording(enabled))), pretty);
            }
            catch (MainThreadUnavailableException ex)
            {
                SendUnavailable(response, ex.Message, pretty);
            }
            catch (Exception ex)
            {
                SendError(response, 500, $"set_recording failed: {ex.Message}", pretty);
            }
            return;
        }

        // Every other POST is listed in the combat record (when one is open), and the game
        // actions its handler enqueues are tagged with the request - see docs/recording.md.
        long apiRequest = Recorder.CombatRecorder.ApiBegin(action, parsed);
        string? apiStatus = null;
        try
        {
            apiStatus = DispatchPostAction(request, response, parsed, action, apiRequest, pretty);
        }
        finally
        {
            Recorder.CombatRecorder.ApiEnd(apiRequest, apiStatus);
        }
    }

    /// <summary>Runs one singleplayer POST and answers it. Returns the result's status for the record.</summary>
    private static string? DispatchPostAction(
        HttpListenerRequest request, HttpListenerResponse response,
        Dictionary<string, JsonElement> parsed, string action, long apiRequest, bool pretty)
    {
        if (action == "dev_console")
            return HandleDevConsole(request, response, parsed, apiRequest, pretty);

        // Revealing timeline epochs is a main-menu operation, so it must not require a run.
        if (action == "timeline_reveal_epochs")
        {
            try
            {
                var result = ExecuteWithOptionalWait(request, parsed,
                    Recorder.CombatRecorder.InHandler(apiRequest, () => ExecuteTimelineRevealEpochs()));
                SendJson(response, result, pretty);
                return result.GetValueOrDefault("status") as string;
            }
            catch (MainThreadUnavailableException ex)
            {
                SendUnavailable(response, ex.Message, pretty);
                return "unavailable";
            }
            catch (Exception ex)
            {
                SendError(response, 500, $"Timeline reveal failed: {ex.Message}", pretty);
                return "exception";
            }
        }

        // Handle menu actions separately (no run required)
        if (action == "menu_select")
        {
            try
            {
                var option = parsed.TryGetValue("option", out var optElem) ? optElem.GetString() ?? "" : "";
                var seed = parsed.TryGetValue("seed", out var seedElem) ? seedElem.GetString() : null;
                int? ascension = ReadOptionalInt(parsed, "ascension");
                var result = ExecuteWithOptionalWait(request, parsed,
                    Recorder.CombatRecorder.InHandler(apiRequest, () => ExecuteMenuSelect(option, seed, ascension)));
                SendJson(response, result, pretty);
                return result.GetValueOrDefault("status") as string;
            }
            catch (MainThreadUnavailableException ex)
            {
                SendUnavailable(response, ex.Message, pretty);
                return "unavailable";
            }
            catch (Exception ex)
            {
                SendError(response, 500, $"Menu action failed: {ex.Message}", pretty);
                return "exception";
            }
        }

        try
        {
            var result = ExecuteWithOptionalWait(request, parsed,
                Recorder.CombatRecorder.InHandler(apiRequest, () => ExecuteAction(action, parsed)),
                readState: (action is "shop_purchase" or "proceed") && parsed.ContainsKey(FakeMerchantGuard)
                    ? ReadPassiveGameState : null);
            SendJson(response, result, pretty);
            return result.GetValueOrDefault("status") as string;
        }
        catch (MainThreadUnavailableException ex)
        {
            SendUnavailable(response, ex.Message, pretty);
            return "unavailable";
        }
        catch (Exception ex)
        {
            SendError(response, 500, $"Action failed: {ex.Message}", pretty);
            return "exception";
        }
    }
}

/// <summary>
/// The game's main thread did not run the requested work: the queue was already backed up, or
/// the wait timed out. Distinct from an action failure so handlers can answer 503 + retry
/// instead of 500 - nothing was executed, and the same request is safe to send again.
/// </summary>
internal sealed class MainThreadUnavailableException : Exception
{
    internal MainThreadUnavailableException(string message) : base(message) { }
}
