using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Models;

internal static class PickupDeckChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var amount = typeof(EnchantmentModel).GetProperty("Amount", instance);
        var storage = typeof(EnchantmentModel).GetField("_amount", instance);
        check(amount?.PropertyType == typeof(int) && amount.GetMethod?.IsPublic == true,
            "Pickup deck reads the public int EnchantmentModel.Amount getter");
        check(storage?.FieldType == typeof(int) && storage.IsPrivate,
            "EnchantmentModel._amount is the private int registered in the inventory");
        var enchantment = typeof(CardModel).GetProperty("Enchantment", instance);
        check(enchantment?.PropertyType == typeof(EnchantmentModel) && enchantment.GetMethod?.IsPublic == true,
            "CardModel.Enchantment is the attached enchantment model");
        var model = typeof(MerchantRelicEntry).GetProperty("Model", instance);
        check(model?.PropertyType == typeof(RelicModel) && model.GetMethod?.IsPublic == true,
            "MerchantRelicEntry.Model is the stocked relic model");
        var removable = typeof(CardModel).GetProperty("IsRemovable", instance);
        check(removable?.PropertyType == typeof(bool) && removable.GetMethod?.IsPublic == true,
            "CardModel.IsRemovable is the removal eligibility getter");
    }
}
