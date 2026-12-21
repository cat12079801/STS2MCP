using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string ShopProceedDirect = "direct";
    private const string ShopProceedViaInventory = "close_inventory_then_proceed";
    private const string ShopProceedUnavailable = "unavailable";

    // MerchantSynchronizer.PurchaseLocalEntry holds this lock through EndPurchase in its finally.
    private static bool ReadShopPurchaseInFlight(MerchantInventory? inventory)
        => ReadDeclaredStateField<bool>(inventory ?? throw new InvalidOperationException("Local shop inventory is not ready"),
            typeof(MerchantInventory), "_purchaseInFlight");

    private static void AttachShopTransactionState(Dictionary<string, object?> state, NMerchantRoom? room,
        MerchantInventory? inventory, Exception? inventoryError = null)
    {
        ReadInternalStateValue(state, ShopPurchaseInFlightKey,
            () => inventoryError == null ? ReadShopPurchaseInFlight(inventory) : throw inventoryError, "shop");
        ReadInternalStateValue(state, "proceed_route",
            () => ReadShopProceedRoute(room, inventory, (bool?)state[ShopPurchaseInFlightKey]).Route, "shop");
    }

    private static (string Route, NButton? Button, string? Reason) ReadShopProceedRoute(
        NMerchantRoom? room, MerchantInventory? inventory, bool? purchaseInFlight)
    {
        if (_headlessRun != null)
            return (purchaseInFlight == true ? ShopProceedUnavailable : ShopProceedViaInventory, null, null);
        if (purchaseInFlight == null)
            throw new InvalidOperationException("Local shop purchase lock is unavailable");
        if (purchaseInFlight == true)
            return (ShopProceedUnavailable, null, "A shop purchase is in flight");
        if (room == null || !IsLiveNode(room) || room.Inventory is not { } panel || !IsLiveNode(panel))
            throw new InvalidOperationException("Shop room or inventory panel is not ready");
        if (!ReferenceEquals(panel.Inventory, inventory))
            throw new InvalidOperationException("Shop panel does not show the local inventory");

        // NMerchantRoom.OnActiveScreenUpdated enables the room's button only while the room
        // is current. NMerchantInventory._Ready wires its own %BackButton to Close.
        var activeScreen = ActiveScreenContext.Instance;
        if (panel.IsOpen)
        {
            if (!activeScreen.IsCurrent(panel))
                return (ShopProceedUnavailable, null, "The shop inventory is covered by another screen");
            var back = panel.GetNodeOrNull<NBackButton>("%BackButton");
            if (!IsLiveNode(back))
                throw new InvalidOperationException("Shop inventory %BackButton is unavailable");
            return back!.IsEnabled
                ? (ShopProceedViaInventory, back, null)
                : (ShopProceedUnavailable, null, "The shop inventory back button is disabled");
        }

        if (!activeScreen.IsCurrent(room))
            return (ShopProceedUnavailable, null, "The shop room is covered by another screen");
        var proceed = room.ProceedButton;
        if (!IsLiveNode(proceed))
            throw new InvalidOperationException("Shop proceed button is unavailable");
        return proceed.IsEnabled
            ? (ShopProceedDirect, proceed, null)
            : (ShopProceedUnavailable, null, "The shop proceed button is disabled");
    }

    private static Dictionary<string, object?> ExecuteShopProceed()
    {
        try
        {
            var room = NMerchantRoom.Instance;
            var inventory = RunManager.Instance.MerchantSynchronizer.GetLocalInventory();
            var route = ReadShopProceedRoute(room, inventory, ReadShopPurchaseInFlight(inventory));
            if (route.Route == ShopProceedViaInventory)
            {
                route.Button!.ForceClick();
                if (!ReferenceEquals(room, NMerchantRoom.Instance))
                    return Error("The shop room changed after pressing the inventory back button");
                inventory = RunManager.Instance.MerchantSynchronizer.GetLocalInventory();
                route = ReadShopProceedRoute(room, inventory, ReadShopPurchaseInFlight(inventory));
                if (route.Route != ShopProceedDirect)
                    return Error(route.Reason ?? "The shop inventory did not close");
            }
            if (route.Route != ShopProceedDirect)
                return Error(route.Reason!);

            route.Button!.ForceClick();
            return new Dictionary<string, object?> { ["status"] = "ok", ["message"] = "Proceeding from shop" };
        }
        catch (Exception ex)
        {
            return Error($"Could not proceed from shop: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void AttachFoulPotionGoldGain(Dictionary<string, object?> row, Player player, FoulPotion potion)
    {
        ReadInternalStateValue(row, "gold_gain", () =>
        {
            // FoulPotion has no DeepCloneFields override. Read the held instance's values on
            // a detached copy so PotionModel.DynamicVars can initialize a cold cache there.
            var snapshot = (FoulPotion)potion.MutableClone();
            decimal amount = Hook.ModifyGoldGained(player.RunState, player.Creature.CombatState,
                snapshot.DynamicVars.Gold.BaseValue, player, out _);
            // FoulPotion.OnUse -> PlayerCmd.GainGold. The AfterModifyingGoldGained notification
            // and the credit itself only run when the player actually sells the potion.
            return amount > 0m ? (int)amount : 0;
        }, "shop.sellable_potions");
    }
}
