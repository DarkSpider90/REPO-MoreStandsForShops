using System;
using System.Collections.Generic;
using System.Linq;
using MoreStandsForShops.Shop;

namespace MoreStandsForShops.Utilities;

/// <summary>
/// Describes what <c>StatsManager.itemDictionary</c> actually holds at the two moments the
/// mod reads it: when the per-item config entries are bound and when the shop pools are
/// rebuilt. Those two counts have been observed to disagree, and an item that is absent,
/// unloaded or carries an item type the mod has no category for silently never reaches a
/// shelf, so the dump names each entry instead of leaving a bare number behind.
/// </summary>
internal static class ShopCatalogDiagnostics
{
    // The per-entry dump and the uncategorized warning describe the catalogue, which does
    // not change between shops, so they are written once per stage instead of every shop.
    private static readonly HashSet<string> detailedStages = new(StringComparer.Ordinal);

    internal static void Reset()
    {
        detailedStages.Clear();
    }

    internal static void DumpItemDictionary(string stage)
    {
        var itemDictionary = StatsManager.instance?.itemDictionary;
        if (itemDictionary == null)
        {
            Plugin.Log.LogWarning($"[ShopCatalog] {stage}: StatsManager.itemDictionary is null.");
            return;
        }

        var lines = new List<string>(itemDictionary.Count);
        var uncategorized = new List<string>();
        int usable = 0;
        int unusable = 0;

        foreach (KeyValuePair<string, Item> pair in itemDictionary)
        {
            Item item = pair.Value;
            if (item == null)
            {
                unusable++;
                lines.Add($"{pair.Key} -> entry is null or already destroyed");
                continue;
            }

            usable++;

            string category = ShopStockCatalog.TryGetConfigKeys(item, out string countKey, out _)
                ? countKey
                : "<no category>";

            if (category == "<no category>")
                uncategorized.Add($"{Describe(item)} [{item.itemType}]");

            lines.Add(
                $"{pair.Key} | display={item.itemName} | type={item.itemType} | volume={item.itemVolume} | " +
                $"secretShop={item.itemSecretShopType} | disabled={item.disabled} | minPlayers={item.minPlayerCount} | " +
                $"maxInShop={item.maxAmountInShop} | prefab={DescribePrefab(item)} | category={category}");
        }

        Plugin.Log.LogInfo(
            $"[ShopCatalog] {stage}: entries={itemDictionary.Count}, usable={usable}, unusable={unusable}, " +
            $"withoutCategory={uncategorized.Count}.");

        bool firstTimeForStage = detailedStages.Add(stage);

        if (uncategorized.Count > 0 && firstTimeForStage)
        {
            // Unconditional: these items are the ones that quietly disappear from the shop.
            Plugin.Log.LogWarning(
                $"[ShopCatalog] {stage}: {uncategorized.Count} registered item(s) have an item type this mod has " +
                $"no category for, so its own pools can never select them: {string.Join(", ", uncategorized)}. " +
                "Vanilla's placement for them is preserved instead.");
        }

        if (Plugin.DebugLogs?.Value != true || !firstTimeForStage)
            return;

        foreach (string line in lines.OrderBy(line => line, StringComparer.Ordinal))
            Plugin.Log.LogInfo($"[ShopCatalog]   {line}");
    }

    private static string Describe(Item item)
    {
        return string.IsNullOrWhiteSpace(item.itemName) ? item.name : item.itemName;
    }

    private static string DescribePrefab(Item item)
    {
        try
        {
            return item.prefab?.ResourcePath ?? "<none>";
        }
        catch (Exception ex)
        {
            return $"<unreadable: {ex.GetType().Name}>";
        }
    }
}
