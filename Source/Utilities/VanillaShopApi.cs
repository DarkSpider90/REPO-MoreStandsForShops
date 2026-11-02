using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MoreStandsForShops.Utilities;

/// <summary>
/// Resolves the vanilla shop population members the mod hooks into.
///
/// R.E.P.O. v0.5.0 turned the shop population entry points into overload pairs and
/// defers the actual instantiation: <c>ShopInitialize()</c> and
/// <c>ShopPopulateItemVolumes()</c> now forward to variants that take a
/// <c>List&lt;PunManager.ItemSpawn&gt;</c>, <c>SpawnShopItem</c> gained that list as a
/// fifth parameter, and when the list is present it only records
/// <c>{prefab, position, rotation}</c> for <c>PunManager.ItemSpawnApply</c> to spawn
/// later. <c>PunManager.ItemSpawn</c> is a private nested struct, so the overloads
/// cannot be named in C# and are resolved here instead of through patch attributes.
/// </summary>
internal static class VanillaShopApi
{
    private const float PositionMatchSqrDistance = 0.0001f;

    static VanillaShopApi()
    {
        ShopInitialize = ResolveWidestOverload(typeof(ShopManager), "ShopInitialize");
        ShopPopulateItemVolumes = ResolveWidestOverload(typeof(PunManager), "ShopPopulateItemVolumes");
        SpawnShopItem = ResolveWidestOverload(typeof(PunManager), "SpawnShopItem");
        ItemSpawnApply = ResolveWidestOverload(typeof(PunManager), "ItemSpawnApply");

        SpawnShopItemParameterCount = SpawnShopItem?.GetParameters().Length ?? 0;

        ParameterInfo[] applyParameters = ItemSpawnApply?.GetParameters();
        if (applyParameters != null && applyParameters.Length == 1)
            ItemSpawnPositionField = AccessTools.Field(applyParameters[0].ParameterType, "position");
    }

    /// <summary>The <c>ShopManager</c> overload that performs the initialization.</summary>
    internal static MethodInfo ShopInitialize { get; }

    /// <summary>The <c>PunManager</c> overload that performs the population.</summary>
    internal static MethodInfo ShopPopulateItemVolumes { get; }

    internal static MethodInfo SpawnShopItem { get; }

    /// <summary>Present from v0.5.0 on, where it performs the deferred instantiation.</summary>
    internal static MethodInfo ItemSpawnApply { get; }

    private static FieldInfo ItemSpawnPositionField { get; }

    private static int SpawnShopItemParameterCount { get; }

    /// <summary>True when vanilla threads a spawn record list through <c>SpawnShopItem</c>.</summary>
    internal static bool SpawnShopItemTakesSpawnList => SpawnShopItemParameterCount >= 5;

    internal static void LogResolvedMembers()
    {
        if (ShopInitialize == null)
            Plugin.Log.LogError("[VanillaShopApi] ShopManager.ShopInitialize was not found; shop customizations are inactive.");

        if (ShopPopulateItemVolumes == null)
            Plugin.Log.LogError("[VanillaShopApi] PunManager.ShopPopulateItemVolumes was not found; shop stock customizations are inactive.");

        if (SpawnShopItem == null)
            Plugin.Log.LogError("[VanillaShopApi] PunManager.SpawnShopItem was not found; controlled shelves cannot place items.");

        if (ItemSpawnApply != null && ItemSpawnPositionField == null)
        {
            Plugin.Log.LogError(
                "[VanillaShopApi] PunManager.ItemSpawn has no \"position\" field; deferred table item " +
                "placement is inactive.");
        }

        if (!Plugin.DebugLogs.Value)
            return;

        Plugin.Log.LogInfo(
            $"[VanillaShopApi] Resolved shop API: ShopInitialize={Describe(ShopInitialize)}, " +
            $"ShopPopulateItemVolumes={Describe(ShopPopulateItemVolumes)}, " +
            $"SpawnShopItem={Describe(SpawnShopItem)}, ItemSpawnApply={Describe(ItemSpawnApply)}, " +
            $"deferredSpawns={SpawnShopItemTakesSpawnList}.");
    }

    /// <summary>
    /// Calls vanilla <c>SpawnShopItem</c>, forwarding the spawn record list when the
    /// running game expects one.
    /// </summary>
    internal static bool InvokeSpawnShopItem(
        PunManager punManager,
        ItemVolume itemVolume,
        List<Item> itemList,
        bool isSecret,
        object spawnList)
    {
        if (SpawnShopItem == null)
            return false;

        object[] args = SpawnShopItemTakesSpawnList
            ? new object[] { itemVolume, itemList, 0, isSecret, spawnList }
            : new object[] { itemVolume, itemList, 0, isSecret };

        return (bool)SpawnShopItem.Invoke(punManager, args);
    }

    /// <summary>Reads the world position out of a boxed <c>PunManager.ItemSpawn</c>.</summary>
    internal static bool TryGetSpawnPosition(object itemSpawn, out Vector3 position)
    {
        position = Vector3.zero;
        if (itemSpawn == null || ItemSpawnPositionField == null)
            return false;

        object value = ItemSpawnPositionField.GetValue(itemSpawn);
        if (value is not Vector3 spawnPosition)
            return false;

        position = spawnPosition;
        return true;
    }

    internal static bool IsSamePosition(Vector3 left, Vector3 right)
    {
        return Vector3.SqrMagnitude(left - right) <= PositionMatchSqrDistance;
    }

    /// <summary>
    /// Picks the overload that carries the implementation. Vanilla keeps the historical
    /// signature as a thin wrapper around the widest one, so the widest overload is the
    /// method worth hooking and resolving it by arity keeps the mod working on the
    /// pre-v0.5.0 signatures as well.
    /// </summary>
    private static MethodInfo ResolveWidestOverload(Type type, string name)
    {
        try
        {
            return AccessTools.GetDeclaredMethods(type)
                .Where(method => method != null && !method.IsStatic && method.Name == name)
                .OrderByDescending(method => method.GetParameters().Length)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[VanillaShopApi] Failed to resolve {type.Name}.{name}: {ex}");
            return null;
        }
    }

    private static string Describe(MethodInfo method)
    {
        if (method == null)
            return "<missing>";

        return $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})";
    }
}
