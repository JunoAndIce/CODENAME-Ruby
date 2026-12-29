using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>What the level editor can show of how a level plays. Each has its own switch.</summary>
[Flags] internal enum AiView { None = 0, Sight = 1, Hiding = 2, Sound = 4, Fight = 8, Rooms = 16 }

/// <summary>A sound the level editor can make at the asked point.</summary>
internal enum LevelSound { Gunshot, Whip, Impact }

/// <summary>Who and what in the open scene the overlays ask. A rebuild replaces the enemies, so it is found anew each time.</summary>
internal sealed class AiScene
{
    public PathGrid Grid;
    public List<EnemyController> Enemies = new();
    public Transform Ruby;
    public Intel Intel;
    /// <summary>Those someone walks between: not one the others sit under, as they do under the Floor Plan laid over the whole level.</summary>
    public List<Room> Rooms = new();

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
            Rooms = Object.FindObjectsByType<Room>().Where(room => room.GetComponentsInChildren<Room>(true).Length == 1).ToList(),
        };
    }

    /// <summary>Whether everyone found is still there.</summary>
    public bool IsWhole => Grid != null && Ruby != null && Enemies.All(enemy => enemy != null);
    public bool HasItsRooms => Grid != null && Rooms.All(room => room != null) && Enemies.All(enemy => enemy != null);

    /// <summary>Why this can't be worked out here, or "" when it can.</summary>
    public string Missing(AiView view)
    {
        bool sight = (view & (AiView.Sight | AiView.Hiding)) != 0, sound = (view & (AiView.Sound | AiView.Fight)) != 0;
        if (Grid == null) return "This scene has no PathGrid, so there is no floor to measure on.";
        if (Enemies.Count == 0) return "This level has no enemies yet.";
        if ((sight || view == AiView.Fight) && Ruby == null) return "This scene has no Ruby, so there is nobody to see.";
        // Asked together with Sight it is about the map they share, which Sight can use without.
        if (view == AiView.Hiding && Intel == null) return "This scene has no Intel, so nothing says how near an object Ruby has to be to hide behind it.";
        if (sound && Intel == null) return "This scene has no Intel, so nobody hears anything.";
        if (sound && Intel.Rules == null) return $"{Intel.name} has no Stimulus Rules, so nobody hears anything.";
        if (view == AiView.Rooms && Rooms.Count == 0) return "This level has no rooms yet.";
        return "";
    }
}

/// <summary>
/// Which overlays are on, the slow map behind Sight and Hiding, how each room opens, and what Sound and Fight answer at the
/// asked point. All of it is worked out once the edits have stopped and the grid is freshly baked, the map and the rooms a
/// slice per editor update, and the last whole one stays up meanwhile.
/// </summary>
internal static class LevelAi
{
    internal const string OnKey = "Ruby.LevelAi.On";
    private const string PointKey = "Ruby.LevelAi.Point", SoundKey = "Ruby.LevelAi.Sound", SpeedKey = "Ruby.LevelAi.ImpactSpeed";
    private const double SliceMs = 8;
    private const AiView Mapped = AiView.Sight | AiView.Hiding, Asked = AiView.Sound | AiView.Fight;

    private static AiScene _scene;
    private static LevelSightMap _pass;
    private static bool _wanted = true;
    // The rooms worked out so far, of those in _roomScene, or null when none are being.
    private static List<LevelRoomView> _roomPass;
    // Each pass keeps the scene it began with: a click finds another while it is under way.
    private static AiScene _mapScene, _roomScene;
    private static bool _roomsWanted = true;
    private static bool _unanswered = true;
    // Whether the grid was baked since the level last changed. Never true after a script reload, which strips the grid's props.
    private static bool _baked;

    public static AiView On
    {
        get => (AiView)SessionState.GetInt(OnKey, 0);
        set
        {
            if (value == On) return;
            SessionState.SetInt(OnKey, (int)value);
            AskAgain();
        }
    }

