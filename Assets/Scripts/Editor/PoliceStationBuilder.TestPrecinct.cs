using UnityEditor;
using UnityEngine;

/// <summary>
/// The test precinct: an original 48 × 40 m test floor, a ring of corridors round a bullpen full of cover, every room
/// there to exercise one system (see the "Test precinct layout" page in the project). Tools > Ruby > Build Test
/// Precinct Scene saves Assets/Scenes/TestPrecinct.unity. It shares every helper with the police station; only the
/// layout below is its own. Coordinates are metres from the south-west corner, north (+Z) up the screen.
/// </summary>
public static partial class PoliceStationBuilder
{
    private const string PistolPath = "Assets/Prefabs/Pistol.prefab";
    // Interior glass walls: office partitions, shorter than the building's walls and thin.
    private const float GlassHeight = 3f;
    private const float GlassThickness = 0.1f;

    [MenuItem("Tools/Ruby/Build Test Precinct Scene")]
    public static void BuildTestPrecinct() => BuildScene(new Layout
    {
        Title = "Build Test Precinct",
        ScenePath = "Assets/Scenes/TestPrecinct.unity",
        AssetFolder = "TestPrecinct",
        RootName = "Test Precinct",
        Width = 48f,
        Depth = 40f,
        // In the lobby, facing the front counter.
        Start = new Vector3(24f, 0f, 1.8f),
        Scale = 1.5f,
        Rooms = PrecinctRooms,
        Walls = PrecinctWalls,
        Furniture = PrecinctFurniture,
        Decorate = PrecinctDecor,
        Lights = PrecinctLights,
        // Off-white, not paper white: with the light below, the floor sits well under bloom's threshold.
        FloorColor = new Color(0.8f, 0.8f, 0.79f),
        Officers = PrecinctOfficers,
    });

    private static void PrecinctRooms(Transform root)
    {
        Transform plan = AddRoom(root, "Floor Plan", R(0, 0, 48, 40)).transform;
        AddRoom(plan, "Lobby", R(12, 0, 36, 8));
        AddRoom(plan, "Records", R(0, 0, 12, 8));
        AddRoom(plan, "Lockers", R(36, 0, 48, 8));
        AddRoom(plan, "Cell Walk", R(0, 8, 4, 30));
        AddRoom(plan, "Cell A", R(4, 8, 12, 15));
        AddRoom(plan, "Cell B", R(4, 15, 12, 22));
        AddRoom(plan, "Cell C", R(4, 22, 12, 30));
        AddRoom(plan, "West Hall", R(12, 8, 15, 30));
        AddRoom(plan, "Bullpen", R(15, 8, 33, 30));
        AddRoom(plan, "Glass Office", R(20, 21, 28, 28));
        AddRoom(plan, "East Hall", R(33, 8, 36, 30));
        AddRoom(plan, "Evidence", R(36, 8, 48, 20));
        AddRoom(plan, "Interview", R(36, 20, 42, 30));
        AddRoom(plan, "Observation", R(42, 20, 48, 30));
        AddRoom(plan, "Briefing", R(0, 30, 20, 40));
        AddRoom(plan, "Break Room", R(20, 30, 30, 40));
        AddRoom(plan, "Armory", R(30, 30, 48, 40));
    }

