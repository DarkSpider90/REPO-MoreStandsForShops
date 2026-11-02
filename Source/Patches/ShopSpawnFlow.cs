using System.Collections.Generic;
using System.Linq;
using MoreStandsForShops.Shop;
using MoreStandsForShops.Spawners;
using MoreStandsForShops.Utilities;

namespace MoreStandsForShops.Patches;

internal static class ShopSpawnFlow
{
    internal static bool IsCallingVanilla => VanillaShopItemSpawner.IsCallingVanilla;

    /// <summary>
    /// The spawn record list vanilla is currently populating, boxed because
    /// <c>PunManager.ItemSpawn</c> is a private nested type. Null on the pre-v0.5.0
    /// signature and whenever vanilla instantiates items immediately.
    /// </summary>
    internal static object CurrentSpawnList { get; private set; }

    /// <summary>
    /// True while vanilla only records spawns for <c>PunManager.ItemSpawnApply</c> to
    /// instantiate later, so no spawned object exists yet when a slot is handled.
    /// </summary>
    internal static bool IsSpawnDeferred => CurrentSpawnList != null;

    internal static void BeginVanillaPopulate(object spawnList)
    {
        CurrentSpawnList = spawnList;
    }

    internal static void EndVanillaPopulate()
    {
        CurrentSpawnList = null;
    }

    internal static void ResetForShop()
    {
        EndVanillaPopulate();
        ShopSceneCache.Rebuild();
        ShelfSpawnController.ResetForShop();
        MultiSizeSlotController.ResetForShop();
        ShopTableItemPlacementController.ResetForShop();
        UpgradeStandSpawner.ResetForShop();
    }


    internal static void PrepareBeforeVanillaPopulate(PunManager punManager)
    {
        ShopPoolPlanner.FillAdaptiveTableCapacity(ShopManager.instance);
        ShelfSpawnController.PrepareVolumesForPopulate(punManager);
        ShopBudgetPlanner.ApplyFillAllShopSlotBudget(ShopManager.instance);
    }


    internal static bool TryHandleSpawnShopItem(
        PunManager punManager,
        ItemVolume itemVolume,
        List<Item> itemList,
        ref int spawnCount,
        bool isSecret,
        out bool result)
    {
        if (ShelfSpawnController.TryHandleSpawnShopItem(
                punManager,
                itemVolume,
                itemList,
                ref spawnCount,
                isSecret,
                out result))
        {
            return true;
        }

        if (MultiSizeSlotController.TrySkipHandledSlot(itemVolume, out result))
        {
            return true;
        }

        return false;
    }


    internal static void NoteSpawnShopItemResult(ItemVolume itemVolume, bool spawned)
    {
        MultiSizeSlotController.NoteSpawnResult(itemVolume, spawned);
        ShopTableItemPlacementController.NoteSpawn(itemVolume, spawned, IsSpawnDeferred);
    }


    internal static void LogPostPopulateResults()
    {
        ShopManager shopManager = ShopManager.instance;
        if (shopManager == null)
            return;

        LogRemainingPool("standard", shopManager.potentialItems);
        LogRemainingPool("upgrades", shopManager.potentialItemUpgrades);
        LogRemainingPool("health", shopManager.potentialItemHealthPacks);
    }


    private static void LogRemainingPool(string poolName, List<Item> pool)
    {
        int remaining = pool?.Count ?? 0;
        if (remaining == 0)
        {
            if (Plugin.DebugLogs.Value)
                Plugin.Log.LogInfo($"[ShopSpawnAudit] {poolName} pool fully placed.");
            return;
        }

        string byVolume = string.Join(", ", pool
            .Where(item => item != null)
            .GroupBy(item => item.itemVolume)
            .OrderBy(group => (int)group.Key)
            .Select(group => $"{group.Key}={group.Count()}"));

        Plugin.Log.LogWarning(
            $"[ShopSpawnAudit] {remaining} configured {poolName} item(s) had no compatible free display place. " +
            $"Remaining by volume: {byVolume}.");
    }

}