    /// <summary>Where Sound and Fight are asked about (m), or null before the first click.</summary>
    public static Vector2? Point
    {
        // Its height says whether there is one: the origin is a point like any other.
        get => SessionState.GetVector3(PointKey, Vector3.down) is { y: 0f } at ? new Vector2(at.x, at.z) : null;
        set
        {
            if (value is Vector2 at) SessionState.SetVector3(PointKey, new Vector3(at.x, 0f, at.y));
            else SessionState.EraseVector3(PointKey);
            AskAgain();
        }
    }

    public static LevelSound SoundKind
    {
        get => (LevelSound)SessionState.GetInt(SoundKey, 0);
        set
        {
            if (value == SoundKind) return;
            SessionState.SetInt(SoundKey, (int)value);
            AskAgain();
        }
    }

    /// <summary>How fast an Impact hits (m/s): within what the rules call noticeable and alarming, and alarming until it is set.</summary>
    public static float ImpactSpeedFor(StimulusRules rules) => Mathf.Clamp(SessionState.GetFloat(SpeedKey, float.MaxValue), rules.NoticeSpeed, rules.AlarmSpeed);

    public static void SetImpactSpeed(float speed)
    {
        SessionState.SetFloat(SpeedKey, speed);
        AskAgain();
    }

    internal static float LoudnessOf(LevelSound sound, StimulusRules rules, float impactSpeed) => sound switch
    {
        LevelSound.Gunshot => rules.GunshotLoudness,
        LevelSound.Whip => rules.WhipLoudness,
        _ => rules.ImpactLoudness(impactSpeed),
    };

    /// <summary>Asks about a point, and turns Fight on when nothing that answers is.</summary>
    public static void Ask(Vector2 point)
    {
        if ((On & Asked) == 0) On |= AiView.Fight;
        Point = point;
    }

    private static void AskAgain()
    {
        _unanswered = true;
        SceneView.RepaintAll();
    }

    /// <summary>The last whole map, or null before the first and where none can be made.</summary>
    public static LevelSightMap Sight { get; private set; }

    /// <summary>What the sound at the point does, or null when it isn't on, nothing was asked or it can't be worked out.</summary>
    public static Earshot Heard { get; private set; }
    /// <summary>Who a fight at the point pulls in, or null likewise.</summary>
    public static FightSpread Fight { get; private set; }
    /// <summary>The numbers sounds go by here, or null until they are found.</summary>
    public static StimulusRules Rules => _scene != null && _scene.Intel != null ? _scene.Intel.Rules : null;
    /// <summary>How many rooms have a behaviour map of their own, which can tell enemies to ignore a sound they hear.</summary>
    public static int RoomMaps { get; private set; }

    /// <summary>Whether something newer than what is showing is on its way.</summary>
    public static bool Working => (On & Mapped) != 0 && (_wanted || _pass != null) || (On & AiView.Rooms) != 0 && (_roomsWanted || _roomPass != null) || (On & Asked) != 0 && Point != null && _unanswered;

