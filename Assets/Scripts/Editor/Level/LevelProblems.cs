using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// What is wrong with a level as it stands: what the build couldn't make, and what it made that won't work in play. The
/// list refreshes itself shortly after a rebuild, not in it, because the grid's bake costs more than an edit should.
/// </summary>
public static class LevelProblems
{
    // How deep the clear space through a doorway is, for spotting things left standing in it (m).
    private const float DoorwayDepth = 1f;
    // Off every side of a box that looks for what stands in it, so what only touches it doesn't count.
    private const float Skin = 0.02f;
    private const double RefreshDelay = 0.5;

    private static double _refreshAt = double.PositiveInfinity;

    /// <summary>The open level's problems as of the last refresh, worst first.</summary>
    public static IReadOnlyList<LevelProblem> Current { get; private set; } = Array.Empty<LevelProblem>();
    public static event Action Changed;

    // Whose list it is. Null until the first refresh and again after every script reload, when an empty list says nothing.
    private static LevelPlan _checked;

    [InitializeOnLoadMethod]
    private static void Hook()
    {
        LevelRebuild.Rebuilt += _ => RefreshSoon();
        EditorApplication.update += () =>
        {
            // Play bakes the grid itself, and the list would describe a scene in motion.
            if (EditorApplication.timeSinceStartup < _refreshAt || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Refresh();
        };
    }

    /// <summary>Whether a refresh has been asked for and hasn't come yet.</summary>
    internal static bool IsDue => !double.IsPositiveInfinity(_refreshAt);

    /// <summary>Asks for a refresh once edits have stopped for a moment.</summary>
    public static void RefreshSoon() => _refreshAt = EditorApplication.timeSinceStartup + RefreshDelay;

    private static void Refresh()
    {
        _refreshAt = double.PositiveInfinity;
        if (LevelRebuild.ActiveLevel(out LevelPlan plan, out LevelRoot root, out PathGrid grid)) Refresh(plan, root.transform, grid);
        else (Current, _checked) = (Array.Empty<LevelProblem>(), null);
        Changed?.Invoke();
    }

    internal static void Refresh(LevelPlan plan, Transform root, PathGrid grid) => (Current, _checked) = (Check(plan, root, grid), plan);

    /// <summary>Whether Current is about this plan's level.</summary>
    public static bool HasChecked(LevelPlan plan) => _checked != null && _checked == plan;

    /// <summary>The list in a few words, for the panel's first line.</summary>
    public static string Heading(LevelPlan plan) => !HasChecked(plan) ? "Not checked yet"
        : Current.Count == 0 ? "No problems found"
        : string.Join(", ", Current.GroupBy(p => p.Severity).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}{(g.Count() > 1 ? "s" : "")}"));

    /// <summary>Every problem with a built level, worst first. Bakes the grid to see where it can be walked.</summary>
    public static List<LevelProblem> Check(LevelPlan plan, Transform root, PathGrid grid)
    {
        List<LevelProblem> problems = new(LevelRebuild.LastBuildProblems);
        void Add(Severity severity, string message, Vector2 at) => problems.Add(new LevelProblem(severity, message, new Vector3(at.x, 0f, at.y)));

        // Things that move aren't on the grid here: they join it at Start, in play. So a way blocked only by crates counts
        // as open, which is right for the light ones an enemy shoves and generous to the rest.
        if (grid != null) grid.Bake();
        else Physics.SyncTransforms();

        CheckWay(plan, grid, Add);
        CheckRooms(plan, Add);
        CheckDressing(plan, Add);
        CheckWalls(plan, root, Add);
        CheckItems(plan, Add);
        CheckOverlaps(root, Add);
        CheckPosts(plan, root, grid, Add);
        CheckLights(plan, root, Add);
        return problems.OrderBy(p => p.Severity).ToList();
    }

    private delegate void Report(Severity severity, string message, Vector2 at);

    private static void CheckWay(LevelPlan plan, PathGrid grid, Report add)
    {
        LevelMarker start = plan.Marker(MarkerKind.Start), exit = plan.Marker(MarkerKind.Exit);
        Vector2 middle = PoliceStationBuilder.LevelArea(plan)?.center ?? Vector2.zero;
        if (start == null) add(Severity.Warning, "There is no start, so Ruby stays where she was and the way to the exit wasn't checked.", middle);
        if (exit == null) add(Severity.Warning, "There is no exit, so the way to it wasn't checked.", middle);
        if (start == null || exit == null || grid == null) return;
        if (!grid.Reaches(OnFloor(start.Position, grid), OnFloor(exit.Position, grid), PropRule.Forceful))
            add(Severity.Error, "Ruby can't reach the exit from the start.", exit.Position);
    }

    private static void CheckRooms(LevelPlan plan, Report add)
    {
        for (int i = 0; i < plan.Rooms.Count; i++)
            for (int j = i + 1; j < plan.Rooms.Count; j++)
                foreach (RectInt a in plan.Rooms[i].Rects)
                    foreach (RectInt b in plan.Rooms[j].Rects)
                        if (a.Overlaps(b))
                        {
                            Vector2 at = new(LevelGeometry.ToMetres(Mathf.Max(a.xMin, b.xMin)), LevelGeometry.ToMetres(Mathf.Max(a.yMin, b.yMin)));
                            add(Severity.Error, $"{plan.Rooms[i].Name} and {plan.Rooms[j].Name} lie over each other at {PoliceStationBuilder.Spot(at)}.", at);
                        }
    }

    // What dressing the rooms said at the time, kept because nothing in the scene shows what isn't there.
    private static void CheckDressing(LevelPlan plan, Report add)
    {
        foreach (LevelRoom room in plan.Rooms)
            foreach (bool wolves in new[] { false, true })
            {
                RoomDressing half = room.Half(wolves);
                if (half.Faults.Count + half.LeftOut.Count == 0 || room.Rects.Count == 0) continue;
                string whose = wolves ? $"{room.Name}, what the Wolves brought" : room.Name;
                Vector2 at = room.Rects[0].center * LevelPlan.Tick;
                foreach (string fault in half.Faults) add(Severity.Error, $"{whose}: {fault}", at);
                foreach (string leftOut in half.LeftOut) add(Severity.Note, $"{whose}: {leftOut}", at);
            }
    }

    // ---------------------------------------------------------------- walls and doorways

    private static void CheckWalls(LevelPlan plan, Transform root, Report add)
    {
        var walls = LevelGeometry.Segments(plan);
        List<WallPaint> adrift = plan.Paints.Where(p => !walls.Contains((p.X, p.Z, p.AlongX))).ToList();
        if (adrift.Count > 0)
        {
            Vector2 at = new(LevelGeometry.ToMetres(adrift[0].X), LevelGeometry.ToMetres(adrift[0].Z));
            add(Severity.Warning, $"{LevelGeometry.ToMetres(adrift.Count):0.##} m of painted wall is where there is no wall, starting at {PoliceStationBuilder.Spot(at)}.", at);
        }

        List<WallRun> runs = LevelGeometry.Runs(plan);
        foreach (LevelOpening door in plan.Openings)
        {
            Vector2 at = PoliceStationBuilder.MiddleOf(door);
            string name = $"The {Name(door.Kind)} at {PoliceStationBuilder.Spot(at)}";
            if (!Enumerable.Range(door.From, door.To - door.From).Any(i => walls.Contains(door.AlongX ? (i, door.At, true) : (door.At, i, false))))
            {
                add(Severity.Warning, $"{name} is where there is no wall, so it does nothing.", at);
                continue;
            }
            WallRun[] around = runs.Where(run => run.AlongX == door.AlongX && run.At == door.At && door.From >= run.From && door.To <= run.To).ToArray();
            if (around.Any(run => LevelGeometry.LetsBodiesThrough(run.Kind)))
            {
                add(Severity.Warning, $"{name} is in a wall that is already open, so it does nothing.", at);
                continue;
            }
            if (around.Length == 0)
                add(Severity.Error, $"{name} isn't wholly on one wall of one kind, so no gap was made for it.", at);
            foreach (WallRun run in runs)
                if (!LevelGeometry.LetsBodiesThrough(run.Kind) && run.AlongX != door.AlongX && run.At > door.From && run.At < door.To && run.From <= door.At && run.To >= door.At)
                    add(Severity.Error, $"{name} is split in two: a wall ends inside it.", at);
            if (door.Kind != OpeningKind.Locked) CheckClear(door, at, name, root, add);
        }
    }

    internal static string Name(OpeningKind kind) => kind switch
    {
        OpeningKind.DoubleDoor => "double doorway",
        OpeningKind.Locked => "locked doorway",
        OpeningKind.BlastHole => "blast hole",
        _ => "doorway",
    };

    private static void CheckClear(LevelOpening door, Vector2 at, string name, Transform root, Report add)
    {
        const float height = 3f;
        Transform items = root.Find("Items");
        if (items == null) return;
        float width = LevelGeometry.ToMetres(door.To - door.From);
        Vector3 size = door.AlongX ? new Vector3(width, height, DoorwayDepth) : new Vector3(DoorwayDepth, height, width);
        string[] standing = InBox(new Vector3(at.x, root.position.y + height / 2f, at.y), size / 2f - Vector3.one * Skin)
            .Where(hit => hit.transform.IsChildOf(items)).Select(hit => ChildOf(items, hit.transform).name).Distinct().ToArray();
        if (standing.Length > 0) add(Severity.Warning, $"{name} has {string.Join(", ", standing)} standing in it.", at);
    }

    // ---------------------------------------------------------------- items and enemies

    private static void CheckItems(LevelPlan plan, Report add)
    {
        for (int i = 0; i < plan.Items.Count; i++)
        {
            Vector2 at = plan.Items[i].Position;
            if (InOrAgainstARoom(plan, at)) continue;
            string name = LevelBuildProblems.instance.ItemName(plan, i) ?? plan.Items[i].CatalogId;
            add(Severity.Warning, $"{name} at {PoliceStationBuilder.Spot(at)} stands outside every room.", at);
        }
    }

    // Physics pushes a body out of what it starts inside, hard enough to throw a crate metres into the air. Two that can't
    // move stay put, and may be meant.
    private static void CheckOverlaps(Transform root, Report add)
    {
        Transform items = root.Find("Items");
        if (items == null) return;
        var solid = new List<(Transform item, bool loose, Collider[] colliders)>();
        foreach (Transform item in items)
        {
            Rigidbody body = item.GetComponentInChildren<Rigidbody>();
            solid.Add((item, body != null && !body.isKinematic, item.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).ToArray()));
        }
        // Wider than the wall it was, so what stood against that can be inside it.
        Transform cavedIn = root.Find("Shell/Caved In");
        Collider[] stones = cavedIn != null ? cavedIn.GetComponentsInChildren<Collider>() : Array.Empty<Collider>();
        foreach ((Transform item, _, Collider[] colliders) in solid.Where(s => s.loose && s.colliders.Any(a => stones.Any(b => Overlap(a, b)))))
        {
            Vector2 at = new(item.position.x, item.position.z);
            add(Severity.Warning, $"{item.name} at {PoliceStationBuilder.Spot(at)} is inside a caved-in wall, so it will be thrown out when play starts.", at);
        }
        for (int i = 0; i < solid.Count; i++)
            for (int j = i + 1; j < solid.Count; j++)
            {
                if (!solid[i].loose && !solid[j].loose) continue;
                if (!solid[i].colliders.Any(a => solid[j].colliders.Any(b => Overlap(a, b)))) continue;
                // At the later one, the likelier to have been put there by mistake.
                Vector2 at = new(solid[j].item.position.x, solid[j].item.position.z);
                add(Severity.Warning, $"{solid[j].item.name} at {PoliceStationBuilder.Spot(at)} is inside {solid[i].item.name}, so they will be thrown apart when play starts.", at);
            }
    }

