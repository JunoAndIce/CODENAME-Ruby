using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>What the level editor can show of how a level plays. Each has its own switch.</summary>
[Flags] internal enum AiView { None = 0, Sight = 1, Hiding = 2, Sound = 4, Fight = 8, Rooms = 16 }

/// <summary>Who and what in the open scene the overlays ask. A rebuild replaces the enemies, so it is found anew each time.</summary>
internal sealed class AiScene
{
    public PathGrid Grid;
    public List<EnemyController> Enemies = new();
    public Transform Ruby;
    public Intel Intel;

    public static AiScene Find()
    {
        LevelRebuild.ActiveLevel(out _, out _, out PathGrid grid);
        PlayerController ruby = Object.FindObjectsByType<PlayerController>().FirstOrDefault();
        return new AiScene
        {
            Grid = grid,
            Enemies = Object.FindObjectsByType<EnemyController>().ToList(),
            Ruby = ruby != null ? ruby.transform : null,
            Intel = Object.FindObjectsByType<Intel>().FirstOrDefault(),
        };
    }

    /// <summary>Whether everyone found is still there.</summary>
    public bool IsWhole => Grid != null && Ruby != null && Enemies.All(enemy => enemy != null);

    /// <summary>Why this can't be worked out here, or "" when it can.</summary>
    public string Missing(AiView view)
    {
        bool sight = (view & (AiView.Sight | AiView.Hiding)) != 0, sound = (view & (AiView.Sound | AiView.Fight)) != 0;
        if (Grid == null) return "This scene has no PathGrid, so there is no floor to measure on.";
        if (Enemies.Count == 0) return "This level has no enemies yet.";
        if ((sight || view == AiView.Fight) && Ruby == null) return "This scene has no Ruby, so there is nobody to see.";
        if (sound && Intel == null) return "This scene has no Intel, so nobody hears anything.";
        if (sound && Intel.Rules == null) return $"{Intel.name} has no Stimulus Rules, so nobody hears anything.";
        return "";
    }
}

/// <summary>
/// Which overlays are on, and the slow map behind Sight and Hiding. A map is worked out once the edits have stopped and the
/// grid is freshly baked, a slice per editor update, and the last whole one stays up meanwhile.
/// </summary>
internal static class LevelAi
{
    internal const string OnKey = "Ruby.LevelAi.On";
    private const double SliceMs = 8;
    private const AiView Mapped = AiView.Sight | AiView.Hiding;

    private static AiScene _scene;
    private static LevelSightMap _pass;
    private static bool _wanted = true;
    // Whether the grid was baked since the level last changed. Never true after a script reload, which strips the grid's props.
    private static bool _baked;

    public static AiView On
    {
        get => (AiView)SessionState.GetInt(OnKey, 0);
        set
        {
            if (value == On) return;
            SessionState.SetInt(OnKey, (int)value);
            SceneView.RepaintAll();
        }
    }

    /// <summary>The last whole map, or null before the first and where none can be made.</summary>
    public static LevelSightMap Sight { get; private set; }

    /// <summary>Whether a newer map than the one showing is on its way.</summary>
    public static bool Working => (On & Mapped) != 0 && (_wanted || _pass != null);

    public static int EnemyCount => _scene?.Enemies.Count ?? 0;
    // The Safe route is what everyone starts on. The active one depends on what they know, and nobody knows anything before Play.
    public static int WalkingCount => _scene?.Enemies.Count(enemy => enemy != null && enemy.SafeRoute.Count > 0) ?? 0;

    /// <summary>Why this overlay shows nothing, or "".</summary>
    public static string Missing(AiView view) => _scene?.Missing(view) ?? "";

    [InitializeOnLoadMethod]
    private static void Hook()
    {
        LevelRebuild.Rebuilt += _ => Outdate();
        LevelProblems.Changed += () =>
        {
            _baked = true;
            Restart();
        };
        Undo.undoRedoPerformed += Restart;
        EditorApplication.playModeStateChanged += _ => Outdate();
        EditorSceneManager.activeSceneChangedInEditMode += (_, _) => Outdate();
        EditorApplication.update += () =>
        {
            if (!LevelTool.IsActive || (On & Mapped) == 0 || !LevelTool.CanEdit(out string _)) return;
            if (_baked) Tick(SliceMs);
            else if (!LevelProblems.IsDue) LevelProblems.RefreshSoon();
        };
    }

    /// <summary>Drops a half-done map, and the enemies it holds, and asks for another.</summary>
    public static void Restart()
    {
        _pass = null;
        _wanted = true;
    }

    // The grid still shows the level as it was, so a new map waits for the bake.
    private static void Outdate()
    {
        _baked = false;
        Restart();
    }

    /// <summary>Drops everything worked out.</summary>
    internal static void Forget()
    {
        Restart();
        _scene = null;
        Sight = null;
    }

    internal static void Begin(AiScene scene)
    {
        if (scene.Grid != null && !scene.Grid.IsBaked)
        {
            Outdate();
            return;
        }
        _wanted = false;
        _scene = scene;
        _pass = scene.Missing(Mapped).Length == 0 ? new LevelSightMap(scene.Grid, scene.Enemies, scene.Ruby) : null;
        // An old map of a level that can't have one now would only mislead.
        if (_pass == null) Sight = null;
        SceneView.RepaintAll();
    }

    internal static void Tick(double milliseconds)
    {
        if (_wanted) Begin(AiScene.Find());
        if (_pass == null) return;
        // Someone deleted by hand, which no rebuild announces.
        if (!_scene.IsWhole)
        {
            Restart();
            return;
        }
        _pass.Step(milliseconds);
        if (!_pass.Done) return;
        Sight = _pass;
        _pass = null;
        SceneView.RepaintAll();
    }
}