    private static void PrecinctWalls(Transform root)
    {
        Transform outer = Group(root, "Outer Walls");
        Transform inner = Group(root, "Walls");

        // Shell: front doors in the south wall, windows where the plan marks glass.
        WallX(outer, "South Wall", 0f, 0f, 48f, Door(24f, 4f), Window(8f), Window(42f));
        WallZ(outer, "West Wall", 0f, 0f, 40f, Window(35f));
        WallX(outer, "North Wall", 40f, 0f, 48f, Window(9f), Window(41f));
        WallZ(outer, "East Wall", 48f, 0f, 40f, Window(14f));

        // Lobby and its side rooms; the bullpen's south wall with the gate and the two hall mouths.
        WallZ(inner, "Lobby West Wall", 12f, 0f, 8f, Door(4f));
        WallZ(inner, "Lobby East Wall", 36f, 0f, 8f, Door(4f));
        WallX(inner, "Records North Wall", 8f, 0f, 12f, Door(2f, 2.5f));
        WallX(inner, "Bullpen South Wall (Gate)", 8f, 12f, 36f, Door(13.5f, 3f), Door(24f, 3f), Door(34.5f, 3f));
        WallX(inner, "Lockers North Wall", 8f, 36f, 48f, Door(39f));

        // Cells off the cell walk.
        WallZ(inner, "Cell Fronts", 4f, 8f, 30f, Door(11.5f), Door(18.5f), Door(25.5f));
        WallX(inner, "Cell A / B", 15f, 4f, 12f);
        WallX(inner, "Cell B / C", 22f, 4f, 12f);
        WallZ(inner, "Cells East Wall", 12f, 8f, 30f);

        // The ring: west and east halls open into the bullpen at two points each.
        WallZ(inner, "Bullpen West Wall", 15f, 8f, 30f, Door(13f, 3f), Door(25f, 3f));
        WallZ(inner, "Bullpen East Wall", 33f, 8f, 30f, Door(13f, 3f), Door(25f, 3f));

        // East wing: evidence, interview and observation, the mirror between the last two.
        WallZ(inner, "East Wing West Wall", 36f, 8f, 30f, Door(12f), Door(27f));
        WallX(inner, "Evidence North Wall", 20f, 36f, 48f, Door(45f));
        WallZ(inner, "Interview / Observation", 42f, 20f, 30f, Mirror(25f));

        // North band: briefing, break room and armory, opening onto the cell walk, the halls and the bullpen.
        WallX(inner, "North Rooms South Wall", 30f, 0f, 48f, Door(2f, 2.5f), Door(13.5f, 2.5f), Door(25f), Door(34.5f, 2.5f));
        WallZ(inner, "Briefing / Break Room", 20f, 30f, 40f, Door(35f));
        WallZ(inner, "Break Room / Armory", 30f, 30f, 40f);

        // The glass office in the bullpen: see-through on every side, one door facing the gate.
        Transform glass = Group(root, "Glass Office Walls");
        GlassX(glass, "Glass Office South", 21f, 20f, 28f, Door(24f));
        GlassZ(glass, "Glass Office West", 20f, 21f, 28f);
        GlassZ(glass, "Glass Office East", 28f, 21f, 28f);
        GlassX(glass, "Glass Office North", 28f, 20f, 28f);
    }

    private static void PrecinctFurniture(Transform root)
    {
        Transform fixtures = Group(root, "Fixtures");
        Transform props = Group(root, "Props");

        // Lobby counter, in front of the gate.
        Block(fixtures, "Front Counter", 17f, 4.6f, 31f, 5.4f, 1.1f);

        // Bullpen: four pillars the whip can anchor to, a cover counter and two desk pods of facing desks.
        foreach (Vector2 at in new[] { P(18, 11), P(30, 11), P(18, 18), P(30, 18) }) Pillar(fixtures, at);
        Block(fixtures, "Cover Counter", 21f, 18.3f, 27f, 19.1f, 1.1f);
        float[] podX = { 21.5f, 26.5f }, podZ = { 13f, 15f };
        foreach (float x in podX)
            foreach (float z in podZ)
                _desks.Add(Prop(_table, props, $"Pod Desk {_desks.Count + 1}", x, Near(z, 14f), 90f));
        // Clear of the hall doorways (Z 23.5..26.5) and a metre off the glass office.
        _desks.Add(Prop(_table, props, "Side Desk West", 18f, 25f, 0f));
        _desks.Add(Prop(_table, props, "Side Desk East", 30f, 25f, 0f));
        _chiefsDesk = Prop(_table, props, "Office Desk", 24f, 24.75f, 90f);

        // Cells: a bunk each.
        Block(fixtures, "Cell A Bunk", 5.5f, Near(13.4f, 15f), 8f, Near(14.4f, 15f), 0.5f);
        Block(fixtures, "Cell B Bunk", 5.5f, Near(20.4f, 22f), 8f, Near(21.4f, 22f), 0.5f);
        Block(fixtures, "Cell C Bunk", 5.5f, Near(28.4f, 30f), 8f, Near(29.4f, 30f), 0.5f);

        // Evidence: three shelf runs with aisles between, and crates loose in the aisles.
        Block(fixtures, "Shelf 1", 38f, 10.6f, 46f, 11.2f, 2f);
        Block(fixtures, "Shelf 2", 38f, 13.6f, 46f, 14.2f, 2f);
        Block(fixtures, "Shelf 3", 38f, 16.6f, 46f, 17.2f, 2f);
        Vector2[] crates = { P(37.6f, 9.2f), P(47f, 9.6f), P(40.6f, 12.6f), P(44.6f, 15.6f), P(37.8f, 18.8f), P(46.8f, 19f) };
        for (int i = 0; i < crates.Length; i++) Prop(_crate, props, $"Evidence Crate {i + 1}", crates[i].x, crates[i].y, 15f * i);

        // Interview table; observation console against the mirror.
        Prop(_table, props, "Interview Table", 39f, 25f, 0f);
        Block(fixtures, "Observation Console", Near(42.4f, 42f), 22f, Near(43.2f, 42f), 28f, 1f);

        // Break room counter; armory table and rack.
        Block(fixtures, "Break Counter", 22f, Near(38.8f, 40f), 29.4f, Near(39.4f, 40f), 1f);
        Block(fixtures, "Armory Table", 36f, 33f, 42f, 34f, 1f);
        Block(fixtures, "Armory East Rack", Near(47.2f, 48f), 31f, Near(47.8f, 48f), 38f, 2f);
        MarkFixtures(fixtures);

        // Loose pistols on the armory table, for unarmed officers to run for (Rearm).
        GameObject pistol = AssetDatabase.LoadAssetAtPath<GameObject>(PistolPath);
        if (pistol != null)
            for (int i = 0; i < 3; i++) Prop(pistol, props, $"Armory Pistol {i + 1}", 37f + 2f * i, 33.5f, 90f, 1f);
        else Debug.LogWarning($"{_layout.Title}: no {PistolPath}, so the armory has no guns.");
    }

