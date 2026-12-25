using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Ruby > Build Internal Playable: a Windows player for internal testers, at Builds/Internal. The build has no
/// menu, so its first scene is all a tester ever reaches; that is the first real level, and the other scenes stay in
/// the list because Ruby's restart reloads her scene by its build index.
///
/// The play-test logs are left out of this build only. Their defines stay on for the editor, where play-tests are read
/// from the log, so they are taken off for the build and put back after it, whatever happens. A stimulus line is
/// written per enemy per gunshot, and a player writes each with its stack trace, which would hitch a fight.
///
/// From the command line: Unity -batchmode -quit -projectPath . -executeMethod InternalBuild.Build. A failed build
/// exits 1.
/// </summary>
public static class InternalBuild
{
    public const string FirstScene = "Assets/Scenes/PrecinctFloor1.unity";
    private const string Output = "Builds/Internal/CODENAME-Ruby.exe";
    public static readonly string[] PlayTestDefines = { DebugLog.Define, DebugLog.StimulusDefine };

    [MenuItem("Tools/Ruby/Build Internal Playable")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Fail("Leave Play mode before building.");
            return;
        }
        if (!ScenesSaved()) return;
        string[] scenes = SceneList();
        if (scenes == null) return;

        NamedBuildTarget target = NamedBuildTarget.Standalone;
        string defines = PlayerSettings.GetScriptingDefineSymbols(target);
        string[] kept = defines.Split(';').Where(d => d.Length > 0 && !PlayTestDefines.Contains(d)).ToArray();
        BuildReport report;
        try
        {
            PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", kept));
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
        }
        finally
        {
            PlayerSettings.SetScriptingDefineSymbols(target, defines);
        }

        BuildSummary summary = report.summary;
        if (summary.result != BuildResult.Succeeded)
        {
            Fail($"The internal build {summary.result.ToString().ToLowerInvariant()} with {summary.totalErrors} errors; the Console above says why.");
            return;
        }
        Debug.Log($"Internal build: {Output}, {summary.totalSize / (1024f * 1024f):0} MB in {summary.totalTime.TotalMinutes:0.0} min, " +
                  $"opening in {System.IO.Path.GetFileNameWithoutExtension(FirstScene)}, without {string.Join(" or ", PlayTestDefines)}.");
        if (!Application.isBatchMode) EditorUtility.RevealInFinder(Output);
    }

    private static bool ScenesSaved()
    {
        // The build reads scenes from disk, so unsaved edits would silently be left out of it.
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return true;
        Fail("The build was cancelled: the open scenes have unsaved changes.");
        return false;
    }

    /// <summary>
    /// The build list's enabled scenes, FirstScene first. Two repairs are part of the rule and saved back, so a build
    /// from File > Build Profiles gets them too, and each is logged: an entry whose GUID no longer matches its scene is
    /// repointed (the level builder gave every rebuilt scene a new GUID until it learned to keep it), and FirstScene is
    /// moved to the front. A scene that is missing, or a list without FirstScene, stops the build.
    /// </summary>
    private static string[] SceneList()
    {
        List<EditorBuildSettingsScene> list = new(EditorBuildSettings.scenes);
        bool changed = false;
        for (int i = 0; i < list.Count; i++)
        {
            string guid = AssetDatabase.AssetPathToGUID(list[i].path, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (string.IsNullOrEmpty(guid))
            {
                Fail($"The build list names {list[i].path}, which doesn't exist. Remove it from File > Build Profiles > Scene List.");
                return null;
            }
            if (list[i].guid.ToString() == guid) continue;
            Debug.Log($"Internal build: the build list's entry for {list[i].path} named GUID {list[i].guid}, which is no scene; it now names the scene's own, {guid}.");
            list[i] = new EditorBuildSettingsScene(new GUID(guid), list[i].enabled);
            changed = true;
        }

        int first = list.FindIndex(s => s.path == FirstScene);
        if (first < 0)
        {
            Fail($"{FirstScene} isn't in the build list, and the internal build opens in it. Build the level (Tools > Ruby), which adds it.");
            return null;
        }
        if (first > 0)
        {
            EditorBuildSettingsScene scene = list[first];
            list.RemoveAt(first);
            list.Insert(0, scene);
            Debug.Log($"Internal build: {FirstScene} moved to the front of the build list, so the build opens in it.");
            changed = true;
        }
        if (!list[0].enabled)
        {
            list[0] = new EditorBuildSettingsScene(list[0].guid, true);
            Debug.Log($"Internal build: {FirstScene} was unticked in the build list; it's ticked now, since the build opens in it.");
            changed = true;
        }
        if (changed) EditorBuildSettings.scenes = list.ToArray();
        return list.Where(s => s.enabled).Select(s => s.path).ToArray();
    }

    private static void Fail(string why)
    {
        Debug.LogError($"Internal build: {why}");
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }
}

/// <summary>
/// Says when a build made any other way than Tools > Ruby > Build Internal Playable carries the play-test logs, which
/// the Standalone defines keep on for the editor. A Development build may want them; a build for testers doesn't.
/// </summary>
internal sealed class PlayTestLogsInBuildWarning : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        NamedBuildTarget target = NamedBuildTarget.FromBuildTargetGroup(report.summary.platformGroup);
        string[] defines = PlayerSettings.GetScriptingDefineSymbols(target).Split(';');
        string[] on = InternalBuild.PlayTestDefines.Where(defines.Contains).ToArray();
        if (on.Length > 0)
            Debug.LogWarning($"This build compiles in the play-test logs ({string.Join(", ", on)}): a line per enemy for every " +
                             "gunshot, each written with its stack trace. For testers, build with Tools > Ruby > Build Internal Playable, which leaves them out.");
    }
}
