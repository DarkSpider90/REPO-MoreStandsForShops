using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MoreStandsForShops.Shop;
using MoreStandsForShops.Spawners;
using MoreStandsForShops.Utilities;
using UnityEngine;

namespace MoreStandsForShops.Patches;

/// <summary>
/// Wraps the vanilla shop population. The target is resolved through
/// <see cref="VanillaShopApi"/> because v0.5.0 added a
/// <c>ShopPopulateItemVolumes(List&lt;PunManager.ItemSpawn&gt;)</c> overload that holds
/// the implementation while the parameterless one became an unused wrapper.
/// </summary>
[HarmonyPatch]
internal static class ShopPopulateItemVolumesPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodInfo target = VanillaShopApi.ShopPopulateItemVolumes;
        if (target != null)
            yield return target;
    }

    [HarmonyPrefix]
    private static void ShopPopulateItemVolumesPrefix(PunManager __instance, object[] __args)
    {
        // __args[0] is the spawn record list on v0.5.0 and absent on the older signature.
        ShopSpawnFlow.BeginVanillaPopulate(__args is { Length: > 0 } ? __args[0] : null);

        if (!Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer() || !SemiFunc.RunIsShop())
        {
            return;
        }

        PunManagerPatch.RunCustomizationStep(
            "prepare custom shop population",
            () => ShopSpawnFlow.PrepareBeforeVanillaPopulate(__instance));
    }

    [HarmonyPostfix]
    private static void ShopPopulateItemVolumesPostfix()
    {
        try
        {
            if (!Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer() || !SemiFunc.RunIsShop())
            {
                return;
            }

            PunManagerPatch.RunCustomizationStep("audit populated shop", ShopSpawnFlow.LogPostPopulateResults);
            PunManagerPatch.RunCustomizationStep(
                "finalize table stabilization",
                ShopTableItemPlacementController.FinalizePopulation);
            PunManagerPatch.RunCustomizationStep(
                "schedule cart overlap recheck",
                UpgradeStandSpawner.SchedulePostPopulateCartOverlapRecheck);
        }
        finally
        {
            ShopSpawnFlow.EndVanillaPopulate();
        }
    }
}

/// <summary>
/// Applies the table placement rules once a deferred spawn record is instantiated.
/// From v0.5.0 on, <c>SpawnShopItem</c> only records the spawn and
/// <c>PunManager.ItemSpawnApply</c> creates the object later from the level generator,
/// so the spawned item does not exist yet while the slot is being handled.
/// </summary>
[HarmonyPatch]
internal static class ItemSpawnApplyPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodInfo target = VanillaShopApi.ItemSpawnApply;
        if (target != null)
            yield return target;
    }

    [HarmonyPostfix]
    private static void ItemSpawnApplyPostfix(object[] __args)
    {
        if (!Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer() || !SemiFunc.RunIsShop())
        {
            return;
        }

        if (__args is not { Length: > 0 } || !VanillaShopApi.TryGetSpawnPosition(__args[0], out Vector3 position))
        {
            return;
        }

        PunManagerPatch.RunCustomizationStep(
            "place deferred table item",
            () => ShopTableItemPlacementController.NoteDeferredSpawnApplied(position));

        // Carts are recorded during population like everything else and only exist from
        // here on, so the stand's cart audit has to be told that something has appeared.
        UpgradeStandSpawner.NoteDeferredSpawnApplied();
    }
}

[HarmonyPatch(typeof(PunManager))]
internal static class PunManagerPatch
{
    [HarmonyPrefix]
    [HarmonyPatch("SpawnShopItem")]
    private static bool SpawnShopItemPrefix(PunManager __instance, ItemVolume itemVolume, List<Item> itemList, ref int spawnCount, bool isSecret, ref bool __result)
    {
        if (ShopSpawnFlow.IsCallingVanilla)
        {
            return true;
        }

        if (!Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer() || !SemiFunc.RunIsShop())
        {
            return true;
        }

        try
        {
            if (ShopSpawnFlow.TryHandleSpawnShopItem(__instance, itemVolume, itemList, ref spawnCount, isSecret, out bool result))
            {
                __result = result;
                return false;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError(
                $"[PunManagerPatch] Custom SpawnShopItem handling failed; using vanilla for this slot. {ex}");
            return true;
        }

        LogTableMultiSizeSpawnCandidate(itemVolume, itemList);

        return true;

    }


    [HarmonyPostfix]
    [HarmonyPatch("SpawnShopItem")]
    private static void SpawnShopItemPostfix(ItemVolume itemVolume, bool __result)
    {
        if (ShopSpawnFlow.IsCallingVanilla || !Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer() || !SemiFunc.RunIsShop())
        {
            return;
        }

        RunCustomizationStep(
            "record adaptive table spawn",
            () => ShopSpawnFlow.NoteSpawnShopItemResult(itemVolume, __result));
    }

    private static void LogTableMultiSizeSpawnCandidate(ItemVolume itemVolume, List<Item> itemList)
    {
        if (!Plugin.DebugLogs.Value || itemVolume == null || itemList == null)
            return;

        MoreStandsMultiSizeVolume marker = itemVolume.GetComponent<MoreStandsMultiSizeVolume>();
        if (marker == null || string.IsNullOrEmpty(marker.GroupId))
            return;

        Item selected = PredictVanillaSelectedItem(itemVolume, itemList);
        if (selected == null)
        {
            Plugin.Log.LogInfo(
                $"[MultiSizeSlot] Vanilla candidate missing: group={marker.GroupId}, " +
                $"slotVolume={itemVolume.itemVolume}, local={itemVolume.transform.localPosition}, " +
                $"world={itemVolume.transform.position}.");
            return;
        }

        Plugin.Log.LogInfo(
            $"[MultiSizeSlot] Vanilla candidate: group={marker.GroupId}, " +
            $"slotVolume={itemVolume.itemVolume}, item={ItemName(selected)}, " +
            $"itemVolume={selected.itemVolume}, local={itemVolume.transform.localPosition}, " +
            $"world={itemVolume.transform.position}, yaw={itemVolume.transform.eulerAngles.y:F1}.");
    }


    private static Item PredictVanillaSelectedItem(ItemVolume itemVolume, List<Item> itemList)
    {
        for (int i = itemList.Count - 1; i >= 0; i--)
        {
            Item item = itemList[i];
            if (item != null && item.itemVolume == itemVolume.itemVolume)
                return item;
        }

        return null;
    }


    private static string ItemName(Item item)
    {
        if (item == null)
            return "<null>";

        return string.IsNullOrWhiteSpace(item.itemName) ? item.name : item.itemName;
    }


    internal static void RunCustomizationStep(string stepName, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError(
                $"[PunManagerPatch] Failed to {stepName}; continuing vanilla shop flow. {ex}");
        }
    }

}