    private static void PrecinctDecor(Transform root)
    {
        Transform solid = Group(root, "Decor (Solid)");
        Transform dressing = Group(root, "Decor");

        // Lobby: loose benches either side, a bin each end.
        Model(Bench, solid, "Lobby Bench West", 14.5f, Near(1.3f, 0f), Long.X, 2.4f, heft: Heft.Medium);
        Model(Bench, solid, "Lobby Bench East", 33.5f, Near(1.3f, 0f), Long.X, 2.4f, heft: Heft.Medium);
        Model(BinRound, dressing, "Lobby Bin West", Near(12.8f, 12f), Near(7.2f, 8f), Long.Any, 0.5f, heft: Heft.Tiny);
        Model(BinRound, dressing, "Lobby Bin East", Near(35.2f, 36f), Near(7.2f, 8f), Long.Any, 0.5f, heft: Heft.Tiny);
        // On the bullpen wall beside the gate, not across it: centred on the gate, it hung in the doorway.
        Model(Television, dressing, "Lobby Screen", 18.75f, Near(7.55f, 8f), Long.X, 3f, y: 1.6f);

        // Records: two runs of filing cabinets, as many as fit the room's length.
        float cabinetsFrom = S(1f), cabinetsTo = S(10.6f);
        for (int i = 0, n = Fit(cabinetsFrom, cabinetsTo, 0.8f); i < n; i++)
        {
            float x = RowAt(cabinetsFrom, 0.8f, i);
            Locker(Cabinet, solid, $"Records Cabinet A{i + 1}", x, 2.3f, Long.Z, 1.22f);
            Locker(Cabinet, solid, $"Records Cabinet B{i + 1}", x, 4.8f, Long.Z, 1.22f);
        }

        // Lockers: rows along the south and north walls, a loose bench between.
        float lockersTo = S(48f) - 1.3f;
        for (int i = 0, n = Fit(S(36f) + 0.3f, lockersTo, 2.5f); i < n; i++)
            Locker(LockerRow, solid, $"Locker Row S{i + 1}", RowAt(S(36f) + 0.3f, 2.5f, i), Near(0.81f, 0f), Long.X, 2.4f);
        // The north row starts east of the door into evidence (X 38..40).
        for (int i = 0, n = Fit(S(40f) + 1.3f, lockersTo, 2.5f); i < n; i++)
            Locker(LockerRow, solid, $"Locker Row N{i + 1}", RowAt(S(40f) + 1.3f, 2.5f, i), Near(7.19f, 8f), Long.X, 2.4f);
        Model(Bench, solid, "Locker Bench", 42f, 4f, Long.X, 2.4f, heft: Heft.Medium);

        // Bullpen: a screen and a tower on every desk, loose; bins in the corners.
        foreach (GameObject desk in _desks)
        {
            Bounds top = BoundsOf(desk);
            OnDesk(desk, top, Monitor, "Monitor", -0.6f, 0.3f, Long.X, 0.8f);
            OnDesk(desk, top, Tower, "Computer", 1.2f, 0.2f, Long.Any, 0f);
        }
        Model(BinSquare, dressing, "Bullpen Bin SW", Near(15.8f, 15f), Near(8.8f, 8f), Long.Any, 0.5f, heft: Heft.Tiny);
        Model(BinSquare, dressing, "Bullpen Bin NE", Near(32.2f, 33f), Near(29.2f, 30f), Long.Any, 0.5f, heft: Heft.Tiny);
        Model(Sign, solid, "Bullpen Sign", 24f, 10f, Long.Any, 1.2f, heft: Heft.Small);

        // Glass office: a laptop on the desk and a stool.
        if (_chiefsDesk != null)
        {
            Bounds top = BoundsOf(_chiefsDesk);
            OnDesk(_chiefsDesk, top, Laptop, "Laptop", 0f, -0.2f, Long.Any, 0.5f);
        }
        Model(Stool, dressing, "Office Stool", 24f, Near(26.6f, 24.75f), Long.Any, 0f, heft: Heft.Tiny);

        // Interview: stools either end of the table. Observation: screens on the console.
        Model(Stool, dressing, "Interview Stool 1", 39f, Near(22.3f, 25f), Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Interview Stool 2", 39f, Near(27.7f, 25f), Long.Any, 0f, heft: Heft.Tiny);
        Model(WallLight, dressing, "Interview Light", Near(36.3f, 36f), 23f, Long.Any, 0f, y: 1.3f);
        Model(Monitor, dressing, "Observation Screen 1", Near(42.8f, 42f), 23.5f, Long.Z, 1f, y: 1.01f, heft: Heft.Tiny);
        Model(Monitor, dressing, "Observation Screen 2", Near(42.8f, 42f), 26.5f, Long.Z, 1f, y: 1.01f, heft: Heft.Tiny);

        // Briefing: three rows of loose benches either side of an aisle, a screen on the north wall.
        float[] rows = { 32.85f, 35.15f, 37.45f };
        // Benches in touching pairs, each pair anchored on its middle so it stays a pair when the layout is scaled.
        float[] seats = { Near(4.8f, 6f), Near(7.2f, 6f), Near(12.8f, 14f), Near(15.2f, 14f) };
        for (int r = 0; r < rows.Length; r++)
            for (int b = 0; b < seats.Length; b++)
                Model(Bench, solid, $"Briefing Bench {r + 1}-{b + 1}", seats[b], rows[r], Long.X, 2.4f, heft: Heft.Medium);
        Model(Television, dressing, "Briefing Screen", 10f, Near(39.55f, 40f), Long.X, 4f, y: 1.4f);

        // Break room: the round table with stools, a bin.
        Model(RoundTable, solid, "Break Table", 25f, 35f, Long.Any, 2f, heft: Heft.Large);
        Model(Stool, dressing, "Break Stool 1", Near(23.5f, 25f), 35f, Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Break Stool 2", Near(26.5f, 25f), 35f, Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Break Stool 3", 25f, Near(33.5f, 35f), Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Break Stool 4", 25f, Near(36.5f, 35f), Long.Any, 0f, heft: Heft.Tiny);
        Model(BinRound, dressing, "Break Bin", Near(20.7f, 20f), Near(39.2f, 40f), Long.Any, 0.5f, heft: Heft.Tiny);

        // Armory: locker rows along the north wall for the weapon racks.
        float weaponsFrom = S(30f) + 1f;
        for (int i = 0, n = Fit(weaponsFrom, S(48f) - 2.6f, 2.4f); i < n; i++)
            Locker(LockerRow, solid, $"Weapon Lockers {i + 1}", RowAt(weaponsFrom, 2.4f, i), Near(39.19f, 40f), Long.X, 2.4f);

        // Lights down the two halls and the cell walk.
        Model(WallLight, dressing, "West Hall Light", Near(14.7f, 15f), 19f, Long.Any, 0f, y: 1.3f);
        Model(WallLight, dressing, "East Hall Light", Near(33.3f, 33f), 19f, Long.Any, 0f, y: 1.3f);
        Model(WallLight, dressing, "Cell Walk Light", Near(0.3f, 0f), 19f, Long.Any, 0f, y: 1.3f);
    }

    private static void PrecinctOfficers(float height)
    {
        Transform enemies = new GameObject("Enemies").transform;

        // Each patrols a loop inside their own room or hall, on open floor.
        Officer(enemies, "Front Desk", 24f, 6.6f, height, P(17f, 6.6f), P(31f, 6.6f));
        Officer(enemies, "Records Clerk", 3f, 6.9f, height, P(1.5f, 6.6f), P(10.5f, 6.6f));
        Officer(enemies, "Locker Room", 46.5f, 5.5f, height, P(38f, 5.5f), P(46f, 5.5f), P(46f, 2.4f), P(38f, 2.4f));
        Officer(enemies, "Cell Walk Guard", 2f, 12f, height, P(2f, 9.5f), P(2f, 28.5f));
        Officer(enemies, "West Hall", 13.5f, 20f, height, P(13.5f, 9.5f), P(13.5f, 28.5f));
        Officer(enemies, "Bullpen 1", 19.5f, 16.5f, height, P(19.5f, 10f), P(28.5f, 10f), P(28.5f, 17f), P(19.5f, 17f));
        Officer(enemies, "Bullpen 2", 27f, 20f, height, P(17f, 20f), P(31f, 20f));
        Officer(enemies, "Office", 24f, 26.6f, height, P(21f, 27f), P(27f, 27f), P(27f, 22.3f), P(21f, 22.3f));
        Officer(enemies, "East Hall", 34.5f, 15f, height, P(34.5f, 9.5f), P(34.5f, 28.5f));
        Officer(enemies, "Evidence Clerk", 37f, 12.4f, height, P(37f, 12.4f), P(47f, 12.4f), P(47f, 15.4f), P(37f, 15.4f));
        Officer(enemies, "Interviewer", 37f, 28f, height, P(37f, 21f), P(41f, 21f), P(41f, 29f), P(37f, 29f));
        Officer(enemies, "Briefing", 10f, 31.5f, height, P(1.5f, 31.5f), P(18.5f, 31.5f), P(18.5f, 38.8f), P(1.5f, 38.8f));
        Officer(enemies, "Break Room", 21.5f, 31.5f, height, P(21.5f, 31.5f), P(28.5f, 31.5f), P(28.5f, 37.5f), P(21.5f, 37.5f));
        Officer(enemies, "Armorer", 38f, 36f, height, P(32f, 32f), P(46f, 32f), P(46f, 37.5f), P(32f, 37.5f));
    }

    // ---------------------------------------------------------------- lighting

    /// <summary>
    /// The low, neutral light every room shares, then the look on top of it (PoliceStationBuilder.Look.cs). The sun
    /// points straight down: slanted, it made the 6 m walls throw long shadow slabs across every room, which read as an
    /// open-air set. It is kept well under full so a room's own lights have something to add to, and high enough that
    /// Ruby, enemies and bullets still read in a room with none.
    /// </summary>
    private static void PrecinctLights(Transform root)
    {
        BaseLight();
        DressPrecinct(root, LookTitle, LobbyLightingPath);
    }

    private static void BaseLight()
    {
        foreach (Light sun in Object.FindObjectsByType<Light>())
        {
            if (sun.type != LightType.Directional) continue;
            sun.enabled = true;
            sun.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            // SampleScene's sun runs on a colour temperature, which tints a neutral floor beige.
            sun.useColorTemperature = false;
            sun.intensity = 0.6f;
            sun.color = new Color(0.93f, 0.933f, 0.965f);
            sun.shadows = LightShadows.Soft;
        }
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.169f, 0.173f, 0.204f);

        // Nothing beyond the building: no skybox, and the camera clears to black past the dark ground round it.
        RenderSettings.skybox = null;
        foreach (Camera cam in Object.FindObjectsByType<Camera>())
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
        }
    }

