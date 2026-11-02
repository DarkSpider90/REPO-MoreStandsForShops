using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace MoreStandsForShops.Truck;

/// <summary>
/// Records what the shop checkout accepted and what it quietly threw away.
///
/// A purchase only reaches the truck if it survives four steps, and three of them drop an
/// item without a word:
///
/// 1. <c>ItemAttributes.ShopInTruckLogic</c> adds the item to <c>ShopManager.shoppingList</c>
///    while <c>roomVolumeCheck.CurrentRooms</c> holds a room flagged <c>Extraction</c>. An
///    item whose room check finds nothing is never added at all.
/// 2. <c>ShopManager.ShopCheck</c>, which runs the moment the tube slams down, calls
///    <c>roomVolumeCheck.CheckSet()</c> on every entry and <b>removes</b> each one whose
///    <c>inExtractionPoint</c> came back false. That check is a <c>Physics.OverlapBox</c>
///    sized from <c>currentSize</c> (or the transform's scale) and filtered by the component's
///    own <c>Mask</c>, so a prefab whose room check is wired differently from vanilla's fails
///    here and is dropped from the basket without a log line, without being charged for and
///    without being delivered.
/// 3. <c>ExtractionPoint.DestroyAllPhysObjectsInShoppingList</c> skips any entry that is
///    already destroyed, carries no <c>PhysGrabObject</c>, or costs more than the money left.
/// 4. Only what survives all that becomes a <c>StatsManager.itemsPurchased</c> entry, and only
///    those are rebuilt into the truck on the next level.
///
/// Everything here is read-only; it just makes those three silent drops visible.
/// </summary>
internal static class ShopCheckoutAudit
{
    private static readonly FieldInfo ShoppingListField = AccessTools.Field(typeof(ShopManager), "shoppingList");
    private static readonly FieldInfo RoomVolumeCheckField = AccessTools.Field(typeof(ItemAttributes), "roomVolumeCheck");
    private static readonly FieldInfo BlockExtractionField = AccessTools.Field(typeof(ItemAttributes), "blockExtraction");
    private static readonly FieldInfo InStartRoomField = AccessTools.Field(typeof(ItemAttributes), "inStartRoom");
    private static readonly FieldInfo InExtractionPointField = AccessTools.Field(typeof(RoomVolumeCheck), "inExtractionPoint");
    private static readonly FieldInfo InTruckField = AccessTools.Field(typeof(RoomVolumeCheck), "inTruck");
    private static readonly FieldInfo MaskField = AccessTools.Field(typeof(RoomVolumeCheck), "Mask");

    private static readonly List<ItemAttributes> BasketBeforeCheck = new();
    private static readonly StringBuilder Report = new();

    /// <summary>Remembers the basket before <c>ShopCheck</c> is allowed to prune it.</summary>
    internal static void RememberBasketBeforeCheck()
    {
        BasketBeforeCheck.Clear();

        if (!SemiFunc.IsMasterClientOrSingleplayer() || !TryGetShoppingList(out List<ItemAttributes> shoppingList))
            return;

        BasketBeforeCheck.AddRange(shoppingList);
    }

    /// <summary>
    /// Names every item <c>ShopCheck</c> removed from the basket, with the room-check state
    /// that decided it. Those items are not charged for and never reach the truck.
    /// </summary>
    internal static void ReportBasketPruning()
    {
        if (BasketBeforeCheck.Count == 0 || !TryGetShoppingList(out List<ItemAttributes> shoppingList))
            return;

        foreach (ItemAttributes attributes in BasketBeforeCheck)
        {
            if (shoppingList.Contains(attributes))
                continue;

            // Ordinary when somebody lifted the item back out of the truck, so this is a note,
            // not a complaint.
            Plugin.Log.LogInfo(
                $"[ShopCheckout] {Describe(attributes)} left the basket at the room check, so it is " +
                $"neither charged for nor delivered. {DescribeRoomCheck(attributes)}");
        }

        Plugin.Log.LogInfo(
            $"[ShopCheckout] Basket after the room check: {shoppingList.Count} of " +
            $"{BasketBeforeCheck.Count} item(s) kept.");

        BasketBeforeCheck.Clear();
    }

    /// <summary>
    /// Names every shop item sitting in the truck or the extraction point that the shop never
    /// registered as a purchase. Those are the ones a player pays attention to and loses.
    /// </summary>
    internal static void ReportUnregisteredItemsInTruck()
    {
        if (!Plugin.DebugLogs.Value || !SemiFunc.IsMasterClientOrSingleplayer())
            return;

        if (!TryGetShoppingList(out List<ItemAttributes> shoppingList))
            return;

        foreach (ItemAttributes attributes in Object.FindObjectsByType<ItemAttributes>(FindObjectsSortMode.None))
        {
            if (attributes == null || shoppingList.Contains(attributes))
                continue;

            RoomVolumeCheck roomCheck = ReadRoomVolumeCheck(attributes);
            if (roomCheck == null || (!ReadBool(InTruckField, roomCheck) && !ReadBool(InExtractionPointField, roomCheck)))
                continue;

            Plugin.Log.LogInfo(
                $"[ShopCheckout] {Describe(attributes)} is standing in the truck but is not in the basket, " +
                $"so the checkout will not pay for it. {DescribeRoomCheck(attributes)}");
        }
    }

