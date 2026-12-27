using System.IO;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Makes a new, nearly empty level for the level editor: the template scene's machinery, and a plan with one room.</summary>
public static partial class PoliceStationBuilder
{
    private const string NewLevelTitle = "New Level";
    private const float FirstRoomSize = 10f;

    [MenuItem("Tools/Ruby/Level Editor/New Level…")]
    private static void NewLevel()
    {
        string path = EditorUtility.SaveFilePanelInProject(NewLevelTitle, "New Level", "unity", "Where the level's scene is saved. Its plan and materials go in a folder of the same name beside it.", "Assets/Scenes");
        // Cancelled.
        if (path.Length == 0) return;
        if (!MakeLevel(path, out string why)) EditorUtility.DisplayDialog(NewLevelTitle, why, "OK");
    }

    /// <summary>Makes the scene at `scenePath` and its plan, builds it, and leaves it open with the Level tool on. False, saying why, when it can't.</summary>
    internal static bool MakeLevel(string scenePath, out string why)
    {
        string name = Path.GetFileNameWithoutExtension(scenePath), parent = Path.GetDirectoryName(scenePath).Replace('\\', '/');
        string planPath = $"{parent}/{name}/{name} Plan.asset";
        why = EditorApplication.isPlayingOrWillChangePlaymode ? "Leave Play mode first."
            : EditorApplication.isCompiling ? "Wait for the scripts to finish compiling."
            : AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null ? $"{scenePath} is there already. Pick a new name: a new level never replaces another."
            : AssetDatabase.LoadAssetAtPath<Object>(planPath) != null ? $"{planPath} is there already. Pick a new name: a new level never replaces another."
            : "";
        if (why.Length > 0) return false;
        if (LevelRebuild.Catalog(out why) == null) return false;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            why = "Cancelled: the open scene has unsaved changes.";
            return false;
        }

        _layout = new Layout { Title = NewLevelTitle, ScenePath = scenePath };
        if (!StartFromTemplate())
        {
            why = $"{TemplatePath} couldn't be copied to {scenePath}.";
            return false;
        }
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        StripTemplateLevel(scene, out _, out PathGrid grid, out _, out _);
        if (grid == null) grid = new GameObject("PathGrid").AddComponent<PathGrid>();
        // It was sized by the template's floor, which it sat under.
        grid.transform.localScale = Vector3.one;
        BaseLight();
        AddToBuildSettings(scenePath);

        LevelPlan plan = ScriptableObject.CreateInstance<LevelPlan>();
        FirstRoom(plan);
        plan.Scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
        plan.RootName = name;
        if (!AssetDatabase.IsValidFolder($"{parent}/{name}")) AssetDatabase.CreateFolder(parent, name);
        AssetDatabase.CreateAsset(plan, planPath);
        // Making the first room isn't an edit to take back.
        Undo.ClearUndo(plan);
        if (!LevelRebuild.Rebuild(plan, LevelGroups.All, out why)) return false;
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssetIfDirty(plan);

        ToolManager.SetActiveTool<LevelTool>();
        if (SceneView.lastActiveSceneView != null)
            SceneView.lastActiveSceneView.Frame(new Bounds(new Vector3(FirstRoomSize / 2f, 0f, FirstRoomSize / 2f), Vector3.one * FirstRoomSize), true);
        Debug.Log($"{NewLevelTitle}: made {scenePath} and {planPath}.", plan);
        return true;
    }

    /// <summary>What a new level begins with: one room, and Ruby's start in the middle of it.</summary>
    internal static void FirstRoom(LevelPlan plan)
    {
        int side = LevelGeometry.ToTicks(FirstRoomSize);
        LevelEdits.AddRoom(plan, new RectInt(0, 0, side, side), "Room", out _, out _);
        LevelEdits.SetMarker(plan, MarkerKind.Start, Vector2.one * FirstRoomSize / 2f, 0f);
    }
}
