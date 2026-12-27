using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds Assets/Scenes/PoliceStation.unity, a police station floor laid out from Juno's sketch: restroom stalls, two
/// holding cells, the archive hall and its stairs, interrogation and observation, break room, storage, meeting room,
/// the chief's office, the bullpen of desks, the android stations, and reception with its benches, glass door and
/// security gate. Tools > Ruby > Build Police Station Scene.
///
/// The scene starts as a copy of SampleScene, so the camera, light, volume, pooler, Intel and Ruby come over with every
/// setting and every reference between them intact. Rebuilding those by hand would silently miss a field. Then the old
/// level is cleared and the station is laid out in clean world coordinates: the floor's top at y = 0, X to the right
/// and Z up the screen (the camera looks straight down with +Z at the top), one unit a metre.
///
/// Walls are Wall prefab instances, as in SampleScene, and doorways are gaps between them: the grid sees a gap as floor
/// and needs about 1.5 m, so every door here is 2 m (the front entrance and glass door 4 m). Fixed furniture is plain
/// boxes with no Rigidbody, so the grid bakes it as static; desks and tables are the Table prefab, so they can be shoved
/// and thrown like SampleScene's. Every area is a Room, nested under one floor-sized room, for searches and maps.
/// Dressing comes from Assets/Models (lockers, terminals, benches, stools, screens, bins, lights, signs), placed by
/// each model's bounds since they import at Blender's scale and turn. Pieces against a wall (lockers, terminals,
/// cabinets) are fixed, with a box collider the grid bakes as static. Free-standing ones (benches, signs, bins, stools,
/// the round table, the desks' computers and monitors) are loose like the crates, so the whip can grab and throw them.
/// Wall screens and lights get no collider.
///
/// Running it again replaces the scene, so tweak the layout here rather than in the scene, or stop using the tool once
/// the scene has been hand-edited.
/// </summary>
public static partial class PoliceStationBuilder
{
    private const string TemplatePath = "Assets/Scenes/SampleScene.unity";
    private const string WallPath = "Assets/Prefabs/Wall.prefab";
    private const string TablePath = "Assets/Prefabs/Table.prefab";
    private const string CratePath = "Assets/Prefabs/Crate_Medium.prefab";
    private const string OfficerPath = "Assets/Prefabs/officer.prefab";

    /// <summary>
    /// One level the builder can make: where it's saved, its bounding rectangle (X 0..Width, Z 0..Depth), the steps
    /// that lay it out, and Ruby's start. The police station and the test precinct (PoliceStationBuilder.TestPrecinct.cs)
    /// share every helper below; only these differ.
    /// </summary>
    private sealed class Layout
    {
        public string Title, ScenePath, AssetFolder, RootName;
        public float Width, Depth;
        public Vector3 Start;
        // Spreads the plan out: every coordinate in the build steps (rooms, walls, doors, props, officers) is
        // multiplied by it, so the plan is written once in its own metres. Sizes that are about bodies stay as they
        // are: wall and door heights, wall thickness, window width, model lengths and patrol point radii.
        public float Scale = 1f;
        public System.Action<Transform> Rooms, Walls, Furniture, Decorate;
        // Optional: lights the level (room lights, the sun's mood). Left null, the scene keeps SampleScene's lighting.
        public System.Action<Transform> Lights;
        // Optional: the floor gets its own material in this colour (saved in the level's asset folder). Left null, it
        // keeps SampleScene's floor material.
        public Color? FloorColor;
        // Optional: places the enemies. Left null, the level is built without any.
        public System.Action<float> Officers;
        // Where the level's own materials are saved. Left null, Assets/Scenes/{AssetFolder}. Empty, they aren't saved at
        // all and live only in the scene.
        public string MaterialFolder;
        // The level's own materials are made once and then left as they are, so a colour tuned by hand outlasts a rebuild.
        public bool KeepsMaterials;
    }

    // The layout being built, set for the length of one build.
    private static Layout _layout;
    private static float Width => S(_layout.Width);
    private static float Depth => S(_layout.Depth);
    /// <summary>A plan coordinate in scene metres, by the layout's Scale.</summary>
    private static float S(float v) => v * _layout.Scale;
    private static string ScenePath => _layout.ScenePath;
    private static string MeshFolder => _layout.MaterialFolder ?? $"Assets/Scenes/{_layout.AssetFolder}";
    // As tall as the window model (wallThreeWindowPlaster), so windows sit flush in the outer walls. Taller than the
    // grid's 3 m band, which is fine: the grid tests a body's height, and anything above it changes nothing.
    private const float WallHeight = 6f;
    // The window model's own length, near enough, so fitting it to the gap barely rescales it.
    private const float WindowWidth = 3.8f;
    // Which way the mirror's glass faces. The glass should show on the interrogation side (the suspect sees a mirror)
    // and be missing from the observation side (the officers see through). If it comes out the wrong way round, flip this.
    private const bool MirrorFlip = false;
    private const float WallThickness = 0.4f;
    private const float DoorWidth = 2f;
    // Fallbacks when SampleScene has no officer or floor to measure from.
    private const float DefaultBodyHeight = 1.1f;

    private static GameObject _wall, _table, _crate, _officer;
    private static Material _blockMaterial;
    private static int _wallCount, _missingModels;
    private static readonly List<GameObject> _desks = new();
    private static GameObject _crateTemplate;
    private static GameObject _chiefsDesk;

    [MenuItem("Tools/Ruby/Build Police Station Scene")]
    public static void Build() => BuildScene(new Layout
    {
        Title = "Build Police Station",
        ScenePath = "Assets/Scenes/PoliceStation.unity",
        AssetFolder = "PoliceStation",
        RootName = "Police Station",
        // X 0..46, Z 0..65 (the stalls stick up to 65; the rest of the north wall is at 60).
        Width = 46f,
        Depth = 65f,
        // Just inside the front doors.
        Start = new Vector3(14f, 0f, 2.5f),
        Rooms = BuildRooms,
        Walls = BuildWalls,
        Furniture = BuildFurniture,
        Decorate = Decorate,
        Officers = BuildOfficers,
    });