    /// <summary>How each room opens and looks, as last worked out whole.</summary>
    public static IReadOnlyList<LevelRoomView> Rooms { get; private set; } = new List<LevelRoomView>();
    /// <summary>Whether there is a Ruby for a long view to end at.</summary>
    public static bool HasRuby => _scene != null && _scene.Ruby != null;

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
            if (!LevelTool.IsActive || On == AiView.None || !LevelTool.CanEdit(out string _)) return;
            if (_baked) Tick(SliceMs);
            else if (!LevelProblems.IsDue) LevelProblems.RefreshSoon();
        };
    }

    /// <summary>Drops what is half done, and the enemies it holds, and asks everything again.</summary>
    public static void Restart()
    {
        _pass = null;
        _wanted = true;
        _roomPass = null;
        _roomsWanted = true;
        _unanswered = true;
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
        _mapScene = null;
        _roomScene = null;
        Sight = null;
        Rooms = new List<LevelRoomView>();
        Heard = null;
        Fight = null;
    }

    // One there but not baked yet, which the hook sees to. One that isn't there at all is for Missing to say.
    private static bool MustWait(AiScene scene)
    {
        if (scene.Grid == null || scene.Grid.IsBaked) return false;
        Outdate();
        return true;
    }

    /// <summary>Works out what the overlays that are on say about the asked point.</summary>
    internal static void Answer(AiScene scene)
    {
        if (MustWait(scene)) return;
        _unanswered = false;
        _scene = scene;
        RoomMaps = Object.FindObjectsByType<Room>().Count(room => room.Map != null);
        Vector3? at = Point is Vector2 point && scene.Grid != null ? new Vector3(point.x, scene.Grid.transform.position.y, point.y) : null;
        // One marking for both: each asks inside a PlayGrid of its own, which then finds the props already on the grid.
        using PlayGrid _ = at != null && (Answers(AiView.Sound) || Answers(AiView.Fight)) ? new PlayGrid(scene.Grid) : null;
        Heard = at != null && Answers(AiView.Sound) ? LevelEars.Sound(scene, at.Value, LoudnessOf(SoundKind, scene.Intel.Rules, ImpactSpeedFor(scene.Intel.Rules))) : null;
        Fight = at != null && Answers(AiView.Fight) ? LevelEars.Fight(scene, at.Value) : null;
        SceneView.RepaintAll();

        bool Answers(AiView view) => (On & view) != 0 && scene.Missing(view).Length == 0;
    }

    internal static void Begin(AiScene scene)
    {
        if (MustWait(scene)) return;
        _wanted = false;
        _scene = scene;
        _mapScene = scene;
        // Without one Hiding isn't drawn, and Missing says why.
        float reach = scene.Intel != null ? scene.Intel.PocketReach : 0f;
        _pass = scene.Missing(Mapped).Length == 0 ? new LevelSightMap(scene.Grid, scene.Enemies, scene.Ruby, reach) : null;
        // An old map of a level that can't have one now would only mislead.
        if (_pass == null) Sight = null;
        SceneView.RepaintAll();
    }

    internal static void BeginRooms(AiScene scene)
    {
        if (MustWait(scene)) return;
        _roomsWanted = false;
        _scene = scene;
        _roomScene = scene;
        _roomPass = scene.Missing(AiView.Rooms).Length == 0 ? new List<LevelRoomView>() : null;
        if (_roomPass == null) Rooms = new List<LevelRoomView>();
        SceneView.RepaintAll();
    }

    // One at the least, and more while there is time.
    private static void StepRooms(double milliseconds)
    {
        if (!_roomScene.HasItsRooms)
        {
            Restart();
            return;
        }
        var clock = Stopwatch.StartNew();
        do _roomPass.Add(LevelRoomView.Of(_roomScene.Rooms[_roomPass.Count], _roomScene));
        while (_roomPass.Count < _roomScene.Rooms.Count && clock.Elapsed.TotalMilliseconds < milliseconds);
        if (_roomPass.Count < _roomScene.Rooms.Count) return;
        Rooms = _roomPass;
        _roomPass = null;
        SceneView.RepaintAll();
    }

    internal static void Tick(double milliseconds)
    {
        // Putting the props on the grid makes the answer slow enough for an update of its own.
        if ((On & Asked) != 0 && _unanswered)
        {
            Answer(AiScene.Find());
            return;
        }
        if ((On & Mapped) != 0 && _wanted) Begin(AiScene.Find());
        if ((On & AiView.Rooms) != 0 && _roomsWanted) BeginRooms(AiScene.Find());
        // Rooms first and the map in the updates after, so the two never share one.
        if (_roomPass != null)
        {
            StepRooms(milliseconds);
            return;
        }
        if (_pass == null) return;
        // Someone deleted by hand, which no rebuild announces.
        if (!_mapScene.IsWhole)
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
