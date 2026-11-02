using System.Collections.Generic;
using System.Reflection;
using MoreStandsForShops.Network;
using MoreStandsForShops.Rewriters;
using MoreStandsForShops.Spawners;
using MoreStandsForShops.Shop;
using MoreStandsForShops.Utilities;
using HarmonyLib;


namespace MoreStandsForShops.Patches;

/// <summary>
/// Runs the host shop customizations before vanilla collects the scene item volumes.
/// The target is resolved through <see cref="VanillaShopApi"/> because v0.5.0 added a
/// <c>ShopInitialize(List&lt;PunManager.ItemSpawn&gt;)</c> overload that holds the
/// implementation while the parameterless one became a wrapper the game no longer calls.
/// </summary>
[HarmonyPatch]
internal static class ShopInitializePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodInfo target = VanillaShopApi.ShopInitialize;
        if (target != null)
            yield return target;
    }

    [HarmonyPrefix]
    private static void ShopInitializePrefix(ShopManager __instance)
    {
        if (!SemiFunc.RunIsShop())
            return;

        if (StatsManager.instance == null)
            return;

        if (!Plugin.EnableMod.Value)
        {
            Plugin.Log.LogInfo("[ShopManagerPatch] Mod disabled by config; shop customizations skipped.");
            return;
        }

        if (SemiFunc.IsMultiplayer())
            ShopTableStabilizationCallbacks.BeginShopSession();

        bool isHostOrSingleplayer = SemiFunc.IsMasterClientOrSingleplayer();

        if (isHostOrSingleplayer)
        {
            ShopSpawnFlow.ResetForShop();
        }

        if (!isHostOrSingleplayer)
        {
            Plugin.Log.LogInfo("[ShopManagerPatch] Client detected; waiting for host shop layout.");
            ClientShopLayoutApplier.ApplyWhenReady();
            return;
        }

        Plugin.Log.LogInfo("[ShopManagerPatch] Running host shop initialization customizations...");

        if (SemiFunc.IsMultiplayer())
            ShopLayoutSync.Clear();

        // 1. Spawn additional upgrade stand
        ShopManagerPatch.RunCustomizationStep("UpgradeStandSpawner", () => UpgradeStandSpawner.TrySpawn(out _, configureItemVolumes: true));

        // 2. Spawn drone/crystal stand
        ShopManagerPatch.RunCustomizationStep("DroneCrystalStandSpawner", () => DroneCrystalStandSpawner.TrySpawn(out _, configureItemVolumes: true));

        // 3. Rewrite vanilla health shelf/table ItemVolumes before vanilla collects scene volumes.
        ShopManagerPatch.RunCustomizationStep("VanillaShelfTableRewriter", VanillaShelfTableRewriter.Apply);

        // 4. Override item counts in StatsManager
        ShopManagerPatch.RunCustomizationStep("ShopItemLimitPlanner", ShopItemLimitPlanner.ApplyConfiguredItemLimits);

        if (SemiFunc.IsMultiplayer())
            ShopLayoutSync.MarkReady();

        Plugin.Log.LogInfo("[ShopManagerPatch] Customization complete.");
    }
}

[HarmonyPatch(typeof(ShopManager))]
internal static class ShopManagerPatch
{

    internal static void RunCustomizationStep(string stepName, System.Action action)
    {
        try
        {
            action();
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogError($"[ShopManagerPatch] {stepName} failed; continuing vanilla shop initialization.\n{ex}");
        }
    }


    [HarmonyPrefix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch("GetAllItemsFromStatsManager")]
    private static void GetAllItemsFromStatsManagerPrefix(ShopManager __instance)
    {
        if (!Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer())
            return;

        RunCustomizationStep(
            "ShopItemLimitPlanner.GetAllItemsPrefix",
            ShopItemLimitPlanner.ApplyConfiguredItemLimits);
    }


    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch("GetAllItemsFromStatsManager")]
    private static void GetAllItemsFromStatsManagerPostfix(ShopManager __instance)
    {
        if (!Plugin.EnableMod.Value || !SemiFunc.IsMasterClientOrSingleplayer())
            return;

        RunCustomizationStep(
            "ShopPoolPlanner.GetAllItemsPostfix",
            () => ShopPoolPlanner.PreparePools(__instance));
        RunCustomizationStep(
            "ShopBudgetPlanner.GetAllItemsPostfix",
            () => ShopBudgetPlanner.ApplyConfiguredBudgets(__instance));
    }

}
