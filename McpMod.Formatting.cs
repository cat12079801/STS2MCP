using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace STS2_MCP;

public static partial class McpMod
{
    private static string FormatAsMarkdown(Dictionary<string, object?> state)
    {
        var sb = new StringBuilder();
        string stateType = state.TryGetValue("state_type", out var st) ? st?.ToString() ?? "unknown" : "unknown";
        bool isMultiplayer = state.TryGetValue("game_mode", out var gm) && gm?.ToString() == "multiplayer";

        if (isMultiplayer)
            sb.AppendLine($"# Multiplayer Game State: {stateType}");
        else
            sb.AppendLine($"# Game State: {stateType}");
        sb.AppendLine();
        // So a pasted markdown state says which build produced it, without a second request.
        sb.AppendLine(FormatStampLine(state));
        if (state.GetValueOrDefault("game_version") is string gameVersion)
        {
            string gameCommit = state.GetValueOrDefault("game_commit") as string ?? "";
            sb.AppendLine($"game {gameVersion}{(gameCommit.Length > 0 ? "+" + gameCommit : "")}");
        }
        sb.AppendLine();

        if (state.GetValueOrDefault(ScenarioCardIdsKey) is 1)
        {
            sb.AppendLine("scenario_card_ids: 1");
            sb.AppendLine();
        }

        // Only on GET ?passive=1&scenario_setup_guard=1 (verification runs, sts2#1037).
        if (state.GetValueOrDefault(ScenarioSetupGuardKey) is Dictionary<string, object?> setupGuard)
        {
            sb.AppendLine($"**Setup guard:** {(setupGuard.GetValueOrDefault("allowed") is true ? "allowed" : "not allowed")}"
                + $" (screen {setupGuard.GetValueOrDefault("screen") ?? "?"}, room {setupGuard.GetValueOrDefault("room") ?? "?"}"
                + $"{(setupGuard.GetValueOrDefault("reason") is string why ? ", " + why : "")})");
            sb.AppendLine();
        }

        if (state.TryGetValue("run", out var runObj) && runObj is Dictionary<string, object?> run)
        {
            sb.AppendLine($"**Act {run["act"]}** | Floor {run["floor"]} | Ascension {run["ascension"]}");
            sb.AppendLine();
        }

        // Loud on purpose: every number below is read live, so a state taken mid-animation
        // reports pre-resolution values.
        if (state.TryGetValue("is_resolving", out var resolving) && resolving is true)
        {
            string why = state.TryGetValue("resolving_reasons", out var rr) && rr is List<string> rl && rl.Count > 0
                ? $" ({string.Join(", ", rl)})" : "";
            sb.AppendLine($"> ⚠ **STILL RESOLVING{why}** — values below may be pre-resolution. Re-read until is_resolving is false.");
            sb.AppendLine();
        }

        // A pasted markdown state is often all a reader gets, so it has to say when parts
        // of it could not be built - otherwise a field that failed reads as a field that
        // is not there.
        if (state.TryGetValue("warnings", out var warningsObj) && warningsObj is List<string> warnings && warnings.Count > 0)
        {
            var head = string.Join(" | ", warnings.GetRange(0, Math.Min(3, warnings.Count)));
            sb.AppendLine($"> ⚠ **{warnings.Count} state warning(s)** — {head}");
            sb.AppendLine();
        }

        if (stateType == "menu")
        {
            FormatMenuMarkdown(sb, state);
            return sb.ToString();
        }

        if (stateType == "game_over")
        {
            FormatGameOverMarkdown(sb, state);
            return sb.ToString();
        }

        // A "message" is a note about the screen, not a replacement for it. Returning
        // here dropped every following section, which is why some screens (treasure
        // among them) rendered as a single line of prose with no contents at all.
        if (state.TryGetValue("message", out var msg) && msg != null)
        {
            sb.AppendLine(msg.ToString());
            sb.AppendLine();
        }

        if (state.GetValueOrDefault("player") is Dictionary<string, object?> poolPlayer
            && poolPlayer.GetValueOrDefault("generation_pool") is Dictionary<string, object?> pool)
        {
            string summary = pool.GetValueOrDefault("known") is true
                && pool.GetValueOrDefault("cards") is List<Dictionary<string, object?>> cards
                ? $"{cards.Count} cards (Attack/Skill/Power), {pool.GetValueOrDefault("players")} player(s)"
                : $"unknown: {pool.GetValueOrDefault("reason")}";
            sb.AppendLine($"Generation pool: {summary}");
            sb.AppendLine();
        }

        if (state.GetValueOrDefault("player") is Dictionary<string, object?> colorlessPlayer
            && colorlessPlayer.GetValueOrDefault("colorless_generation_pool") is Dictionary<string, object?> colorlessPool)
        {
            string summary = colorlessPool.GetValueOrDefault("known") is true
                && colorlessPool.GetValueOrDefault("cards") is List<Dictionary<string, object?>> cards
                ? $"{cards.Count} cards"
                : $"unknown: {colorlessPool.GetValueOrDefault("reason")}";
            sb.AppendLine($"Colorless generation pool: {summary}");
            sb.AppendLine();
        }

        if (state.GetValueOrDefault("player") is Dictionary<string, object?> splashPlayer
            && splashPlayer.GetValueOrDefault("other_character_attack_generation_pool") is Dictionary<string, object?> splashPool)
        {
            string summary = splashPool.GetValueOrDefault("known") is true
                && splashPool.GetValueOrDefault("cards") is List<Dictionary<string, object?>> cards
                ? $"{cards.Count} cards"
                : $"unknown: {splashPool.GetValueOrDefault("reason")}";
            sb.AppendLine($"Other-character attack pool: {summary}");
            sb.AppendLine();
        }

        if (state.GetValueOrDefault("player") is Dictionary<string, object?> transformPlayer
            && transformPlayer.GetValueOrDefault("transformation_options") is Dictionary<string, object?> transform)
            AppendTransformationOptionsMarkdown(sb, transform);

        if (state.GetValueOrDefault("player") is Dictionary<string, object?> unlockedPlayer
            && unlockedPlayer.GetValueOrDefault("unlocked_pools") is Dictionary<string, object?> unlocked)
        {
            string CountPool(Dictionary<string, object?>? source, string key)
                => source?.GetValueOrDefault(key) is List<string> ids ? ids.Count.ToString() : "unknown";
            var potions = unlocked.GetValueOrDefault("potions") as Dictionary<string, object?>;
            sb.AppendLine($"Unlocked pools: colorless cards {CountPool(unlocked, "colorless_cards")} | character cards {CountPool(unlocked, "character_cards")} | potions character {CountPool(potions, "character")}, shared {CountPool(potions, "shared")}");
            sb.AppendLine();
        }

        // Multiplayer players summary (top-level)
        if (isMultiplayer && state.TryGetValue("players", out var playersListObj)
            && playersListObj is List<Dictionary<string, object?>> playersList && playersList.Count > 0)
        {
            sb.AppendLine("## Party");
            foreach (var p in playersList)
            {
                string youTag = p["is_local"] is true ? " **(YOU)**" : "";
                string aliveTag = p["is_alive"] is false ? " [DEAD]" : "";
                string readyTag = p.TryGetValue("is_ready_to_end_turn", out var rdy) && rdy is true ? " [READY]" : "";
                sb.AppendLine($"- **{p["character"]}**{youTag}{aliveTag}{readyTag} - HP: {p["hp"]}/{p["max_hp"]} | Gold: {p["gold"]}");

                // Show teammate pets inline
                if (p.TryGetValue("pets", out var tPetsObj) && tPetsObj is List<Dictionary<string, object?>> tPets)
                {
                    foreach (var pet in tPets)
                    {
                        sb.AppendLine($"  - Pet: **{pet["name"] ?? "?"}** - {FormatPetHealth(pet)}");
                    }
                }
            }
            sb.AppendLine();
        }

        // Top-level player summary (non-combat singleplayer only; combat renders its own detailed view)
        bool hasBattle = state.ContainsKey("battle");
        if (!isMultiplayer && !hasBattle
            && state.TryGetValue("player", out var topPlayerObj) && topPlayerObj is Dictionary<string, object?> topPlayer)
        {
            sb.AppendLine("## Player (You)");
            string stars = topPlayer.TryGetValue("stars", out var s) && s != null ? $" | Stars: {s}" : "";
            sb.AppendLine($"**{topPlayer["character"]}** - HP: {topPlayer["hp"]}/{topPlayer["max_hp"]} | Gold: {topPlayer["gold"]}{stars}{FormatAllowlistedState(topPlayer, "player")}");
            sb.AppendLine();

            FormatListSection(sb, "Relics", topPlayer, "relics", r =>
            {
                string counter = r.TryGetValue("counter", out var c) && c != null ? $" [{c}]" : "";
                string used = r.GetValueOrDefault("used_up") is true ? " (used)" : "";
                string melted = r.GetValueOrDefault("melted") is true ? " (melted)" : "";
                return $"- **{r["name"]}**{counter}{used}{melted}{FormatRelicCombatState(r)}{FormatAllowlistedState(r, "relic")}: {r["description"]}";
            });
            FormatPotionsSection(sb, topPlayer);
            FormatMasterDeckMarkdown(sb, topPlayer);
        }

        if (state.TryGetValue("battle", out var battleObj) && battleObj is Dictionary<string, object?> battle)
        {
            var battlePlayer = state.TryGetValue("player", out var bp) && bp is Dictionary<string, object?> bpd ? bpd : null;
            FormatBattleMarkdown(sb, battle, battlePlayer);
        }

        if (state.TryGetValue("event", out var eventObj) && eventObj is Dictionary<string, object?> eventData)
        {
            FormatEventMarkdown(sb, eventData);
            if (isMultiplayer)
                FormatEventVotesMarkdown(sb, eventData);
        }

        if (state.TryGetValue("rest_site", out var restObj) && restObj is Dictionary<string, object?> restData)
        {
            FormatRestSiteMarkdown(sb, restData);
        }

        if (state.TryGetValue("shop", out var shopObj) && shopObj is Dictionary<string, object?> shopData)
        {
            FormatShopMarkdown(sb, shopData);
        }

        if (state.TryGetValue("fake_merchant", out var fmObj) && fmObj is Dictionary<string, object?> fmData)
        {
            FormatFakeMerchantMarkdown(sb, fmData);
        }

        if (state.TryGetValue("map", out var mapObj) && mapObj is Dictionary<string, object?> mapData)
        {
            FormatMapMarkdown(sb, mapData);
            if (isMultiplayer)
                FormatMapVotesMarkdown(sb, mapData);
        }

        if (state.TryGetValue("rewards", out var rewardsObj) && rewardsObj is Dictionary<string, object?> rewards)
        {
            FormatRewardsMarkdown(sb, rewards);
        }

        if (state.TryGetValue("card_reward", out var cardRewardObj) && cardRewardObj is Dictionary<string, object?> cardReward)
        {
            FormatCardRewardMarkdown(sb, cardReward);
        }

        if (state.TryGetValue("hand_select", out var handSelectObj) && handSelectObj is Dictionary<string, object?> handSelect)
        {
            FormatHandSelectMarkdown(sb, handSelect);
            AppendChoiceSourceMarkdown(sb, handSelect);
            AppendDecisionContextMarkdown(sb, handSelect);
        }

        if (state.TryGetValue("card_select", out var cardSelectObj) && cardSelectObj is Dictionary<string, object?> cardSelect)
        {
            FormatCardSelectMarkdown(sb, cardSelect);
            AppendChoiceSourceMarkdown(sb, cardSelect);
            AppendDecisionContextMarkdown(sb, cardSelect);
        }

        if (state.TryGetValue("bundle_select", out var bundleSelectObj) && bundleSelectObj is Dictionary<string, object?> bundleSelect)
        {
            FormatBundleSelectMarkdown(sb, bundleSelect);
            AppendDecisionContextMarkdown(sb, bundleSelect);
        }

        if (state.TryGetValue("relic_select", out var relicSelectObj) && relicSelectObj is Dictionary<string, object?> relicSelect)
        {
            FormatRelicSelectMarkdown(sb, relicSelect);
            AppendDecisionContextMarkdown(sb, relicSelect);
        }

        if (state.TryGetValue("crystal_sphere", out var crystalSphereObj) && crystalSphereObj is Dictionary<string, object?> crystalSphere)
        {
            FormatCrystalSphereMarkdown(sb, crystalSphere);
        }

        if (state.TryGetValue("treasure", out var treasureObj) && treasureObj is Dictionary<string, object?> treasureData)
        {
            FormatTreasureMarkdown(sb, treasureData, isMultiplayer);
            if (isMultiplayer)
                FormatTreasureBidsMarkdown(sb, treasureData);
        }

        if (state.TryGetValue("overlay", out var overlayObj) && overlayObj is Dictionary<string, object?> overlayData)
        {
            FormatOverlayMarkdown(sb, overlayData);
        }

        // Keyword glossary - collect all unique keyword definitions
        var glossary = new Dictionary<string, string>();
        CollectKeywordsFromState(state, glossary);
        if (glossary.Count > 0)
        {
            sb.AppendLine("## Keyword Glossary");
            foreach (var (name, description) in glossary.OrderBy(kv => kv.Key))
                sb.AppendLine($"- **{name}**: {description}");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void FormatMenuMarkdown(StringBuilder sb, Dictionary<string, object?> state)
    {
        var screen = state.TryGetValue("menu_screen", out var ms) ? ms?.ToString() ?? "main" : "main";
        sb.AppendLine($"## Menu: {screen}");

        if (state.TryGetValue("message", out var msg) && msg != null)
            sb.AppendLine(msg.ToString());
        sb.AppendLine();

        if (screen == "popup" && state.TryGetValue("body", out var body) && body != null)
        {
            sb.AppendLine(body.ToString());
            sb.AppendLine();
        }

        // MP lobby block — ready/ascension/roster — same shape on character_select and load_lobby
        if (state.TryGetValue("lobby", out var lobbyObj) &&
            lobbyObj is Dictionary<string, object?> lobby)
        {
            FormatLobbyMarkdown(sb, lobby);
        }

        // Multiplayer Join — friends list
        if (state.TryGetValue("friends", out var friendsObj) &&
            friendsObj is List<Dictionary<string, object?>> friends)
        {
            bool fastMp = state.TryGetValue("fast_mp", out var fastObj) && fastObj is true;
            bool loading = state.TryGetValue("loading", out var loadingObj) && loadingObj is true;
            bool noFriends = state.TryGetValue("no_friends", out var noObj) && noObj is true;

            sb.AppendLine($"### Friends ({friends.Count})"
                          + (fastMp ? "  _[FastMP — auto-joins localhost:33771]_" : "")
                          + (loading ? "  _[loading...]_" : ""));
            if (friends.Count == 0)
            {
                sb.AppendLine(noFriends
                    ? "_No friends with open lobbies. Use `refresh` to retry._"
                    : "_(empty)_");
            }
            else
            {
                foreach (var friend in friends)
                {
                    var idx = friend.GetValueOrDefault("index")?.ToString() ?? "?";
                    var name = friend.GetValueOrDefault("name")?.ToString() ?? "(unknown)";
                    var pid = friend.GetValueOrDefault("player_id")?.ToString() ?? "?";
                    var enabled = !friend.TryGetValue("enabled", out var en) || en is not false;
                    sb.AppendLine($"- `join_{idx}` **{name}** ({pid}){(enabled ? "" : " (disabled)")}");
                }
            }
            sb.AppendLine();
        }

        if (state.TryGetValue("options", out var optionsObj) && optionsObj != null)
            FormatMenuOptionsMarkdown(sb, optionsObj);

        if (state.TryGetValue("characters", out var charactersObj) &&
            charactersObj is List<Dictionary<string, object?>> characters &&
            characters.Count > 0)
        {
            sb.AppendLine("### Characters");
            foreach (var character in characters)
            {
                var id = character.GetValueOrDefault("id")?.ToString() ?? "?";
                var name = character.GetValueOrDefault("name")?.ToString() ?? id;
                var locked = character.TryGetValue("locked", out var lockedObj) && lockedObj is true ? " (LOCKED)" : "";
                var hp = character.GetValueOrDefault("hp")?.ToString() ?? "?";
                var gold = character.GetValueOrDefault("gold")?.ToString() ?? "?";
                var energy = character.GetValueOrDefault("energy")?.ToString() ?? "?";
                sb.AppendLine($"- `{id}` **{name}**{locked} - HP: {hp} | Gold: {gold} | Energy: {energy}");
            }
            sb.AppendLine();
            sb.AppendLine("Use `menu_select` with an unlocked character ID or name, then `confirm`/`embark`.");
            sb.AppendLine();
        }
    }

    private static void FormatLobbyMarkdown(StringBuilder sb, Dictionary<string, object?> lobby)
    {
        var type = lobby.GetValueOrDefault("type")?.ToString() ?? "?";
        var mode = lobby.GetValueOrDefault("game_mode")?.ToString() ?? "standard";
        var asc = lobby.GetValueOrDefault("ascension")?.ToString() ?? "0";
        var maxAsc = lobby.GetValueOrDefault("max_ascension")?.ToString();
        var allReady = lobby.TryGetValue("all_ready", out var ar) && ar is true;
        var aboutToBegin = lobby.TryGetValue("is_about_to_begin", out var ab) && ab is true;

        sb.Append($"### Lobby ({type}, {mode}) — Ascension: {asc}");
        if (!string.IsNullOrEmpty(maxAsc) && maxAsc != "0")
            sb.Append($" / max {maxAsc}");
        sb.AppendLine();
        sb.AppendLine($"- All ready: **{allReady}**" + (aboutToBegin ? "  — about to begin" : ""));

        // MP load lobby uses act/floor/connected_player_count/expected_player_count
        if (lobby.TryGetValue("act", out var actObj))
        {
            var act = actObj?.ToString();
            var floor = lobby.GetValueOrDefault("floor")?.ToString();
            sb.AppendLine($"- Saved progress: act {act}, floor {floor}");
        }
        if (lobby.TryGetValue("connected_player_count", out var connObj))
        {
            var conn = connObj?.ToString();
            var expected = lobby.GetValueOrDefault("expected_player_count")?.ToString();
            sb.AppendLine($"- Connected: {conn}/{expected}");
        }

        if (lobby.TryGetValue("players", out var pObj) &&
            pObj is List<Dictionary<string, object?>> pl &&
            pl.Count > 0)
        {
            sb.AppendLine("- Players:");
            foreach (var p in pl)
            {
                var local = p.TryGetValue("is_local", out var l) && l is true ? " (you)" : "";
                var host = p.TryGetValue("is_host", out var h) && h is true ? " [host]" : "";
                var ready = p.TryGetValue("is_ready", out var r) && r is true ? " ✓" : "";
                var connected = p.TryGetValue("is_connected", out var c) ? (c is true ? "" : " (disconnected)") : "";
                var name = p.GetValueOrDefault("platform_name")?.ToString();
                var charName = p.GetValueOrDefault("character")?.ToString()
                               ?? p.GetValueOrDefault("character_id")?.ToString() ?? "?";
                var label = string.IsNullOrEmpty(name) ? p.GetValueOrDefault("id")?.ToString() ?? "?" : name;
                sb.AppendLine($"  - {label}{local}{host}: {charName}{ready}{connected}");
            }
        }
        sb.AppendLine();
    }

    private static void FormatGameOverMarkdown(StringBuilder sb, Dictionary<string, object?> state)
    {
        if (state.TryGetValue("game_over", out var gameOverObj) &&
            gameOverObj is Dictionary<string, object?> gameOver)
        {
            if (gameOver.TryGetValue("message", out var msg) && msg != null)
                sb.AppendLine(msg.ToString());
            if (gameOver.TryGetValue("options", out var optionsObj) && optionsObj != null)
                FormatMenuOptionsMarkdown(sb, optionsObj);
        }
    }

    private static void FormatMenuOptionsMarkdown(StringBuilder sb, object optionsObj)
    {
        if (optionsObj is List<string> names && names.Count > 0)
        {
            sb.AppendLine("### Options");
            foreach (var name in names)
                sb.AppendLine($"- `{name}`");
            sb.AppendLine();
            return;
        }

        if (optionsObj is List<Dictionary<string, object?>> options && options.Count > 0)
        {
            sb.AppendLine("### Options");
            foreach (var opt in options)
            {
                var name = opt.GetValueOrDefault("name")?.ToString() ?? "?";
                var enabled = !opt.TryGetValue("enabled", out var enabledObj) || enabledObj is not false;
                sb.AppendLine($"- `{name}`{(enabled ? "" : " (disabled)")}");
            }
            sb.AppendLine();
        }
    }

    private static void FormatBattleMarkdown(StringBuilder sb, Dictionary<string, object?> battle, Dictionary<string, object?>? player)
    {
        string allReady = battle.TryGetValue("all_players_ready", out var ar) ? $" | All Ready: {ar}" : "";
        sb.AppendLine($"**Round {battle["round"]}** | Turn: {battle["turn"]} | Play Phase: {battle["is_play_phase"]}{allReady}{FormatAllowlistedState(battle, "battle")}");
        sb.AppendLine();

        if (player != null)
        {
            sb.AppendLine("## Player (You)");
            string stars = player.TryGetValue("stars", out var s) && s != null ? $" | Stars: {s}" : "";
            sb.AppendLine($"**{player["character"]}** - HP: {player["hp"]}/{player["max_hp"]} | Block: {player["block"]} | Energy: {player["energy"]}/{player["max_energy"]}{stars} | Gold: {player["gold"]}{FormatCanReceivePowers(player)}{FormatAllowlistedState(player, "player")}");
            sb.AppendLine();

            FormatListSection(sb, "Status", player, "status", p => $"- **{p["name"]}** ({FormatStatusAmountWithDisplay(p)}){FormatPowerInternalState(p)}{FormatAllowlistedState(p, "power")}: {p["description"]}");
            FormatListSection(sb, "Relics", player, "relics", r =>
            {
                string counter = r.TryGetValue("counter", out var c) && c != null ? $" [{c}]" : "";
                string used = r.GetValueOrDefault("used_up") is true ? " (used)" : "";
                string melted = r.GetValueOrDefault("melted") is true ? " (melted)" : "";
                return $"- **{r["name"]}**{counter}{used}{melted}{FormatRelicCombatState(r)}{FormatAllowlistedState(r, "relic")}: {r["description"]}";
            });
            FormatPotionsSection(sb, player);
            AppendCombatHistoryMarkdown(sb, player);

            if (player.TryGetValue("hand", out var handObj) && handObj is List<Dictionary<string, object?>> hand && hand.Count > 0)
            {
                sb.AppendLine("### Hand");
                foreach (var card in hand)
                {
                    string playable = card["can_play"] is bool canPlay ? (canPlay ? "✓" : "✗") : "?";
                    string keywords = card.TryGetValue("keywords", out var kw) && kw is List<string> kwList && kwList.Count > 0
                        ? $" [{string.Join(", ", kwList)}]" : "";
                    string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                    string uid = card.TryGetValue("uid", out var u) && u != null ? $" `{u}`" : "";
                    string exhaustNext = card.GetValueOrDefault("exhaust_on_next_play") is true ? " [exhaust-next]" : "";
                    sb.AppendLine($"- [{card["index"]}]{uid} **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}] {playable}{keywords}{exhaustNext} - {card["description"]} (target: {card["target_type"]})");
                    FormatCardTargetPreviews(sb, card);
                    AppendUpgradePreviewLine(sb, card, showReady: false);   // failures only; ready values are in the JSON
                    AppendCardEnergyCostMarkdown(sb, card);
                    AppendCardDetailsMarkdown(sb, card);
                }
                sb.AppendLine();
            }

            FormatDeckPilesMarkdown(sb, player);

            if (player.TryGetValue("orbs", out var orbsObj) && orbsObj is List<Dictionary<string, object?>> orbs && orbs.Count > 0)
            {
                int slots = player.TryGetValue("orb_slots", out var osVal) && osVal is int sv ? sv : orbs.Count;
                int empty = player.TryGetValue("orb_empty_slots", out var esVal) && esVal is int ev ? ev : 0;
                sb.AppendLine($"### Orbs ({orbs.Count}/{slots} slots)");
                foreach (var orb in orbs)
                {
                    string desc = orb.TryGetValue("description", out var d) && d != null ? $" - {d}" : "";
                    sb.AppendLine($"- **{orb["name"]}** (passive: {orb["passive_val"]}, evoke: {orb["evoke_val"]}){desc}");
                }
                if (empty > 0)
                    sb.AppendLine($"- *{empty} empty slot(s)*");
                sb.AppendLine();
            }

            FormatPetsMarkdown(sb, player);
        }

        if (battle.TryGetValue("enemies", out var enemiesObj) && enemiesObj is List<Dictionary<string, object?>> enemies && enemies.Count > 0)
        {
            sb.AppendLine("## Enemies");
            string contextLine = FormatEnemyMoveContext(battle);
            if (contextLine.Length > 0)
                sb.AppendLine(contextLine);
            foreach (var enemy in enemies)
            {
                string combatIdTag = enemy.TryGetValue("combat_id", out var cid) && cid != null
                    ? $" / combat_id `{cid}`" : "";
                // A dead enemy is only listed at all when the game is keeping it in the
                // fight, so it has to be unmistakable in the heading: it cannot be
                // targeted, and it may be about to stand back up.
                bool alive = enemy.GetValueOrDefault("alive") is not bool a || a;
                string deadTag = alive ? "" : " — DEAD";
                sb.AppendLine($"### {enemy["name"]} (`{enemy["entity_id"]}`{combatIdTag}){deadTag}");
                sb.AppendLine($"HP: {enemy["hp"]}/{enemy["max_hp"]}{FormatEnemyHpDisplay(enemy)} | Block: {enemy["block"]}{FormatEnemyHittable(enemy)}{FormatCanReceivePowers(enemy)}{FormatEnemySlotName(enemy)}");
                string moveLine = FormatEnemyMoveState(enemy);
                if (moveLine.Length > 0)
                    sb.AppendLine(moveLine);
                string combatStateLine = FormatEnemyCombatState(enemy);
                if (combatStateLine.Length > 0)
                    sb.AppendLine(combatStateLine);
                if (!alive)
                    sb.AppendLine(FormatReviveLine(enemy));

                if (enemy.TryGetValue("intents", out var intentsObj) && intentsObj is List<Dictionary<string, object?>> intents && intents.Count > 0)
                {
                    sb.Append("**Intent:** ");
                    sb.AppendLine(string.Join(", ", intents.Select(i =>
                    {
                        string title = i.TryGetValue("title", out var t) && t != null ? t.ToString()! : i["type"]!.ToString()!;
                        string typeTag = $" ({i["type"]})";
                        string label = i.TryGetValue("label", out var l) && l is string ls && ls.Length > 0 ? $" {ls}" : "";
                        string desc = i.TryGetValue("description", out var d) && d is string ds && ds.Length > 0 ? $" - {ds}" : "";
                        return $"{title}{typeTag}{label}{FormatEnemyAttackIntent(i)}{desc}";
                    })));
                }

                FormatListSection(sb, "Status", enemy, "status", p => $"  - **{p["name"]}** ({FormatStatusAmountWithDisplay(p)}){FormatPowerInternalState(p)}{FormatAllowlistedState(p, "power")}: {p["description"]}");
                sb.AppendLine();
            }
        }

        AppendCombatLogMarkdown(sb, battle);
    }

    /// <summary>
    /// The one line that says whether a corpse is staying down. "Waiting to revive" is
    /// the whole point of listing it: a Decimillipede segment is back two enemy turns
    /// after it falls, and a plan made without that spends those turns on the wrong
    /// segment.
    /// </summary>
    private static string FormatReviveLine(Dictionary<string, object?> enemy)
    {
        if (enemy.GetValueOrDefault("revive") is not Dictionary<string, object?> revive)
            return "**Down, and staying down** (no revive scheduled) - cannot be targeted.";

        object? turns = revive.GetValueOrDefault("in_turns");
        object? hp = revive.GetValueOrDefault("hp");
        string at = hp != null ? $" at {hp} HP" : "";
        string by = revive.GetValueOrDefault("power_name") is object p ? $" ({p})" : "";
        string when = turns != null ? $"in {turns} enemy turn(s)" : "on an unknown turn";
        return $"**⚠ WAITING TO REVIVE** {when}{at}{by} - cannot be targeted until it is back.";
    }

    /// <summary>
    /// The game's targeted per-hit damage previews at the current state.
    /// </summary>
    private static void FormatCardTargetPreviews(StringBuilder sb, Dictionary<string, object?> card)
    {
        if (!card.TryGetValue("vs_targets", out var vtObj)
            || vtObj is not List<Dictionary<string, object?>> targets
            || targets.Count == 0)
            return;

        var parts = targets.Select(t =>
        {
            string label = t.GetValueOrDefault("target")?.ToString() ?? "?";
            if (!t.TryGetValue("damage", out var dmg) || dmg == null)
                return $"{label}: -";
            string hits = t.TryGetValue("hits", out var h) && h != null
                ? $" x{h} = {t.GetValueOrDefault("total_damage")}" : "";
            string cap = "";
            if (t.TryGetValue("damage_cap", out var capObj) && capObj is Dictionary<string, object?> c)
                cap = $" ({c.GetValueOrDefault("capped_by")}: {c.GetValueOrDefault("note")})";
            return $"{label}: {dmg}{hits}{cap}";
        });
        sb.AppendLine($"  - damage preview: {string.Join(", ", parts)}");
    }

    /// <summary>
    /// The master deck, out of combat only (in a fight the piles already list every card).
    /// Deck effects refer to individual positions. Other screens group identical
    /// copies to keep the deck summary compact.
    /// Keywords are left off here on purpose: the glossary section already explains every
    /// keyword that appears anywhere in the state, including these cards.
    /// </summary>
    private static void FormatMasterDeckMarkdown(StringBuilder sb, Dictionary<string, object?> player)
    {
        if (!player.TryGetValue("deck", out var deckObj)
            || deckObj is not List<Dictionary<string, object?>> deck)
            return;

        object? countObj = player.GetValueOrDefault("deck_count") ?? deck.Count;
        sb.AppendLine($"### Deck ({countObj} cards)");

        if (deck.Any(card => card.ContainsKey("tags") || card.ContainsKey("upgrade_preview") ||
            card.ContainsKey("upgrade_after") || card.ContainsKey("downgrade_preview")))
        {
            foreach (var card in deck)
            {
                string tags = card.GetValueOrDefault("tags") is string[] names ? string.Join(", ", names) : "unknown";
                string eligibility = string.Join(", ", new[] { "is_removable", "is_transformable" }
                    .Where(card.ContainsKey).Select(key => $"{key}: {card[key] ?? "unknown"}"));
                string starCost = card.GetValueOrDefault("star_cost") is string sc ? $" + {sc} star" : "";
                sb.AppendLine($"- [{card["index"]}] **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}] - {card["description"]}");
                if (card.ContainsKey("tags"))
                    sb.AppendLine($"  - Tags: {(tags.Length == 0 ? "none" : tags)} | {eligibility}");
                AppendUpgradePreviewLine(sb, card);
                FormatRandomDeckStagesMarkdown(sb, card);
                if (card.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> reasons)
                    sb.AppendLine($"  - Unavailable: {string.Join(", ", reasons.Select(reason => $"{reason.Key}: {reason.Value}"))}");
            }
            sb.AppendLine();
            return;
        }

        // Group key has to include the upgrade state: an upgraded Strike is a different card
        // to reason about, and merging it with its base version would misreport the deck.
        var seen = new Dictionary<string, int>();
        var order = new List<(Dictionary<string, object?> Card, string Key)>();
        foreach (var card in deck)
        {
            string key = $"{card.GetValueOrDefault("id")}|{card.GetValueOrDefault("is_upgraded")}";
            if (seen.TryGetValue(key, out int count))
            {
                seen[key] = count + 1;
                continue;
            }
            seen[key] = 1;
            order.Add((card, key));
        }

        foreach (var (card, key) in order)
        {
            string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
            string copies = seen[key] > 1 ? $" ×{seen[key]}" : "";
            sb.AppendLine($"- [{card["index"]}] **{card["name"]}**{copies} ({card["cost"]} energy{starCost}) [{card["type"]}] - {card["description"]}");
        }
        sb.AppendLine();
    }

    private static string FormatPetHealth(Dictionary<string, object?> pet) => pet.GetValueOrDefault("alive") switch
    {
        true => $"HP: {pet["hp"] ?? "?"}/{pet["max_hp"] ?? "?"} | Block: {pet["block"] ?? "?"}",
        false => "DEAD",
        _ => "UNKNOWN"
    };

    private static void FormatPetsMarkdown(StringBuilder sb, Dictionary<string, object?> player)
    {
        if (!player.TryGetValue("pets", out var petsObj)
            || petsObj is not List<Dictionary<string, object?>> pets
            || pets.Count == 0)
            return;

        sb.AppendLine("### Pets");
        foreach (var pet in pets)
        {
            bool alive = pet.TryGetValue("alive", out var a) && a is true;
            sb.AppendLine($"- **{pet["name"] ?? "?"}** (`{pet["id"] ?? "?"}`) - {FormatPetHealth(pet)}");
            if (alive && pet.TryGetValue("status", out var statusObj)
                && statusObj is List<Dictionary<string, object?>> statusList && statusList.Count > 0)
            {
                sb.AppendLine("  **Status**");
                foreach (var p in statusList)
                    sb.AppendLine($"  - **{p["name"]}** ({FormatStatusAmountWithDisplay(p)}){FormatPowerInternalState(p)}{FormatAllowlistedState(p, "power")}: {p["description"]}");
            }
        }
        sb.AppendLine();
    }

    private static Dictionary<string, object?>? FormatRoomInputMarkdown(StringBuilder sb, Dictionary<string, object?> room)
    {
        if (room.GetValueOrDefault("room_input") is not Dictionary<string, object?> input)
            return null;

        string foreground = input.GetValueOrDefault("foreground") switch
        {
            true => "foreground",
            false => "covered",
            _ => "foreground unknown"
        };
        sb.AppendLine($"**Room input** · `{input["room_id"] ?? "unavailable"}` · {foreground}");
        if (input.GetValueOrDefault("reason") is string reason)
            sb.AppendLine($"Input unavailable (`{reason}`).");
        if (input.GetValueOrDefault("option_indices") is int[] { Length: > 0 } indices)
            sb.AppendLine($"Available option indices — {string.Join(", ", indices)}");
        sb.AppendLine();
        return input;
    }

    private static void FormatEventMarkdown(StringBuilder sb, Dictionary<string, object?> evt)
    {
        string name = evt.TryGetValue("event_name", out var n) && n != null ? n.ToString()! : "Unknown Event";
        bool isAncient = evt.TryGetValue("is_ancient", out var a) && a is true;
        sb.AppendLine($"## {(isAncient ? "Ancient" : "Event")}: {name}");
        sb.AppendLine();
        var input = FormatRoomInputMarkdown(sb, evt);
        if (evt.GetValueOrDefault("standard_solo") is bool standardSolo)
            sb.AppendLine($"Standard solo: {(standardSolo ? "true" : "false")}");

        bool inDialogue = evt.TryGetValue("in_dialogue", out var d) && d is true;
        bool hasDialogueLine = evt.GetValueOrDefault("dialogue_line_index") is int;
        if (hasDialogueLine)
            sb.AppendLine($"Dialogue line index: {evt["dialogue_line_index"]}");
        if (inDialogue)
        {
            sb.AppendLine(input == null || input.GetValueOrDefault("can_advance_dialogue") is true
                ? "*Ancient dialogue in progress - use `advance_dialogue` to continue.*"
                : "*Ancient dialogue in progress.*");
            sb.AppendLine();
            return;
        }

        if (evt.TryGetValue("options", out var optObj) && optObj is List<Dictionary<string, object?>> options && options.Count > 0)
        {
            sb.AppendLine("### Options");
            foreach (var opt in options)
            {
                bool locked = opt["is_locked"] is true;
                bool proceed = opt["is_proceed"] is true;
                bool chosen = opt["was_chosen"] is true;

                string tag = locked ? " (LOCKED)" : chosen ? " (CHOSEN)" : proceed ? " (PROCEED)" : "";
                if (hasDialogueLine && opt.GetValueOrDefault("input_ready") is false) tag += " (INPUT UNAVAILABLE)";
                if (opt.GetValueOrDefault("will_kill_player") is true) tag += " (LETHAL)";
                string relic = opt.TryGetValue("relic_name", out var rn) && rn != null ? $" [Relic: {rn}]" : "";
                sb.AppendLine($"- [{opt["index"]}] **{opt["title"]}**{tag}{relic} - {opt["description"]}");
                FormatAncientDeckTargetsMarkdown(sb, opt);
                FormatEventEnchantmentOptionMarkdown(sb, opt);
                FormatEventDeckOptionMarkdown(sb, opt);
                FormatEventRandomOptionMarkdown(sb, opt);
                FormatEventRelicOfferMarkdown(sb, opt);
            }
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("No options available.");
            sb.AppendLine();
        }
    }

    private static void FormatRestSiteMarkdown(StringBuilder sb, Dictionary<string, object?> restSite)
    {
        var input = FormatRoomInputMarkdown(sb, restSite);
        if (restSite.TryGetValue("options", out var optObj) && optObj is List<Dictionary<string, object?>> options && options.Count > 0)
        {
            sb.AppendLine("## Rest Site Options");
            foreach (var opt in options)
            {
                string enabled = opt["is_enabled"] is true ? "" : " (DISABLED)";
                // Only worth printing when it is false - a model option with no button is
                // the mismatch that used to make choose_rest_option press the wrong thing.
                string noButton = opt.TryGetValue("has_button", out var hb) && hb is false
                    ? " (no button on screen)"
                    : "";
                sb.AppendLine($"- [{opt["index"]}] `{opt["id"]}` **{opt["name"]}**{enabled}{noButton} - {opt["description"]}");
            }
            sb.AppendLine();
        }

        bool canProceed = (input ?? restSite).GetValueOrDefault("can_proceed") is true;
        sb.AppendLine($"**Can proceed:** {(canProceed ? "Yes" : "No")}");
        sb.AppendLine();
    }

    private static void FormatShopMarkdown(StringBuilder sb, Dictionary<string, object?> shop)
    {
        if (shop.TryGetValue("error", out var err) && err != null)
        {
            sb.AppendLine("## Shop");
            sb.AppendLine($"**Note:** {err}");
            sb.AppendLine();
        }

        if (shop.TryGetValue("sellable_potions", out var spObj)
            && spObj is List<Dictionary<string, object?>> sellable && sellable.Count > 0)
        {
            sb.AppendLine("### Potions this merchant will buy");
            foreach (var p in sellable)
            {
                sb.Append($"- [slot {p["slot"]}] **{p["potion_name"]}** — `sell_potion slot {p["slot"]}`");
                if (p.TryGetValue("gold_gain", out var gain))
                    sb.Append($" | Gold gain: {(gain is int gold ? $"{gold}g" : "Unknown")}");
                sb.AppendLine();
            }
            sb.AppendLine();
        }

        if (shop.TryGetValue("items", out var itemsObj) && itemsObj is List<Dictionary<string, object?>> items)
        {
            sb.AppendLine("## Shop Inventory");
            string? lastCategory = null;
            foreach (var item in items)
            {
                string category = item["category"]?.ToString() ?? "";
                if (category != lastCategory)
                {
                    string header = category switch { "card" => "Cards", "relic" => "Relics", "potion" => "Potions", "card_removal" => "Services", _ => category };
                    sb.AppendLine($"### {header}");
                    lastCategory = category;
                }

                bool stocked = item["is_stocked"] is true;
                bool afford = item["can_afford"] is true;
                string priceTag = stocked ? $"{item["price"]}g" : "SOLD";
                string affordTag = stocked && !afford ? " (can't afford)" : "";
                string saleTag = item.TryGetValue("on_sale", out var os) && os is true ? " **SALE**" : "";

                string cardCost = item.TryGetValue("card_cost", out var cc) && cc != null ? cc.ToString()! : "";
                string cardStarCost = item.TryGetValue("card_star_cost", out var csc) && csc != null ? $" + {csc} star" : "";
                string cardEnergy = cardCost != "" ? $" ({cardCost} energy{cardStarCost})" : "";
                string desc = category switch
                {
                    "card" => $"**{item.GetValueOrDefault("card_name")}**{cardEnergy} [{item.GetValueOrDefault("card_type")}] {item.GetValueOrDefault("card_rarity")} - {item.GetValueOrDefault("card_description")}",
                    "relic" => $"**{item.GetValueOrDefault("relic_name")}** - {item.GetValueOrDefault("relic_description")}",
                    "potion" => $"**{item.GetValueOrDefault("potion_name")}** - {item.GetValueOrDefault("potion_description")}",
                    "card_removal" => "**Remove a card** from your deck",
                    _ => "Unknown item"
                };
                sb.AppendLine($"- [{item["index"]}] {desc} - {priceTag}{saleTag}{affordTag}");
                FormatShopPickupDeckMarkdown(sb, item, "deck_targets", "  - Deck targets");
            }
            sb.AppendLine();
        }

        FormatShopPickupDeckMarkdown(sb, shop, "pickup_deck", "**Pickup deck**");
        bool canProceed = shop.TryGetValue("can_proceed", out var cp) && cp is true;
        sb.AppendLine($"**Can proceed:** {(canProceed ? "Yes" : "No")}");
        if (shop.TryGetValue("proceed_route", out var route))
            sb.AppendLine($"**Proceed route:** {route as string ?? "Unknown"}");
        if (shop.TryGetValue("purchase_in_flight", out var purchase))
            sb.AppendLine($"**Purchase in flight:** {(purchase is bool inFlight ? (inFlight ? "Yes" : "No") : "Unknown")}");
        sb.AppendLine();
    }

    private static void FormatFakeMerchantMarkdown(StringBuilder sb, Dictionary<string, object?> fm)
    {
        string name = fm.TryGetValue("event_name", out var n) && n != null ? n.ToString()! : "Fake Merchant";
        bool startedFight = fm.TryGetValue("started_fight", out var sf) && sf is true;

        sb.AppendLine($"## Event: {name}");
        sb.AppendLine();

        if (startedFight)
        {
            sb.AppendLine("*The fake merchant has been defeated. Use `proceed` to open the map.*");
            sb.AppendLine();
            return;
        }

        sb.AppendLine("*This is a fake merchant selling dubious relics. You can browse and buy, or throw a Foul Potion (use_potion) to start a fight.*");
        sb.AppendLine();

        // Reuse shop formatting for the nested shop object
        if (fm.TryGetValue("shop", out var shopObj) && shopObj is Dictionary<string, object?> shopData)
            FormatShopMarkdown(sb, shopData);
    }

    private static void FormatMapMarkdown(StringBuilder sb, Dictionary<string, object?> map)
    {
        // Act boss. Bosses are rolled per act and are known as soon as the map exists,
        // so this is the single most load-bearing line for planning card picks - it used
        // to be JSON-only, which made it invisible to the markdown workflow.
        FormatMapBossMarkdown(sb, map);
        FormatMapEventContextMarkdown(sb, map);

        // Only said when false: the usual map takes a choice; the field is absent when NMapScreen.Instance is missing.
        if (map.GetValueOrDefault("travel_enabled") is false)
        {
            sb.AppendLine("**Travel:** not enabled - the current room is not finished (or the map is traveling); choose_map_node is refused.");
            sb.AppendLine();
        }

        // What this act has already served. NOT what comes next - the game does not show that
        // before the room is entered, and neither do we (see BuildEncountersSeen).
        if (map.TryGetValue("encounters_seen", out var esObj) && esObj is Dictionary<string, object?> seen && seen.Count > 0)
        {
            var parts = new List<string>();
            foreach (var key in new[] { "monster", "elite", "event" })
            {
                if (seen.GetValueOrDefault(key) is not List<Dictionary<string, object?>> rooms || rooms.Count == 0)
                    continue;
                parts.Add($"{key}: " + string.Join(", ", rooms.Select(r =>
                {
                    string name = r.TryGetValue("name", out var n) && n != null ? n.ToString()! : r.GetValueOrDefault("id")?.ToString() ?? "?";
                    string floor = r.TryGetValue("floor", out var f) && f != null ? $" (f{f})" : "";
                    return $"{name}{floor}";
                })));
            }
            if (parts.Count > 0)
            {
                string cycle = seen.GetValueOrDefault("elite_cycle") is int c && c > 0
                    ? $" - elite pool cycled x{c} (a fought elite can return)" : "";
                sb.AppendLine("**Fought this act:** " + string.Join(" | ", parts) + cycle);
                sb.AppendLine();
            }
        }

        // Path taken
        if (map.TryGetValue("visited", out var visitedObj) && visitedObj is List<Dictionary<string, object?>> visited && visited.Count > 0)
        {
            sb.AppendLine("## Path Taken");
            var parts = visited.Select((v, i) => $"{i + 1}. {v["type"]} ({v["col"]},{v["row"]})");
            sb.AppendLine(string.Join(" → ", parts) + " ← current");
            sb.AppendLine();
        }

        if (map.TryGetValue("marked_nodes", out var markedObj)
            && markedObj is List<Dictionary<string, object?>> markedNodes && markedNodes.Count > 0)
        {
            var labels = markedNodes.Select(n =>
            {
                var by = n.TryGetValue("marked_by", out var b) && b is List<string> bl ? string.Join("/", bl) : "?";
                return $"({n["col"]},{n["row"]}) by {by}";
            });
            sb.AppendLine($"**Marked rooms:** {string.Join(", ", labels)}");
            sb.AppendLine();
        }

        // Build node lookup for path traversal
        var nodeLookup = new Dictionary<string, Dictionary<string, object?>>();
        if (map.TryGetValue("nodes", out var nodesObj) && nodesObj is List<Dictionary<string, object?>> nodes)
        {
            foreach (var node in nodes)
                nodeLookup[$"{node["col"]},{node["row"]}"] = node;
        }

        // Next options with future path trees
        if (map.TryGetValue("next_options", out var optObj) && optObj is List<Dictionary<string, object?>> options && options.Count > 0)
        {
            sb.AppendLine("## Choose Next Node");
            foreach (var opt in options)
            {
                string marked = opt.TryGetValue("marked_by", out var mb) && mb is List<string> mbl && mbl.Count > 0
                    ? $" [marked by {string.Join(", ", mbl)}]" : "";
                sb.AppendLine($"- [{opt["index"]}] **{opt["type"]}** ({opt["col"]},{opt["row"]}){marked}");
                string tree = BuildFuturePathTree(opt, nodeLookup);
                if (tree.Length > 0)
                    sb.AppendLine($"  Future paths: {tree}");
            }
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("## Map");
            sb.AppendLine("No travelable nodes available.");
            sb.AppendLine();
        }

        FormatMapGraphMarkdown(sb, map);
    }

    /// <summary>
    /// The act's map as an adjacency list, row by row.
    /// "Future paths" above flattens each level and loses which node leads where, so
    /// planning a route meant reading the save file's saved_map by hand. The same
    /// coordinates that choose_map_node accepts are printed here.
    /// </summary>
    private static void FormatMapGraphMarkdown(StringBuilder sb, Dictionary<string, object?> map)
    {
        if (!map.TryGetValue("nodes", out var nodesObj)
            || nodesObj is not List<Dictionary<string, object?>> nodes
            || nodes.Count == 0)
            return;

        sb.AppendLine("## Map Graph");
        sb.AppendLine("`(col,row) Type -> children`, one line per row of the act.");

        var byRow = new SortedDictionary<int, List<Dictionary<string, object?>>>();
        foreach (var node in nodes)
        {
            int row = ToInt(node.GetValueOrDefault("row"));
            if (!byRow.TryGetValue(row, out var list))
                byRow[row] = list = new List<Dictionary<string, object?>>();
            list.Add(node);
        }

        foreach (var (row, rowNodes) in byRow)
        {
            var parts = rowNodes
                .OrderBy(n => ToInt(n.GetValueOrDefault("col")))
                .Select(n =>
                {
                    var childKeys = GetChildKeys(n).OrderBy(k => k).ToList();
                    string children = childKeys.Count > 0 ? string.Join("/", childKeys) : "-";
                    string marked = n.TryGetValue("marked_by", out var mb) && mb is List<string> mbl && mbl.Count > 0
                        ? "*" : "";
                    return $"({n["col"]},{row}) {n["type"]}{marked} -> {children}";
                });
            sb.AppendLine($"- row {row}: {string.Join(" | ", parts)}");
        }
        sb.AppendLine();
    }

    private static int ToInt(object? value)
        => value is int i ? i : (value == null ? 0 : Convert.ToInt32(value));

    private static void FormatMapBossMarkdown(StringBuilder sb, Dictionary<string, object?> map)
    {
        var bosses = map.TryGetValue("bosses", out var bs) && bs is List<Dictionary<string, object?>> bl && bl.Count > 0
            ? bl
            : (map.TryGetValue("boss", out var b) && b is Dictionary<string, object?> bd
                ? new List<Dictionary<string, object?>> { bd }
                : null);
        if (bosses == null)
            return;

        var labels = new List<string>();
        foreach (var boss in bosses)
        {
            string name = boss.TryGetValue("name", out var n) && n != null
                ? n.ToString()!
                : (boss.TryGetValue("id", out var i) && i != null ? i.ToString()! : "Unknown");
            labels.Add($"{name} ({boss["col"]},{boss["row"]})");
        }
        if (labels.Count == 0)
            return;

        sb.AppendLine(labels.Count > 1
            ? $"**Boss candidates:** {string.Join(" / ", labels)}"
            : $"**Boss:** {labels[0]}");
        sb.AppendLine();
    }

    /// <summary>
    /// BFS from a node through its children to build a future path tree string.
    /// Format: -> Type (col,row) or Type (col,row) -> Type (col,row) or ...
    /// </summary>
    private static string BuildFuturePathTree(Dictionary<string, object?> startNode, Dictionary<string, Dictionary<string, object?>> nodeLookup)
    {
        // Look up the canonical node (with children) from the full node list
        string startKey = $"{startNode["col"]},{startNode["row"]}";
        var canonicalStart = nodeLookup.TryGetValue(startKey, out var cs) ? cs : startNode;
        var currentKeys = GetChildKeys(canonicalStart);
        var sb = new StringBuilder();

        while (currentKeys.Count > 0)
        {
            // Collect node info for this level
            var levelNodes = new List<(string type, int col, int row)>();
            var nextKeys = new HashSet<string>();

            foreach (var key in currentKeys.OrderBy(k => k))
            {
                if (nodeLookup.TryGetValue(key, out var node))
                {
                    string type = node["type"]?.ToString() ?? "Unknown";
                    int col = node["col"] is int c ? c : Convert.ToInt32(node["col"]);
                    int row = node["row"] is int r ? r : Convert.ToInt32(node["row"]);
                    levelNodes.Add((type, col, row));

                    foreach (var childKey in GetChildKeys(node))
                        nextKeys.Add(childKey);
                }
            }

            if (levelNodes.Count == 0) break;

            sb.Append("-> ");
            sb.Append(string.Join(" or ", levelNodes.Select(n => $"{n.type} ({n.col},{n.row})")));
            sb.Append(' ');

            currentKeys = nextKeys;
        }

        return sb.ToString().TrimEnd();
    }

    private static HashSet<string> GetChildKeys(Dictionary<string, object?> node)
    {
        var keys = new HashSet<string>();
        if (node.TryGetValue("children", out var childrenObj) && childrenObj is System.Collections.IList childList)
        {
            foreach (var child in childList)
            {
                if (child is System.Collections.IList coords && coords.Count >= 2)
                    keys.Add($"{coords[0]},{coords[1]}");
            }
        }
        return keys;
    }

    private static void FormatRelicSelectMarkdown(StringBuilder sb, Dictionary<string, object?> relicSelect)
    {
        sb.AppendLine("## Relic Selection");
        if (relicSelect.TryGetValue("prompt", out var p) && p != null)
            sb.AppendLine($"*{p}*");
        sb.AppendLine();

        if (relicSelect.TryGetValue("relics", out var relicsObj) && relicsObj is List<Dictionary<string, object?>> relics)
        {
            foreach (var relic in relics)
                sb.AppendLine($"- [{relic["index"]}] **{relic["name"]}** - {relic["description"]}");
            sb.AppendLine();
        }

        if (relicSelect.GetValueOrDefault("candidates_complete") is false)
            sb.AppendLine($"Relic input unavailable: {relicSelect.GetValueOrDefault("candidates_unavailable_reason")}");
        else
            sb.AppendLine("Use `select_relic(index)` to choose.");
        string canSkip = relicSelect.GetValueOrDefault("can_skip") switch { true => "Yes", false => "No", _ => "Unknown" };
        sb.AppendLine($"Can skip: {canSkip}");
        sb.AppendLine();
    }

    private static void FormatHandSelectMarkdown(StringBuilder sb, Dictionary<string, object?> handSelect)
    {
        sb.AppendLine("## In-Combat Card Selection");

        if (handSelect.TryGetValue("prompt", out var promptObj) && promptObj != null)
            sb.AppendLine($"*{promptObj}*");
        sb.AppendLine();

        string mode = handSelect.TryGetValue("mode", out var m) ? m?.ToString() ?? "simple_select" : "simple_select";
        if (mode == "upgrade_select")
            sb.AppendLine("**Mode:** Upgrade selection");
        sb.AppendLine();

        if (handSelect.TryGetValue("cards", out var cardsObj) && cardsObj is List<Dictionary<string, object?>> cards && cards.Count > 0)
        {
            sb.AppendLine("### Selectable Cards");
            foreach (var card in cards)
            {
                string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                string uid = card.GetValueOrDefault("uid") is string u ? $" `{u}`" : "";
                string disabled = card.GetValueOrDefault("enabled") is false ? " (not selectable now)" : "";
                sb.AppendLine($"- [{card["index"]}]{uid} **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}]{disabled} - {card["description"]}");
                AppendUpgradePreviewLine(sb, card);
                AppendCombatInstanceMarkdown(sb, card);
            }
            sb.AppendLine();
        }

        if (handSelect.TryGetValue("selected_cards", out var selObj) && selObj is List<Dictionary<string, object?>> selected && selected.Count > 0)
        {
            sb.AppendLine("### Already Selected");
            foreach (var card in selected)
                sb.AppendLine($"- {(card.GetValueOrDefault("uid") is string u ? $"`{u}` " : "")}{card["name"]}");
            sb.AppendLine();
        }
        else if (handSelect.ContainsKey("selected_cards") && handSelect["selected_cards"] == null)
        {
            sb.AppendLine($"**Already selected:** unknown ({handSelect.GetValueOrDefault("selected_cards_unavailable_reason") ?? "unreadable"})");
            sb.AppendLine();
        }
        if (handSelect.GetValueOrDefault("min_select") is int minSelect && handSelect.GetValueOrDefault("max_select") is int maxSelect)
            sb.AppendLine($"**Select:** {minSelect}-{maxSelect}");
        if (handSelect.GetValueOrDefault("peeking") is true)
            sb.AppendLine("**Peeking:** the game ignores card presses until the peek ends");

        bool canConfirm = handSelect.TryGetValue("can_confirm", out var cc) && cc is true;
        sb.AppendLine($"Use `combat_select_card(card_index)` to select. Can confirm: {(canConfirm ? "Yes - use `combat_confirm_selection`" : "No - select more cards")}");
        sb.AppendLine();
    }

    private static void FormatBundleSelectMarkdown(StringBuilder sb, Dictionary<string, object?> bundleSelect)
    {
        sb.AppendLine("## Bundle Selection");

        if (bundleSelect.TryGetValue("prompt", out var promptObj) && promptObj != null)
            sb.AppendLine($"*{promptObj}*");
        sb.AppendLine();

        if (bundleSelect.TryGetValue("bundles", out var bundlesObj) && bundlesObj is List<Dictionary<string, object?>> bundles && bundles.Count > 0)
        {
            sb.AppendLine("### Bundles");
            foreach (var bundle in bundles)
            {
                sb.AppendLine($"- [{bundle["index"]}] Bundle with {bundle["card_count"]} card(s)");
                if (bundle.TryGetValue("cards", out var cardsObj) && cardsObj is List<Dictionary<string, object?>> cards)
                {
                    foreach (var card in cards)
                    {
                        string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                        sb.AppendLine($"  **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}] {card["rarity"]} - {card["description"]}");
                    }
                }
            }
            sb.AppendLine();
        }

        if (bundleSelect.GetValueOrDefault("preview_showing") is true)
        {
            if (bundleSelect.GetValueOrDefault("selected_bundle_index") is int index)
                sb.AppendLine($"**Selected bundle:** [{index}]");
            if (bundleSelect.TryGetValue("preview_cards", out var previewCardsObj) && previewCardsObj is List<Dictionary<string, object?>> previewCards && previewCards.Count > 0)
            {
                sb.AppendLine("### Preview Cards");
                foreach (var card in previewCards)
                {
                    string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                    sb.AppendLine($"- **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}] {card["rarity"]} - {card["description"]}");
                }
                sb.AppendLine();
            }
        }

        if (bundleSelect.GetValueOrDefault("screen_visible") is not true)
            sb.AppendLine($"Bundle selection is hidden (hidden_by: {bundleSelect.GetValueOrDefault("hidden_by") ?? "unknown"}). Re-read state when it is visible.");
        else if (bundleSelect.GetValueOrDefault("selectable_indices") is int[] { Length: > 0 } selectable)
            sb.AppendLine($"Use `select_bundle(index)` with an index from [{string.Join(", ", selectable)}].");
        else
        {
            bool canConfirm = bundleSelect.GetValueOrDefault("can_confirm") is true;
            bool canCancel = bundleSelect.GetValueOrDefault("can_cancel") is true;
            if (canConfirm)
                sb.AppendLine("Use `confirm_bundle_selection()` to confirm the previewed bundle.");
            if (canCancel)
                sb.AppendLine("Use `cancel_bundle_selection()` to return to the bundle list.");
            if (!canConfirm && !canCancel)
                sb.AppendLine("No bundle actions are available. Re-read state before acting.");
        }
        sb.AppendLine();
    }

    private static void FormatCrystalSphereMarkdown(StringBuilder sb, Dictionary<string, object?> crystalSphere)
    {
        sb.AppendLine("## Crystal Sphere");

        if (crystalSphere.TryGetValue("instructions_title", out var titleObj) && titleObj != null)
            sb.AppendLine($"**{titleObj}**");
        if (crystalSphere.TryGetValue("instructions_description", out var descObj) && descObj != null)
            sb.AppendLine(descObj.ToString());
        sb.AppendLine();

        var tool = crystalSphere.GetValueOrDefault("active_tool")
            ?? (crystalSphere.ContainsKey("active_tool") ? "Unknown" : crystalSphere.GetValueOrDefault("tool"));
        var divinationsLeft = crystalSphere.GetValueOrDefault("divinations_left")
            ?? crystalSphere.GetValueOrDefault("divinations_left_text");
        sb.AppendLine($"**Tool:** {tool ?? "Unknown"} | **Divinations:** {divinationsLeft ?? "Unknown"}");
        if (crystalSphere.GetValueOrDefault(CrystalSphereStandardSoloKey) is bool standardSolo)
            sb.AppendLine($"Standard solo: {(standardSolo ? "true" : "false")}");
        if (crystalSphere.GetValueOrDefault("enabled_tools") is List<string> tools && tools.Count > 0)
            sb.AppendLine($"**Enabled tools:** {string.Join(", ", tools)}");
        if (crystalSphere.GetValueOrDefault("input_id") is string inputId)
            sb.AppendLine($"**Input ID:** `{inputId}`");
        sb.AppendLine();

        if (crystalSphere.TryGetValue("clickable_cells", out var cellsObj) && cellsObj is List<Dictionary<string, object?>> clickableCells && clickableCells.Count > 0)
        {
            sb.AppendLine("### Clickable Cells");
            foreach (var cell in clickableCells)
                sb.AppendLine($"- ({cell["x"]}, {cell["y"]})");
            sb.AppendLine();
        }

        if (crystalSphere.TryGetValue("revealed_items", out var itemsObj) && itemsObj is List<Dictionary<string, object?>> revealedItems && revealedItems.Count > 0)
        {
            sb.AppendLine("### Revealed Items");
            foreach (var item in revealedItems)
                sb.AppendLine($"- **{item["item_type"]}** at ({item["x"]}, {item["y"]}) size {item["width"]}x{item["height"]}");
            sb.AppendLine();
        }

        bool canProceed = crystalSphere.TryGetValue("can_proceed", out var cp) && cp is true;
        if (canProceed)
        {
            sb.AppendLine("Use `crystal_sphere_proceed()` to continue.");
        }
        else if (crystalSphere.GetValueOrDefault("is_resolving") is true)
        {
            sb.AppendLine("Waiting for the Crystal Sphere to resolve.");
        }
        else if (cellsObj is List<Dictionary<string, object?>> { Count: > 0 })
        {
            sb.AppendLine("Use `crystal_sphere_click_cell(x, y)` with the active tool, or select an enabled tool with `crystal_sphere_set_tool(tool)`.");
        }
        sb.AppendLine();
    }

    private static void FormatOverlayMarkdown(StringBuilder sb, Dictionary<string, object?> overlay)
    {
        sb.AppendLine($"## Overlay: {overlay.GetValueOrDefault("screen_type")}");
        sb.AppendLine(overlay.GetValueOrDefault("message")?.ToString());
        if (overlay.GetValueOrDefault("pandoras_box") is Dictionary<string, object?> box)
        {
            sb.AppendLine($"Player: {box.GetValueOrDefault("player_id") ?? "unavailable"}");
            if (box.GetValueOrDefault("return_room") is Dictionary<string, object?> room)
                sb.AppendLine($"**Room behind the results** · `{room["kind"]}` · `{room["room_id"]}`");
            if (box.GetValueOrDefault("cards") is List<Dictionary<string, object?>> cards)
                foreach (var card in cards)
                    sb.AppendLine($"- {card["name"] ?? card["id"]} ({card["id"]}, upgrade {card["upgrade_level"]}, deck index {card["deck_index"]})");
            if (box.GetValueOrDefault("can_close") is true)
                sb.AppendLine($"Close with `close_pandoras_box` and `expected_input_id: {box["input_id"]}`.");
            else
                sb.AppendLine($"Close unavailable: {box.GetValueOrDefault("reason")}.");
        }
        else if (overlay.GetValueOrDefault("reason") is string reason)
            sb.AppendLine($"Overlay input unavailable: {reason}.");
        sb.AppendLine();
    }

    private static void FormatTreasureMarkdown(StringBuilder sb, Dictionary<string, object?> treasure, bool isMultiplayer)
    {
        sb.AppendLine("## Treasure");
        string prefix = isMultiplayer ? "mp_" : "";
        var phase = treasure.GetValueOrDefault("phase");
        sb.AppendLine($"**Phase:** {phase ?? "unknown"}");
        if (treasure.GetValueOrDefault("game_mode") is string mode)
            sb.AppendLine($"**Mode:** {mode}");
        if (treasure.GetValueOrDefault("pick_round") is int round)
            sb.AppendLine($"**Pick round:** {round}");
        if (treasure.GetValueOrDefault("input_id") is string input)
            sb.AppendLine($"**Input ID:** `{input}`");
        if (treasure.GetValueOrDefault("empty_chest") is true)
            sb.AppendLine("The chest is empty.");
        if (treasure.GetValueOrDefault("message") is string message)
            sb.AppendLine(message);

        if (treasure.GetValueOrDefault("can_open") is true)
            sb.AppendLine($"Use `{prefix}treasure_open_chest()` to open the chest.");
        if (phase is "offered" && treasure.GetValueOrDefault("relics") is List<Dictionary<string, object?>> relics)
        {
            foreach (var relic in relics)
            {
                string rarity = relic.TryGetValue("rarity", out var r) && r != null ? $" ({r})" : "";
                sb.AppendLine($"- [{relic["index"]}] **{relic["name"]}**{rarity} - {relic["description"]}");
            }
            sb.AppendLine($"Use `{prefix}treasure_claim_relic(relic_index)` to choose a relic.");
            if (treasure.GetValueOrDefault("can_proceed") is true && treasure.GetValueOrDefault("proceed_is_skip") is true)
                sb.AppendLine("The proceed button currently skips the relic choice.");
        }
        if (phase is "finished")
            sb.AppendLine($"Use `{prefix}proceed_to_map()` to continue.");
        sb.AppendLine();
    }

    private static string FormatStatusAmount(object? amount)
    {
        if (amount is int i && i == -1) return "indefinite";
        return amount?.ToString() ?? "0";
    }

    /// <summary>
    /// "(2)" normally, "(2, shown as 0)" when the on-screen number is a different
    /// quantity than the stack count (e.g. Tender shows cards played this turn).
    /// </summary>
    private static string FormatStatusAmountWithDisplay(Dictionary<string, object?> power)
    {
        string amount = FormatStatusAmount(power.GetValueOrDefault("amount"));
        if (power.TryGetValue("display_amount", out var shown) && shown != null)
            return $"{amount}, shown as {FormatStatusAmount(shown)}";
        return amount;
    }

    private static void FormatListSection(StringBuilder sb, string title, Dictionary<string, object?> parent, string key,
        Func<Dictionary<string, object?>, string> formatter)
    {
        if (parent.TryGetValue(key, out var listObj) && listObj is List<Dictionary<string, object?>> list && list.Count > 0)
        {
            sb.AppendLine($"### {title}");
            foreach (var item in list)
                sb.AppendLine(formatter(item));
            sb.AppendLine();
        }
    }

    private static void FormatPotionsSection(StringBuilder sb, Dictionary<string, object?> playerDict)
    {
        if (!playerDict.TryGetValue("potions", out var potionsObj)
            || potionsObj is not List<Dictionary<string, object?>> potions
            || potions.Count == 0)
            return;
        int max = playerDict.TryGetValue("max_potion_slots", out var ms) && ms is int msi ? msi : potions.Count;
        sb.AppendLine($"### Potions ({potions.Count}/{max})");
        foreach (var p in potions)
            sb.AppendLine($"- [{p["slot"]}] **{p["name"]}**: {p["description"]}{FormatPotionUsability(p)}");
        sb.AppendLine();
    }

    private static void FormatMapVotesMarkdown(StringBuilder sb, Dictionary<string, object?> mapData)
    {
        if (!mapData.TryGetValue("votes", out var votesObj) || votesObj is not List<Dictionary<string, object?>> votes || votes.Count == 0)
            return;

        sb.AppendLine("## Map Votes");
        foreach (var vote in votes)
        {
            string youTag = vote["is_local"] is true ? " (YOU)" : "";
            if (vote["voted"] is true)
                sb.AppendLine($"- **{vote["player"]}**{youTag}: voted for ({vote["vote_col"]},{vote["vote_row"]})");
            else
                sb.AppendLine($"- **{vote["player"]}**{youTag}: *waiting...*");
        }
        bool allVoted = mapData.TryGetValue("all_voted", out var av) && av is true;
        if (allVoted)
            sb.AppendLine("**All players have voted!**");
        sb.AppendLine();
    }

    private static void FormatEventVotesMarkdown(StringBuilder sb, Dictionary<string, object?> eventData)
    {
        bool isShared = eventData.TryGetValue("is_shared", out var sh) && sh is true;
        if (!isShared) return;

        if (!eventData.TryGetValue("votes", out var votesObj) || votesObj is not List<Dictionary<string, object?>> votes || votes.Count == 0)
            return;

        sb.AppendLine("## Event Votes (Shared Event)");
        foreach (var vote in votes)
        {
            string youTag = vote["is_local"] is true ? " (YOU)" : "";
            if (vote["voted"] is true)
                sb.AppendLine($"- **{vote["player"]}**{youTag}: voted for option {vote["vote_option"]}");
            else
                sb.AppendLine($"- **{vote["player"]}**{youTag}: *waiting...*");
        }
        bool allVoted = eventData.TryGetValue("all_voted", out var av) && av is true;
        if (allVoted)
            sb.AppendLine("**All players have voted!**");
        sb.AppendLine();
    }

    private static void FormatTreasureBidsMarkdown(StringBuilder sb, Dictionary<string, object?> treasureData)
    {
        if (treasureData.TryGetValue("is_bidding_phase", out var bp) && bp is not true)
            return;

        if (!treasureData.TryGetValue("bids", out var bidsObj) || bidsObj is not List<Dictionary<string, object?>> bids || bids.Count == 0)
            return;

        sb.AppendLine("## Treasure Bids");
        foreach (var bid in bids)
        {
            string youTag = bid["is_local"] is true ? " (YOU)" : "";
            if (bid["voted"] is true)
                sb.AppendLine(bid["vote_relic_index"] is int index
                    ? $"- **{bid["player"]}**{youTag}: bid on relic #{index}"
                    : $"- **{bid["player"]}**{youTag}: skipped");
            else
                sb.AppendLine($"- **{bid["player"]}**{youTag}: *waiting...*");
        }
        bool allBid = treasureData.TryGetValue("all_bid", out var ab) && ab is true;
        if (allBid)
            sb.AppendLine("**All players have bid!**");
        sb.AppendLine();
    }

    private static void CollectKeywordsFromState(object? obj, Dictionary<string, string> glossary)
    {
        if (obj is Dictionary<string, object?> dict)
        {
            if (dict.TryGetValue("keywords", out var kw) && kw is List<Dictionary<string, object?>> keywords)
            {
                foreach (var keyword in keywords)
                {
                    string? name = keyword.GetValueOrDefault("name")?.ToString();
                    string? desc = keyword.GetValueOrDefault("description")?.ToString();
                    if (name == null)
                        continue;
                    // A keyword with no text used to be dropped from the glossary
                    // entirely, so it showed up in a card's keyword list with nothing
                    // to explain it and no sign that the game itself has no text for it.
                    glossary.TryAdd(name, desc ?? "(no description in game data)");
                }
            }
            foreach (var (key, value) in dict)
            {
                if (key != "keywords")
                    CollectKeywordsFromState(value, glossary);
            }
        }
        else if (obj is List<Dictionary<string, object?>> list)
        {
            foreach (var item in list)
                CollectKeywordsFromState(item, glossary);
        }
    }
}
