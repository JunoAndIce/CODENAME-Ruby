using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

/// <summary>
/// Keeps a scene matching its level plan: finds the plan, builds it under the scene's LevelRoot, locks what it made, and
/// builds again when an undo or a reload has left the two apart. Nothing outside the root changes except Ruby's place and
/// the PathGrid's size.
/// </summary>
public static class LevelRebuild
{
    private const string Title = "Level Editor";
    // Past this an edit stops feeling like one.
    private const long SlowMs = 500;

    private static readonly LevelGroups[] EachGroup = { LevelGroups.Shell, LevelGroups.Items, LevelGroups.Enemies, LevelGroups.Markers };

    /// <summary>Whether this session has built all of the plan, so LastBuildProblems is the whole story.</summary>
    public static bool KnowsProblemsOf(LevelPlan plan) => EachGroup.All(group => LevelBuildProblems.instance.Knows(plan, group));

    /// <summary>Raised after every rebuild.</summary>
    public static event Action<LevelPlan> Rebuilt;

    /// <summary>What the last build of each group couldn't make as drawn.</summary>
    public static IReadOnlyList<LevelProblem> LastBuildProblems => LevelBuildProblems.instance.All.ToList();

    [InitializeOnLoadMethod]
    private static void Hook()
    {
        Undo.undoRedoPerformed += SyncActiveScene;
        EditorSceneManager.sceneSaving += OnSceneSaving;
        // An undo during Play is only acted on after it: the scene in Play is a copy.
        EditorApplication.playModeStateChanged += change =>
        {
            if (change != PlayModeStateChange.EnteredEditMode) return;
            LockOpenScenes();
            SyncActiveScene();
        };
        EditorSceneManager.sceneOpened += (scene, _) => LockScene(scene);
        // The scene Unity starts up with isn't open yet here.
        EditorApplication.update += LockOnce;
    }

    private static void LockOnce()
    {
        EditorApplication.update -= LockOnce;
        if (!EditorApplication.isPlayingOrWillChangePlaymode) LockOpenScenes();
    }

    // ---------------------------------------------------------------- finding things

    public static LevelPlan PlanForActiveScene(out string why) => PlanFor(SceneManager.GetActiveScene().path, AllPlans(), out why);

    internal static LevelPlan PlanFor(string scenePath, IEnumerable<LevelPlan> plans, out string why)
    {
        why = "";
        if (string.IsNullOrEmpty(scenePath))
        {
            why = "This scene has never been saved, so no level plan can name it.";
            return null;
        }
        List<LevelPlan> found = plans.Where(plan => plan.ScenePath == scenePath).ToList();
        if (found.Count == 1) return found[0];
        string scene = System.IO.Path.GetFileNameWithoutExtension(scenePath);
        why = found.Count == 0 ? $"No level plan names {scene}."
            : $"{found.Count} level plans name {scene}: {string.Join(", ", found.Select(plan => plan.name))}. Clear the Scene field on all but one.";
        return null;
    }

    internal static IEnumerable<LevelPlan> AllPlans() => AssetDatabase.FindAssets($"t:{nameof(LevelPlan)}")
        .Select(guid => AssetDatabase.LoadAssetAtPath<LevelPlan>(AssetDatabase.GUIDToAssetPath(guid))).Where(plan => plan != null);

    internal const string DressingPath = PoliceStationBuilder.CatalogFolder + "/LevelDressing.asset";

    /// <summary>What the room states are made of, or null with a reason.</summary>
    public static LevelDressing Dressing(out string why)
    {
        LevelDressing dressing = AssetDatabase.LoadAssetAtPath<LevelDressing>(DressingPath);
        why = dressing != null ? "" : $"There is no dressing at {DressingPath}, so no room can be given a state.";
        return dressing;
    }

    public static LevelCatalog Catalog(out string why)
    {
        LevelCatalog catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>(PoliceStationBuilder.CatalogPath);
        why = catalog != null ? "" : $"There is no catalog at {PoliceStationBuilder.CatalogPath}. Tools > Ruby > Level Editor > Make Missing Catalog Prefabs makes it.";
        return catalog;
    }

    private static List<T> InScene<T>(Scene scene) where T : Component
        => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToList();

    /// <summary>The open scene's level: its plan, what was built from it, and the grid under it (null when there's none). False when it isn't one.</summary>
    internal static bool ActiveLevel(out LevelPlan plan, out LevelRoot root, out PathGrid grid)
    {
        Scene scene = SceneManager.GetActiveScene();
        root = InScene<LevelRoot>(scene).FirstOrDefault();
        grid = InScene<PathGrid>(scene).FirstOrDefault();
        plan = root != null ? PlanForActiveScene(out _) : null;
        return plan != null;
    }

