using System.Collections.Generic;
using UnityEngine;

namespace MoreStandsForShops.Truck;

/// <summary>
/// Finds the space inside the truck that delivered items may be put down in.
///
/// The obvious measure - the <c>RoomVolume</c> the truck marks itself with - turns out to be
/// far larger than the truck itself: in the lobby it came back 13.45 m long and 4.28 m tall,
/// which is the whole bay the truck is parked in. Laying a grid over that puts items on the
/// floor around the truck rather than in it.
///
/// So the truck's own item places are used as the measure instead. Those are the shelves
/// vanilla delivers onto, they are inside the truck by definition, and they move with whatever
/// module the level generator built the truck from. Their bounding box, grown by a little to
/// take in the floor below and the air above, is the space worth filling; the room volume is
/// only kept as an outer limit and as a fallback when the truck has no places at all.
/// </summary>
internal static class TruckInterior
{
    /// <summary>How far past the truck's own places a new place may sit.</summary>
    private const float SideGrowth = 0.5f;
    private const float GrowthBelow = 0.45f;
    private const float GrowthAbove = 1.0f;

    /// <summary>Kept clear of the walls, floor and roof of the room the truck reports.</summary>
    private const float WallMargin = 0.35f;
    private const float FloorMargin = 0.12f;
    private const float RoofMargin = 0.45f;

    /// <summary>Below this a volume is a doorway or a marker, not a room.</summary>
    private const float MinimumRoomVolume = 1.5f;

    /// <summary>
    /// The usable interior in world space. False when the level has no truck, which is the
    /// case in the shop and the arena.
    /// </summary>
    internal static bool TryResolveUsableSpace(
        List<ItemVolume> truckPlaces, out Bounds usableSpace, out Transform truck)
    {
        usableSpace = default;

        bool hasRoom = TryResolveTruckRoom(out Bounds room, out truck);

        if (TryResolveAreaAroundPlaces(truckPlaces, out Bounds aroundPlaces))
        {
            usableSpace = hasRoom ? Intersect(aroundPlaces, Inset(room)) : aroundPlaces;
            return IsUsable(usableSpace);
        }

        if (!hasRoom)
            return false;

        usableSpace = Inset(room);
        return IsUsable(usableSpace);
    }

    /// <summary>The box the truck's own item places occupy, grown to take in floor and air.</summary>
    private static bool TryResolveAreaAroundPlaces(List<ItemVolume> truckPlaces, out Bounds aroundPlaces)
    {
        aroundPlaces = default;

        if (truckPlaces == null)
            return false;

        bool any = false;

        foreach (ItemVolume place in truckPlaces)
        {
            if (place == null)
                continue;

            if (!any)
            {
                aroundPlaces = new Bounds(place.transform.position, Vector3.zero);
                any = true;
                continue;
            }

            aroundPlaces.Encapsulate(place.transform.position);
        }

        if (!any)
            return false;

        Vector3 min = aroundPlaces.min - new Vector3(SideGrowth, GrowthBelow, SideGrowth);
        Vector3 max = aroundPlaces.max + new Vector3(SideGrowth, GrowthAbove, SideGrowth);

        aroundPlaces = FromCorners(min, max);
        return true;
    }

    private static bool TryResolveTruckRoom(out Bounds room, out Transform truck)
    {
        room = default;
        truck = null;
        float largest = 0f;

        foreach (RoomVolume candidate in Object.FindObjectsByType<RoomVolume>(FindObjectsSortMode.None))
        {
            if (candidate == null || !candidate.Truck)
                continue;

            Collider collider = candidate.GetComponent<Collider>()
                                ?? candidate.GetComponentInChildren<Collider>(true);
            if (collider == null)
                continue;

            Bounds bounds = collider.bounds;
            Vector3 size = bounds.size;
            float volume = size.x * size.y * size.z;

            if (volume < MinimumRoomVolume || volume <= largest)
                continue;

            largest = volume;
            room = bounds;
            truck = candidate.transform;
        }

        return largest > 0f;
    }

    private static Bounds Inset(Bounds room)
    {
        Vector3 min = room.min + new Vector3(WallMargin, FloorMargin, WallMargin);
        Vector3 max = room.max - new Vector3(WallMargin, RoofMargin, WallMargin);
        return FromCorners(min, max);
    }

    private static Bounds Intersect(Bounds left, Bounds right)
    {
        return FromCorners(Vector3.Max(left.min, right.min), Vector3.Min(left.max, right.max));
    }

    private static Bounds FromCorners(Vector3 min, Vector3 max)
    {
        Bounds bounds = new();
        bounds.SetMinMax(min, max);
        return bounds;
    }

    private static bool IsUsable(Bounds space)
    {
        Vector3 size = space.size;
        return size.x > 0f && size.y > 0f && size.z > 0f;
    }
}
