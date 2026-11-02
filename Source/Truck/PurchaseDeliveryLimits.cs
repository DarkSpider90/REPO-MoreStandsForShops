using System;
using System.Collections.Generic;

namespace MoreStandsForShops.Truck;

/// <summary>
/// Makes sure the game hands over every copy the group paid for.
///
/// <c>ItemManager.GetPurchasedItems</c> builds the delivery list like this:
///
/// <code>int amount = Mathf.Clamp(count, 0, itemDictionary[key].maxAmount);</code>
///
/// <c>Item.maxAmount</c> is read nowhere else in the game, so it is not a spawn limit - it is
/// the cap on how many copies of one item a purchase may hand over. Vanilla sets it to the
/// amount vanilla expects you to be able to buy: ten for an upgrade, three for a grenade, and
/// one for a gun. This mod is what lets a shop carry more copies of the same item than vanilla
/// planned for, so without lifting that cap a player can buy three shotguns, pay for three and
/// receive one. The other two are not refunded either: nothing ever decrements
/// <c>StatsManager.itemsPurchased</c>, so they sit in the ledger and are clamped away again on
/// every level for the rest of the run.
///
/// The cap is therefore raised to what is actually owed, per item, right before the delivery
/// list is built. Raising it has exactly one effect - more copies are handed over - because
/// nothing else reads the field.
/// </summary>
internal static class PurchaseDeliveryLimits
{
    // Item assets live for the whole session, so a cap is only ever raised once per item.
    private static readonly Dictionary<string, int> ReportedCaps = new(StringComparer.Ordinal);

    /// <summary>
    /// Raises each purchased item's delivery cap to the number of copies still owed.
    /// </summary>
    internal static void LiftCapsForOwedCopies()
    {
        if (!Plugin.EnableMod.Value || !Plugin.DeliverEveryPurchasedCopy.Value)
            return;

        StatsManager statsManager = StatsManager.instance;
        if (statsManager?.itemsPurchased == null || statsManager.itemDictionary == null)
            return;

        foreach (KeyValuePair<string, int> owed in statsManager.itemsPurchased)
        {
            if (owed.Value <= 0)
                continue;

            if (!statsManager.itemDictionary.TryGetValue(owed.Key, out Item item) || item == null)
                continue;

            if (item.maxAmount >= owed.Value)
                continue;

            int vanillaCap = item.maxAmount;
            item.maxAmount = owed.Value;

            if (ReportedCaps.TryGetValue(owed.Key, out int reported) && reported >= owed.Value)
                continue;

            ReportedCaps[owed.Key] = owed.Value;

            Plugin.Log.LogInfo(
                $"[PurchaseDelivery] {ItemLabel(item)}: {owed.Value} copy/copies are owed but the game would " +
                $"only hand over {vanillaCap}. Raised the delivery cap so none of them is lost.");
        }
    }

    private static string ItemLabel(Item item)
    {
        return string.IsNullOrWhiteSpace(item.itemName) ? item.name : item.itemName;
    }
}
