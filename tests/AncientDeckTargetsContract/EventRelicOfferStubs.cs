using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace MegaCrit.Sts2.Core.HoverTips
{
    public interface IHoverTip
    {
        string Id { get; }
        AbstractModel? CanonicalModel { get; }

        // Ordinary tips only. The game handles smart/instanced powers and combined melodies.
        static IEnumerable<IHoverTip> RemoveDupes(IEnumerable<IHoverTip> tips)
        {
            var result = new List<IHoverTip>();
            foreach (var tip in tips)
            {
                if (!string.IsNullOrEmpty(tip.Id))
                    result.RemoveAll(previous => previous.Id == tip.Id);
                result.Add(tip);
            }
            return result;
        }
    }

    public readonly record struct HoverTip(string Id, string? Title, string Description, AbstractModel? CanonicalModel = null) : IHoverTip;
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class SunkenStatue() : EventModel(new("SUNKEN_STATUE"), new("沈んだ像"));
    public sealed class ColossalFlower() : EventModel(new("COLOSSAL_FLOWER"), new("巨花"));
    public sealed class DrowningBeacon() : EventModel(new("DROWNING_BEACON"), new("灯台"));
    public sealed class TeaMaster() : EventModel(new("TEA_MASTER"), new("茶人"));
    public sealed class LostWisp() : EventModel(new("LOST_WISP"), new("ウィスプ"));
    public sealed class ShrineOfTheWarlord() : EventModel(new("SHRINE_OF_THE_WARLORD"), new("祠"));
    public sealed class HungryForMushrooms() : EventModel(new("HUNGRY_FOR_MUSHROOMS"), new("キノコ"));

    public sealed class RelicTrader() : EventModel(new("RELIC_TRADER"), new("レリック商人"))
    {
        private IReadOnlyList<RelicModel>? _ownedRelics;
        private IReadOnlyList<RelicModel>? _newRelics;
        private IReadOnlyList<RelicModel> OwnedRelics => throw new InvalidOperationException("Lazy owned relics getter was called.");
        private IReadOnlyList<RelicModel> NewRelics => throw new InvalidOperationException("Lazy new relics getter was called.");
        public void SetPairs(IReadOnlyList<RelicModel>? owned, IReadOnlyList<RelicModel>? gain)
            => (_ownedRelics, _newRelics) = (owned, gain);
        public (IReadOnlyList<RelicModel>?, IReadOnlyList<RelicModel>?) PeekPairs() => (_ownedRelics, _newRelics);
    }

    public sealed partial class MuseumOfTorture
    {
        private RelicModel? _offeredRelic;
        public RelicModel? Shown { get => _offeredRelic; set => _offeredRelic = value; }
    }

    public sealed partial class WelcomeToWongos
    {
        private RelicModel? _featuredItem;
        public RelicModel? Shown { get => _featuredItem; set => _featuredItem = value; }
    }

    public sealed class ThermaeNonupeipe() : EventModel(new("THERMAE_NONUPEIPE"), new("浴場"))
    {
        private RelicModel? _drinkRelic;
        public RelicModel? Shown { get => _drinkRelic; set => _drinkRelic = value; }
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    public sealed class PowerModel : AbstractModel;
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    public abstract class TestRelic(string id) : RelicModel { public override ModelId Id => new(id); }
    public sealed class SwordOfStone() : TestRelic("SWORD_OF_STONE");
    public sealed class PollinousCore() : TestRelic("POLLINOUS_CORE")
    {
        public override LocString Title => new("花粉の核") { LocTable = "relics", LocEntryKey = "POLLINOUS_CORE.title" };
    }
    public sealed class ForgottenSoul() : TestRelic("FORGOTTEN_SOUL");
    public sealed class ChosenCheese() : TestRelic("CHOSEN_CHEESE");
    public sealed partial class FresnelLens() : TestRelic("FRESNEL_LENS");
    public sealed class BoneTea() : TestRelic("BONE_TEA");
    public sealed class EmberTea() : TestRelic("EMBER_TEA");
    public sealed class TeaOfDiscourtesy() : TestRelic("TEA_OF_DISCOURTESY");
    public sealed class LostWisp() : TestRelic("LOST_WISP");
    public sealed class MightyWings() : TestRelic("MIGHTY_WINGS");
    public sealed class RoyalPoison() : TestRelic("ROYAL_POISON");
    public sealed class Wuppy() : TestRelic("WUPPY");
    public sealed class BathTowel() : TestRelic("BATH_TOWEL");
    public sealed class BathRobes() : TestRelic("BATH_ROBES");
    public sealed partial class WongosMysteryTicket() : TestRelic("WONGOS_MYSTERY_TICKET");
    public sealed class HistoryCourse() : TestRelic("HISTORY_COURSE");
    public sealed class BigMushroom() : TestRelic("BIG_MUSHROOM");
    public sealed class FragrantMushroom() : TestRelic("FRAGRANT_MUSHROOM");
    public sealed class ObsidianVice() : TestRelic("OBSIDIAN_VICE");
    public sealed class Thumbscrew() : TestRelic("THUMBSCREW");
    public sealed class TormentousCollar() : TestRelic("TORMENTOUS_COLLAR");
    public sealed class Anchor() : TestRelic("ANCHOR");
    public sealed class HappyFlower() : TestRelic("HAPPY_FLOWER");
    public sealed class Strawberry() : TestRelic("STRAWBERRY")
    {
        public override string Rarity => "Common";
        protected override IEnumerable<DynamicVar> CanonicalVars => [new MaxHpVar(7) { Name = "MaxHp" }];
    }
}

namespace MegaCrit.Sts2.Core.Helpers
{
    public static class EnergyIconHelper
    {
        public static string GetPrefix(RelicModel _) => "";
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static DynamicVarSet ReadRelicDynamicVarSet(RelicModel relic, Func<DynamicVarSet>? whenNull = null)
            => (relic as CandidateVarRelic)?.Values ?? relic.InitializedVars ?? whenNull?.Invoke()
                ?? throw new InvalidOperationException("Relic variables are uninitialized.");

        private sealed class CandidateVarRelic(string id, DynamicVarSet? values)
            : MegaCrit.Sts2.Core.Models.Relics.TestRelic(id)
        {
            public DynamicVarSet? Values { get; } = values;
        }
    }
}
