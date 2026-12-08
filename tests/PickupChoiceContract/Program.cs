using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly string? _choiceSourceTrackingError = null;
    private static bool _covered;
    private static List<NGridCardHolder> GetChooseCardHolders(NChooseACardSelectionScreen screen) => screen.Holders;
    private static (bool Visible, bool CanReveal) GetCardSelectVisibility(NChooseACardSelectionScreen screen) => (screen.Visible, false);
    private static bool IsNodeVisible(Node node) => node.Visible;
    private static bool IsMapScreenOpenOrVisible() => false;
    private static object? GetOpenModalNode() => null;
    private static object? GetOpenRunSubmenu(Node root) => _covered ? root : null;
    private static bool IsAnyFtueVisible(Node root) => false;
    private static NChoiceSelectionSkipButton? GetChooseSkipButton(NChooseACardSelectionScreen screen) => screen.SkipNode;
    private static Dictionary<string, object?> PressChooseCard(NGridCardHolder holder) => Press(holder.CardModel);
    private static Dictionary<string, object?> SkipCardChoice(NChoiceSelectionSkipButton skip) => Press(null);
    private static Dictionary<string, object?> Press(CardModel? card)
    {
        ((NChooseACardSelectionScreen)NOverlayStack.Instance.Overlay!).Press(card);
        return new() { ["status"] = "ok" };
    }
    private static Dictionary<string, object?> Error(string message) => new() { ["status"] = "error", ["message"] = message };
    private static void Warn(string key, Exception error) { }
    private static void Warn(string key, string error) { }

    public static void Main()
    {
        var run = new RunState();
        var player = new Player(run, 1);
        var remote = new Player(run, 2);
        run.LocalPlayer = player;
        RunManager.Instance.Run = run;
        CardModel[] cards = [new("SAME_CARD", player), new("SAME_CARD", player)];

        var screen = Open();
        Time.Ticks = 1350;
        var opening = View();
        Check(opening is { Phase: "opening", InputId: not null }, "350 ms is opening");
        string inputId = opening!.InputId!;
        Reject(inputId, 0);
        Reject(inputId);
        Time.Ticks = 1351;
        Check(View() is { Phase: "ready" } ready && ready.InputId == inputId && View()?.InputId == inputId,
            "351 ms and repeated reads preserve the input ID");
        var wire = JsonSerializer.SerializeToElement(View()!.ToState());
        Check(wire.EnumerateObject().Count() == 2 && wire.GetProperty("input_id").GetString() == inputId
            && wire.GetProperty("phase").GetString() == "ready", "pickup_choice wire fields");
        string session = Recorder.CombatRecorder.SessionId;
        Recorder.CombatRecorder.SessionId = "other-session";
        Check(View()!.InputId != inputId, "the ID is bound to the process session");
        Reject(inputId, 0);
        Recorder.CombatRecorder.SessionId = session;

        foreach (var invalid in new object?[] { null, "", " ", 42, false, inputId + "_stale", "combat-session/42/1" })
        {
            Reject(invalid, 0);
            Reject(invalid);
        }
        foreach (var arg in new[] { "expected_selection_id", "expected_uid" })
        {
            var mixed = new Dictionary<string, JsonElement> { [arg] = JsonSerializer.SerializeToElement("combat") };
            Reject(inputId, 0, mixed);
            Reject(inputId, null, mixed);
        }
        Reject(inputId, -1);
        Reject(inputId, 2);

        screen.Visible = false;
        Unavailable(inputId, "hidden screen");
        screen.Visible = true;
        _covered = true;
        Unavailable(inputId, "run submenu");
        _covered = false;
        ActiveScreenContext.Instance.Screen = new object();
        Unavailable(inputId, "covered active screen");
        ActiveScreenContext.Instance.Screen = screen;
        screen.Holders[0].SetClickable(false);
        Unavailable(inputId, "unpressable holder");
        screen.Holders[0].SetClickable(true);

        run.LocalPlayer = remote;
        Unavailable(inputId, "another chooser");
        run.LocalPlayer = player;
        cards[0].Owner = remote;
        Unavailable(inputId, "another card owner");
        cards[0].Owner = player;
        CombatManager.Instance.IsInProgress = true;
        Check(View() == null, "combat, including an out-of-combat record that is still open");
        Reject(inputId, 0);
        Reject(inputId);
        CombatManager.Instance.IsInProgress = false;
        run.GameMode = GameMode.Blitz;
        Check(View() == null, "Blitz");
        Reject(inputId, 0);
        run.GameMode = GameMode.Standard;

        screen.Holders[0].CardModel = new CardModel(cards[0].Id, player);
        Unavailable(inputId, "different instance with the same model ID");
        screen.Holders[0].CardModel = cards[0];
        screen.Holders[1].CardModel = cards[0];
        Unavailable(inputId, "duplicate card reference");
        screen.Holders[1].CardModel = cards[1];
        screen.Holders.Reverse();
        string reordered = View()!.InputId!;
        Check(reordered != inputId && View()?.Phase == "ready", "index reordering changes the ID");
        Reject(inputId, 0);
        Reject(inputId);
        inputId = reordered;
        screen.Holders[0] = new NGridCardHolder(cards[1]);
        Check(View()!.InputId != inputId, "new holder changes the ID even for the same card reference");
        Reject(inputId, 0);
        inputId = View()!.InputId!;

        screen.Complete = true;
        Check(View()?.Phase == "closed", "screen complete flag");
        Reject(inputId, 0);
        Reject(inputId);
        screen.Complete = false;
        Check(Equals(Send(inputId, 0)["status"], "ok") && ReferenceEquals(screen.Result!.Single(), cards[1]),
            "selection completes with the current holder's exact card");
        Check(View()?.Phase == "closed", "completed UI task with pending selector");
        Reject(inputId, 0);
        Reject(inputId);
        Check(screen.Presses == 1, "only a single press after selection");

        screen = Open();
        string sameOffer = View()!.InputId!;
        var sameScreenName = new NChooseACardSelectionScreen(cards, 1000);
        sameScreenName.ConnectSkipNode();
        NOverlayStack.Instance.Overlay = ActiveScreenContext.Instance.Screen = screen = sameScreenName;
        string newScreenId = View()!.InputId!;
        Check(newScreenId != sameOffer, "same name, owner, opener and candidates on a different screen produce a different ID");
        Reject(sameOffer, 0);
        Reject(sameOffer);
        var skip = screen.SkipNode!;
        skip.IsEnabled = false;
        Reject(newScreenId);
        skip.IsEnabled = true;
        skip.Visible = false;
        Reject(newScreenId);
        skip.Visible = true;
        screen.SkipNode = new NChoiceSelectionSkipButton();
        Unavailable(newScreenId, "game skip control does not match the node");
        screen.ConnectSkipNode();
        Check(Equals(Send(newScreenId)["status"], "ok") && screen.Result?.Any() == false, "skip completes with no card");
        Reject(newScreenId);
        Reject(newScreenId, 0);
        Check(screen.Presses == 1, "only a single press after skip");

        screen = Open("HeftyTablet", "HEFTY_TABLET");
        string tablet = View()!.InputId!;
        screen.IgnorePress = true;
        Check(Equals(Send(tablet, 0)["status"], "error") && screen.Presses == 1, "no success on an ignored press");
        Reject(tablet);
        Check(View()?.Phase == "unavailable", "reservation avoids a second press while completion is unresolved");
        screen = Open("MassiveScroll", "MASSIVE_SCROLL");
        string scroll = View()!.InputId!;
        screen.LoseCompletionSource();
        Unavailable(scroll, "completion source cannot be read");

        screen = Open("Toolbox", "TOOLBOX", "BeforeHandDraw");
        Check(View() == null, "other relic hook");
        Reject(scroll);
        screen = Open("LeadPaperweight", "LEAD_PAPERWEIGHT", combat: new object());
        Check(View() == null, "combat selector record");
        screen = Open();
        string pending = View()!.InputId!;
        Record("LeadPaperweight", "LEAD_PAPERWEIGHT", "AfterObtained", null);
        Check(View() == null, "ambiguous selector provenance");
        Reject(pending, 0);
        Reject(pending);

        string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", name));
        string builder = Source("McpMod.StateBuilder.cs");
        Check(builder.Contains("ObservePickupChoice(screen, runState, holders, holderCards)")
            && builder.Contains("state[\"pickup_choice\"] = pickup.ToState();"), "GET exposes the observation");
        string actions = Source("McpMod.Actions.cs");
        Check(actions.Contains("return ExecutePickupChoiceAction(data, expectedPickup, index);")
            && actions.Contains("return ExecutePickupChoiceAction(data, expectedPickup);"), "both actions route the guard");
        Console.WriteLine("Pickup choice contract OK");
        return;

        NChooseACardSelectionScreen Open(string type = "LeadPaperweight", string id = "LEAD_PAPERWEIGHT",
            string method = "AfterObtained", object? combat = null)
        {
            OpenCardSelections.Clear();
            Record(type, id, method, combat);
            var view = new NChooseACardSelectionScreen(cards, 1000);
            view.ConnectSkipNode();
            ActiveScreenContext.Instance.Screen = NOverlayStack.Instance.Overlay = view;
            return view;
        }

        void Record(string type, string id, string method, object? combat)
        {
            var record = OpenCardSelections.Add(OpenCardSelection.ChooseSelector, new object(), player, combat,
                candidates: cards, chooserPlayerId: player.NetId.ToString());
            record.SelectionTask = new TaskCompletionSource().Task;
            record.Opener = new Dictionary<string, object?>
            {
                ["kind"] = "relic", ["model_type"] = type, ["model_id"] = id, ["method"] = method
            };
        }

        PickupChoiceObservation? View() => ObservePickupChoice(screen, run, screen.Holders,
            screen.Holders.Select(holder => holder.CardModel).ToList());

        void Unavailable(string oldId, string reason)
        {
            Check(View()?.Phase == "unavailable", reason);
            Reject(oldId, 0);
            Reject(oldId);
        }

        void Reject(object? id, int? index = null, Dictionary<string, JsonElement>? data = null)
        {
            int presses = screen.Presses;
            Check(Equals(Send(id, index, data)["status"], "error") && screen.Presses == presses,
                $"guard refuses input {id} at index {index} in phase {View()?.Phase} without pressing");
        }
    }

    private static Dictionary<string, object?> Send(object? id, int? index = null, Dictionary<string, JsonElement>? data = null) =>
        ExecutePickupChoiceAction(data ?? [], JsonSerializer.SerializeToElement(id), index);

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
