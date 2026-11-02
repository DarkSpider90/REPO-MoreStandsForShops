using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace MoreStandsForShops.Truck;

/// <summary>
/// Gives the truck a place for every item the group bought.
///
/// <c>PunManager.TruckPopulateItemVolumes</c> walks the purchased items and, for each one,
/// looks for a free <c>ItemVolume</c> whose size matches the item's own. An item that finds no
/// matching volume is skipped: the leftover volumes are destroyed, the list is cleared, and
/// nothing says the item was never handed over. The truck carries a fixed handful of places
/// per size, which is as many as vanilla ever needed, and this mod is what lets a shop carry
/// far more than that.
///
/// Rather than scatter the surplus around the level - which is what a player would read as
/// losing it - the free floor, shelf height and upper space of the truck's own cargo bay are
/// measured and turned into as many extra places as are missing. Vanilla's own placement loop
/// then has somewhere to put everything, and it destroys the places it did not use itself at
/// the end of the same call.
/// </summary>
internal static class TruckDeliverySlots
{
    /// <summary>
    /// A ceiling on how much is created in one delivery, so a runaway purchase list cannot
    /// fill the truck with thousands of markers. The grid over a cargo bay yields fewer
    /// candidate places than this anyway, so in practice the bay's own size is the limit.
    /// </summary>
    private const int MaxCreatedPlaces = 256;

    /// <summary>Spacing of the candidate grid across the cargo bay floor.</summary>
    private const float GridStep = 0.45f;

    /// <summary>Height between one layer of candidate places and the next.</summary>
    private const float TierStep = 0.5f;

    /// <summary>How far a new place stays from a place that is already taken.</summary>
    private const float PlaceSpacing = 0.34f;

    private static readonly Dictionary<SemiFunc.itemVolume, int> Demand = new();
    private static readonly Dictionary<SemiFunc.itemVolume, int> Supply = new();
    private static readonly List<Vector3> CandidatePlaces = new();
    private static readonly List<Vector3> TakenPlaces = new();
    private static readonly Collider[] ProbeHits = new Collider[16];
    private static readonly StringBuilder Report = new();

    /// <summary>
    /// Adds the places the truck is missing for the items waiting to be handed over. Called
    /// just before the delivery runs, so the counts are the ones the delivery will see.
    /// </summary>
    internal static void EnsureEveryPurchasedItemHasAPlace()
    {
        if (!Plugin.EnableMod.Value || !Plugin.DeliverEveryPurchasedItem.Value)
            return;

        // Only the host hands items over; clients receive them over the network.
        if (SemiFunc.IsNotMasterClient())
            return;

        ItemManager itemManager = ItemManager.instance;
        if (itemManager?.purchasedItems == null || itemManager.itemVolumes == null)
            return;

        if (itemManager.purchasedItems.Count == 0)
            return;

        MeasureDemand(itemManager.purchasedItems);
        MeasureSupply(itemManager.itemVolumes);

        if (!IsAnythingShort())
        {
            if (Plugin.DebugLogs.Value)
            {
                Plugin.Log.LogInfo(
                    "[TruckDelivery] The truck already has a place for every purchased item.");
            }

            return;
        }

        LogBalance(itemManager.purchasedItems.Count);

        if (!TruckInterior.TryResolveUsableSpace(
                itemManager.itemVolumes, out Bounds usableSpace, out Transform truck))
        {
            Plugin.Log.LogWarning(
                "[TruckDelivery] Some purchased items have no place in the truck, and the truck's own room " +
                "volume could not be measured, so no extra places were added.");
            return;
        }

        CollectCandidatePlaces(usableSpace);

        int created = 0;
        foreach (KeyValuePair<SemiFunc.itemVolume, int> demand in Demand)
        {
            Supply.TryGetValue(demand.Key, out int available);
            int missing = demand.Value - available;
            if (missing <= 0)
                continue;

            int added = AddPlaces(itemManager, truck, demand.Key, missing, MaxCreatedPlaces - created);
            created += added;

            if (added >= missing)
            {
                Plugin.Log.LogInfo(
                    $"[TruckDelivery] The truck had {available} \"{demand.Key}\" place(s) for " +
                    $"{demand.Value} purchased item(s); added {added} so none of them is left behind.");
                continue;
            }

            Plugin.Log.LogWarning(
                $"[TruckDelivery] {missing - added} purchased \"{demand.Key}\" item(s) found no room in the " +
                "truck. They stay in the purchase list and are handed over on a later level.");
        }

        if (Plugin.DebugLogs.Value)
        {
            Plugin.Log.LogInfo(
                $"[TruckDelivery] Cargo bay {usableSpace.center} size {usableSpace.size}: " +
                $"{CandidatePlaces.Count} candidate place(s), {created} added.");
        }

        CandidatePlaces.Clear();
        TakenPlaces.Clear();
    }

    private static void MeasureDemand(List<Item> purchasedItems)
    {
        Demand.Clear();

        foreach (Item item in purchasedItems)
        {
            if (item == null || !DeservesAPlace(item))
                continue;

            Demand.TryGetValue(item.itemVolume, out int count);
            Demand[item.itemVolume] = count + 1;
        }
    }

    /// <summary>
    /// Power crystals are left out on purpose. The truck carries no place for them at all -
    /// vanilla gives it none - because the charging station reads the purchased count straight
    /// out of the run stats and turns it into charge, so a crystal is never meant to exist as
    /// an object in the truck. Handing it a place would put a crystal there that the game does
    /// not expect and that the player cannot use.
    /// </summary>
    private static bool DeservesAPlace(Item item)
    {
        return item.itemVolume != SemiFunc.itemVolume.power_crystal
               && item.itemType != SemiFunc.itemType.power_crystal;
    }

