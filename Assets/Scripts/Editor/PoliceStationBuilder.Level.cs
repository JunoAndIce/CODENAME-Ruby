using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds a level from a LevelPlan, for the level editor. Each group (Shell, Items, Enemies, Markers) is one child of the
/// level's root and is replaced whole, so moving a crate never rebuilds a wall. Everything is made with the same helpers as
/// the other levels, at a scale of 1: a plan is already in scene metres.
/// </summary>
public static partial class PoliceStationBuilder
{
    // Low enough to see over, as the front counter is, and thinner than a wall.
    private const float HalfWallHeight = 1.1f, HalfWallThickness = 0.2f;

    /// <summary>Loads what every level is built from. False, saying what is wrong, when some of it is missing.</summary>
    internal static bool PrepareLevel(LevelPlan plan, out string why)
    {
        string asset = AssetDatabase.GetAssetPath(plan);
        _layout = new Layout
        {
            Title = "Level Editor",
            MaterialFolder = asset.Length > 0 ? Path.GetDirectoryName(asset).Replace('\\', '/') : "",
            KeepsMaterials = true,
        };
        _planOrigin = Vector2.zero;
        why = LoadPrefabs() ? "" : "A prefab every level is built from is missing (the Console names it), so nothing was rebuilt.";
        return why.Length == 0;
    }

    /// <summary>Replaces the groups asked for under `root`, and returns what couldn't be built as drawn.</summary>
    internal static List<LevelProblem> BuildLevel(LevelPlan plan, LevelCatalog catalog, Transform root, LevelGroups groups)
    {
        List<LevelProblem> problems = new();
        if (!PrepareLevel(plan, out string missing))
        {
            problems.Add(new LevelProblem(Severity.Error, missing, root.position));
            return problems;
        }

        if (groups.HasFlag(LevelGroups.Shell)) LevelShell(plan, Fresh(root, "Shell"), problems);
        if (groups.HasFlag(LevelGroups.Items)) LevelItems(plan, catalog, Fresh(root, "Items"), problems);
        if (groups.HasFlag(LevelGroups.Enemies)) LevelEnemies(plan, Fresh(root, "Enemies"), problems);
        // They're named after the rooms, which are the Shell's.
        if ((groups & (LevelGroups.Shell | LevelGroups.Enemies)) != 0) NameEnemies(plan, root.Find("Enemies"));
        if (groups.HasFlag(LevelGroups.Markers)) LevelMarkers(plan, Fresh(root, "Markers"), problems);
        return problems;
    }

    /// <summary>An empty group in the old one's place.</summary>
    private static Transform Fresh(Transform root, string name)
    {
        Transform old = root.Find(name);
        int place = old != null ? old.GetSiblingIndex() : root.childCount;
        if (old != null) Object.DestroyImmediate(old.gameObject);
        Transform group = Group(root, name);
        group.SetSiblingIndex(place);
        return group;
    }

    /// <summary>The plan's bounds in metres, or null when there's nothing in it.</summary>
    internal static Rect? LevelArea(LevelPlan plan)
    {
        RectInt bounds = LevelGeometry.Bounds(plan);
        return bounds.width == 0 && bounds.height == 0 ? null : InMetres(bounds);
    }

    // Not through R, which takes the scale of whatever layout was built last: this is asked with nothing built since a reload.
    private static Rect InMetres(RectInt ticks) => Rect.MinMaxRect(LevelGeometry.ToMetres(ticks.xMin), LevelGeometry.ToMetres(ticks.yMin),
        LevelGeometry.ToMetres(ticks.xMax), LevelGeometry.ToMetres(ticks.yMax));

    private static Vector3 OnFloor(Vector2 at) => new(at.x, 0f, at.y);

    /// <summary>A place as the problems list writes it.</summary>
    internal static string Spot(Vector2 at) => $"({at.x:0.##}, {at.y:0.##})";

    // ---------------------------------------------------------------- floor, rooms and walls