    // ---------------------------------------------------------------- precinct helpers

    /// <summary>
    /// A plan coordinate `v` that keeps its real distance from `anchor` (a wall, or the table a stool sits at) when
    /// the layout is scaled, instead of drifting off it: the scaled anchor plus the unscaled offset, given back in
    /// plan metres for the helpers to scale. Rows of models that touch (lockers, cabinets) anchor on their first one.
    /// </summary>
    private static float Near(float v, float anchor) => anchor + (v - anchor) / _layout.Scale;

    /// <summary>How many models `pitch` apart fit between `from` and `to` (scene metres), so a row fills its wall at any scale.</summary>
    private static int Fit(float from, float to, float pitch) => Mathf.Max(0, Mathf.FloorToInt((to - from) / pitch + 0.001f));

    /// <summary>The `i`th slot of a row starting at `from` (scene metres), in plan metres for the helpers to scale.</summary>
    private static float RowAt(float from, float pitch, int i) => (from + pitch * (i + 0.5f)) / _layout.Scale;

    /// <summary>
    /// A square pillar, the Wall prefab stood on end: static, with a grapple node of its own as an anchor, because walls
    /// carry none. The node is copied off the crate, as MakeGrabbable does.
    /// </summary>
    private static void Pillar(Transform parent, Vector2 at)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(_wall, parent);
        go.name = $"Pillar ({at.x:0.#}, {at.y:0.#})";
        go.transform.SetPositionAndRotation(new Vector3(S(at.x), WallHeight / 2f, S(at.y)), Quaternion.identity);
        go.transform.localScale = new Vector3(1f, WallHeight, 1f);

