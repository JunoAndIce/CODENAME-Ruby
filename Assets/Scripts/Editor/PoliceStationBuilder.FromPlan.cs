using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Builds a scene from a floor plan exported by the precinct lobby planner (its JSON, saved as it comes out of the
/// page). Tools > Ruby > Build Precinct Floor 1 Scene reads Assets/Scenes/PrecinctFloor1/plan.json and saves
/// Assets/Scenes/PrecinctFloor1.unity: to change the level, edit the plan in the planner, replace that file and build
/// again.
///
/// The planner's rules are kept: where two rooms share a wall the more open side wins, doors are gaps, the smallest
/// room holding a point is the one it's in, and rotation 0 faces north. Plan metres are multiplied by the plan's scale;
/// crates and furniture keep their own size, as in the other levels. A plan may reach past its own origin (a forecourt
/// at negative Z), so it is moved to start at (0, 0); names and warnings give the planner's own coordinates.
///
/// Anything the plan asks for that can't be built, or won't work as drawn, is logged. Enemies are officers on the plan's
/// posts (see PlanOfficers).
/// </summary>
public static partial class PoliceStationBuilder
{
    private const string OutsideZone = "outside";
    // How deep the clear space through a doorway is, for spotting things left standing in it.
    private const float DoorwayDepth = 1f;

    // Where rooms meet, the first of these either of them asks for is built. The planner also has half walls and one-way
    // mirrors; a plan that uses one is refused until there is something to build it from.
    private static readonly string[] WallKinds = { "open", "glass", "bars", "solid" };

    private static readonly Dictionary<string, (string Label, string Prefab)> Crates = new()
    {
        ["crate_t"] = ("Tiny Crate", CratePath2),
        ["crate_s"] = ("Small Crate", "Assets/Prefabs/Crate_Small.prefab"),
        ["crate"] = ("Medium Crate", CratePath),
        ["crate_l"] = ("Large Crate", "Assets/Prefabs/Crate_Heavy.prefab"),
        ["crate_h"] = ("Huge Crate", "Assets/Prefabs/Crate_Huge.prefab"),
        ["crate_i"] = ("Immovable Crate", "Assets/Prefabs/Crate_Imm.prefab"),
    };

    // ---------------------------------------------------------------- the planner's JSON

    // Field names are the JSON's own, which is how JsonUtility matches them.
    [Serializable] private class Plan { public float scale; public PlanFloor[] floors; }
    [Serializable] private class PlanFloor { public string name; public PlanRoom[] rooms; public PlanProp[] props; }
    [Serializable] private class PlanSides { public string n, e, s, w; }
    [Serializable] private class PlanDoor { public string side; public float at, w; public bool locked; }
    [Serializable] private class PlanProp { public string k, gun; public float x, z, rot; }

    [Serializable]
    private class PlanRoom
    {
        public string name, zone;
        public float x1, z1, x2, z2;
        public PlanSides sides;
        public PlanDoor[] doors;

        public float Area => (x2 - x1) * (z2 - z1);
        public bool Holds(Vector2 p) => p.x > x1 && p.x < x2 && p.y > z1 && p.y < z2;

        public Edge EdgeOn(string side) => side switch
        {
            "n" => new Edge(true, z2, x1, x2, sides.n),
            "s" => new Edge(true, z1, x1, x2, sides.s),
            "e" => new Edge(false, x2, z1, z2, sides.e),
            "w" => new Edge(false, x1, z1, z2, sides.w),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, $"{name} has a door on a side that isn't n, e, s or w"),
        };
    }

    /// <summary>A stretch of wall on one line: along X at a Z, or along Z at an X.</summary>
    private readonly struct Edge
    {
        public readonly bool AlongX;
        public readonly float At, From, To;
        public readonly string Kind;

        public Edge(bool alongX, float at, float from, float to, string kind)
        {
            AlongX = alongX;
            At = Cm(at);
            From = Cm(from);
            To = Cm(to);
            Kind = kind;
        }

        public float Middle => (From + To) / 2f;
        public Vector2 Point(float along, float across = 0f) => AlongX ? new Vector2(along, At + across) : new Vector2(At + across, along);

        // To the centimetre, so edges typed on the same line compare equal.
        public static float Cm(float v) => Mathf.Round(v * 100f) / 100f;
    }

    private readonly struct Doorway
    {
        public readonly Edge Span;
        public readonly bool Locked;
        public readonly string Label;
        public Doorway(Edge span, bool locked, string label) { Span = span; Locked = locked; Label = label; }
        public bool IsIn(Edge run) => Span.AlongX == run.AlongX && Span.At == run.At && Span.From >= run.From && Span.To <= run.To;
    }

    private static PlanFloor _plan;
    // Planner coordinates minus this are the level's.
    private static Vector2 _planOrigin;
    // Materials made this build, by name, so each is made and written once.
    private static readonly Dictionary<string, Material> _planMaterials = new();

    // ---------------------------------------------------------------- building

    [MenuItem("Tools/Ruby/Build Precinct Floor 1 Scene")]
    public static void BuildPrecinctFloor1()
    {
        const string title = "Build Precinct Floor 1", folder = "PrecinctFloor1";
        LevelPlan level = LevelRebuild.AllPlans().FirstOrDefault(plan => plan.ScenePath == ScenePathOf(folder));
        if (level != null)
        {
            Debug.LogWarning($"{title}: {ScenePathOf(folder)} is built from {level.name} now, and this would replace it. Use the level editor.", level);
            return;
        }
        BuildFromPlan(title, folder, "Precinct Floor 1");
    }

    private static string PlanPathOf(string assetFolder) => $"Assets/Scenes/{assetFolder}/plan.json";
    private static string ScenePathOf(string assetFolder) => $"Assets/Scenes/{assetFolder}.unity";

    private static void BuildFromPlan(string title, string assetFolder, string rootName)
    {
        string path = PlanPathOf(assetFolder);
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        if (json == null)
        {
            Debug.LogError($"{title}: no plan at {path}. Export it from the planner and save it there.");
            return;
        }
        List<string> warnings = new();
        string wrong = ReadPlan(json.text, warnings, out float scale);
        if (wrong.Length > 0)
        {
            Debug.LogError($"{title}: {path}: {wrong} Nothing was built.");
            return;
        }
        foreach (string warning in warnings) Debug.LogWarning($"{title}: {warning}");
        _planMaterials.Clear();
        PlanProp start = _plan.props.First(p => p.k == "ruby");

        BuildScene(new Layout
        {
            Title = title,
            ScenePath = ScenePathOf(assetFolder),
            AssetFolder = assetFolder,
            RootName = rootName,
            Width = _plan.rooms.Max(r => r.x2),
            Depth = _plan.rooms.Max(r => r.z2),
            Start = new Vector3(start.x, 0f, start.z),
            Scale = scale,
            Rooms = PlanRooms,
            Walls = PlanWalls,
            Furniture = PlanProps,
            Decorate = PlanPaving,
            Officers = PlanOfficers,
            Lights = root =>
            {
                BaseLight();
                DressPrecinct(root, title, null);
            },
        });
    }

    /// <summary>Reads the planner's JSON into _plan, moved to start at (0, 0). Returns why it can't be used, or nothing.</summary>
    private static string ReadPlan(string json, List<string> warnings, out float scale)
    {
        Plan plan = JsonUtility.FromJson<Plan>(json);
        scale = plan.scale;
        if (plan.floors == null || plan.floors.Length == 0 || plan.floors[0].rooms.Length == 0 || plan.scale <= 0f)
            return "The plan has no rooms or no scale.";
        _plan = plan.floors[0];
        if (plan.floors.Length > 1) warnings.Add($"The plan has {plan.floors.Length} floors and only the first, {_plan.name}, was read.");

        string[] unknown = _plan.rooms.SelectMany(r => new[] { r.sides.n, r.sides.e, r.sides.s, r.sides.w })
            .Where(kind => !WallKinds.Contains(kind)).Distinct().ToArray();
        if (unknown.Length > 0) return $"The plan uses walls that can't be read yet ({string.Join(", ", unknown)}).";
        int starts = _plan.props.Count(p => p.k == "ruby");
        if (starts != 1) return $"The plan needs exactly one Ruby start and has {starts}.";

        _planOrigin = new Vector2(_plan.rooms.Min(r => r.x1), _plan.rooms.Min(r => r.z1));
        foreach (PlanRoom room in _plan.rooms)
        {
            room.x1 -= _planOrigin.x;
            room.x2 -= _planOrigin.x;
            room.z1 -= _planOrigin.y;
            room.z2 -= _planOrigin.y;
        }
        foreach (PlanProp prop in _plan.props)
        {
            prop.x -= _planOrigin.x;
            prop.z -= _planOrigin.y;
        }
        return "";
    }

    private static void PlanRooms(Transform root)
    {
        Transform floor = AddRoom(root, "Floor Plan", R(0f, 0f, _layout.Width, _layout.Depth)).transform;
        foreach (PlanRoom room in _plan.rooms) AddRoom(floor, room.name, R(room.x1, room.z1, room.x2, room.z2));
    }

    // ---------------------------------------------------------------- walls

    private static void PlanWalls(Transform root)
    {
        Transform outer = Group(root, "Outer Walls"), inner = Group(root, "Walls");
        Transform glass = Group(root, "Glass Walls"), bars = Group(root, "Bars"), street = Group(root, "Street Edge");
        List<Edge> runs = WallRuns();
        List<Doorway> doors = Doorways();
        CheckDoorways(runs, doors);

        foreach (Edge run in runs)
        {
            Gap[] gaps = doors.Where(d => !d.Locked && d.IsIn(run)).Select(d => Door(d.Span.Middle, d.Span.To - d.Span.From)).ToArray();
            string name = NameOf(run);
            switch (run.Kind)
            {
                case "solid": Wall(FacesOutside(run) ? outer : inner, name, run.AlongX, run.At, run.From, run.To, gaps); break;
                case "glass": GlassWall(glass, name, run.AlongX, run.At, run.From, run.To, gaps); break;
                case "bars": BarsWall(bars, name, run, gaps); break;
                // Open between two rooms is no wall at all.
                case "open": if (OnTheVoid(run)) StreetEdge(street, name, run); break;
            }
        }
    }

    /// <summary>The floor's walls: every line cut where a room begins or ends, then joined up again where its neighbour is the same kind.</summary>
    private static List<Edge> WallRuns()
    {
        List<Edge> runs = new();
        var lines = _plan.rooms.SelectMany(r => new[] { "n", "e", "s", "w" }.Select(r.EdgeOn)).GroupBy(e => (e.AlongX, e.At));
        foreach (var line in lines)
        {
            float[] cuts = line.SelectMany(e => new[] { e.From, e.To }).Distinct().OrderBy(v => v).ToArray();
            Edge? last = null;
            for (int i = 0; i < cuts.Length - 1; i++)
            {
                float middle = (cuts[i] + cuts[i + 1]) / 2f;
                string[] wanted = line.Where(e => e.From < middle && e.To > middle).Select(e => e.Kind).ToArray();
                if (wanted.Length == 0) continue;
                Edge run = new(line.Key.AlongX, line.Key.At, cuts[i], cuts[i + 1], WallKinds.First(wanted.Contains));
                // Joined across rooms, so a doorway on the line where two rooms meet isn't cut in half by a wall's end.
                if (last is Edge before && before.To == run.From && before.Kind == run.Kind
                    && FacesOutside(before) == FacesOutside(run) && OnTheVoid(before) == OnTheVoid(run))
                {
                    run = new Edge(run.AlongX, run.At, before.From, run.To, run.Kind);
                    runs.RemoveAt(runs.Count - 1);
                }
                runs.Add(run);
                last = run;
            }
        }
        return runs;
    }

    private static List<Doorway> Doorways()
    {
        List<Doorway> doors = new();
        foreach (PlanRoom room in _plan.rooms)
            foreach (PlanDoor door in room.doors)
            {
                Edge side = room.EdgeOn(door.side);
                float centre = side.From + door.at;
                Edge span = new(side.AlongX, side.At, centre - door.w / 2f, centre + door.w / 2f, "door");
                Vector2 at = span.Point(centre) + _planOrigin;
                doors.Add(new Doorway(span, door.locked, $"{room.name}'s {door.side.ToUpperInvariant()} door at ({at.x:0.##}, {at.y:0.##})"));
            }
        return doors;
    }

    /// <summary>Says which doors won't work as drawn. They are built as drawn all the same: where a door goes is the plan's to decide.</summary>
    private static void CheckDoorways(List<Edge> runs, List<Doorway> doors)
    {
        foreach (Doorway door in doors)
        {
            if (door.Locked) Debug.LogWarning($"{_layout.Title}: {door.Label} is locked, and there are no locked doors yet, so the wall was left whole there.");
            if (!runs.Any(run => run.Kind != "open" && door.IsIn(run)))
                Debug.LogWarning($"{_layout.Title}: {door.Label} isn't wholly on one wall, so no gap was made for it.");
            foreach (Edge run in runs)
                if (run.Kind != "open" && run.AlongX != door.Span.AlongX && run.At > door.Span.From && run.At < door.Span.To
                    && run.From <= door.Span.At && run.To >= door.Span.At)
                    Debug.LogWarning($"{_layout.Title}: {door.Label} is split in two: the {run.Kind} {NameOf(run)} ends inside it.");
        }
    }

    private static PlanRoom PlanRoomAt(Vector2 p) => _plan.rooms.Where(r => r.Holds(p)).OrderBy(r => r.Area).FirstOrDefault();

    private static PlanRoom[] RoomsBeside(Edge run) => new[] { PlanRoomAt(run.Point(run.Middle, -0.3f)), PlanRoomAt(run.Point(run.Middle, 0.3f)) };

    private static bool OnTheVoid(Edge run) => RoomsBeside(run).Contains(null);

    /// <summary>Part of the building's shell, kept apart from the inner walls in the Hierarchy.</summary>
    private static bool FacesOutside(Edge run) => RoomsBeside(run).Any(r => r == null || r.zone == OutsideZone);

    /// <summary>Named by where it is in the planner, so a wall in the Hierarchy can be found on the page.</summary>
    private static string NameOf(Edge run)
    {
        Vector2 from = run.Point(run.From) + _planOrigin, to = run.Point(run.To) + _planOrigin;
        return run.AlongX ? $"Wall z {from.y:0.##}, x {from.x:0.##} to {to.x:0.##}" : $"Wall x {from.x:0.##}, z {from.y:0.##} to {to.y:0.##}";
    }

    /// <summary>
    /// Cell bars: one collider a stretch, solid to bodies, bullets and the grid like the glass, and marked SeeThrough.
    /// The posts are wider than the rails, so from straight above they read as a row of bars and not as a thin wall.
    /// </summary>
    private static void BarsWall(Transform parent, string name, Edge run, Gap[] gaps)
    {
        const float post = 0.14f, rail = 0.06f, spacing = 0.4f;
        int index = 0;
        foreach (Vector2 piece in Pieces(S(run.From), S(run.To), GlassThickness / 2f, gaps))
        {
            float length = piece.y - piece.x;
            if (length < 0.05f) continue;
            float mid = (piece.x + piece.y) / 2f;
            Transform holder = Group(parent, $"{name} {++index}");
            holder.SetPositionAndRotation(run.AlongX ? new Vector3(mid, 0f, S(run.At)) : new Vector3(S(run.At), 0f, mid),
                Quaternion.Euler(0f, run.AlongX ? 0f : 90f, 0f));
            BoxCollider box = holder.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, GlassHeight / 2f, 0f);
            box.size = new Vector3(length, GlassHeight, GlassThickness);
            holder.gameObject.AddComponent<SeeThrough>();

            int posts = Mathf.Max(2, Mathf.RoundToInt(length / spacing) + 1);
            for (int i = 0; i < posts; i++)
                Visual(holder, "Bar", PrimitiveType.Cylinder, Steel(),
                    new Vector3(Mathf.Lerp(-length / 2f, length / 2f, i / (posts - 1f)), GlassHeight / 2f, 0f), new Vector3(post, GlassHeight / 2f, post));
            foreach (float height in new[] { 0.15f, GlassHeight - 0.15f })
                Visual(holder, "Rail", PrimitiveType.Cube, Steel(), new Vector3(0f, height, 0f), new Vector3(length, rail, rail));
        }
    }

    /// <summary>
    /// An open side with nothing built beyond it. The ground runs on only a few metres past the plan, so an unseen wall
    /// stands on the line, or Ruby walks off the edge of the world.
    /// </summary>
    private static void StreetEdge(Transform parent, string name, Edge run)
    {
        Transform edge = Group(parent, name.Replace("Wall", "Edge"));
        Vector2 middle = run.Point(run.Middle);
        edge.position = new Vector3(S(middle.x), WallHeight / 2f, S(middle.y));
        float length = S(run.To - run.From) + WallThickness;
        edge.gameObject.AddComponent<BoxCollider>().size = run.AlongX
            ? new Vector3(length, WallHeight, WallThickness) : new Vector3(WallThickness, WallHeight, length);
    }

    // ---------------------------------------------------------------- props

    private static void PlanProps(Transform root)
    {
        Transform fixtures = Group(root, "Fixtures"), props = Group(root, "Props"), decor = Group(root, "Decor");
        Dictionary<string, int> placed = new();
        List<string> standIns = new();

        foreach (PlanProp p in _plan.props)
        {
            bool turned = Mathf.Abs(p.rot % 180f) > 45f;
            Long along = turned ? Long.Z : Long.X;

            // Numbered only where there are several, so the one front counter is just that.
            string Named(string label)
            {
                placed.TryGetValue(p.k, out int before);
                placed[p.k] = before + 1;
                return _plan.props.Count(other => other.k == p.k) > 1 ? $"{label} {before + 1}" : label;
            }
            GameObject Fixture(string label, float width, float depth, float height)
            {
                float w = turned ? depth : width, d = turned ? width : depth;
                return Block(fixtures, Named(label), p.x - w / 2f, p.z - d / 2f, p.x + w / 2f, p.z + d / 2f, height);
            }
            void StandIn(string label, Vector3 size, Heft heft, Color color)
            {
                LooseBox(props, Named(label), p.x, p.z, size, heft, PlanMaterial(label, color));
                if (!standIns.Contains(label)) standIns.Add(label);
            }

            if (Crates.TryGetValue(p.k, out var crate))
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(crate.Prefab);
                if (prefab == null) Debug.LogWarning($"{_layout.Title}: no {crate.Prefab}, so a {crate.Label} was left out.");
                else Prop(prefab, props, Named(crate.Label), p.x, p.z, p.rot);
                continue;
            }
            switch (p.k)
            {
                case "officer" or "rusher" or "rector": break;   // PlanOfficers, after every wall and prop is in
                case "ruby": break;   // the layout's Start
                case "exit": ExitMarker(decor, p); break;

                // Fixed, and sized by the plan, so they grow with it as the walls do.
                case "counter": Fixture("Front Counter", 6f, 0.8f, 1.1f); break;
                case "turnstile": Fixture("Turnstile", 0.4f, 1.2f, 1f); break;
                case "vending": Fixture("Vending Machine", 1f, 0.8f, 2f); break;
                case "eblocker": Fixture("E-Blocker Cabinet", 1f, 0.4f, 2f); break;
                case "scanner": ScannerArch(fixtures, Named("Scanner Arch"), p, turned); break;
                case "pillar": Pillar(fixtures, P(p.x, p.z)); break;
                case "kiosk": Model(Terminal, fixtures, Named("Parabellum Kiosk"), p.x, p.z, along, 0f, solid: true); break;
                case "photowall":
                    // At eye height with no collider: a picture is nothing to walk round.
                    GameObject photos = Fixture("Squad Photo Wall", 3f, 0.2f, 1.2f);
                    Object.DestroyImmediate(photos.GetComponent<Collider>());
                    photos.transform.position += Vector3.up * 1.2f;
                    break;

                // The Table prefab is four metres long, and runs along Z until it's turned.
                case "table": Prop(_table, props, Named("Table"), p.x, p.z, p.rot + 90f); break;
                case "desk": SetWeight(Prop(_table, props, Named("Desk"), p.x, p.z, p.rot + 90f), Heft.Large); break;
                case "chair": Model(Stool, props, Named("Chair"), p.x, p.z, Long.Any, 0f, heft: Heft.Tiny); break;
                case "bench": Model(Bench, props, Named("Lobby Bench"), p.x, p.z, along, 2.4f, heft: Heft.Medium); break;

                case "planter": StandIn("Planter", new Vector3(0.8f, 0.9f, 0.8f), Heft.Small, new Color(0.36f, 0.52f, 0.38f)); break;
                case "cooler": StandIn("Water Cooler", new Vector3(0.5f, 1.3f, 0.5f), Heft.Small, new Color(0.55f, 0.72f, 0.82f)); break;
                case "extinguisher": StandIn("Fire Extinguisher", new Vector3(0.3f, 0.6f, 0.3f), Heft.Tiny, PropColor); break;

                default: Debug.LogWarning($"{_layout.Title}: no way to build a \"{p.k}\", so it was left out."); break;
            }
        }

        MarkFixtures(fixtures);
        CheckDoorwaysClear(fixtures, props);
        if (standIns.Count > 0) Debug.Log($"{_layout.Title}: plain boxes stand in for models the project doesn't have: {string.Join(", ", standIns)}.");
    }

    // ---------------------------------------------------------------- enemies

    /// <summary>
    /// Every enemy on the plan is an officer from the officer prefab, on the plan's spot and facing its arrow, with no
    /// route: an officer with no route idles at their post, which is what the planner draws. The planner's rushers and its
    /// shotgun and carbine are things the game doesn't have yet, so those are plain officers with the prefab's pistol, and
    /// the log names them; Rector isn't an enemy on this floor and is left out.
    /// </summary>
    private static void PlanOfficers(float height)
    {
        Transform enemies = new GameObject("Enemies").transform;
        var posts = _plan.props.Where(p => p.k is "officer" or "rusher").Select(p => (Prop: p, Room: PlanRoomAt(new Vector2(p.x, p.z)))).ToList();
        foreach (PlanProp rector in _plan.props.Where(p => p.k == "rector"))
            Debug.LogWarning($"{_layout.Title}: Captain Rector at {PlanPoint(rector)} was left out: Rector isn't an enemy on this floor.");

        Dictionary<string, int> named = new();
        List<string> rushers = new(), planGuns = new();
        foreach (var (p, room) in posts)
        {
            // Named by room, numbered only where a room holds several, so they can be found against the plan.
            string place = room != null ? room.name : "Outside";
            named.TryGetValue(place, out int before);
            named[place] = before + 1;
            string name = posts.Count(other => other.Room == room) > 1 ? $"{place} Officer {before + 1}" : $"{place} Officer";
            if (room == null) Debug.LogWarning($"{_layout.Title}: {name} at {PlanPoint(p)} stands outside every room, so no search or map covers their post.");

            GameObject officer = Officer(enemies, name, p.x, p.z, height);
            // The planner's 0 faces north (+Z) and turns clockwise seen from above, as Unity's yaw does.
            officer.transform.rotation = Quaternion.Euler(0f, p.rot, 0f);
            if (p.k == "rusher") rushers.Add(name);
            else if (!string.IsNullOrEmpty(p.gun) && p.gun != "pistol") planGuns.Add($"{name} ({p.gun})");
        }

        CheckPostsClear(enemies);
        Debug.Log($"{_layout.Title}: placed {posts.Count} officers, each idling at their post.");
        if (rushers.Count > 0)
            Debug.Log($"{_layout.Title}: there are no rushers yet, so {rushers.Count} hold their post as officers with a pistol: {string.Join(", ", rushers)}.");
        if (planGuns.Count > 0)
            Debug.Log($"{_layout.Title}: only the pistol is in the game, so these officers carry it in place of the plan's gun: {string.Join(", ", planGuns)}.");
    }

    /// <summary>Says which officers stand in something solid, which would shove them out or jam them at the start of play.</summary>
    private static void CheckPostsClear(Transform enemies)
    {
        Physics.SyncTransforms();
        foreach (Transform officer in enemies)
        {
            if (!officer.TryGetComponent(out CapsuleCollider body)) continue;
            Bounds b = body.bounds;
            // Lifted off the ground, which every body touches.
            Vector3 centre = b.center + Vector3.up * 0.1f, half = b.extents - Vector3.up * 0.1f;
            string[] inside = Physics.OverlapBox(centre, half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                .Where(hit => !hit.transform.IsChildOf(officer))
                .Select(hit => hit.attachedRigidbody != null ? hit.attachedRigidbody.name : hit.name).Distinct().ToArray();
            if (inside.Length > 0)
                Debug.LogWarning($"{_layout.Title}: {officer.name} at {PlanPoint(officer.position)} stands in {string.Join(", ", inside)}. Move the post in the plan.");
        }
    }

    private static string PlanPoint(PlanProp p) => $"({p.x + _planOrigin.x:0.##}, {p.z + _planOrigin.y:0.##})";
    private static string PlanPoint(Vector3 world) => $"({world.x / _layout.Scale + _planOrigin.x:0.##}, {world.z / _layout.Scale + _planOrigin.y:0.##})";

    private static void CheckDoorwaysClear(params Transform[] groups)
    {
        foreach (Doorway door in Doorways())
        {
            if (door.Locked) continue;
            Vector2 middle = door.Span.Point(door.Span.Middle);
            float width = S(door.Span.To - door.Span.From);
            Bounds opening = new(new Vector3(S(middle.x), 1.5f, S(middle.y)),
                door.Span.AlongX ? new Vector3(width, 3f, DoorwayDepth) : new Vector3(DoorwayDepth, 3f, width));
            foreach (Transform group in groups)
                foreach (Transform prop in group)
                    if (BoundsOf(prop.gameObject).Intersects(opening))
                        Debug.LogWarning($"{_layout.Title}: {prop.name} stands in {door.Label}.");
        }
    }

    /// <summary>Two posts and a beam to walk through. The beam has no collider, or the grid would call the arch shut.</summary>
    private static void ScannerArch(Transform parent, string name, PlanProp p, bool turned)
    {
        const float height = 2.5f, post = 0.2f;
        float width = S(1.2f), depth = S(0.6f);
        Transform arch = Group(parent, name);
        arch.SetPositionAndRotation(new Vector3(S(p.x), 0f, S(p.z)), Quaternion.Euler(0f, turned ? 90f : 0f, 0f));
        foreach (float side in new[] { -1f, 1f })
            Visual(arch, "Post", PrimitiveType.Cube, Steel(), new Vector3(side * (width - post) / 2f, height / 2f, 0f), new Vector3(post, height, depth))
                .AddComponent<BoxCollider>();
        Visual(arch, "Beam", PrimitiveType.Cube, Steel(), new Vector3(0f, height + 0.1f, 0f), new Vector3(width, 0.2f, 0.3f));
    }

    /// <summary>A plain box as loose as a crate, for a prop with no model yet. Real metres, as crates are.</summary>
    private static void LooseBox(Transform parent, string name, float x, float z, Vector3 size, Heft heft, Material material)
    {
        Transform holder = Group(parent, name);
        holder.position = new Vector3(S(x), 0.01f, S(z));
        Visual(holder, "Box", PrimitiveType.Cube, material, Vector3.up * size.y / 2f, size);
        BoxCollider box = holder.gameObject.AddComponent<BoxCollider>();
        box.center = Vector3.up * size.y / 2f;
        box.size = size;
        MakeGrabbable(holder.gameObject, heft);
    }

    /// <summary>Where the plan puts the floor's exit. Only a marker: nothing in the game ends a floor yet.</summary>
    private static void ExitMarker(Transform parent, PlanProp p)
    {
        Plate(parent, "Floor Exit", p.x, p.z, ExitMaterial());
        Debug.Log($"{_layout.Title}: Floor Exit is a marker only. Reaching it does nothing yet.");
    }

    /// <summary>A flat square on the floor that marks a spot.</summary>
    private static void Plate(Transform parent, string name, float x, float z, Material material)
    {
        Transform plate = Group(parent, name);
        plate.position = new Vector3(S(x), 0f, S(z));
        Visual(plate, "Plate", PrimitiveType.Cube, material, Vector3.up * 0.01f, new Vector3(S(1.2f), 0.02f, S(1.2f)));
    }

    private static Material ExitMaterial() => PlanMaterial("Exit", new Color(0.25f, 0.7f, 0.45f));

    // ---------------------------------------------------------------- paving and parts

    private static void PlanPaving(Transform root)
    {
        foreach (PlanRoom room in _plan.rooms.Where(r => r.zone == OutsideZone)) Pave(root, room.name, R(room.x1, room.z1, room.x2, room.z2));
    }

    /// <summary>Pavement under an outside room, a hair above the building's floor so it draws on top. Visual only, as that floor is.</summary>
    private static void Pave(Transform root, string room, Rect area)
    {
        // Not Station/Pavement.mat: that one fades to black, for a street only seen through the glass. This is walked on.
        Material pavement = PlanMaterial("Pavement", new Color(0.353f, 0.365f, 0.4f));
        // A Plane is 10 m square.
        Visual(root, $"{room} Pavement", PrimitiveType.Plane, pavement, new Vector3(area.center.x, 0.004f, area.center.y),
            new Vector3(area.width / 10f, 1f, area.height / 10f));
    }

    /// <summary>A shape with no collider, placed in its parent's space.</summary>
    private static GameObject Visual(Transform parent, string name, PrimitiveType shape, Material material, Vector3 position, Vector3 scale)
    {
        GameObject go = GameObject.CreatePrimitive(shape);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    // Reported by DressPrecinct at the end of the build if it's gone.
    private static Material Steel() => AssetDatabase.LoadAssetAtPath<Material>(StationMaterialFolder + "/StationSteel.mat");

    private static Material PlanMaterial(string name, Color color)
    {
        // One that was never saved goes when its scene is closed.
        if (!_planMaterials.TryGetValue(name, out Material material) || material == null) _planMaterials[name] = material = ToonMaterial(name, color);
        return material;
    }
}