    private static void LevelShell(LevelPlan plan, Transform shell, List<LevelProblem> problems)
    {
        if (LevelArea(plan) is not Rect area) return;
        BuildFloor(shell, null, area);

        if (plan.Rooms.Count > 0)
        {
            // Every other room nests inside it, which is how the game gives the whole floor one map.
            Transform floor = AddRoom(shell, "Floor Plan", area).transform;
            foreach (LevelRoom room in plan.Rooms)
            {
                Rect[] rects = room.Rects.Select(InMetres).ToArray();
                AddRoom(floor, room.Name, rects);
                if (!room.Outside) continue;
                foreach (Rect rect in rects) Pave(shell, room.Name, rect);
            }
        }

        LevelWalls(plan, shell, problems);
        if (DressSurfaces(shell, _layout.Title) < 0)
            problems.Add(new LevelProblem(Severity.Error, "A station material is missing (the Console names it), so walls and floor keep the bare prefab's look.", OnFloor(area.center)));
    }

    private static void LevelWalls(LevelPlan plan, Transform shell, List<LevelProblem> problems)
    {
        Transform outer = Group(shell, "Outer Walls"), inner = Group(shell, "Walls"), half = Group(shell, "Half Walls");
        Transform glass = Group(shell, "Glass Walls"), bars = Group(shell, "Bars"), street = Group(shell, "Street Edge");
        Transform shattered = Group(shell, "Shattered Glass"), cavedIn = Group(shell, "Caved In"), rubble = Group(shell, "Rubble");

        foreach (WallRun run in LevelGeometry.Runs(plan))
        {
            Edge edge = new(run.AlongX, LevelGeometry.ToMetres(run.At), LevelGeometry.ToMetres(run.From), LevelGeometry.ToMetres(run.To), run.Kind.ToString());
            LevelOpening[] openings = plan.Openings
                .Where(o => o.Kind != OpeningKind.Locked && o.AlongX == run.AlongX && o.At == run.At && o.From >= run.From && o.To <= run.To).ToArray();
            Gap[] gaps = openings.Select(o => new Gap(LevelGeometry.ToMetres(o.From), LevelGeometry.ToMetres(o.To), Fill.Open)).ToArray();
            string name = NameOf(edge);
            switch (run.Kind)
            {
                case WallKind.Solid: Wall(run.FacesOutside ? outer : inner, name, run.AlongX, edge.At, edge.From, edge.To, gaps); break;
                case WallKind.Glass: GlassWall(glass, name, run.AlongX, edge.At, edge.From, edge.To, gaps); break;
                case WallKind.Frosted: GlassWall(glass, name, run.AlongX, edge.At, edge.From, edge.To, gaps, seeThrough: false); break;
                case WallKind.Bars: BarsWall(bars, name, edge, gaps); break;
                case WallKind.Half: HalfWall(half, name, edge, gaps); break;
                // Open between two rooms is no wall at all.
                case WallKind.Open: if (run.OnVoid) StreetEdge(street, name, edge); break;
                case WallKind.CavedIn: CavedInWall(cavedIn, name, edge, gaps); break;
                case WallKind.Shattered:
                    ShatteredWall(shattered, name, edge);
                    if (run.OnVoid) StreetEdge(street, name, edge);
                    break;
                default: problems.Add(new LevelProblem(Severity.Error, $"No way to build a {run.Kind} wall, so {name} was left out.", OnFloor(edge.Point(edge.Middle)))); break;
            }
            // One in a wall that is open already does nothing, and the problems list says so.
            if (LevelGeometry.LetsBodiesThrough(run.Kind)) continue;
            foreach (LevelOpening hole in openings.Where(o => o.Kind == OpeningKind.BlastHole))
                BlastHole(rubble, edge, run.Kind, LevelGeometry.ToMetres(hole.From), LevelGeometry.ToMetres(hole.To));
        }
        MarkFixtures(half);

        foreach (LevelOpening door in plan.Openings.Where(o => o.Kind == OpeningKind.Locked))
        {
            Vector2 at = MiddleOf(door);
            problems.Add(new LevelProblem(Severity.Warning, $"The locked door at {Spot(at)} is plain wall: there are no locked doors yet.", OnFloor(at)));
        }
    }

