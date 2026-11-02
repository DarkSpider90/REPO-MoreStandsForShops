using MoreStandsForShops.Truck;
using MoreStandsForShops.Utilities;
using HarmonyLib;

namespace MoreStandsForShops.Patches;

/// <summary>
/// Puts modded items back into <c>StatsManager.itemDictionary</c> at the two points where
/// R.E.P.O. v0.5.0 loses them.
///
/// <c>StatsManager.LoadItemsFromFolder()</c> now clears the dictionary before refilling it
/// from <c>Resources</c>, and REPOLib only restores its own items in a postfix on
/// <c>StatsManager.RunStartStats()</c>. Anything that reads the dictionary in between sees
/// an incomplete catalogue. <c>ItemManager.GetPurchasedItems()</c> is one such reader, and
/// it silently drops every purchased item it cannot look up - so an item bought in the shop
/// never arrives at the truck and the player loses what they paid for.
/// </summary>
// Harmony skips a class that carries no [HarmonyPatch] attribute of its own, even when
// its methods are annotated, so the bare attribute here is what makes the patches below
// apply at all.
[HarmonyPatch]
internal static class ItemDictionaryRestorePatch
{
    /// <summary>
    /// Refuses a rebuild of the item dictionary that the game did not ask for.
    ///
    /// <c>RunStartStats</c> is the only vanilla caller. A mod that calls the method again
    /// mid-run - on every level load, as at least one spawn-control mod does - wipes every
    /// modded item out of the dictionary and refills it from <c>Resources</c>, which holds
    /// vanilla assets only. Putting the items back afterwards is not enough, because
    /// everything the game had already derived from that dictionary is left pointing at the
    /// catalogue as it was. Not emptying it in the first place is.
    /// </summary>
    [HarmonyPatch(typeof(StatsManager), "LoadItemsFromFolder")]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static bool LoadItemsFromFolderPrefix(StatsManager __instance)
    {
        if (Plugin.EnableMod?.Value == false || !Plugin.KeepItemDictionaryIntact.Value)
            return true;

        // The first build has nothing to lose, and the game's own rebuild has to go through.
        if (__instance?.itemDictionary == null || __instance.itemDictionary.Count == 0)
            return true;

        if (ItemDictionaryGuard.IsVanillaRunStartRebuild())
            return true;

        // Only refuse a rebuild whose requester is actually identified. Failing to recognise
        // the caller must leave the game's own behaviour alone, never block it.
        string requester = ItemDictionaryGuard.DescribeRequester();
        if (requester == null)
        {
            if (Plugin.DebugLogs.Value)
            {
                Plugin.Log.LogInfo(
                    "[ItemDictionary] A rebuild was requested by something the stack does not name - a " +
                    "UnityEvent wired up in a scene looks like this - so it was allowed through and the " +
                    "modded items were put back afterwards.");
            }

            return true;
        }

        if (ItemDictionaryGuard.ShouldReport(requester))
        {
            Plugin.Log.LogWarning(
                $"[ItemDictionary] {requester} asked the game to rebuild StatsManager.itemDictionary " +
                "mid-run. Since v0.5.0 that empties the dictionary and refills it from Resources, which " +
                "holds vanilla items only, so modded items bought in the shop stop arriving. The rebuild " +
                "was skipped and the catalogue left as it was.");
        }
        else if (Plugin.DebugLogs.Value)
        {
            Plugin.Log.LogInfo($"[ItemDictionary] Skipped another rebuild requested by {requester}.");
        }

        return false;
    }

    [HarmonyPatch(typeof(StatsManager), "LoadItemsFromFolder")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.First)]
    private static void LoadItemsFromFolderPostfix()
    {
        if (Plugin.EnableMod?.Value != false)
            RepoLibCatalog.RestoreMissingItems();
    }

    [HarmonyPatch(typeof(ItemManager), "GetPurchasedItems")]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void GetPurchasedItemsPrefix()
    {
        if (Plugin.EnableMod?.Value == false)
            return;

        RepoLibCatalog.RestoreMissingItems();

        // The delivery list is built from this method's own clamp against Item.maxAmount, so
        // the cap has to be lifted before it runs, not after.
        PurchaseDeliveryLimits.LiftCapsForOwedCopies();
    }
}
