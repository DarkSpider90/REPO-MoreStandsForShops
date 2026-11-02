using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace MoreStandsForShops.Utilities;

/// <summary>
/// Soft bridge to REPOLib's item registry.
///
/// R.E.P.O. v0.5.0 made <c>StatsManager.LoadItemsFromFolder()</c> clear
/// <c>itemDictionary</c> before refilling it from <c>Resources</c>, which the previous
/// build did not do. Every shop path reads that dictionary - vanilla's own pool building,
/// pricing and purchase tracking included - so a modded item that is missing from it
/// cannot reach the shop even though it still spawns fine through a debug or admin
/// command. REPOLib keeps its own list of the items it registered, so the gap can be
/// closed by handing those items back to the game through REPOLib's own extension
/// method, which also keeps the per-item stat dictionaries consistent.
///
/// Everything here is reflection so the mod keeps working with no REPOLib installed and
/// does not break when REPOLib changes its internals.
/// </summary>
internal static class RepoLibCatalog
{
    private const string ItemsTypeName = "REPOLib.Modules.Items";
    private const string ExtensionsTypeName = "REPOLib.Extensions.StatsManagerExtensions";

    private static bool resolved;
    private static PropertyInfo registeredItemsProperty;
    private static MethodInfo addItemMethod;
    private static bool reportedResolveFailure;

    // Vanilla wipes the dictionary on every run start, so the same items are restored over
    // and over. Only the first restore of a given item is worth a warning.
    private static readonly HashSet<string> reportedRestores = new(StringComparer.Ordinal);

    internal static bool IsAvailable
    {
        get
        {
            Resolve();
            return registeredItemsProperty != null && addItemMethod != null;
        }
    }

    /// <summary>
    /// Re-adds every item REPOLib registered that is no longer in
    /// <c>StatsManager.itemDictionary</c>. Returns how many were restored.
    /// </summary>
    internal static int RestoreMissingItems()
    {
        Resolve();

        StatsManager statsManager = StatsManager.instance;
        if (statsManager?.itemDictionary == null || registeredItemsProperty == null || addItemMethod == null)
            return 0;

        IEnumerable registeredItems;
        try
        {
            registeredItems = registeredItemsProperty.GetValue(null) as IEnumerable;
        }
        catch (Exception ex)
        {
            ReportResolveFailure($"reading {ItemsTypeName}.RegisteredItems failed. {ex.GetType().Name}: {ex.Message}");
            return 0;
        }

        if (registeredItems == null)
            return 0;

        var restored = new List<string>();
        foreach (object entry in registeredItems)
        {
            if (entry is not Item item || item == null)
                continue;

            string key = item.name;
            if (string.IsNullOrWhiteSpace(key) || statsManager.itemDictionary.ContainsKey(key))
                continue;

            try
            {
                addItemMethod.Invoke(null, new object[] { statsManager, item });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(
                    $"[RepoLibCatalog] Could not restore modded item '{key}' into StatsManager. " +
                    $"{ex.GetType().Name}: {ex.Message}");
                continue;
            }

            if (statsManager.itemDictionary.ContainsKey(key))
                restored.Add(DescribeItem(item));
        }

        if (restored.Count > 0)
        {
            bool firstTime = false;
            foreach (string entry in restored)
                firstTime |= reportedRestores.Add(entry);

            string message =
                $"[RepoLibCatalog] Restored {restored.Count} modded item(s) that REPOLib registered but that " +
                $"were missing from StatsManager.itemDictionary: {string.Join(", ", restored)}. " +
                "Without them the shop cannot stock that content and purchased copies are lost on level load.";

            if (firstTime)
                Plugin.Log.LogWarning(message);
            else if (Plugin.DebugLogs?.Value == true)
                Plugin.Log.LogInfo(message);
        }
        else if (Plugin.DebugLogs?.Value == true && IsAvailable)
        {
            Plugin.Log.LogInfo("[RepoLibCatalog] Every REPOLib item is present in StatsManager.itemDictionary.");
        }

        return restored.Count;
    }

    private static void Resolve()
    {
        if (resolved)
            return;

        resolved = true;

        Type itemsType = AccessTools.TypeByName(ItemsTypeName);
        Type extensionsType = AccessTools.TypeByName(ExtensionsTypeName);

        if (itemsType == null || extensionsType == null)
        {
            // No REPOLib installed; nothing to bridge.
            return;
        }

        registeredItemsProperty = AccessTools.Property(itemsType, "RegisteredItems");
        addItemMethod = AccessTools.Method(extensionsType, "AddItem", new[] { typeof(StatsManager), typeof(Item) });

        if (registeredItemsProperty == null || addItemMethod == null)
        {
            ReportResolveFailure(
                $"RegisteredItems={(registeredItemsProperty != null ? "found" : "missing")}, " +
                $"AddItem={(addItemMethod != null ? "found" : "missing")}");
            return;
        }

        if (Plugin.DebugLogs?.Value == true)
            Plugin.Log.LogInfo("[RepoLibCatalog] REPOLib item registry resolved.");
    }

    private static void ReportResolveFailure(string detail)
    {
        if (reportedResolveFailure)
            return;

        reportedResolveFailure = true;
        Plugin.Log.LogWarning(
            "[RepoLibCatalog] REPOLib is installed but its item registry could not be read, so modded items " +
            $"the game drops from StatsManager cannot be restored. {detail}");
    }

    private static string DescribeItem(Item item)
    {
        string displayName = string.IsNullOrWhiteSpace(item.itemName) ? item.name : item.itemName;
        return $"{displayName} ({item.itemType})";
    }
}
