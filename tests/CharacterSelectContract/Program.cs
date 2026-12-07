using System.Text.Json;

STS2_MCP.McpMod.RunCharacterSelectContract();

namespace STS2_MCP
{
    public static partial class McpMod
    {
        public static void RunCharacterSelectContract()
        {
            const string key = "selected_character_id";
            var ironclad = new CharacterModel("IRONCLAD");
            var silent = new CharacterModel("SILENT");
            var lobby = new StartRunLobby(new NetService(NetGameType.Singleplayer));
            // Put a different row first and expose only Ironclad as a visible candidate.
            // The state must follow the local row even when those other inputs disagree.
            lobby.Players.AddRange([new(2, ironclad), new(1, ironclad)]);
            var screen = new NCharacterSelectScreen(ironclad) { CurrentLobby = lobby };

            ExpectSelection("IRONCLAD");
            ExpectSelection("IRONCLAD");
            lobby.Players[1] = new(1, silent);
            ExpectSelection("SILENT");
            ExpectSelection("SILENT");
            Check(ReferenceEquals(lobby.LocalPlayer.character, silent), "polling keeps the local character");

            lobby.Players.RemoveAt(1);
            ExpectSelection(null);
            lobby.Players.Add(new(1, null));
            ExpectSelection(null);
            lobby.Players[1] = new(1, new CharacterModel(""));
            ExpectSelection(null);
            lobby.Players[1] = new(1, new CharacterModel("SILENT") { FailIdRead = true });
            ExpectSelection(null, "menu.character_select.selected_character_id: InvalidOperationException: ID unavailable");

            screen.CurrentLobby = new(new NetService(NetGameType.Singleplayer) { FailLocalPlayerRead = true });
            screen.CurrentLobby.Players.Add(new(1, silent));
            ExpectSelection(null, "menu.character_select.selected_character_id: InvalidOperationException: Local player unavailable");
            lobby.Players[1] = new(1, ironclad);
            screen.CurrentLobby = lobby;
            ExpectSelection("IRONCLAD");

            foreach (var type in new[] { NetGameType.Host, NetGameType.Client, NetGameType.None, NetGameType.Replay })
            {
                screen.CurrentLobby = new(new NetService(type));
                screen.CurrentLobby.Players.Add(new(1, silent));
                var state = ReadState(_jsonOptions);
                Check(!state.TryGetProperty(key, out _), $"{type} omits the solo selection key");
                var multiplayer = type is NetGameType.Host or NetGameType.Client;
                Check(state.TryGetProperty("lobby", out _) == multiplayer, $"{type} scopes the roster to multiplayer");
                Check(HasOption(state, "unready", false) == multiplayer, $"{type} scopes unready to multiplayer");
            }

            screen.CurrentLobby = null;
            ExpectOmitted();
            screen.CurrentLobby = new(null);
            ExpectOmitted();
            screen.CurrentLobby = new(new NetService(NetGameType.Singleplayer) { FailTypeRead = true });
            ExpectOmitted("menu.character_select.lobby: InvalidOperationException: Net type unavailable");
            screen.FailLobbyRead = true;
            ExpectOmitted("menu.character_select.lobby: InvalidOperationException: Lobby unavailable");

            Console.WriteLine("PASS: character select contract (solo IDs, null, omission, warnings and screen continuity)");

            JsonElement ReadState(JsonSerializerOptions options)
            {
                BeginStateWarnings();
                var state = new Dictionary<string, object?>();
                AddCharacterSelectMenuState(state, screen);
                EndStateWarnings(state);
                var wire = JsonSerializer.SerializeToElement(state, options);
                Check(wire.GetProperty("state_type").GetString() == "menu", "state remains a menu");
                Check(wire.GetProperty("menu_screen").GetString() == "character_select", "screen remains character_select");
                Check(wire.GetProperty("ascension").GetInt32() == 7 && wire.GetProperty("max_ascension").GetInt32() == 7
                    && wire.GetProperty("ascension_selectable").GetBoolean(), "ascension controls stay visible");
                Check(wire.GetProperty("characters")[0].GetProperty("id").GetString() == "IRONCLAD", "candidate stays visible");
                Check(HasOption(wire, "embark", true), "embark stays visible and enabled");
                return wire;
            }

            void ExpectSelection(string? expected, string? warning = null)
            {
                foreach (var options in new[] { _jsonOptions, _jsonOptionsPretty })
                {
                    var state = ReadState(options);
                    Check(state.TryGetProperty(key, out var id) && id.GetString() == expected,
                        $"solo JSON contains {key} = {expected ?? "null"}");
                    Check(!state.TryGetProperty("lobby", out _), "solo omits the roster");
                    ExpectWarning(state, warning);
                }
            }

            void ExpectOmitted(string? warning = null)
            {
                var state = ReadState(_jsonOptions);
                Check(!state.TryGetProperty(key, out _), "unconfirmed solo omits the selection key");
                ExpectWarning(state, warning);
            }
        }

        private static bool HasOption(JsonElement state, string option, bool enabled)
            => state.GetProperty("options").EnumerateArray().Any(row =>
                row.GetProperty("name").GetString() == option && row.GetProperty("enabled").GetBoolean() == enabled);

        private static void ExpectWarning(JsonElement state, string? expected)
        {
            var present = state.TryGetProperty("warnings", out var warnings);
            Check(expected == null ? !present : present && warnings.GetArrayLength() == 1 && warnings[0].GetString() == expected,
                $"warnings match {expected ?? "no warning"}");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
