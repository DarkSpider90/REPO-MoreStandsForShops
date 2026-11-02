using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MoreStandsForShops.Truck;

namespace MoreStandsForShops.Patches;

/// <summary>
/// Gives the truck enough places before the purchased items are handed over.
///
/// v0.5.0 moved the implementation into a
/// <c>TruckPopulateItemVolumes(List&lt;PunManager.ItemSpawn&gt;)</c> overload whose parameter
/// type is a private nested struct and cannot be named in C#, so the target is resolved by
/// arity instead of through a patch attribute.
/// </summary>
[HarmonyPatch]
internal static class TruckPopulateItemVolumesPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodInfo target = AccessTools
            .GetDeclaredMethods(typeof(PunManager))
            .Where(method => method is { IsStatic: false, Name: "TruckPopulateItemVolumes" })
            .OrderByDescending(method => method.GetParameters().Length)
            .FirstOrDefault();

        if (target != null)
            yield return target;
    }

    // First among the prefixes. Other mods replace this delivery wholesale from a prefix of
    // their own and empty the purchase list as they go, so the places have to be in place
    // before any of them runs.
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void TruckPopulateItemVolumesPrefix()
    {
        PunManagerPatch.RunCustomizationStep(
            "make room in the truck for every purchased item",
            TruckDeliverySlots.EnsureEveryPurchasedItemHasAPlace);
    }
}

/// <summary>
/// Watches the step that decides which items in the truck count as handed over.
///
/// <c>ShopManager.ShopCheck</c> re-runs every basket entry's room check and removes the ones
/// that do not report themselves inside the extraction point. Pulling an item back out of the
/// truck before the tube comes down is the ordinary way that happens, so this only writes to
/// the log, and only when debug logging is on; it exists so a purchase that vanishes can be
/// traced to the step that dropped it instead of being guessed at.
/// </summary>
[HarmonyPatch(typeof(ShopManager), "ShopCheck")]
internal static class ShopCheckAuditPatch
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void ShopCheckPrefix()
    {
        if (!Plugin.DebugLogs.Value)
            return;

        PunManagerPatch.RunCustomizationStep("remember the basket before the shop prunes it", () =>
        {
            ShopCheckoutAudit.LogShoppingList("basket at the tube");
            ShopCheckoutAudit.ReportUnregisteredItemsInTruck();
            ShopCheckoutAudit.RememberBasketBeforeCheck();
        });
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void ShopCheckPostfix()
    {
        if (!Plugin.DebugLogs.Value)
            return;

        PunManagerPatch.RunCustomizationStep(
            "report what the shop dropped from the basket", ShopCheckoutAudit.ReportBasketPruning);
    }
}

/// <summary>
/// Records what the shop checkout registered, so a purchased item that never reaches the
/// truck can be traced to the step that lost it. Debug logging only.
/// </summary>
[HarmonyPatch(typeof(ExtractionPoint))]
internal static class ShopCheckoutAuditPatch
{
    [HarmonyPatch("DestroyAllPhysObjectsInShoppingList")]
    [HarmonyPrefix]
    private static void DestroyAllPrefix()
    {
        PunManagerPatch.RunCustomizationStep(
            "audit the shop checkout", () => ShopCheckoutAudit.LogShoppingList("checkout"));
    }

    [HarmonyPatch("DestroyAllPhysObjectsInShoppingList")]
    [HarmonyPostfix]
    private static void DestroyAllPostfix()
    {
        PunManagerPatch.RunCustomizationStep(
            "audit the purchase ledger", () => ShopCheckoutAudit.LogPurchaseLedger("checkout"));
    }

    [HarmonyPatch("DestroyTheFirstPhysObjectsInShopList")]
    [HarmonyPrefix]
    private static void DestroyFirstPrefix()
    {
        PunManagerPatch.RunCustomizationStep(
            "audit the partial shop checkout",
            () => ShopCheckoutAudit.LogShoppingList("partial checkout"));
    }

    [HarmonyPatch("DestroyTheFirstPhysObjectsInShopList")]
    [HarmonyPostfix]
    private static void DestroyFirstPostfix()
    {
        PunManagerPatch.RunCustomizationStep(
            "audit the purchase ledger after a partial checkout",
            () => ShopCheckoutAudit.LogPurchaseLedger("partial checkout"));
    }
}