    // ---------------------------------------------------------------- rebuilding

    /// <summary>Rebuilds these groups of the open scene's level. False, with a warning, when it can't.</summary>
    public static bool Rebuild(LevelPlan plan, LevelGroups groups, out string why)
    {
        why = Refusal(plan);
        LevelCatalog catalog = null;
        if (why.Length == 0) catalog = Catalog(out why);
        // Asked before the old level is taken away, or there would be nothing to put in its place.
        if (why.Length == 0) PoliceStationBuilder.PrepareLevel(plan, out why);
        if (why.Length > 0)
        {
            Debug.LogWarning($"{Title}: {why}");
            return false;
        }

        Scene scene = SceneManager.GetActiveScene();
        LevelRoot root = InScene<LevelRoot>(scene).FirstOrDefault();
        if (root == null)
        {
            if (!AdoptScene(plan, scene))
            {
                why = "Cancelled: the level in the scene was left as it was.";
                return false;
            }
            root = new GameObject(plan.RootName).AddComponent<LevelRoot>();
            groups = LevelGroups.All;
        }
        RebuildInto(plan, catalog, root, InScene<PathGrid>(scene).FirstOrDefault(), groups);
        return true;
    }

    private static string Refusal(LevelPlan plan)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "Leave Play mode first: a level built in Play is lost with it.";
        if (EditorApplication.isCompiling) return "Wait for the scripts to finish compiling.";
        Scene scene = SceneManager.GetActiveScene();
        if (plan.ScenePath != scene.path) return $"{plan.name} builds {plan.ScenePath}, and the open scene is {scene.path}.";
        int roots = InScene<LevelRoot>(scene).Count, grids = InScene<PathGrid>(scene).Count;
        if (roots > 1) return $"{scene.name} has {roots} level roots, and a plan builds one. Delete the others.";
        if (grids > 1) return $"{scene.name} has {grids} PathGrids, and a level has one. Delete the others.";
        return "";
    }

    /// <summary>
    /// Builds the groups under `root`, locks them, and puts Ruby and the grid where the plan has them. Asks nothing. When
    /// nothing could be built the root and the plan stay marked as apart, so the next build makes up for it.
    /// </summary>
    internal static List<LevelProblem> RebuildInto(LevelPlan plan, LevelCatalog catalog, LevelRoot root, PathGrid grid, LevelGroups groups)
    {
        Stopwatch watch = Stopwatch.StartNew();
        LevelBuildProblems problems = LevelBuildProblems.instance;
        problems.StartOn(plan);
        if (!PoliceStationBuilder.PrepareLevel(plan, out string missing))
        {
            problems.Set(LevelGroups.None, new List<LevelProblem> { new(Severity.Error, missing, root.transform.position) });
            Rebuilt?.Invoke(plan);
            return LastBuildProblems.ToList();
        }

        // The floor is the Shell's, and it reaches as far as whatever stands furthest out.
        Rect area = PoliceStationBuilder.LevelArea(plan) ?? default;
        if (area != root.BuiltArea) groups |= LevelGroups.Shell;
        // With no record of what was built, only building all of it makes one.
        if (root.Built.Count == 0) groups = LevelGroups.All;
        MoveOutHandPlaced(root, groups);

        // The builder works in scene coordinates.
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        root.transform.localScale = Vector3.one;
        foreach (LevelGroups group in EachGroup)
            if (groups.HasFlag(group)) problems.Set(group, PoliceStationBuilder.BuildLevel(plan, catalog, root.transform, group));
        root.SetBuilt(plan.Revision, area, BuiltUnder(root, groups));
        Lock(root);

        List<LevelProblem> scene = new();
        PlaceRuby(plan, root.gameObject.scene, scene);
        if (grid == null) scene.Add(new LevelProblem(Severity.Error, "The scene has no PathGrid, so enemies can't find their way.", Vector3.zero));
        else if (area != default) PoliceStationBuilder.SizeGrid(grid, area);
        problems.Set(LevelGroups.None, scene);

        plan.Dirty &= ~groups;
        EditorUtility.SetDirty(plan);
        EditorSceneManager.MarkSceneDirty(root.gameObject.scene);

        if (watch.ElapsedMilliseconds > SlowMs) Debug.LogWarning($"{Title}: rebuilding {groups} took {watch.ElapsedMilliseconds} ms.");
        Rebuilt?.Invoke(plan);
        return LastBuildProblems.ToList();
    }

    private static void PlaceRuby(LevelPlan plan, Scene scene, List<LevelProblem> problems)
    {
        // A plan with no start is the problems list's to report.
        LevelMarker start = plan.Marker(MarkerKind.Start);
        if (start == null) return;
        Vector3 at = new(start.Position.x, 0f, start.Position.y);
        PlayerController player = InScene<PlayerController>(scene).FirstOrDefault();
        if (player == null)
        {
            problems.Add(new LevelProblem(Severity.Error, "The scene has no Ruby. Drop the Red prefab in, and the next rebuild puts her on the start.", at));
            return;
        }
        // Her whole prefab, not just the object carrying PlayerController, at the height it already stands.
        Transform ruby = player.transform.root;
        at.y = ruby.position.y;
        ruby.SetPositionAndRotation(at, Quaternion.Euler(0f, start.Yaw, 0f));
    }

    // ---------------------------------------------------------------- what the level editor made, and what it didn't

    /// <summary>
    /// Locks what the level editor built, so nobody makes a hand edit that the next rebuild throws away. A scene file drops
    /// the flag from prefab instances, so this runs whenever a scene is opened, and it changes nothing that is saved.
    /// </summary>
    internal static void Lock(LevelRoot root)
    {
        List<Transform> built = new();
        if (root.Built.Count > 0) Sort(root.transform, new HashSet<Transform>(root.Built), built, new List<Transform>());
        else foreach (Transform group in GroupsOf(root, LevelGroups.All)) built.AddRange(group.GetComponentsInChildren<Transform>(true));
        foreach (Transform made in built) made.gameObject.hideFlags |= HideFlags.NotEditable;
    }

    private static void LockScene(Scene scene)
    {
        foreach (LevelRoot root in InScene<LevelRoot>(scene)) Lock(root);
    }

    private static void LockOpenScenes()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isLoaded) LockScene(SceneManager.GetSceneAt(i));
    }

    /// <summary>Tells what the level editor made under `parent` from what was put there by hand. Only the top of each hand-placed thing is listed.</summary>
    private static void Sort(Transform parent, HashSet<Transform> known, List<Transform> built, List<Transform> byHand)
    {
        foreach (Transform child in parent)
        {
            if (!known.Contains(child) && !SamePrefab(parent, child))
            {
                byHand.Add(child);
                continue;
            }
            built.Add(child);
            Sort(child, known, built, byHand);
        }
    }

    private static List<Transform> GroupsOf(LevelRoot root, LevelGroups groups) => EachGroup.Where(group => groups.HasFlag(group))
        .Select(group => root.transform.Find(group.ToString())).Where(group => group != null).ToList();

    // A part of the very prefab instance its parent is part of, and not something added to it in the scene.
    private static bool SamePrefab(Transform parent, Transform child) =>
        PrefabUtility.GetOutermostPrefabInstanceRoot(child.gameObject) is GameObject instance
        && instance == PrefabUtility.GetOutermostPrefabInstanceRoot(parent.gameObject)
        && !PrefabUtility.IsAddedGameObjectOverride(child.gameObject);

    /// <summary>The root's record after a build: what stood before in the groups left alone, and all there is in the new ones.</summary>
    private static List<Transform> BuiltUnder(LevelRoot root, LevelGroups groups)
    {
        // What was in a replaced group is destroyed by now.
        List<Transform> built = root.Built.Where(made => made != null).ToList();
        foreach (Transform group in GroupsOf(root, groups))
            built.AddRange(group.GetComponentsInChildren<Transform>(true).Where(made => !SamePrefab(made.parent, made)));
        return built;
    }

    /// <summary>Takes what somebody dropped into these groups out to the top of the scene, or it would go with the group.</summary>
    private static void MoveOutHandPlaced(LevelRoot root, LevelGroups groups)
    {
        List<Transform> replaced = GroupsOf(root, groups);
        if (root.Built.Count == 0)
        {
            if (replaced.Count > 0) Debug.LogWarning($"{Title}: {root.name} has no record of what the level editor built, as in a scene saved by an "
                + "older version. All that stood in its groups was replaced, and anything placed in them by hand went too.");
            return;
        }
        HashSet<Transform> known = new(root.Built);
        List<Transform> byHand = new();
        foreach (Transform group in replaced) Sort(group, known, new List<Transform>(), byHand);
        if (byHand.Count == 0) return;
        foreach (Transform placed in byHand)
        {
            // A copy of a built object is locked as that was.
            foreach (Transform part in placed.GetComponentsInChildren<Transform>(true)) part.gameObject.hideFlags &= ~HideFlags.NotEditable;
            placed.SetParent(null, true);
        }
        Debug.LogWarning($"{Title}: moved {string.Join(", ", byHand.Select(placed => placed.name))} out of {root.name} to the top of the scene. "
            + "The level editor replaces what is in its groups, so what you place by hand goes outside them.", byHand[0]);
    }

    // ---------------------------------------------------------------- staying in step

    /// <summary>Brings the open scene up to its plan. Does nothing in a scene the level editor hasn't built.</summary>
    public static void SyncActiveScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        Scene scene = SceneManager.GetActiveScene();
        LevelRoot root = InScene<LevelRoot>(scene).FirstOrDefault();
        if (root == null) return;
        LevelPlan plan = PlanForActiveScene(out string why);
        // What the Rebuild button would refuse, this does too.
        if (plan != null) why = Refusal(plan);
        LevelCatalog catalog = null;
        if (why.Length == 0) catalog = Catalog(out why);
        if (why.Length > 0)
        {
            Debug.LogWarning($"{Title}: the scene wasn't checked against its plan. {why}");
            return;
        }
        SyncToPlan(plan, catalog, root, InScene<PathGrid>(scene).FirstOrDefault());
    }

    /// <summary>Rebuilds everything if the plan has changed since the last build, and says whether it had. An undo takes the plan's own list of changed groups back too, so only the revision can tell.</summary>
    internal static bool SyncToPlan(LevelPlan plan, LevelCatalog catalog, LevelRoot root, PathGrid grid)
    {
        if (plan.Revision == root.BuiltRevision) return false;
        RebuildInto(plan, catalog, root, grid, LevelGroups.All);
        return true;
    }

    /// <summary>Saves the plan with its scene, or closing Unity could keep one and lose the other.</summary>
    internal static void OnSceneSaving(Scene scene, string path)
    {
        foreach (LevelPlan plan in AllPlans().Where(plan => plan.ScenePath == path)) AssetDatabase.SaveAssetIfDirty(plan);
    }

    // ---------------------------------------------------------------- taking over a scene an older builder made

    /// <summary>Clears the way for the first build in a scene, asking first when there's a level in it. False when told not to.</summary>
    private static bool AdoptScene(LevelPlan plan, Scene scene)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        GameObject oldRoot = roots.FirstOrDefault(root => root.name == plan.RootName);
        GameObject oldEnemies = roots.FirstOrDefault(root => root.name == "Enemies" && root.GetComponentInChildren<EnemyController>(true) != null);
        if (oldRoot == null && oldEnemies == null) return true;

        string message = $"{scene.name} already has a level. Building {plan.name} here removes:\n";
        if (oldRoot != null)
            foreach (Transform child in oldRoot.transform)
                if (IsBuilders(child)) message += $"\n    {oldRoot.name} / {child.name}" + (child.childCount > 0 ? $" ({child.childCount} inside)" : "");
        if (oldEnemies != null) message += $"\n    Enemies ({oldEnemies.transform.childCount} inside)";
        message += "\n\nAnything placed or changed by hand inside those goes too. The saved scene file isn't touched until you save.";
        if (oldRoot != null && HandPlaced(oldRoot) is { Count: > 0 } kept)
            message += $"\n\nKept, moved out to the top of the scene: {string.Join(", ", kept.Select(go => go.name))}.";
        if (!EditorUtility.DisplayDialog(Title, message, "Remove and build", "Cancel")) return false;
        RemoveOldLevel(oldRoot, oldEnemies);
        return true;
    }

    // What the older builder puts straight under a level's root.
    private static readonly HashSet<string> BuildersOwn = new()
    {
        "Floor", "Floor Inside", "Floor Plan", "Outer Walls", "Walls", "Glass Walls", "Bars", "Street Edge", "Fixtures", "Props", "Decor",
    };

    private static bool IsBuilders(Transform child) => BuildersOwn.Contains(child.name) || child.name.EndsWith(" Pavement");

    /// <summary>What stands straight under an old level's root that no builder made, such as a room's lights.</summary>
    internal static List<GameObject> HandPlaced(GameObject oldRoot) => oldRoot.transform.Cast<Transform>()
        .Where(child => !IsBuilders(child) && child.GetComponent<PathGrid>() == null).Select(child => child.gameObject).ToList();

    internal static void RemoveOldLevel(GameObject oldRoot, GameObject oldEnemies)
    {
        if (oldRoot != null)
        {
            foreach (PathGrid grid in oldRoot.GetComponentsInChildren<PathGrid>(true)) grid.transform.SetParent(null, true);
            foreach (GameObject kept in HandPlaced(oldRoot)) kept.transform.SetParent(null, true);
            Object.DestroyImmediate(oldRoot);
        }
        if (oldEnemies != null) Object.DestroyImmediate(oldEnemies);
    }
}
