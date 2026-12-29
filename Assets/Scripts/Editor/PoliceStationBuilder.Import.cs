using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Turns the old planner's JSON into a level plan, once: from then on the plan is edited with the level editor and the JSON
/// is history. Nothing is changed quietly. Whatever is left out, moved to a tick or cut is in the warnings.
/// </summary>
public static partial class PoliceStationBuilder
{
    // As wide as this a doorway needs two leaves (m).
    private const float DoubleDoorWidth = 4f;

    // What the old builder sized by the plan's scale, where everything else keeps its own size.
    private static readonly HashSet<string> GrowsWithThePlan = new() { "counter", "turnstile", "vending", "eblocker", "scanner", "photowall" };

    [MenuItem("Tools/Ruby/Level Editor/Import Precinct Floor 1 Plan")]
    public static void ImportPrecinctFloor1()
    {
        const string title = "Import Precinct Floor 1 Plan", folder = "PrecinctFloor1";
        // A scene of its own: the first one holds work done by hand.
        const string scene = "Assets/Scenes/PrecinctFloor1Level.unity", asset = "Assets/Scenes/PrecinctFloor1/PrecinctFloor1 Plan.asset";
        void Refuse(string why) => Debug.LogError($"{title}: {why} Nothing was imported.");

        if (EditorApplication.isPlayingOrWillChangePlaymode) { Refuse("Leave Play mode first."); return; }
        if (AssetDatabase.LoadAssetAtPath<LevelPlan>(asset) != null) { Refuse($"{asset} is there already, and importing would replace what was drawn in it. Delete it first to start again."); return; }
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(PlanPathOf(folder));
        if (json == null) { Refuse($"There is no plan at {PlanPathOf(folder)}."); return; }
        LevelCatalog catalog = LevelRebuild.Catalog(out string why);
        if (catalog == null) { Refuse(why); return; }

        List<string> warnings = new();
        LevelPlan plan = ImportPlanJson(json.text, catalog, warnings);
        if (plan == null) { Refuse(string.Join(" ", warnings)); return; }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null && !AssetDatabase.CopyAsset(ScenePathOf(folder), scene))
        {
            Object.DestroyImmediate(plan);
            Refuse($"{ScenePathOf(folder)} couldn't be copied to {scene}.");
            return;
        }
        plan.Scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scene);
        plan.RootName = "Precinct Floor 1";
        AddToBuildSettings(scene);
        AssetDatabase.CreateAsset(plan, asset);
        AssetDatabase.SaveAssetIfDirty(plan);

        if (warnings.Count > 0) Debug.LogWarning($"{title}: {warnings.Count} things to know:\n- {string.Join("\n- ", warnings)}", plan);
        Debug.Log($"{title}: {plan.Rooms.Count} rooms, {plan.Items.Count} items and {plan.Enemies.Count} enemies in {asset}. It builds {scene}.", plan);
    }

    /// <summary>The planner's first floor as a level plan, in memory only, or null with the reason in `warnings`.</summary>
    internal static LevelPlan ImportPlanJson(string json, LevelCatalog catalog, List<string> warnings)
    {
        string wrong = ReadPlan(json, warnings, out float scale);
        if (wrong.Length > 0)
        {
            warnings.Add(wrong);
            return null;
        }
        LevelPlan level = ScriptableObject.CreateInstance<LevelPlan>();
        ImportRooms(level, scale, warnings);
        ImportWalls(level, scale);
        ImportDoors(level, scale, warnings);
        ImportProps(level, catalog, scale, warnings);
        return level;
    }

    // To the centimetre first, as the walls' lines are, so a room's edge and the wall on it land on the same tick.
    private static int PlanTicks(float plan, float scale) => LevelGeometry.ToTicks(Edge.Cm(plan) * scale);

    private static bool OnATick(float metres) => Mathf.Abs(metres / LevelPlan.Tick - Mathf.Round(metres / LevelPlan.Tick)) < 0.01f;

    private static void ImportRooms(LevelPlan level, float scale, List<string> warnings)
    {
        foreach (PlanRoom room in _plan.rooms)
        {
            foreach (var (name, value, origin) in new[] { ("x1", room.x1, _planOrigin.x), ("z1", room.z1, _planOrigin.y), ("x2", room.x2, _planOrigin.x), ("z2", room.z2, _planOrigin.y) })
                if (!OnATick(value * scale))
                    warnings.Add($"{room.name}'s {name}, {value + origin:0.##}, isn't on a quarter metre at a scale of {scale:0.##}, so that wall moved to the nearest one.");

            int x = PlanTicks(room.x1, scale), z = PlanTicks(room.z1, scale);
            level.Rooms.Add(new LevelRoom
            {
                Id = level.NextId(),
                Name = room.name,
                Outside = room.zone == OutsideZone,
                Rects = { new RectInt(x, z, PlanTicks(room.x2, scale) - x, PlanTicks(room.z2, scale) - z) },
            });
        }

        // In the planner the smallest room holding a point is the one it's in. Here floors can't lie over one another, so
        // the smaller room keeps its floor and the larger loses it, which comes to the same.
        List<LevelRoom> bySize = level.Rooms.OrderBy(r => r.Rects[0].width * r.Rects[0].height).ToList();
        for (int small = 0; small < bySize.Count; small++)
            for (int large = small + 1; large < bySize.Count; large++)
            {
                List<RectInt> left = new();
                foreach (RectInt cut in bySize[small].Rects)
                {
                    left.Clear();
                    foreach (RectInt held in bySize[large].Rects) LevelEdits.AddWithout(held, cut, left);
                    if (left.SequenceEqual(bySize[large].Rects)) continue;
                    warnings.Add($"{bySize[small].Name} lies over {bySize[large].Name}, so its floor was cut out of {bySize[large].Name}.");
                    bySize[large].Rects = new List<RectInt>(left);
                }
            }
        foreach (LevelRoom covered in level.Rooms.Where(r => r.Rects.Count == 0).ToList())
        {
            warnings.Add($"{covered.Name} is wholly under smaller rooms, so it was left out.");
            level.Rooms.Remove(covered);
        }
    }

    private static void ImportWalls(LevelPlan level, float scale)
    {
        var outlines = LevelGeometry.Segments(level);
        foreach (Edge run in WallRuns())
        {
            WallKind kind = run.Kind switch { "open" => WallKind.Open, "glass" => WallKind.Glass, "bars" => WallKind.Bars, _ => WallKind.Solid };
            int at = PlanTicks(run.At, scale), from = PlanTicks(run.From, scale), to = PlanTicks(run.To, scale);
            bool onOutlines = true;
            for (int along = from; along < to; along++)
            {
                (int x, int z) = run.AlongX ? (along, at) : (at, along);
                onOutlines &= outlines.Contains((x, z, run.AlongX));
                if (kind != WallKind.Solid) level.Paints.Add(new WallPaint { X = x, Z = z, AlongX = run.AlongX, Kind = kind });
            }
            // A wall the cut above left standing inside the smaller room is still a wall.
            if (!onOutlines && kind != WallKind.Open) level.Walls.Add(new LevelWall { Id = level.NextId(), AlongX = run.AlongX, At = at, From = from, To = to });
        }
    }

    private static void ImportDoors(LevelPlan level, float scale, List<string> warnings)
    {
        foreach (Doorway door in Doorways())
        {
            float width = (door.Span.To - door.Span.From) * scale;
            int at = PlanTicks(door.Span.At, scale), from = PlanTicks(door.Span.From, scale), to = from + LevelGeometry.ToTicks(width);
            // The width is what a body has to fit through, so it is kept and the door slides.
            if (!OnATick(door.Span.From * scale) || !OnATick(width))
                warnings.Add($"{door.Label} moved less than a quarter metre along its wall, onto one.");
            LevelOpening over = level.Openings.Find(o => o.AlongX == door.Span.AlongX && o.At == at && o.From < to && o.To > from);
            if (over != null)
            {
                warnings.Add($"{door.Label} lies over another door in the same wall, so it was left out.");
                continue;
            }
            level.Openings.Add(new LevelOpening
            {
                Id = level.NextId(), AlongX = door.Span.AlongX, At = at, From = from, To = to,
                Kind = door.Locked ? OpeningKind.Locked : width >= DoubleDoorWidth ? OpeningKind.DoubleDoor : OpeningKind.Doorway,
            });
        }
    }

    private static void ImportProps(LevelPlan level, LevelCatalog catalog, float scale, List<string> warnings)
    {
        foreach (PlanProp p in _plan.props)
        {
            Vector2 at = new Vector2(p.x, p.z) * scale;
            switch (p.k)
            {
                case "officer" or "rusher":
                    level.Enemies.Add(new LevelEnemy
                    {
                        Id = level.NextId(), Kind = p.k == "rusher" ? EnemyKind.Rusher : EnemyKind.Officer,
                        Position = at, Yaw = p.rot, Gun = string.IsNullOrEmpty(p.gun) ? "pistol" : p.gun,
                    });
                    break;
                case "ruby" or "exit":
                    level.Markers.Add(new LevelMarker { Id = level.NextId(), Kind = p.k == "ruby" ? MarkerKind.Start : MarkerKind.Exit, Position = at, Yaw = p.rot });
                    break;
                case "rector":
                    warnings.Add($"Captain Rector at {PlanPoint(p)} was left out: Rector isn't an enemy on this floor.");
                    break;
                // The catalog's ids are the planner's own words.
                case var kind when catalog.Find(kind) != null:
                    level.Items.Add(new LevelItem
                    {
                        Id = level.NextId(), CatalogId = kind, Position = at, Yaw = p.rot,
                        Scale = GrowsWithThePlan.Contains(kind) ? new Vector3(scale, 1f, scale) : Vector3.one,
                    });
                    break;
                default:
                    warnings.Add($"The catalog has no \"{p.k}\", so the one at {PlanPoint(p)} was left out.");
                    break;
            }
        }
    }
}