        Component node = _crate.GetComponent("GrappleNode");
        if (node == null)
        {
            Debug.LogWarning($"{_layout.Title}: {CratePath} has no GrappleNode to copy, so the whip can't anchor to {go.name}.");
            return;
        }
        GameObject anchor = new("Anchor");
        anchor.transform.SetParent(go.transform, false);
        // Just inside the west face: sight ignores only the surface within the grapple's Mount Skip of a node.
        anchor.transform.localPosition = new Vector3(-0.33f, 0f, 0f);
        UnityEditorInternal.ComponentUtility.CopyComponent(node);
        UnityEditorInternal.ComponentUtility.PasteComponentAsNew(anchor);
    }

    private static void GlassX(Transform parent, string name, float z, float x1, float x2, params Gap[] gaps)
        => GlassWall(parent, name, true, z, x1, x2, gaps);

    private static void GlassZ(Transform parent, string name, float x, float z1, float z2, params Gap[] gaps)
        => GlassWall(parent, name, false, x, z1, z2, gaps);

    /// <summary>
    /// An interior glass wall: thin clear panes with box colliders, solid to bodies, bullets and the grid but marked
    /// SeeThrough, so officers see across. Broken at each gap for a door, like Wall. With `seeThrough` off it is frosted
    /// glass, which blocks sight and looks it.
    /// </summary>
    private static void GlassWall(Transform parent, string name, bool alongX, float at, float from, float to, Gap[] gaps, bool seeThrough = true)
    {
        at = S(at); from = S(from); to = S(to);
        int index = 0;
        foreach (Vector2 piece in Pieces(from, to, GlassThickness / 2f, gaps))
        {
            float length = piece.y - piece.x;
            if (length < 0.05f) continue;
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"{name} {++index}";
            go.transform.SetParent(parent, false);
            float mid = (piece.x + piece.y) / 2f;
            go.transform.position = alongX ? new Vector3(mid, GlassHeight / 2f, at) : new Vector3(at, GlassHeight / 2f, mid);
            go.transform.localScale = alongX ? new Vector3(length, GlassHeight, GlassThickness) : new Vector3(GlassThickness, GlassHeight, length);
            go.GetComponent<Renderer>().sharedMaterial = GlassMaterial(frosted: !seeThrough);
            if (seeThrough) go.AddComponent<SeeThrough>();
        }
    }
}
