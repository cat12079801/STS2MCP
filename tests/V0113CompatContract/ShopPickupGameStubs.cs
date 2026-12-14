using STS2_MCP;

namespace MegaCrit.Sts2.Core.Models
{
    internal record EnchantmentModel(string Entry, int Amount)
    {
        public McpMod.ModelId Id => new(Entry);
        public virtual int DisplayAmount => Amount + 10;
        protected virtual bool CanEnchantType(string type) => true;
        public bool CanEnchant(McpMod.CardModel card)
        {
            if (card.FailEligibility) throw new InvalidOperationException("Cannot read eligibility");
            return card.DeckType is not ("Curse" or "Status" or "Quest") && CanEnchantType(card.DeckType)
                && !card.Unplayable && card.Enchantment == null;
        }
    }
    internal static class ModelDb
    {
        public static T Enchantment<T>() where T : EnchantmentModel, new() => new();
    }
}

namespace MegaCrit.Sts2.Core.Models.Enchantments
{
    internal sealed record Adroit() : EnchantmentModel("ADROIT", 0);
    internal sealed record RoyallyApproved() : EnchantmentModel("ROYALLY_APPROVED", 0)
    {
        protected override bool CanEnchantType(string type) => type is "Attack" or "Skill";
    }
    internal sealed record Momentum() : EnchantmentModel("MOMENTUM", 0)
    {
        protected override bool CanEnchantType(string type) => type == "Attack";
    }
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    internal sealed record DollysMirror() : RelicModel("DOLLYS_MIRROR");
    internal sealed record Kifuda() : RelicModel("KIFUDA");
    internal sealed record RoyalStamp() : RelicModel("ROYAL_STAMP");
    internal sealed record PunchDagger() : RelicModel("PUNCH_DAGGER");
}