    /// <summary>Logs the items the checkout is about to pay for.</summary>
    internal static void LogShoppingList(string stage)
    {
        if (!Plugin.DebugLogs.Value || !SemiFunc.IsMasterClientOrSingleplayer())
            return;

        if (!TryGetShoppingList(out List<ItemAttributes> shoppingList))
        {
            Plugin.Log.LogWarning(
                "[ShopCheckout] ShopManager.shoppingList could not be read, so the purchase audit is blank.");
            return;
        }

        Report.Clear();
        Report.Append("[ShopCheckout] ").Append(stage).Append(": ").Append(shoppingList.Count)
              .Append(" item(s) in the basket");

        if (shoppingList.Count == 0)
        {
            Report.Append('.');
        }
        else
        {
            Report.Append(" -");
            for (int i = 0; i < shoppingList.Count; i++)
            {
                Report.Append(i > 0 ? ", " : " ").Append(Describe(shoppingList[i]));
            }

            Report.Append('.');
        }

        Plugin.Log.LogInfo(Report.ToString());
    }

    /// <summary>Logs what the checkout left behind in the purchase ledger.</summary>
    internal static void LogPurchaseLedger(string stage)
    {
        if (!Plugin.DebugLogs.Value || !SemiFunc.IsMasterClientOrSingleplayer())
            return;

        StatsManager statsManager = StatsManager.instance;
        if (statsManager?.itemsPurchased == null)
            return;

        Report.Clear();
        Report.Append("[ShopCheckout] ").Append(stage).Append(" ledger:");

        bool any = false;
        foreach (KeyValuePair<string, int> entry in statsManager.itemsPurchased)
        {
            if (entry.Value <= 0)
                continue;

            any = true;
            bool known = statsManager.itemDictionary != null && statsManager.itemDictionary.ContainsKey(entry.Key);
            Report.Append(' ').Append(entry.Key).Append(" x").Append(entry.Value);
            if (!known)
                Report.Append("(MISSING FROM ITEM DICTIONARY)");
        }

        if (!any)
            Report.Append(" nothing awaiting delivery.");

        Plugin.Log.LogInfo(Report.ToString());
    }

    private static bool TryGetShoppingList(out List<ItemAttributes> shoppingList)
    {
        shoppingList = ShoppingListField?.GetValue(ShopManager.instance) as List<ItemAttributes>;
        return shoppingList != null;
    }

    private static string Describe(ItemAttributes attributes)
    {
        if (attributes == null)
            return "<destroyed item>";

        Item item = attributes.item;
        if (item == null)
            return attributes.name;

        string name = string.IsNullOrWhiteSpace(item.itemName) ? item.name : item.itemName;
        return $"{name} (key=\"{item.name}\", {item.itemType}/{item.itemVolume})";
    }

    /// <summary>
    /// The state vanilla uses to decide whether an item counts as handed over. A modded prefab
    /// that reports no rooms here is one whose <c>RoomVolumeCheck</c> is wired differently from
    /// the vanilla item it was copied from.
    /// </summary>
    private static string DescribeRoomCheck(ItemAttributes attributes)
    {
        if (attributes == null)
            return "The item is already destroyed.";

        RoomVolumeCheck roomCheck = ReadRoomVolumeCheck(attributes);
        if (roomCheck == null)
            return "It carries no RoomVolumeCheck, so the shop can never see it in the extraction point.";

        int rooms = roomCheck.CurrentRooms?.Count ?? -1;
        string mask = MaskField?.GetValue(roomCheck) is LayerMask layerMask
            ? layerMask.value.ToString()
            : "<unreadable>";

        return $"rooms={rooms}, inExtractionPoint={ReadBool(InExtractionPointField, roomCheck)}, " +
               $"inTruck={ReadBool(InTruckField, roomCheck)}, mask={mask}, " +
               $"checkSize={roomCheck.currentSize}, checkOffset={roomCheck.CheckPosition}, " +
               $"scale={attributes.transform.localScale}, " +
               $"blockExtraction={ReadBool(BlockExtractionField, attributes)}, " +
               $"inStartRoom={ReadBool(InStartRoomField, attributes)}.";
    }

    private static RoomVolumeCheck ReadRoomVolumeCheck(ItemAttributes attributes)
    {
        return RoomVolumeCheckField?.GetValue(attributes) as RoomVolumeCheck
               ?? attributes.GetComponent<RoomVolumeCheck>();
    }

    private static bool ReadBool(FieldInfo field, object target)
    {
        return field?.GetValue(target) is true;
    }
}