    // Further than the hair that things placed side by side can share.
    private static bool Overlap(Collider a, Collider b) => a.bounds.Intersects(b.bounds)
        && Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out _, out float depth)
        && depth > Skin;

    // A tick past the floor still counts: a picture hangs on the wall's own line.
    private static bool InOrAgainstARoom(LevelPlan plan, Vector2 at)
    {
        Vector2 ticks = at / LevelPlan.Tick;
        return plan.Rooms.SelectMany(room => room.Rects)
            .Any(rect => ticks.x >= rect.xMin - 1 && ticks.x <= rect.xMax + 1 && ticks.y >= rect.yMin - 1 && ticks.y <= rect.yMax + 1);
    }

    private static void CheckPosts(LevelPlan plan, Transform root, PathGrid grid, Report add)
    {
        Transform enemies = root.Find("Enemies");
        // Not built, and the build has said why.
        if (enemies == null || enemies.childCount != plan.Enemies.Count) return;
        for (int i = 0; i < plan.Enemies.Count; i++)
        {
            Transform enemy = enemies.GetChild(i);
            Vector2 at = plan.Enemies[i].Position;
            string name = $"{enemy.name} at {PoliceStationBuilder.Spot(at)}";
            if (LevelGeometry.RoomAt(plan, at) == null)
                add(Severity.Warning, $"{name} stands outside every room, so no search or map covers their post.", at);

            Bounds body = enemy.GetComponent<CapsuleCollider>().bounds;
            // Lifted off the ground, which every body touches.
            string[] inside = InBox(body.center + Vector3.up * 0.1f, body.extents - Vector3.up * 0.1f)
                .Where(hit => !hit.transform.IsChildOf(enemy))
                .Select(hit => hit.attachedRigidbody != null ? hit.attachedRigidbody.name : hit.name).Distinct().ToArray();
            string stands = inside.Length > 0 ? $" stands in {string.Join(", ", inside)}" : " has something solid against them";
            if (grid != null && grid.Covers(OnFloor(at, grid)) && !grid.IsOpenSpot(OnFloor(at, grid)))
                add(Severity.Error, $"{name}{stands}, so they can't walk from their post.", at);
            else if (inside.Length > 0)
                add(Severity.Warning, $"{name}{stands}, and one will shove the other when play starts.", at);
        }
    }

    // ---------------------------------------------------------------- lights

    // The rooms' own lights count too: they are in the scene and not in the plan, and share the same shadow texture.
    private static void CheckLights(LevelPlan plan, Transform root, Report add)
    {
        UniversalRenderPipelineAsset settings = UniversalRenderPipeline.asset;
        if (settings == null)
        {
            add(Severity.Note, "The project isn't drawn by URP, so whether the lights' shadows fit wasn't checked.", Vector2.zero);
            return;
        }
        if (!settings.supportsAdditionalLightShadows) return;
        List<LevelLights.Shadowed> together = LevelLights.Worst(LevelLights.In(root.gameObject.scene, settings));
        long room = (long)settings.additionalLightsShadowmapResolution * settings.additionalLightsShadowmapResolution;
        if (together.Sum(light => light.Texels) <= room) return;

        // Round what can be done something about: the level's own, where most of them are.
        List<Vector2> own = together.Where(light => light.Light.transform.IsChildOf(root))
            .Select(light => new Vector2(light.Light.transform.position.x, light.Light.transform.position.z)).ToList();
        if (own.Count == 0) own.Add(together[0].Reach.center);
        IGrouping<LevelRoom, Vector2> most = own.GroupBy(at => LevelGeometry.RoomAt(plan, at)).OrderByDescending(group => group.Count()).First();
        string where = most.Key != null ? most.Key.Name : PoliceStationBuilder.Spot(most.First());
        add(Severity.Warning, $"{together.Count} lights can be on screen together round {where}, too many for the shadow texture, so all shadows there turn coarse. " +
            "Take some lights out or put them further apart.", most.First());
    }

    // ---------------------------------------------------------------- helpers

    private static Vector3 OnFloor(Vector2 at, PathGrid grid) => new(at.x, grid.transform.position.y, at.y);

    private static Collider[] InBox(Vector3 centre, Vector3 half) =>
        Physics.OverlapBox(centre, half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);

    private static Transform ChildOf(Transform group, Transform inside)
    {
        while (inside.parent != group) inside = inside.parent;
        return inside;
    }
}