    private static void MeasureSupply(List<ItemVolume> itemVolumes)
    {
        Supply.Clear();
        TakenPlaces.Clear();

        foreach (ItemVolume volume in itemVolumes)
        {
            if (volume == null)
                continue;

            Supply.TryGetValue(volume.itemVolume, out int count);
            Supply[volume.itemVolume] = count + 1;
            TakenPlaces.Add(volume.transform.position);
        }
    }

    /// <summary>
    /// One line saying what is waiting and what the truck has for it, per size. This is the
    /// line to read when a purchase does not turn up.
    /// </summary>
    private static void LogBalance(int purchasedCount)
    {
        Report.Clear();
        Report.Append("[TruckDelivery] ").Append(purchasedCount)
              .Append(" item(s) to hand over. Waiting / places in the truck:");

        foreach (KeyValuePair<SemiFunc.itemVolume, int> demand in Demand)
        {
            Supply.TryGetValue(demand.Key, out int available);
            Report.Append(' ').Append(demand.Key).Append('=').Append(demand.Value)
                  .Append('/').Append(available);
        }

        Plugin.Log.LogInfo(Report.ToString());
    }

    private static bool IsAnythingShort()
    {
        foreach (KeyValuePair<SemiFunc.itemVolume, int> demand in Demand)
        {
            Supply.TryGetValue(demand.Key, out int available);
            if (demand.Value > available)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Lays a grid over the cargo bay, floor first and upwards from there, so the first places
    /// handed out are the ones a player finds without looking up.
    /// </summary>
    private static void CollectCandidatePlaces(Bounds usableSpace)
    {
        CandidatePlaces.Clear();

        Vector3 min = usableSpace.min;
        Vector3 max = usableSpace.max;

        for (float y = min.y; y <= max.y; y += TierStep)
        {
            for (float z = min.z; z <= max.z; z += GridStep)
            {
                for (float x = min.x; x <= max.x; x += GridStep)
                    CandidatePlaces.Add(new Vector3(x, y, z));
            }
        }
    }

    private static int AddPlaces(ItemManager itemManager, Transform truck, SemiFunc.itemVolume volume, int missing, int budget)
    {
        if (budget <= 0)
            return 0;

        float clearance = ClearanceFor(volume);
        int added = 0;

        for (int i = 0; i < CandidatePlaces.Count && added < missing && added < budget; i++)
        {
            Vector3 place = CandidatePlaces[i];

            // Vector3 equality is approximate and never matches infinity, so the spent marker
            // is read back as a plain float check.
            if (float.IsInfinity(place.x))
                continue;

            if (IsTooCloseToATakenPlace(place) || IsBlockedByLevelGeometry(place, clearance))
                continue;

            ItemVolume created = CreatePlace(place, truck, volume, added);
            if (created == null)
                continue;

            itemManager.itemVolumes.Add(created);
            TakenPlaces.Add(place);

            // Spent, so a later size does not try the same spot.
            CandidatePlaces[i] = Vector3.positiveInfinity;
            added++;
        }

        return added;
    }

    private static ItemVolume CreatePlace(Vector3 position, Transform truck, SemiFunc.itemVolume volume, int index)
    {
        GameObject place = new($"MoreStandsForShops Truck Place {volume} {index + 1:00}");

        // The truck is a moving object, so a place belongs to it rather than to the world.
        if (truck != null)
            place.transform.SetParent(truck, false);

        place.transform.position = position;
        place.transform.rotation = Quaternion.identity;

        ItemVolume created = place.AddComponent<ItemVolume>();
        created.itemVolume = volume;
        created.itemSecretShopType = SemiFunc.itemSecretShopType.none;

        if (Plugin.DebugLogs.Value)
            Plugin.Log.LogInfo($"[TruckDelivery] Created {place.name} at {position}.");

        return created;
    }

    private static bool IsTooCloseToATakenPlace(Vector3 place)
    {
        float squared = PlaceSpacing * PlaceSpacing;

        foreach (Vector3 taken in TakenPlaces)
        {
            if ((taken - place).sqrMagnitude < squared)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Keeps a place out of the truck's own shelves, crates and walls. Loose stock is ignored:
    /// those are items, and two items sharing a spot sort themselves out by falling.
    /// </summary>
    private static bool IsBlockedByLevelGeometry(Vector3 place, float clearance)
    {
        // The box sits on the place rather than straddling it. Centring it would dig the lower
        // half into whatever the item is meant to stand on - the truck's own floor, first of
        // all - and reject every place at floor level.
        Vector3 probeCenter = place + Vector3.up * clearance;

        int hitCount = Physics.OverlapBoxNonAlloc(
            probeCenter,
            Vector3.one * clearance,
            ProbeHits,
            Quaternion.identity,
            ~0,
            QueryTriggerInteraction.Ignore);

        bool blocked = false;

        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = ProbeHits[i];
            ProbeHits[i] = null;

            if (blocked || hit == null)
                continue;

            if (hit.GetComponentInParent<PhysGrabObject>() != null)
                continue;

            blocked = true;
        }

        return blocked;
    }

    /// <summary>Half the room an item of this size needs around its place.</summary>
    private static float ClearanceFor(SemiFunc.itemVolume volume)
    {
        switch (volume)
        {
            case SemiFunc.itemVolume.large:
            case SemiFunc.itemVolume.large_wide:
            case SemiFunc.itemVolume.large_high:
            case SemiFunc.itemVolume.large_plus:
                return 0.32f;
            case SemiFunc.itemVolume.vehicle:
                return 0.45f;
            case SemiFunc.itemVolume.medium:
                return 0.22f;
            default:
                return 0.15f;
        }
    }
}