    internal static Vector2 MiddleOf(LevelOpening opening)
    {
        float at = LevelGeometry.ToMetres(opening.At), along = (LevelGeometry.ToMetres(opening.From) + LevelGeometry.ToMetres(opening.To)) / 2f;
        return opening.AlongX ? new Vector2(along, at) : new Vector2(at, along);
    }

    /// <summary>A wall to see over and not walk through.</summary>
    private static void HalfWall(Transform parent, string name, Edge run, Gap[] gaps)
    {
        const float half = HalfWallThickness / 2f;
        int index = 0;
        foreach (Vector2 piece in Pieces(run.From, run.To, half, gaps))
        {
            if (piece.y - piece.x < 0.05f) continue;
            string label = $"{name} {++index}";
            if (run.AlongX) Block(parent, label, piece.x, run.At - half, piece.y, run.At + half, HalfWallHeight);
            else Block(parent, label, run.At - half, piece.x, run.At + half, piece.y, HalfWallHeight);
        }
    }

    // ---------------------------------------------------------------- items

    private static void LevelItems(LevelPlan plan, LevelCatalog catalog, Transform parent, List<LevelProblem> problems)
    {
        Dictionary<string, int> placed = new();
        Transform[] built = new Transform[plan.Items.Count];
        for (int i = 0; i < plan.Items.Count; i++)
        {
            LevelItem item = plan.Items[i];
            CatalogEntry entry = catalog.Find(item.CatalogId);
            if (entry == null || entry.Prefab == null)
            {
                problems.Add(new LevelProblem(Severity.Error, entry == null
                    ? $"The catalog has no \"{item.CatalogId}\", so the one at {Spot(item.Position)} was left out."
                    : $"The catalog's \"{item.CatalogId}\" has no prefab, so the one at {Spot(item.Position)} was left out.", OnFloor(item.Position)));
                continue;
            }
            placed.TryGetValue(item.CatalogId, out int before);
            placed[item.CatalogId] = before + 1;
            built[i] = PlaceItem(item, entry, parent, $"{entry.Name} {before + 1}");
        }
        LevelBuildProblems.instance.NameItems(built.Select(item => item != null ? item.name : ""));

        // Once all are there: what one stands on can come after it in the plan.
        for (int i = 0; i < built.Length; i++)
        {
            LevelItem item = plan.Items[i];
            if (item.On < 0 || built[i] == null) continue;
            int under = plan.Items.FindIndex(other => other.Id == item.On);
            string wrong = under < 0 ? "stood on something that is no longer in the level"
                : built[under] == null ? $"stands on a \"{plan.Items[under].CatalogId}\" that couldn't be built"
                : LevelGeometry.TopOf(plan.Items[under], catalog) <= 0f ? $"stands on {built[under].name}, which has no top to stand on"
                : !LevelGeometry.Covers(plan.Items[under], catalog, item.Position) ? $"stands on {built[under].name}, which isn't under it" : null;
            if (wrong != null)
            {
                problems.Add(new LevelProblem(Severity.Warning, $"{built[i].name} at {Spot(item.Position)} {wrong}, so it was put on the floor. Move it to settle it.", OnFloor(item.Position)));
                continue;
            }
            built[i].position += Vector3.up * (BoundsOf(built[under].gameObject).min.y + LevelGeometry.TopOf(plan.Items[under], catalog));
            built[i].SetParent(built[under], true);
        }
    }

    private static Transform PlaceItem(LevelItem item, CatalogEntry entry, Transform parent, string name)
    {
        // The entry's own turn comes before the mirror, so mirrored it goes the other way.
        GameObject go = Prop(entry.Prefab, parent, name, item.Position.x, item.Position.y, item.Yaw + (item.Mirror ? -entry.YawOffset : entry.YawOffset));
        Vector3 scale = Vector3.Scale(entry.Prefab.transform.localScale, item.Scale);
        if (item.Mirror) scale.x = -scale.x;
        go.transform.localScale = scale;
        // Things with no collider hang where their prefab does (a picture at eye height). The rest stand on the floor.
        bool decor = go.GetComponentInChildren<Collider>(true) == null;
        Bounds footprint = LevelCatalog.Footprint(entry.Prefab);
        CentreOn(go, item.Position.x, item.Position.y, decor ? footprint.min.y * item.Scale.y : OffTheFloor);
        // By its own middle and not that of what it draws as it is turned, which shifts for anything uneven: a heap would
        // stand a few centimetres into what the plan has it beside.
        Vector2 middle = new((item.Mirror ? -footprint.center.x : footprint.center.x) * item.Scale.x, footprint.center.z * item.Scale.z);
        Vector2 at = item.Position - LevelGeometry.Turned(middle, item.Yaw + (item.Mirror ? -entry.YawOffset : entry.YawOffset));
        go.transform.position = new Vector3(at.x, go.transform.position.y, at.y);
        return go.transform;
    }

