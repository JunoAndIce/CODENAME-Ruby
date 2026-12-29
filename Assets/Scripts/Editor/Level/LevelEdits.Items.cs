using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>Editing items: placing them, changing one, and what stands on what.</summary>
public static partial class LevelEdits
{
    /// <summary>Adds an item. `on` is what it stands on, as Footing finds it.</summary>
    public static LevelItem AddItem(LevelPlan p, string catalogId, Vector2 at, float yaw, bool mirror = false, int on = -1)
    {
        var item = new LevelItem { CatalogId = catalogId, Position = at, Yaw = yaw, Mirror = mirror, On = on };
        Change(p, "Add item", LevelGroups.Items, () =>
        {
            item.Id = p.NextId();
            p.Items.Add(item);
            ClaimUnder(p, item);
        });
        return item;
    }

    /// <summary>Strews things along a drag of the brush. They are placed by hand like any other.</summary>
    internal static bool Scatter(LevelPlan p, LevelCatalog catalog, string id, IReadOnlyList<Vector2> stroke, float density, float width, int seed, out string why)
    {
        if (!LevelScatter.Suits(catalog, id, out why)) return false;
        List<LevelItem> made = LevelScatter.Along(p, catalog, id, stroke, density, width, seed);
        if (made.Count == 0) return Refuse(out why, $"There is no room for {catalog.Find(id).Name} there.");
        Change(p, "Scatter", LevelGroups.Items, () =>
        {
            foreach (LevelItem item in made)
            {
                item.Id = p.NextId();
                p.Items.Add(item);
                ClaimUnder(p, item);
            }
        });
        return Done(out why);
    }

    /// <summary>Takes up what the brush passed over of that kind, and leaves everything else.</summary>
    internal static bool TakeUp(LevelPlan p, LevelCatalog catalog, string id, IReadOnlyList<Vector2> stroke, float width, out string why)
    {
        if (!LevelScatter.Suits(catalog, id, out why)) return false;
        List<LevelItem> under = LevelScatter.Under(p, id, stroke, width);
        if (under.Count == 0) return Refuse(out why, $"There is no {catalog.Find(id).Name} there to take up.");
        return Delete(p, under.ConvertAll(item => new LevelRef(LevelElement.Item, item.Id)), out why);
    }

    /// <summary>
    /// Changes one item's own fields. What stands on it keeps its place on it, and falls to the floor when there is no top
    /// under it any more. The item is one placed by hand from then on.
    /// </summary>
    public static void EditItem(LevelPlan p, string label, LevelItem item, Action change, LevelCatalog catalog) => Change(p, label, LevelGroups.Items, () =>
    {
        List<LevelItem> riders = p.Items.FindAll(other => other.On == item.Id);
        Vector2[] offsets = riders.ConvertAll(rider => LevelGeometry.Turned(rider.Position - item.Position, -item.Yaw)).ToArray();
        (float yaw, bool mirror, float scale) = (item.Yaw, item.Mirror, item.Scale.x);
        change();

        bool flipped = item.Mirror != mirror;
        for (int i = 0; i < riders.Count; i++)
        {
            Vector2 offset = offsets[i] * (item.Scale.x / scale);
            if (flipped) offset.x = -offset.x;
            float turn = riders[i].Yaw - yaw;
            riders[i].Position = item.Position + LevelGeometry.Turned(offset, item.Yaw);
            riders[i].Yaw = Mathf.Repeat(item.Yaw + (flipped ? -turn : turn), 360f);
            riders[i].Mirror ^= flipped;
            Refoot(p, catalog, riders[i]);
            ClaimIfElsewhere(p, riders[i]);
        }
        Claim(item);
        Refoot(p, catalog, item);
    });

    /// <summary>Makes an item one placed by hand: its room's state no longer replaces it or takes it away.</summary>
    public static void Claim(LevelItem item)
    {
        item.FromState = item.ForWolves = false;
        item.RoomId = -1;
    }

    // What went out of its room on a table: the next change to that room would reach into another one to clear the table.
    private static void ClaimIfElsewhere(LevelPlan p, LevelItem item)
    {
        if (item.FromState && LevelGeometry.RoomAt(p, item.Position)?.Id != item.RoomId) Claim(item);
    }

    // What stands under something placed by hand is needed there now, and a reroll would take it away.
    private static void ClaimUnder(LevelPlan p, LevelItem item)
    {
        if (!item.FromState && item.On >= 0 && p.Items.Find(other => other.Id == item.On) is LevelItem under) Claim(under);
    }

    /// <summary>What a room's state put in it and nobody has touched since.</summary>
    public static List<LevelItem> DressingOf(LevelPlan p, LevelRoom room) => p.Items.FindAll(item => item.FromState && item.RoomId == room.Id);

    /// <summary>The item with a top under that point, the highest when there are several, or null.</summary>
    public static LevelItem TopUnder(LevelPlan p, LevelCatalog catalog, Vector2 at, int ignoreId)
    {
        LevelItem highest = null;
        foreach (LevelItem item in p.Items)
            if (item.Id != ignoreId && LevelGeometry.TopOf(item, catalog) > (highest != null ? LevelGeometry.TopOf(highest, catalog) : 0f) && LevelGeometry.Covers(item, catalog, at))
                highest = item;
        return highest;
    }

    /// <summary>
    /// What a thing of that kind stands on there: the id of the item under it, or -1 for the floor. Without a catalog
    /// nothing is known to have a top, so it is the floor.
    /// </summary>
    public static int Footing(LevelPlan p, LevelCatalog catalog, string catalogId, Vector2 at, int ignoreId = -1)
    {
        CatalogEntry entry = catalog != null ? catalog.Find(catalogId) : null;
        return entry != null && entry.StandsOnThings && TopUnder(p, catalog, at, ignoreId) is LevelItem top ? top.Id : -1;
    }

    private static int Footing(LevelPlan p, LevelCatalog catalog, LevelItem item) => Footing(p, catalog, item.CatalogId, item.Position, item.Id);

    private static void Refoot(LevelPlan p, LevelCatalog catalog, LevelItem item)
    {
        item.On = Footing(p, catalog, item);
        ClaimUnder(p, item);
    }

    // What a held room's state put in it, and what stands on something held, are held too without having been chosen.
    private static void TakeAlong(LevelPlan p, Held held)
    {
        foreach (LevelRoom room in held.Rooms)
            foreach (LevelItem item in DressingOf(p, room))
                if (held.Items.Add(item)) held.Along.Add(item);
        var ids = new HashSet<int>(held.Items.Select(item => item.Id));
        foreach (LevelItem item in p.Items)
            if (item.On >= 0 && ids.Contains(item.On) && held.Items.Add(item)) held.Along.Add(item);
    }

    // What a room's state left on floor that was cut off it, or where the new wall goes, with what stands on it.
    private static bool DropDressingOffTheFloor(LevelPlan p, LevelRoom room, RectInt cut, LevelCatalog catalog)
    {
        var gone = new FloorBox(cut.center * LevelPlan.Tick, (Vector2)cut.size * (LevelPlan.Tick * 0.5f) + Vector2.one * (PoliceStationBuilder.ThicknessOf(WallKind.Solid) * 0.5f));
        // Flush against the wall isn't in it.
        const float skin = 0.02f;
        var off = new HashSet<int>(DressingOf(p, room).Where(item => FloorBox.Of(item, catalog).Overlaps(gone, skin)).Select(item => item.Id));
        return p.Items.RemoveAll(item => off.Contains(item.Id) || off.Contains(item.On)) > 0;
    }
}
