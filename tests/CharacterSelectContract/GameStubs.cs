namespace STS2_MCP;

internal enum NetGameType { None, Singleplayer, Host, Client, Replay }

internal static class NetGameTypeExtensions
{
    internal static bool IsMultiplayer(this NetGameType type) => type is NetGameType.Host or NetGameType.Client;
}

internal sealed record ModelId(string Entry);
internal sealed record RelicModel(string Title, string DynamicDescription);
internal sealed record CardModel(string Title);
internal sealed record CardPoolModel(CardModel[] AllCards);
internal sealed record RelicPoolModel(RelicModel[] AllRelics);
internal sealed record PotionPoolModel(object[] AllPotions);

internal sealed class CharacterModel(string id)
{
    public bool FailIdRead { get; init; }
    public ModelId Id => FailIdRead ? throw new InvalidOperationException("ID unavailable") : new(id);
    public string Title => "Localized name";
    public string CardsModifierDescription => "Starting deck modifiers";
    public int StartingHp => 70;
    public int StartingGold => 99;
    public int MaxEnergy => 3;
    public RelicModel[] StartingRelics => [];
    public CardModel[] StartingDeck => [];
    public CardPoolModel? CardPool => null;
    public RelicPoolModel? RelicPool => null;
    public PotionPoolModel? PotionPool => null;
}

internal sealed record NCharacterSelectButton(CharacterModel Character, bool IsLocked = false);
internal sealed record NClickableControl(bool IsEnabled);

internal sealed class NAscensionPanel(int current, int maximum)
{
    public int Ascension { get; } = current;
    // The builder reads this field by name.
    internal readonly int _maxAscension = maximum;
}

internal sealed class NCharacterSelectScreen(CharacterModel availableCharacter)
{
    public StartRunLobby? CurrentLobby { get; set; }
    public bool FailLobbyRead { get; set; }
    public StartRunLobby? Lobby => FailLobbyRead ? throw new InvalidOperationException("Lobby unavailable") : CurrentLobby;
    public NCharacterSelectButton[] Buttons { get; } = [new(availableCharacter)];
    internal readonly NClickableControl _embarkButton = new(true);
    internal readonly NClickableControl _backButton = new(true);
    internal readonly NClickableControl _unreadyButton = new(false);
    internal readonly NAscensionPanel _ascensionPanel = new(7, 7);
}

internal sealed class NetService(NetGameType type)
{
    public bool FailTypeRead { get; init; }
    public bool FailLocalPlayerRead { get; init; }
    public NetGameType Type => FailTypeRead ? throw new InvalidOperationException("Net type unavailable") : type;
    public ulong NetId => FailLocalPlayerRead ? throw new InvalidOperationException("Local player unavailable") : 1UL;
}

internal readonly record struct StartRunLobbyPlayer(ulong id, CharacterModel? character);

internal sealed class StartRunLobby(NetService? netService)
{
    public NetService? NetService { get; } = netService;
    public List<StartRunLobbyPlayer> Players { get; } = [];
    public StartRunLobbyPlayer LocalPlayer => Players.Find(player => player.id == NetService!.NetId);
}

public static partial class McpMod
{
    private static List<T> FindAll<T>(NCharacterSelectScreen screen) => screen.Buttons.OfType<T>().ToList();
    private static bool IsNodeVisible(object node) => true;
    private static string? SafeGetText(Func<string?> read) => read();
    private static Dictionary<string, object?> BuildStartRunLobbyState(StartRunLobby lobby)
        => new() { ["type"] = lobby.NetService!.Type.ToString().ToLowerInvariant() };

    private static Dictionary<string, object?> BuildGameStateCore() => throw new NotSupportedException();
    private static Dictionary<string, object?> BuildMultiplayerGameStateCore() => throw new NotSupportedException();
}