    // ---------------------------------------------------------------- enemies and markers

    private static void LevelEnemies(LevelPlan plan, Transform parent, List<LevelProblem> problems)
    {
        CapsuleCollider body = _officer.GetComponent<CapsuleCollider>();
        if (body == null)
        {
            problems.Add(new LevelProblem(Severity.Error, $"{OfficerPath} has no CapsuleCollider to stand it on the floor by, so no enemies were built.", parent.position));
            return;
        }
        float height = OffTheFloor + (body.height / 2f - body.center.y) * _officer.transform.localScale.y;

        foreach (LevelEnemy enemy in plan.Enemies)
        {
            GameObject officer = Officer(parent, "Officer", enemy.Position.x, enemy.Position.y, height, enemy.Route.ToArray());
            officer.transform.rotation = Quaternion.Euler(0f, enemy.Yaw, 0f);
            if (enemy.Kind == EnemyKind.Rusher)
                problems.Add(new LevelProblem(Severity.Note, $"The rusher at {Spot(enemy.Position)} is built as an officer: there are no rushers yet.", OnFloor(enemy.Position)));
            if (enemy.Gun != "pistol")
                problems.Add(new LevelProblem(Severity.Note, $"The enemy at {Spot(enemy.Position)} carries a pistol: there is no {enemy.Gun} yet.", OnFloor(enemy.Position)));
        }
    }

    /// <summary>Names the built enemies by room, numbered only where a room holds several.</summary>
    private static void NameEnemies(LevelPlan plan, Transform enemies)
    {
        // A Shell built on its own into an empty root, or enemies that couldn't be built.
        if (enemies == null || enemies.childCount != plan.Enemies.Count) return;
        string[] places = plan.Enemies.Select(e => LevelGeometry.RoomAt(plan, e.Position)?.Name ?? "Outside").ToArray();
        Dictionary<string, int> named = new();
        for (int i = 0; i < places.Length; i++)
        {
            named.TryGetValue(places[i], out int before);
            named[places[i]] = before + 1;
            enemies.GetChild(i).name = places.Count(p => p == places[i]) > 1 ? $"{places[i]} Officer {before + 1}" : $"{places[i]} Officer";
        }
    }

    private static void LevelMarkers(LevelPlan plan, Transform parent, List<LevelProblem> problems)
    {
        void Mark(LevelMarker marker, string name, Material material, string missing)
        {
            Plate(parent, name, marker.Position.x, marker.Position.y, material);
            problems.Add(new LevelProblem(Severity.Note, missing, OnFloor(marker.Position)));
        }
        foreach (LevelMarker marker in plan.Markers)
            switch (marker.Kind)
            {
                case MarkerKind.Start: break;   // Ruby herself stands there
                case MarkerKind.Exit: Mark(marker, "Floor Exit", ExitMaterial(), "The exit is a marker only: reaching it does nothing yet."); break;
                case MarkerKind.LevelStart:
                    Mark(marker, "Level Start (not wired yet)", PlanMaterial("Level Start", new Color(0.85f, 0.85f, 0.85f)), "The level start is a marker only, not wired yet.");
                    break;
                case MarkerKind.Restart:
                    Mark(marker, "Restart (not wired yet)", PlanMaterial("Restart", new Color(0.45f, 0.45f, 0.5f)), "The restart point is a marker only, not wired yet.");
                    break;
                default: problems.Add(new LevelProblem(Severity.Error, $"No way to build a {marker.Kind} marker.", OnFloor(marker.Position))); break;
            }
    }
}
