using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// The scatter brush: what one drag of it strews about, and what it takes up. It only answers; LevelEdits changes the plan.
/// </summary>
internal static class LevelScatter
{
    public const float LeastDensity = 0.2f, MostDensity = 4f, LeastWidth = 0.5f, MostWidth = 6f;
    // How many places each thing is tried at before the floor there counts as full.
    private const int Tries = 8;

    private static float _density = 1f, _width = 2f;

    /// <summary>How many things for each square metre.</summary>
    public static float Density { get => _density; set => _density = Mathf.Clamp(value, LeastDensity, MostDensity); }
    /// <summary>How wide a strip the brush covers (m).</summary>
    public static float Width { get => _width; set => _width = Mathf.Clamp(value, LeastWidth, MostWidth); }

    /// <summary>Whether that catalog entry can be scattered. What stops a body can't: it would be left standing in the way.</summary>
    public static bool Suits(LevelCatalog catalog, string id, out string why)
    {
        CatalogEntry entry = catalog.Find(id);
        why = entry == null || entry.Prefab == null ? "Pick an item in the Level panel first."
            : LevelCatalog.Describe(entry.Prefab).heft != ItemHeft.Decor ? "Only things nobody can bump into can be scattered."
            : "";
        return why.Length == 0;
    }

    /// <summary>
    /// What a drag strews, not in the plan yet. A longer drag gives the same again and more, so what is outlined under the
    /// brush doesn't jump about.
    /// </summary>
    public static List<LevelItem> Along(LevelPlan plan, LevelCatalog catalog, string id, IReadOnlyList<Vector2> stroke, float density, float width, int seed)
    {
        var made = new List<LevelItem>();
        if (stroke.Count == 0 || !Suits(catalog, id, out _)) return made;

        float reach = width * 0.5f + LevelCatalog.Footprint(catalog.Find(id).Prefab).extents.magnitude;
        List<(LevelItem item, FloorBox box)> there = plan.Items.Select(item => (item, FloorBox.Of(item, catalog)))
            .Where(near => DistanceTo(stroke, near.Item2.Centre) <= reach + near.Item2.Half.magnitude).ToList();
        List<FloorBox> taken = there.Where(near => near.item.CatalogId == id).Select(near => near.box).ToList();
        List<(LevelItem item, FloorBox box)> solid = there.FindAll(near => IsSolid(catalog, near.item));
        // Whole walls, doorways too: nothing lies across a threshold.
        List<FloorBox> walls = LevelDrawing.Runs(plan).Where(run => !LevelGeometry.LetsBodiesThrough(run.Kind)).Select(LevelRoomFloor.BoxOf).ToList();

        float apart = 1f / (density * width), length = LengthOf(stroke);
        for (int i = 0; i * apart <= length; i++)
        {
            // Each has dice of its own, or one that finds no room would change all that come after it.
            var dice = new System.Random(unchecked((seed * 7919 + i) * (int)2654435761u));
            for (int n = 0; n < Tries; n++)
            {
                (Vector2 at, Vector2 aside) = PointAt(stroke, Mathf.Max(0f, (i - (float)dice.NextDouble()) * apart));
                var item = new LevelItem { CatalogId = id, Position = at + aside * (((float)dice.NextDouble() - 0.5f) * width), Yaw = dice.Next(360) };
                item.On = LevelEdits.Footing(plan, catalog, id, item.Position);
                var box = FloorBox.Of(item, catalog);
                if (!Fits(box, item.On)) continue;
                made.Add(item);
                taken.Add(box);
                break;
            }
        }
        return made;

        bool Fits(FloorBox box, int on)
        {
            Vector2[] corners = box.Corners;
            if (on >= 0 && plan.Items.Find(item => item.Id == on) is LevelItem top && !corners.All(corner => LevelGeometry.Covers(top, catalog, corner))) return false;
            return corners.All(corner => LevelGeometry.RoomAt(plan, corner) != null)
                && !walls.Exists(wall => wall.Overlaps(box, 0f)) && !taken.Exists(other => other.Overlaps(box, 0f))
                && !solid.Exists(near => near.item.Id != on && near.box.Overlaps(box, 0f));
        }
    }

    /// <summary>The things of that kind a drag passes over.</summary>
    public static List<LevelItem> Under(LevelPlan plan, string id, IReadOnlyList<Vector2> stroke, float width) =>
        plan.Items.FindAll(item => item.CatalogId == id && DistanceTo(stroke, item.Position) <= width * 0.5f);

    // One that is gone from the catalog may be anything, so nothing goes on it.
    private static bool IsSolid(LevelCatalog catalog, LevelItem item) =>
        catalog.Find(item.CatalogId)?.Prefab is not GameObject prefab || prefab == null || LevelCatalog.Describe(prefab).heft != ItemHeft.Decor;

    private static float LengthOf(IReadOnlyList<Vector2> stroke)
    {
        float length = 0f;
        for (int i = 1; i < stroke.Count; i++) length += Vector2.Distance(stroke[i - 1], stroke[i]);
        return length;
    }

    private static float DistanceTo(IReadOnlyList<Vector2> stroke, Vector2 at)
    {
        float least = Vector2.Distance(stroke[0], at);
        for (int i = 1; i < stroke.Count; i++) least = Mathf.Min(least, FloorBox.Along(stroke[i - 1], stroke[i], 0f).DistanceTo(at));
        return least;
    }

    // The point that far along, and the way across the drag there.
    private static (Vector2 at, Vector2 aside) PointAt(IReadOnlyList<Vector2> stroke, float along)
    {
        for (int i = 1; i < stroke.Count; i++)
        {
            float step = Vector2.Distance(stroke[i - 1], stroke[i]);
            if (step <= 0f) continue;
            Vector2 ahead = (stroke[i] - stroke[i - 1]) / step;
            if (along <= step) return (stroke[i - 1] + ahead * along, new Vector2(ahead.y, -ahead.x));
            along -= step;
        }
        return (stroke[^1], Vector2.right);
    }
}