    private static void BuildScene(Layout layout)
    {
        _layout = layout;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog(layout.Title, "Leave Play mode first.", "OK");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null &&
            !EditorUtility.DisplayDialog(layout.Title, $"{ScenePath} already exists. Replace it with a fresh build?", "Replace", "Cancel"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (!LoadPrefabs()) return;
        _wallCount = 0;
        _missingModels = 0;
        _desks.Clear();
        _crateTemplate = null;
        _glassMeshes.Clear();
        ForgetMaterials();
        _prop = null;
        _chiefsDesk = null;

        if (!StartFromTemplate()) return;
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        StripTemplateLevel(scene, out Transform ruby, out PathGrid grid, out float enemyHeight, out Material floorMaterial);

        Transform station = new GameObject(layout.RootName).transform;
        if (layout.FloorColor is Color floorColor) floorMaterial = FloorMaterial(floorColor);
        BuildFloor(station, floorMaterial, new Rect(0f, 0f, Width, Depth));
        if (grid == null) grid = new GameObject("PathGrid").AddComponent<PathGrid>();
        PlaceGrid(grid, station);
        layout.Rooms(station);
        layout.Walls(station);
        layout.Furniture(station);
        layout.Decorate(station);
        layout.Lights?.Invoke(station);
        layout.Officers?.Invoke(enemyHeight);

        if (ruby != null) ruby.SetPositionAndRotation(new Vector3(S(layout.Start.x), ruby.position.y, S(layout.Start.z)), Quaternion.identity);
        else Debug.LogWarning($"{layout.Title}: SampleScene had no PlayerController, so there's no Ruby in the level. Drop the Red prefab in at the start.");

        // Pictures for checking the build by eye (Logs/{AssetFolder}-overview.png, -ruby.png). Before the save, so the
        // camera it borrows is back in place when the scene is written.
        SavePreviews(_layout.AssetFolder);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AddToBuildSettings(ScenePath);
        Debug.Log($"{_layout.Title}: saved {ScenePath} with {_wallCount} wall pieces." +
                  (_missingModels > 0 ? $" {_missingModels} decoration models weren't found and were skipped (see the warnings)." : ""));
    }

    /// <summary>
    /// Empties a scene copied from the template down to its machinery: Ruby (null when it has none) at her height over a
    /// floor at 0, the grid (null when it has none) at the top of the scene, the camera, the lights and the managers.
    /// </summary>
    private static void StripTemplateLevel(Scene scene, out Transform ruby, out PathGrid grid, out float enemyHeight, out Material floorMaterial)
    {
        // Measure before clearing: how high Ruby's and an officer's pivots stood above SampleScene's floor, so they
        // stand on this one at the same height instead of dropping in or sinking.
        GameObject[] roots = scene.GetRootGameObjects();
        Transform oldFloor = FindDeep(roots, "Floor");
        float oldFloorTop = 0f;
        floorMaterial = null;
        if (oldFloor != null && oldFloor.TryGetComponent(out Renderer floorRenderer))
        {
            oldFloorTop = floorRenderer.bounds.max.y;
            floorMaterial = floorRenderer.sharedMaterial;
        }
        PlayerController player = null;
        EnemyController sampleEnemy = null;
        grid = null;
        foreach (GameObject root in roots)
        {
            if (player == null) player = root.GetComponentInChildren<PlayerController>(true);
            if (sampleEnemy == null) sampleEnemy = root.GetComponentInChildren<EnemyController>(true);
            if (grid == null) grid = root.GetComponentInChildren<PathGrid>(true);
        }
        // Ruby's whole prefab moves, not just the object carrying PlayerController.
        ruby = player != null ? player.transform.root : null;
        // The new floor's top is at 0.
        if (ruby != null) ruby.position += Vector3.down * oldFloorTop;
        enemyHeight = sampleEnemy != null ? sampleEnemy.transform.position.y - oldFloorTop : DefaultBodyHeight;

        // Keep the scene's machinery, drop SampleScene's level. The grid is kept for its tuning and moved out first,
        // because it sits under the old floor.
        if (grid != null) grid.transform.SetParent(null, true);
        foreach (GameObject root in roots)
        {
            if (ruby != null && root.transform == ruby) continue;
            if (root.name == "Level")
            {
                // The camera, light and volume stay; walls, items and the floor go.
                foreach (Transform child in ChildrenOf(root.transform))
                    if (child.GetComponent<Camera>() == null && child.GetComponent<Light>() == null && !child.name.Contains("Volume"))
                        Object.DestroyImmediate(child.gameObject);
                continue;
            }
            if (root.name is "Pooler" or "Intel" or "Camera Focus") continue;
            if (grid != null && root == grid.gameObject) continue;
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>Loads the prefabs every build is made from. False, with an error, when one is missing.</summary>
    private static bool LoadPrefabs()
    {
        _wall = AssetDatabase.LoadAssetAtPath<GameObject>(WallPath);
        _table = AssetDatabase.LoadAssetAtPath<GameObject>(TablePath);
        _crate = AssetDatabase.LoadAssetAtPath<GameObject>(CratePath);
        _officer = AssetDatabase.LoadAssetAtPath<GameObject>(OfficerPath);
        if (_wall == null || _table == null || _crate == null || _officer == null)
        {
            Debug.LogError($"{_layout.Title}: a prefab is missing (needs {WallPath}, {TablePath}, {CratePath}, {OfficerPath}).");
            return false;
        }
        Renderer wallRenderer = _wall.GetComponentInChildren<Renderer>();
        _blockMaterial = wallRenderer != null ? wallRenderer.sharedMaterial : null;
        // Kept from the last build, they'd put another level's materials on this one.
        if (_materialsFrom != MeshFolder) ForgetMaterials();
        _materialsFrom = MeshFolder;
        return true;
    }

    // The folder the remembered materials belong to.
    private static string _materialsFrom;

    private static void ForgetMaterials()
    {
        _glass = _frosted = null;
        _planMaterials.Clear();
    }

    /// <summary>
    /// Puts the template at ScenePath. A scene that's already there has its file written over rather than deleted and
    /// copied, so its .meta, and with it the scene's GUID, stays: deleting gave every rebuild a new GUID, which left the
    /// build list's entry naming a scene that no longer existed. Nothing may be open while the file is replaced, or
    /// Unity finds the open scene changed underneath it.
    /// </summary>
    private static bool StartFromTemplate()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
        {
            if (AssetDatabase.CopyAsset(TemplatePath, ScenePath)) return true;
            Debug.LogError($"{_layout.Title}: couldn't copy {TemplatePath} to {ScenePath}.");
            return false;
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        File.Copy(TemplatePath, ScenePath, overwrite: true);
        AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
        return true;
    }

    // ---------------------------------------------------------------- floor and grid

    /// <summary>The ground under `area` and round it, and the building's own floor in `material` on top.</summary>
    private static void BuildFloor(Transform station, Material material, Rect area)
    {
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.SetParent(station, false);
        // A Plane is 10 m square. It reaches 4 m past the outer walls, past the grid's 2 m margin: the grid calls that
        // margin walkable, so a body sent out the front door (to cover, a firing spot) must find ground there. With the
        // floor stopping at the walls they walked off its edge, fell, and were left on no PathGrid for good.
        floor.transform.localPosition = new Vector3(area.center.x, 0f, area.center.y);
        floor.transform.localScale = new Vector3((area.width + 8f) / 10f, 1f, (area.height + 8f) / 10f);
        // That ground outside is dark, so the building reads as an interior with its edge at the outer walls.
        Material outside = OutsideMaterial();
        if (outside != null) floor.GetComponent<Renderer>().sharedMaterial = outside;

        // The building's own floor: a second plane, the building's size, a hair above the ground so it draws on top.
        // Visual only: the ground's collider carries everything, so nothing steps up a ledge at the walls.
        GameObject inside = GameObject.CreatePrimitive(PrimitiveType.Plane);
        inside.name = "Floor Inside";
        inside.transform.SetParent(station, false);
        Object.DestroyImmediate(inside.GetComponent<Collider>());
        inside.transform.localPosition = new Vector3(area.center.x, 0.002f, area.center.y);
        inside.transform.localScale = new Vector3(area.width / 10f, 1f, area.height / 10f);
        if (material != null) inside.GetComponent<Renderer>().sharedMaterial = material;
    }

    /// <summary>The dark ground round the building, saved as {MeshFolder}/Outside.mat.</summary>
    // Black, so the ground runs seamlessly into the black background past it.
    private static Material OutsideMaterial() => ToonMaterial("Outside", Color.black);

    private static void PlaceGrid(PathGrid grid, Transform station)
    {
        grid.transform.SetParent(station, false);
        grid.transform.localScale = Vector3.one;
        SizeGrid(grid, new Rect(0f, 0f, Width, Depth));
    }

    /// <summary>Puts the grid over `area` in scene metres.</summary>
    internal static void SizeGrid(PathGrid grid, Rect area)
    {
        grid.transform.SetPositionAndRotation(new Vector3(area.center.x, 0f, area.center.y), Quaternion.identity);
        // A couple of metres past the outer walls on every side, so the grid's edge never stands in for a wall.
        SerializedObject so = new(grid);
        so.FindProperty("_size").vector2Value = area.size + new Vector2(4f, 4f);
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // ---------------------------------------------------------------- rooms

    private static void BuildRooms(Transform station)
    {
        // The floor-sized room: every other room nests inside it, as SampleScene's Floor Plan does.
        Transform plan = AddRoom(station, "Floor Plan", R(0, 0, _layout.Width, _layout.Depth)).transform;

        AddRoom(plan, "Lobby", R(0, 0, 46, 10));
        AddRoom(plan, "Security Gate", R(28, 4.5f, 32, 10));
        AddRoom(plan, "Bullpen", R(0, 10, 32, 28));
        AddRoom(plan, "Holding Area", R(0, 28, 9.5f, 38), R(5.5f, 38, 9.5f, 42), R(9.5f, 35, 23.5f, 42), R(23, 28, 32, 42));
        AddRoom(plan, "Chief's Office", R(9.5f, 28, 23, 35));
        AddRoom(plan, "Archive Hall", R(0, 38, 5.5f, 54));
        AddRoom(plan, "Archive Stairs", R(5.5f, 50, 23.5f, 54));
        AddRoom(plan, "Cell 1", R(5.5f, 42, 14.5f, 50));
        AddRoom(plan, "Cell 2", R(14.5f, 42, 23.5f, 50));
        AddRoom(plan, "East Hall", R(23.5f, 42, 32, 60));
        AddRoom(plan, "Restroom", R(5.5f, 54, 23.5f, 60));
        AddRoom(plan, "Stall 1", R(5.5f, 60, 10, 65));
        AddRoom(plan, "Stall 2", R(10, 60, 14.5f, 65));
        AddRoom(plan, "Stall 3", R(14.5f, 60, 19, 65));
        AddRoom(plan, "Stall 4", R(19, 60, 23.5f, 65));
        AddRoom(plan, "Interrogation", R(32, 51, 46, 60));
        AddRoom(plan, "Observation", R(32, 42, 46, 51));
        AddRoom(plan, "Break Room", R(32, 33, 46, 42));
        AddRoom(plan, "Storage", R(32, 28, 46, 33));
        AddRoom(plan, "Meeting Room", R(32, 10, 46, 28));
    }

    /// <summary>A rectangle from its corners, (x1, z1) to (x2, z2).</summary>
    private static Rect R(float x1, float z1, float x2, float z2) => Rect.MinMaxRect(S(x1), S(z1), S(x2), S(z2));

    private static Room AddRoom(Transform parent, string name, params Rect[] rects)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        // The object sits at the first rectangle's centre so its handles and label land in the room.
        Vector3 origin = new(rects[0].center.x, 0f, rects[0].center.y);
        go.transform.position = origin;
        Room room = go.AddComponent<Room>();

        SerializedObject so = new(room);
        SerializedProperty list = so.FindProperty("_rects");
        list.arraySize = rects.Length;
        for (int i = 0; i < rects.Length; i++)
        {
            SerializedProperty rect = list.GetArrayElementAtIndex(i);
            rect.FindPropertyRelative("Offset").vector3Value = new Vector3(rects[i].center.x, 0f, rects[i].center.y) - origin;
            rect.FindPropertyRelative("Size").vector2Value = rects[i].size;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
        return room;
    }

    // ---------------------------------------------------------------- walls

    private static void BuildWalls(Transform station)
    {
        Transform outer = Group(station, "Outer Walls");
        Transform inner = Group(station, "Walls");

        // Outer shell. The front entrance is the 4 m gap in the south wall; windows line the lobby, the bullpen, the
        // archive hall, the meeting and break rooms and the east hall, roughly where the sketch marks them.
        WallX(outer, "South Wall", 0f, 0f, 46f, Door(14f, 4f), Window(5f), Window(22f), Window(38f));
        WallZ(outer, "West Wall", 0f, 0f, 54f, Window(14f), Window(20f), Window(26f), Window(33f), Window(50f));
        WallX(outer, "Archive North Wall", 54f, 0f, 5.5f);
        WallZ(outer, "Restroom West Wall", 5.5f, 54f, 65f);
        WallX(outer, "Stalls North Wall", 65f, 5.5f, 23.5f);
        WallZ(outer, "Stalls East Wall", 23.5f, 60f, 65f);
        WallX(outer, "North Wall", 60f, 23.5f, 46f, Window(28f));
        WallZ(outer, "East Wall", 46f, 0f, 60f, Window(5f), Window(15f), Window(22f), Window(37f));

        // Reception: the bullpen's south wall, with the glass door at the end of the security-gate lane, and the
        // gate itself, a 2 m opening between two short posts.
        WallX(inner, "Bullpen South Wall (Glass Door)", 10f, 0f, 46f, Door(30f, 4f));
        WallZ(inner, "Gate Lane West", 28f, 4.5f, 10f);
        WallZ(inner, "Gate Lane East", 32f, 4.5f, 10f);
        WallX(inner, "Security Gate", 4.5f, 28f, 32f, Door(30f));

        // The east rooms, each opening west.
        WallZ(inner, "East Rooms West Wall", 32f, 10f, 60f, Door(23f), Door(30.5f), Door(39f), Door(45f), Door(57.5f));
        WallX(inner, "Meeting / Storage", 28f, 32f, 46f);
        WallX(inner, "Storage / Break Room", 33f, 32f, 46f);
        WallX(inner, "Break Room / Observation", 42f, 32f, 46f);
        // The one-way mirror: the window model on its own, glass on one side only (see Wall). Solid, so nobody sees
        // through it in the game's sense: a mirror that sight crosses would need its own collider rules.
        WallX(inner, "Observation / Interrogation", 51f, 32f, 46f, Mirror(39f));

        // The chief's office, door on the bullpen side.
        WallX(inner, "Office South Wall", 28f, 9.5f, 23f, Door(16.5f));
        WallX(inner, "Office North Wall", 35f, 9.5f, 23f);
        WallZ(inner, "Office West Wall", 9.5f, 28f, 35f);
        WallZ(inner, "Office East Wall", 23f, 28f, 35f);

        // Cells, the archive stairs above them, and the archive hall down the west side.
        WallX(inner, "Cell Fronts", 42f, 5.5f, 23.5f, Door(10f), Door(19f));
        WallZ(inner, "Cell Divider", 14.5f, 42f, 50f);
        WallX(inner, "Cells / Archive Stairs", 50f, 5.5f, 23.5f);
        WallZ(inner, "Cells East Wall (Restroom Door)", 23.5f, 42f, 60f, Door(56.5f));
        WallZ(inner, "Archive Hall East Wall", 5.5f, 38f, 54f, Door(52f));
        WallX(inner, "Archive Hall South Wall", 38f, 0f, 5.5f, Door(2.75f));

        // Restroom and stalls.
        WallX(inner, "Restroom South Wall", 54f, 5.5f, 23.5f);
        WallX(inner, "Stall Fronts", 60f, 5.5f, 23.5f, Door(7.75f), Door(12.25f), Door(16.75f), Door(21.25f));
        WallZ(inner, "Stall Partition 1", 10f, 60f, 65f);
        WallZ(inner, "Stall Partition 2", 14.5f, 60f, 65f);
        WallZ(inner, "Stall Partition 3", 19f, 60f, 65f);
    }

    private enum Fill { Open, Window, Mirror }

    /// <summary>A break in a wall, along its length: a doorway left open, a window, or a one-way mirror.</summary>
    private readonly struct Gap
    {
        public readonly float From, To;
        public readonly Fill Fill;
        public Gap(float from, float to, Fill fill) { From = from; To = to; Fill = fill; }
    }

    private static Gap Door(float centre, float width = DoorWidth) => new(S(centre - width / 2f), S(centre + width / 2f), Fill.Open);
    private static Gap Window(float centre) => new(S(centre) - WindowWidth / 2f, S(centre) + WindowWidth / 2f, Fill.Window);
    private static Gap Mirror(float centre) => new(S(centre) - WindowWidth / 2f, S(centre) + WindowWidth / 2f, Fill.Mirror);

    /// <summary>A wall running along X at `z`, from `x1` to `x2`, broken at each door (a span along X).</summary>
    private static void WallX(Transform parent, string name, float z, float x1, float x2, params Gap[] gaps)
        => Wall(parent, name, true, z, x1, x2, gaps);

    /// <summary>A wall running along Z at `x`, from `z1` to `z2`, broken at each door (a span along Z).</summary>
    private static void WallZ(Transform parent, string name, float x, float z1, float z2, params Gap[] gaps)
        => Wall(parent, name, false, x, z1, z2, gaps);

    private static void Wall(Transform parent, string name, bool alongX, float at, float from, float to, Gap[] gaps)
    {
        // Gaps arrive already scaled (Door, Window, Mirror); the wall's own line is scaled here.
        at = S(at); from = S(from); to = S(to);
        // The wall's own ends run on half a thickness so corners close; a door's edges don't, so a 2 m door stays 2 m.
        List<Vector2> pieces = Pieces(from, to, WallThickness / 2f, gaps);
        int index = 0;
        foreach (Vector2 piece in pieces)
        {
            float length = piece.y - piece.x;
            if (length < 0.05f) continue;
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(_wall, parent);
            go.name = pieces.Count > 1 ? $"{name} {++index}" : name;
            float mid = (piece.x + piece.y) / 2f;
            // The prefab is a unit cube whose length runs along its local Z, so a wall along X turns 90°.
            Vector3 position = alongX ? new Vector3(mid, WallHeight / 2f, at) : new Vector3(at, WallHeight / 2f, mid);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, alongX ? 90f : 0f, 0f));
            go.transform.localScale = new Vector3(WallThickness, WallHeight, length);
            _wallCount++;
        }

        // Windows fill their gaps with the window model, solid like the wall round it, so the grid and bullets treat
        // the wall as whole. Its box collider also blocks sight, as the wall does. The model's three glass panes are
        // single planes, so the glass shows from one side only: that's the one-way mirror. An outside window instead
        // gets clear glass (MakeGlass), so the room shows through it from inside and out, and SeeThrough, so officers'
        // sight passes it too. Bodies and bullets still stop at the box collider. The mirror stays opaque to sight.
        int windows = 0;
        foreach (Gap gap in gaps)
        {
            if (gap.Fill == Fill.Open) continue;
            float mid = (gap.From + gap.To) / 2f;
            float x = alongX ? mid : at, z = alongX ? at : mid;
            Long along = alongX ? Long.X : Long.Z;
            string label = gap.Fill == Fill.Mirror ? "Mirror" : "Window";
            GameObject window = ModelAt(WindowModel, parent, $"{name} {label} {++windows}", x, z, along, gap.To - gap.From,
                solid: true, flip: gap.Fill == Fill.Mirror && MirrorFlip);
            if (window != null && gap.Fill == Fill.Window)
            {
                MakeGlass(window);
                window.AddComponent<SeeThrough>();
            }
        }
    }

    /// <summary>The stretches of a wall left standing between its gaps, its own ends run on by `half`. Scene metres.</summary>
    private static List<Vector2> Pieces(float from, float to, float half, Gap[] gaps)
    {
        List<Vector2> pieces = new();
        float start = from - half;
        System.Array.Sort(gaps, (a, b) => a.From.CompareTo(b.From));
        foreach (Gap gap in gaps)
        {
            pieces.Add(new Vector2(start, gap.From));
            start = gap.To;
        }
        pieces.Add(new Vector2(start, to + half));
        return pieces;
    }

    // ---------------------------------------------------------------- furniture

    private static void BuildFurniture(Transform station)
    {
        Transform fixtures = Group(station, "Fixtures");
        Transform props = Group(station, "Props");

        // Reception: the front counter with the desk officer behind it, and two benches by the door.
        Block(fixtures, "Reception Counter", 8f, 6.6f, 24f, 7.4f, 1.1f);


        // The bullpen: a run of filing cabinets down the middle, desks either side, the middle row in facing pairs.
        Block(fixtures, "Filing Cabinets", 14.9f, 13f, 16.6f, 25f, 1.3f);
        float[] rows = { 25f, 20.3f, 18.3f, 14.5f };
        for (int i = 0; i < rows.Length; i++)
        {
            _desks.Add(Prop(_table, props, $"Desk L{i + 1}", 10f, rows[i], 90f));
            _desks.Add(Prop(_table, props, $"Desk R{i + 1}", 21f, rows[i], 90f));
        }

        // Chief's office: lockers along the north wall and the chief's desk.
        _chiefsDesk = Prop(_table, props, "Chief's Desk", 16.5f, 31.5f, 90f);

        // Cells: a bunk each. Archive stairs: the stairwell down, a low block the grid walks round.
        Block(fixtures, "Cell 1 Bunk", 6f, 48.8f, 9f, 49.8f, 0.5f);
        Block(fixtures, "Cell 2 Bunk", 15f, 48.8f, 18f, 49.8f, 0.5f);
        Block(fixtures, "Stairwell Down", 12f, 51f, 20f, 52.5f, 0.3f);

        // East rooms.
        Block(fixtures, "Observation Console", 34f, 50.2f, 44f, 50.8f, 1f);
        Prop(_table, props, "Interrogation Table", 39f, 55.5f, 90f);
        Block(fixtures, "Kitchen Counter", 45f, 34f, 45.8f, 41f, 1f);
        Prop(_table, props, "Meeting Table 1", 39f, 16f, 0f);
        Prop(_table, props, "Meeting Table 2", 39f, 20f, 0f);
        Prop(_crate, props, "Storage Crate 1", 40f, 30.5f, 0f);
        Prop(_crate, props, "Storage Crate 2", 42f, 30.5f, 0f);
        Prop(_crate, props, "Storage Crate 3", 44.5f, 31f, 15f);
        MarkFixtures(fixtures);
    }

    /// <summary>
    /// Marks every fixed, solid thing under the groups as a Fixture, so enemies tell it from a wall. Loose props are left
    /// out (their GridObstacle says it), and so are things with no collider, which hide nobody.
    /// </summary>
    private static int MarkFixtures(params Transform[] groups)
    {
        int marked = 0;
        foreach (Transform group in groups)
            foreach (Transform child in group)
            {
                if (child.GetComponentInChildren<Collider>() == null || child.GetComponentInChildren<GridObstacle>() != null) continue;
                if (child.TryGetComponent(out Fixture _)) continue;
                child.gameObject.AddComponent<Fixture>();
                marked++;
            }
        return marked;
    }

    /// <summary>A fixed box from (x1, z1) to (x2, z2), `height` tall, standing on the floor. No Rigidbody, so the grid bakes it as static.</summary>
    private static GameObject Block(Transform parent, string name, float x1, float z1, float x2, float z2, float height)
    {
        x1 = S(x1); z1 = S(z1); x2 = S(x2); z2 = S(z2);
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3((x1 + x2) / 2f, height / 2f, (z1 + z2) / 2f);
        go.transform.localScale = new Vector3(x2 - x1, height, z2 - z1);
        if (_blockMaterial != null) go.GetComponent<Renderer>().sharedMaterial = _blockMaterial;
        return go;
    }

    /// <summary>
    /// A prefab prop centred on (x, z), turned `yaw` degrees, resting on the floor (or on a surface `y` up). Placed by its renderers' bounds,
    /// not its pivot, because Table's pivot sits well away from its top.
    /// </summary>
    private static GameObject Prop(GameObject prefab, Transform parent, string name, float x, float z, float yaw, float y = 0f)
    {
        x = S(x); z = S(z);
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.name = name;
        go.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * prefab.transform.rotation;
        CentreOn(go, x, z, y + OffTheFloor);
        return go;
    }

    // A hair above the floor so a body doesn't start intersecting it.
    private const float OffTheFloor = 0.01f;

    /// <summary>Moves a placed prop so what it draws is centred on (x, z) in scene metres, with its lowest point at `bottom`.</summary>
    private static void CentreOn(GameObject go, float x, float z, float bottom)
    {
        if (go.GetComponentInChildren<Renderer>() == null)
        {
            go.transform.position = new Vector3(x, 0f, z);
            return;
        }
        Bounds bounds = BoundsOf(go);
        go.transform.position += new Vector3(x - bounds.center.x, bottom - bounds.min.y, z - bounds.center.z);
    }

    // ---------------------------------------------------------------- decoration

    // The models in Assets/Models. They come in at Blender's scale and turn, so each is placed by its renderers'
    // bounds: turned so its long side runs the way asked, optionally scaled (evenly) so that side is a set length,
    // then centred on the spot and stood on the given height.
    private const string Models = "Assets/Models/";
    private const string WindowModel = Models + "Walls/GenericWalls/wallThreeWindowPlaster.fbx";
    private const string LockerRow = Models + "Walls/AgainstWallObjects/wallLockerThreePiece.fbx";
    private const string Cabinet = Models + "Walls/AgainstWallObjects/wallLockerCabinetPiece.fbx";
    private const string Terminal = Models + "Walls/AgainstWallObjects/wallLockerLoginPiece.fbx";
    private const string Television = Models + "Walls/WallFixtures/fixtureTelevisionRound.fbx";
    private const string WallLight = Models + "GenericProps/LightFixture/lightWallRoundFixture.fbx";
    private const string Stool = Models + "GenericProps/Seats/seatLeatherStool.fbx";
    private const string Bench = Models + "GenericProps/Seats/seatLockerBench.fbx";
    private const string Tower = Models + "GenericProps/SmallProps/computerDesktopBox.fbx";
    private const string Laptop = Models + "GenericProps/SmallProps/computerLaptopFuturistic.fbx";
    private const string Monitor = Models + "GenericProps/SmallProps/computerMonitorFuturistic.fbx";
    private const string Sign = Models + "GenericProps/SmallProps/signCircularSpinning.fbx";
    private const string BinRound = Models + "GenericProps/SmallProps/trashcanCircularTall.fbx";
    private const string BinSquare = Models + "GenericProps/SmallProps/trashcanRectangleTall.fbx";
    private const string RoundTable = Models + "GenericProps/Tables/tableCircularFuturistic.fbx";

    private enum Long { Any, X, Z }

    /// <summary>Fixed props stay put. The rest are loose like the crates, with the crate's weight class of that name.</summary>
    private enum Heft { Fixed, Tiny, Small, Medium, Large, Huge }

    private const string CratePath2 = "Assets/Prefabs/Crate.prefab";

    /// <summary>
    /// Makes a prop loose like a crate: the crate's Rigidbody, GrappleNode (so the whip can grab, pull and throw it),
    /// Weight and GridObstacle (so the grid marks it where it lands rather than baking it as a wall), copied from
    /// Crate.prefab with every setting, then the Weight's class set for this prop. Copied rather than added by type
    /// because the grapple and weight types live in assemblies this editor assembly doesn't reference.
    /// </summary>
    private static void MakeGrabbable(GameObject holder, Heft heft)
    {
        if (_crateTemplate == null) _crateTemplate = AssetDatabase.LoadAssetAtPath<GameObject>(CratePath2);
        if (_crateTemplate == null)
        {
            Debug.LogWarning($"{_layout.Title}: no {CratePath2} to copy a loose prop's parts from, so {holder.name} stays fixed.");
            return;
        }
        // Rigidbody first: Weight requires one.
        string[] order = { "Rigidbody", "GrappleNode", "Weight", "GridObstacle" };
        foreach (string typeName in order)
        {
            foreach (Component part in _crateTemplate.GetComponents<Component>())
            {
                if (part == null || part.GetType().Name != typeName) continue;
                UnityEditorInternal.ComponentUtility.CopyComponent(part);
                UnityEditorInternal.ComponentUtility.PasteComponentAsNew(holder);
            }
        }
        SetWeight(holder, heft);
    }

    /// <summary>Sets a loose prop's weight class, as for a prop that isn't the class its prefab carries.</summary>
    private static void SetWeight(GameObject prop, Heft heft)
    {
        foreach (MonoBehaviour behaviour in prop.GetComponentsInChildren<MonoBehaviour>())
        {
            if (behaviour == null || behaviour.GetType().Name != "Weight") continue;
            SerializedObject so = new(behaviour);
            SerializedProperty weightClass = so.FindProperty("_class");
            // WeightClass's numbers, which aren't in order: Tiny 0, Small 1, Medium 6, Large 7, Huge 2.
            if (weightClass != null)
                weightClass.intValue = heft switch
                {
                    Heft.Tiny => 0, Heft.Small => 1, Heft.Medium => 6, Heft.Large => 7, Heft.Huge => 2,
                    _ => throw new System.ArgumentOutOfRangeException(nameof(heft), heft, "no weight class for this heft"),
                };
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void Decorate(Transform station)
    {
        // Terminals against a wall get a box collider and no Rigidbody, so the grid bakes them as static like the
        // fixtures. Lockers and cabinets are loose (Locker), and so are free-standing pieces, which get a Heft: loose
        // and grabbable like a crate (MakeGrabbable). Wall screens and lights get no collider at all.
        Transform solid = Group(station, "Decor (Solid)");
        Transform dressing = Group(station, "Decor");

        // Reception: benches by the door, a sign either side, bins, and a screen on the wall behind the counter.
        Model(Bench, solid, "Bench 1", 2.75f, 1.3f, Long.X, 2.4f, heft: Heft.Medium);
        Model(Bench, solid, "Bench 2", 2.75f, 3.7f, Long.X, 2.4f, heft: Heft.Medium);
        Model(Sign, solid, "Lobby Sign 1", 8f, 2f, Long.Any, 1.2f, heft: Heft.Small);
        Model(Sign, solid, "Lobby Sign 2", 40f, 5f, Long.Any, 1.2f, heft: Heft.Small);
        Model(BinRound, dressing, "Lobby Bin 1", 5.6f, 0.8f, Long.Any, 0.5f, heft: Heft.Tiny);
        Model(BinRound, dressing, "Lobby Bin 2", 26.5f, 0.8f, Long.Any, 0.5f, heft: Heft.Tiny);
        Model(Television, dressing, "Reception Screen", 16f, 9.55f, Long.X, 2.5f, y: 1.4f);

        // Ten android stations along the bullpen's south wall.
        for (int i = 0; i < 10; i++)
            Model(Terminal, solid, $"Android Station {i + 1}", 3.5f + 2f * i, 10.8f, Long.Z, 1.2f, solid: true);

        // A screen and a tower on every bullpen desk, each loose and grabbable on its own.
        foreach (GameObject desk in _desks)
        {
            Bounds top = BoundsOf(desk);
            OnDesk(desk, top, Monitor, "Monitor", -0.6f, 0.4f, Long.X, 0.8f);
            OnDesk(desk, top, Tower, "Computer", 1.3f, 0.3f, Long.Any, 0f);
        }
        Model(BinSquare, dressing, "Bullpen Bin 1", 1f, 27.2f, Long.Any, 0.5f, heft: Heft.Tiny);
        Model(BinSquare, dressing, "Bullpen Bin 2", 31f, 27.2f, Long.Any, 0.5f, heft: Heft.Tiny);
        Model(BinRound, dressing, "Bullpen Bin 3", 13.4f, 12.4f, Long.Any, 0.5f, heft: Heft.Tiny);

        // Chief's office: a row of lockers along the north wall, a laptop and a screen on the desk.
        Locker(LockerRow, solid, "Lockers 1", 12.2f, 34.19f, Long.X, 2.4f);
        Locker(LockerRow, solid, "Lockers 2", 14.6f, 34.19f, Long.X, 2.4f);
        if (_chiefsDesk != null)
        {
            Bounds top = BoundsOf(_chiefsDesk);
            OnDesk(_chiefsDesk, top, Laptop, "Laptop", -0.5f, -0.2f, Long.Any, 0.5f);
            OnDesk(_chiefsDesk, top, Monitor, "Monitor", 0.8f, 0.4f, Long.X, 0.8f);
        }
        Model(BinSquare, dressing, "Office Bin", 22.2f, 28.8f, Long.Any, 0.45f, heft: Heft.Tiny);

        MarkFixtures(solid);   // the android stations; the rest of the group is loose

        // Archive hall: record cabinets down the west wall.
        for (int i = 0; i < 8; i++)
            Locker(Cabinet, solid, $"Archive Cabinet {i + 1}", 0.81f, 40.9f + 0.8f * i, Long.X, 1.22f);

        // Break room: a round table with stools, a bin by the counter.
        Model(RoundTable, solid, "Break Room Table", 38.5f, 37.5f, Long.Any, 2f, heft: Heft.Large);
        Model(Stool, dressing, "Break Stool 1", 37f, 37.5f, Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Break Stool 2", 40f, 37.5f, Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Break Stool 3", 38.5f, 36f, Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Break Stool 4", 38.5f, 39f, Long.Any, 0f, heft: Heft.Tiny);
        Model(BinRound, dressing, "Break Room Bin", 45.3f, 33.6f, Long.Any, 0.5f, heft: Heft.Tiny);

        // Meeting room: stools down both sides of the long table, a screen on the far wall.
        for (int i = 0; i < 4; i++)
        {
            float z = 15f + 2f * i;
            Model(Stool, dressing, $"Meeting Stool L{i + 1}", 37.2f, z, Long.Any, 0f, heft: Heft.Tiny);
            Model(Stool, dressing, $"Meeting Stool R{i + 1}", 40.8f, z, Long.Any, 0f, heft: Heft.Tiny);
        }
        Model(Television, dressing, "Meeting Screen", 45.55f, 18f, Long.Z, 3f, y: 1f);

        // Interrogation: a stool each side of the table. Observation: screens along the console.
        Model(Stool, dressing, "Interrogation Stool 1", 39f, 53.9f, Long.Any, 0f, heft: Heft.Tiny);
        Model(Stool, dressing, "Interrogation Stool 2", 39f, 57.1f, Long.Any, 0f, heft: Heft.Tiny);
        Model(WallLight, dressing, "Interrogation Light", 45.7f, 55.5f, Long.Any, 0f, y: 1.3f);
        for (int i = 0; i < 3; i++)
            Model(Monitor, dressing, $"Observation Screen {i + 1}", 36f + 3f * i, 50.5f, Long.X, 1f, y: 1.01f, heft: Heft.Tiny);

        // Lights along the east hall and in the restroom; bins in the restroom and by the cells.
        Model(WallLight, dressing, "East Hall Light 1", 31.7f, 47f, Long.Any, 0f, y: 1.3f);
        Model(WallLight, dressing, "East Hall Light 2", 31.7f, 53f, Long.Any, 0f, y: 1.3f);
        Model(WallLight, dressing, "Restroom Light", 14.5f, 54.3f, Long.Any, 0f, y: 1.3f);
        Model(BinSquare, dressing, "Restroom Bin", 22.9f, 59.3f, Long.Any, 0.45f, heft: Heft.Tiny);
        Model(BinRound, dressing, "Holding Area Bin", 22.8f, 41.3f, Long.Any, 0.5f, heft: Heft.Tiny);
    }

    /// <summary>
    /// A model from `path`, its long side along `along` (Any leaves its own turn), scaled evenly so that side is
    /// `length` (0 keeps its size), centred on (x, z) with its bottom at `y`. `solid` adds a box collider around it.
    /// Named in a holder object, so the holder carries the collider unturned by the model's import rotation.
    /// </summary>
    private static GameObject Model(string path, Transform parent, string name, float x, float z, Long along, float length,
        float y = 0f, bool solid = false, bool flip = false, Heft heft = Heft.Fixed)
        => ModelAt(path, parent, name, S(x), S(z), along, length, y, solid, flip, heft);

    /// <summary>Model at (x, z) in scene metres, already scaled: for windows in a scaled wall and items on a placed desk.</summary>
    private static GameObject ModelAt(string path, Transform parent, string name, float x, float z, Long along, float length,
        float y = 0f, bool solid = false, bool flip = false, Heft heft = Heft.Fixed)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null)
        {
            Debug.LogWarning($"{_layout.Title}: no model at {path}, so {name} was skipped.");
            _missingModels++;
            return null;
        }

        GameObject holder = new(name);
        holder.transform.SetParent(parent, false);
        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(asset, holder.transform);
        ToonProps(model);
        // Measured with the holder at the origin and unturned, so world bounds are holder-space bounds.
        Bounds bounds = BoundsOf(model);
        bool longIsX = bounds.size.x >= bounds.size.z;
        if ((along == Long.X && !longIsX) || (along == Long.Z && longIsX))
        {
            model.transform.rotation = Quaternion.Euler(0f, 90f, 0f) * model.transform.rotation;
            bounds = BoundsOf(model);
        }
        // Half a turn swaps the model's faces without moving its bounds' footprint, so the box below still fits.
        if (flip) model.transform.rotation = Quaternion.Euler(0f, 180f, 0f) * model.transform.rotation;
        if (length > 0f)
        {
            float side = Mathf.Max(bounds.size.x, bounds.size.z);
            if (side > 0.001f) model.transform.localScale *= length / side;
            bounds = BoundsOf(model);
        }
        model.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        holder.transform.position = new Vector3(x, y, z);

        if (solid || heft != Heft.Fixed)
        {
            BoxCollider box = holder.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, bounds.size.y / 2f, 0f);
            box.size = bounds.size;
        }
        if (heft != Heft.Fixed) MakeGrabbable(holder, heft);
        return holder;
    }

    /// <summary>
    /// A model on top of a desk, at (dx, dz) from the middle of the desk's bounds (`top`, measured before anything was
    /// put on it). A loose Tiny prop of its own, like a bin: the whip can grab it off the desk, and it falls off when
    /// the desk is shoved or thrown. Built in the desk's group, which is unscaled, since Model measures in its parent's
    /// space; set a hair above the top so it doesn't start inside the desk.
    /// </summary>
    private static void OnDesk(GameObject desk, Bounds top, string path, string name, float dx, float dz, Long along, float length)
        => ModelAt(path, desk.transform.parent, $"{desk.name} {name}", top.center.x + dx, top.center.z + dz, along, length,
            y: top.max.y + 0.01f, heft: Heft.Tiny);

    /// <summary>
    /// A locker or cabinet against a wall: loose and grabbable like a crate, at Huge, so enemies can't shove it and
    /// Ruby drags it slowly. Its tilt is frozen, as a character's is: slid or thrown, floor friction at its foot would
    /// tip a box this tall and narrow onto its face, and from above a fallen locker only looks like a longer one. It
    /// still turns about its height. Set clear of anything it starts inside (a window's frame stands proud of its
    /// wall), because a body that wakes overlapping a wall is shoved out on the first physics step and visibly jumps.
    /// </summary>
    private static void Locker(string path, Transform parent, string name, float x, float z, Long along, float length)
    {
        GameObject holder = Model(path, parent, name, x, z, along, length, heft: Heft.Huge);
        // No model, or no crate to copy a body from: Model and MakeGrabbable have already said why.
        if (holder == null || !holder.TryGetComponent(out Rigidbody body)) return;
        body.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

        BoxCollider box = holder.GetComponent<BoxCollider>();
        Physics.SyncTransforms();
        Bounds bounds = box.bounds;
        foreach (Collider other in Physics.OverlapBox(bounds.center, bounds.extents, holder.transform.rotation, ~0,
                     QueryTriggerInteraction.Ignore))
        {
            if (other.transform.IsChildOf(holder.transform)) continue;
            if (!Physics.ComputePenetration(box, holder.transform.position, holder.transform.rotation,
                    other, other.transform.position, other.transform.rotation, out Vector3 direction, out float distance))
                continue;
            // Sideways only: the floor touches its foot, and a neighbour flush against it overlaps by a hair.
            if (distance <= 0.005f || Mathf.Abs(direction.y) > 0.5f) continue;
            direction.y = 0f;
            holder.transform.position += direction.normalized * (distance + 0.001f);
            Physics.SyncTransforms();
        }
    }

    // Glass-window meshes made this build, by source mesh, so every window shares one asset; and the glass material.
    private static readonly Dictionary<Mesh, Mesh> _glassMeshes = new();
    private static Material _glass, _frosted;

    /// <summary>
    /// Gives a window clear glass: its panes move to a submesh of their own, drawn with a transparent, unculled glass
    /// material, so the room shows through from inside and out. The model's panes are single planes on the window's
    /// middle plane with an opaque material, so they hid one side and vanished from the other.
    /// </summary>
    private static void MakeGlass(GameObject window)
    {
        if (GlassMaterial() == null) return;   // already reported
        foreach (MeshRenderer renderer in window.GetComponentsInChildren<MeshRenderer>())
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            Mesh mesh = GlassMesh(filter.sharedMesh, filter.transform.lossyScale);
            if (mesh == null) continue;
            filter.sharedMesh = mesh;
            Material[] materials = renderer.sharedMaterials;
            // Frame submeshes keep their materials; the last submesh is the glass.
            Material[] withGlass = new Material[mesh.subMeshCount];
            for (int i = 0; i < withGlass.Length - 1; i++)
                withGlass[i] = i < materials.Length ? materials[i] : materials[materials.Length - 1];
            withGlass[withGlass.Length - 1] = GlassMaterial();
            renderer.sharedMaterials = withGlass;
        }
    }

    /// <summary>
    /// A copy of `source` with the panes pulled out into a last submesh. A pane is a triangle lying wholly on the
    /// mesh's middle plane across its thinnest axis: the frame's faces all sit off it. Thinnest as placed, so `scale`
    /// (the mesh's lossy scale) weighs each axis: these imports keep Blender's node scale off the vertices, and in the
    /// raw mesh the window's depth isn't its smallest side. Null if there are no panes.
    /// Saved as an asset beside the scene so the scene can reference it, and remade each build.
    /// </summary>
    private static Mesh GlassMesh(Mesh source, Vector3 scale)
    {
        if (_glassMeshes.TryGetValue(source, out Mesh made)) return made;

        Bounds bounds = source.bounds;
        Vector3 size = bounds.size;
        Vector3 placed = Vector3.Scale(size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        int axis = placed.x <= placed.y && placed.x <= placed.z ? 0 : placed.y <= placed.z ? 1 : 2;
        float middle = bounds.center[axis];
        float tolerance = Mathf.Max(size[axis] * 0.02f, 0.0001f);
        Vector3[] vertices = source.vertices;
        bool OnMiddle(int v) => Mathf.Abs(vertices[v][axis] - middle) <= tolerance;

        List<int[]> frames = new();
        List<int> panes = new();
        for (int sub = 0; sub < source.subMeshCount; sub++)
        {
            int[] triangles = source.GetTriangles(sub);
            List<int> frame = new();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                List<int> into = OnMiddle(triangles[t]) && OnMiddle(triangles[t + 1]) && OnMiddle(triangles[t + 2]) ? panes : frame;
                into.Add(triangles[t]);
                into.Add(triangles[t + 1]);
                into.Add(triangles[t + 2]);
            }
            frames.Add(frame.ToArray());
        }
        if (panes.Count == 0)
        {
            Debug.LogWarning($"{_layout.Title}: found no glass panes in {source.name}, so its windows keep their own look.");
            _glassMeshes[source] = null;
            return null;
        }

        Mesh mesh = Object.Instantiate(source);
        mesh.name = $"{source.name}_Glass";
        mesh.subMeshCount = frames.Count + 1;
        for (int sub = 0; sub < frames.Count; sub++) mesh.SetTriangles(frames[sub], sub);
        mesh.SetTriangles(panes.ToArray(), frames.Count);
        mesh.RecalculateBounds();

        EnsureFolder(MeshFolder);
        string path = $"{MeshFolder}/{mesh.name}.asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        _glassMeshes[source] = mesh;
        return mesh;
    }

    /// <summary>A plain toon floor in `color`, saved as {MeshFolder}/Floor.mat.</summary>
    private static Material FloorMaterial(Color color) => ToonMaterial("Floor", color);

    // Every placed model's own material, where the model has none of its own. Off-white, as the floor is, so a lit top
    // sits under bloom's threshold; room colours come later.
    private static readonly Color PropColor = new(0.82f, 0.82f, 0.82f);
    private static Material _prop;

    /// <summary>
    /// The models in Assets/Models carry no materials, so they render with URP's built-in default Lit (a package asset
    /// no converter can reach). Each placed model's default slots get the build's toon prop material instead; any
    /// material of the model's own is left alone.
    /// </summary>
    private static void ToonProps(GameObject model)
    {
        _prop ??= ToonMaterial("Prop", PropColor);
        if (_prop == null) return;
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && !AssetDatabase.GetAssetPath(materials[i]).StartsWith("Packages/")) continue;
                materials[i] = _prop;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }
    }

    /// <summary>
    /// A Ruby/Toon material in `color`, its shade derived as the converter derives it, saved as {name}.mat in `folder`, or
    /// in the level's own MeshFolder when none is given. One that's already there is recoloured in place, because deleting
    /// it would leave everything wearing it, in every other level and prefab, without a material. Null, with an error, if
    /// the shader is missing: the build then keeps the old material rather than quietly making a Lit one.
    /// </summary>
    private static Material ToonMaterial(string name, Color color, string folder = null)
    {
        Shader shader = Shader.Find(ToonConversion.ToonShaderName);
        if (shader == null)
        {
            Debug.LogError($"{_layout.Title}: shader {ToonConversion.ToonShaderName} not found, so {name}.mat wasn't made and the old material stays.");
            return null;
        }
        Material material = SavedMaterial(folder ?? MeshFolder, name, shader, out bool made);
        if (!made && _layout.KeepsMaterials) return material;
        material.SetColor("_BaseColor", color);
        material.SetColor("_ShadeColor", ToonConversion.ShadeColorFor(color));
        WriteOut(material);
        return material;
    }

    // Straight away: its asset was written before its colours were set, and a scene saved on its own leaves it that way.
    private static void WriteOut(Material material)
    {
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);
    }

    /// <summary>The material asset at {folder}/{name}.mat on this shader, made if it isn't there. With no folder, one that isn't saved.</summary>
    private static Material SavedMaterial(string folder, string name, Shader shader, out bool made)
    {
        made = true;
        if (folder.Length == 0) return new Material(shader) { name = name };
        string path = $"{folder}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
        {
            if (material.shader != shader) material.shader = shader;
            made = false;
            return material;
        }
        EnsureFolder(folder);
        material = new Material(shader) { name = name };
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    internal static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        int slash = folder.LastIndexOf('/');
        EnsureFolder(folder[..slash]);
        AssetDatabase.CreateFolder(folder[..slash], folder[(slash + 1)..]);
    }

    /// <summary>A pale see-through URP Lit material with no highlights, drawn from both sides. Frosted is nearly opaque, because it blocks sight.</summary>
    private static Material GlassMaterial(bool frosted = false)
    {
        Material known = frosted ? _frosted : _glass;
        if (known != null) return known;
        // Glass stays on URP Lit: transparent, so the outline pass doesn't ink it and it needs no toon bands.
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            Debug.LogError($"{_layout.Title}: shader Universal Render Pipeline/Lit not found, so windows keep their opaque panes.");
            return null;
        }
        Material glass = SavedMaterial(MeshFolder, frosted ? "FrostedGlass" : "WindowGlass", shader, out bool made);
        if (frosted) _frosted = glass;
        else _glass = glass;
        if (!made && _layout.KeepsMaterials) return glass;
        // The tint alone has to show where the pane is: any clearer and a wall that stops bullets fades into the floor.
        glass.SetColor("_BaseColor", frosted ? new Color(0.8f, 0.86f, 0.9f, 0.85f) : new Color(0.7f, 0.85f, 0.95f, 0.35f));
        glass.SetFloat("_Smoothness", 0.9f);
        // No highlights. The sun and the camera both look straight down, so a pane's flat top edge mirrors the sun
        // into the lens at full strength however clear the glass is, and bloom spreads it into a white glow.
        glass.SetFloat("_SpecularHighlights", 0f);
        glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        glass.SetFloat("_Surface", 1f);   // Transparent
        glass.SetFloat("_Blend", 0f);     // Alpha
        glass.SetFloat("_Cull", 0f);      // Both faces: a pane is one plane
        glass.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        glass.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        glass.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        glass.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        glass.SetFloat("_ZWrite", 0f);
        glass.SetOverrideTag("RenderType", "Transparent");
        glass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        glass.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

        WriteOut(glass);
        return glass;
    }

    private static Bounds BoundsOf(GameObject go)
    {
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }


    // ---------------------------------------------------------------- officers

    private static void BuildOfficers(float height)
    {
        Transform enemies = new GameObject("Enemies").transform;

        // Every officer patrols a loop that stays inside their own room, on open floor clear of the furniture, so the
        // patrol never takes them out through a door. Only the Safe route is set: with no Aggressive route they walk
        // this one whatever their mood, and there's one set of handles to drag.
        Officer(enemies, "Desk Officer", 16f, 8.6f, height, P(9.5f, 8.6f), P(22.5f, 8.6f));
        Officer(enemies, "Bullpen Officer 1", 5f, 22f, height, P(2.5f, 13f), P(2.5f, 26.5f), P(13.4f, 27f), P(13.4f, 14.5f));
        Officer(enemies, "Bullpen Officer 2", 26f, 16f, height, P(29.5f, 26.5f), P(29.5f, 12.5f), P(24.5f, 12.5f), P(24.5f, 26.5f));
        Officer(enemies, "Bullpen Officer 3", 17.75f, 22f, height, P(17.75f, 13.5f), P(17.75f, 26.8f), P(13.4f, 26.8f), P(13.4f, 13.5f));
        Officer(enemies, "Chief", 16.5f, 33f, height, P(11f, 29.5f), P(21.5f, 29.5f), P(21.5f, 33.6f));
        Officer(enemies, "Cell Guard", 16f, 39.5f, height, P(11f, 37.5f), P(22f, 37.5f), P(22f, 40.3f), P(11f, 40.3f));
        Officer(enemies, "Break Room Officer", 36f, 37f, height, P(34f, 35f), P(43.5f, 35f), P(43.5f, 40.5f), P(34f, 40.5f));
        Officer(enemies, "Meeting Room Officer", 35f, 18f, height, P(34.5f, 12f), P(43.5f, 12f), P(43.5f, 26f), P(34.5f, 26f));
        Officer(enemies, "Interrogator", 36f, 56f, height, P(34f, 53f), P(44f, 53f), P(44f, 58.5f), P(34f, 58.5f));
        Officer(enemies, "East Hall Officer", 28f, 48f, height, P(27.75f, 43.5f), P(27.75f, 58.5f));
        Officer(enemies, "Archive Officer", 3.25f, 46f, height, P(3.5f, 39.5f), P(3.25f, 52.5f));
    }

    private static Vector2 P(float x, float z) => new(x, z);

    private const float PatrolPointRadius = 0.75f;

    private static GameObject Officer(Transform parent, string name, float x, float z, float height, params Vector2[] route)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(_officer, parent);
        go.name = name;
        go.transform.position = new Vector3(S(x), height, S(z));
        if (route.Length == 0) return go;

        EnemyController enemy = go.GetComponentInChildren<EnemyController>(true);
        if (enemy == null) return go;
        SerializedObject so = new(enemy);
        SetRoute(so.FindProperty("_safeRoute"), route);
        SetRoute(so.FindProperty("_aggressiveRoute"), new Vector2[0]);
        so.ApplyModifiedPropertiesWithoutUndo();
        return go;
    }

    /// <summary>A Loop route through small circles at each spot, on the floor (y 0).</summary>
    private static void SetRoute(SerializedProperty route, Vector2[] spots)
    {
        if (route == null) return;
        route.FindPropertyRelative("_mode").intValue = (int)PatrolMode.Loop;
        SerializedProperty points = route.FindPropertyRelative("_points");
        points.arraySize = spots.Length;
        for (int i = 0; i < spots.Length; i++)
        {
            SerializedProperty point = points.GetArrayElementAtIndex(i);
            point.FindPropertyRelative("_position").vector3Value = new Vector3(S(spots[i].x), 0f, S(spots[i].y));
            point.FindPropertyRelative("_shape").intValue = (int)AreaShape.Circle;
            point.FindPropertyRelative("_radius").floatValue = PatrolPointRadius;
            point.FindPropertyRelative("_pauseTime").floatValue = -1f;
        }
    }

    // ---------------------------------------------------------------- helpers

    private static Transform Group(Transform parent, string name)
    {
        Transform group = new GameObject(name).transform;
        group.SetParent(parent, false);
        return group;
    }

    private static Transform FindDeep(GameObject[] roots, string name)
    {
        foreach (GameObject root in roots)
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
        return null;
    }

    private static List<Transform> ChildrenOf(Transform parent)
    {
        List<Transform> children = new();
        foreach (Transform child in parent) children.Add(child);
        return children;
    }

    // Ruby's restart reloads the active scene by build index, which a scene outside the build list doesn't have.
    private static void AddToBuildSettings(string scenePath)
    {
        List<EditorBuildSettingsScene> scenes = new(EditorBuildSettings.scenes);
        if (scenes.Exists(s => s.path == scenePath)) return;
        scenes.Add(new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }
}
