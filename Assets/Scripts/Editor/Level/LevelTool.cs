using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public enum LevelMode { Select, Room, Wall, Opening, Item, Enemy, Marker, Ask, Stamp, State }

/// <summary>
/// The Scene view tool a level is edited with. While it is on, the view looks straight down as the game does, a click
/// takes parts of the plan rather than scene objects, and every edit rebuilds the part of the scene it changed.
/// </summary>
[EditorTool("Level Editor")]
public sealed class LevelTool : EditorTool
{
    // How far the mouse goes before a press is a drag, and how near a line a click must be (pixels).
    internal const float DragStarts = 4f, LineReach = 6f;
    private static readonly int ControlHint = "RubyLevelTool".GetHashCode();
    private static readonly Quaternion StraightDown = Quaternion.Euler(90f, 0f, 0f);
    // What draws over the whole floor by itself: the grid's cells, there since every edit bakes them, and the room names.
    private static readonly Type[] Loud = { typeof(PathGrid), typeof(Room) };

    private enum Drag { None, Pressed, Box, Move }

    [Serializable]
    private struct ViewState
    {
        public SceneView View;
        public Quaternion Rotation;
        public bool Orthographic, Locked, In2D;
    }

    // Serialized, so a script reload in between doesn't take the locked view for the user's own.
    [SerializeField] private List<ViewState> _views = new();
    [SerializeField] private List<int> _quietened = new();
    private Keys _keys;

    private static LevelMode _mode;
    private static LevelRoot _root;
    // Until the tool has looked. Empty would read as fine to edit, and after a script reload the overlays ask before it looks.
    private static string _whyNoPlan = "The Level Editor hasn't looked for this scene's plan yet. Click in the Scene view.";
    private static LevelClipboard _clipboard = new();
    // Where the mouse last was over the floor (m).
    private static Vector2 _cursor;

    private static Drag _drag;
    private static Vector2 _pressPixel, _pressedAt;
    private static LevelRef? _pressed;
    private static Vector2Int _dragTicks;
    private static Vector2 _dragMetres;

    /// <summary>What is selected. An Undo can take away something in it, and then it leaves the list.</summary>
    public static List<LevelRef> Selection { get; } = new();
    public static LevelPlan Plan { get; private set; }
    public static LevelCatalog Catalog { get; private set; }

    public static LevelMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            CancelDrag();
            _mode = value;
            SceneView.RepaintAll();
        }
    }

    public static bool IsActive => ToolManager.activeToolType == typeof(LevelTool);

    public override GUIContent toolbarIcon =>
        new(EditorGUIUtility.IconContent("Grid.BoxTool").image, "Level Editor: draw and change the open scene's level plan");

    // ---------------------------------------------------------------- on and off

    public override void OnActivated() => TurnOn();

    private void TurnOn()
    {
        if (_keys != null) return;
        _keys = new Keys();
        ShortcutManager.RegisterContext(_keys);
        EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;
        EditorApplication.projectChanged += FindLevel;
        EditorApplication.hierarchyChanged += OnHierarchyChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Undo.undoRedoPerformed += OnUndo;
        LevelProblems.Changed += SceneView.RepaintAll;

        OpenLevel();
        foreach (SceneView view in SceneView.sceneViews) LookDown(view);
        for (int i = 0; i < Loud.Length; i++)
        {
            if (!GizmoUtility.TryGetGizmoInfo(Loud[i], out GizmoInfo info) || !info.gizmoEnabled) continue;
            GizmoUtility.SetGizmoEnabled(Loud[i], false, false);
            _quietened.Add(i);
        }
        SceneView.RepaintAll();
    }

    public override void OnWillBeDeactivated()
    {
        CancelDrag();
        if (_keys != null) ShortcutManager.UnregisterContext(_keys);
        _keys = null;
        EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;
        EditorApplication.projectChanged -= FindLevel;
        EditorApplication.hierarchyChanged -= OnHierarchyChanged;
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        Undo.undoRedoPerformed -= OnUndo;
        LevelProblems.Changed -= SceneView.RepaintAll;
        LevelAiDrawing.Dispose();
        foreach (ViewState state in _views) LookAsBefore(state);
        _views.Clear();
        foreach (int i in _quietened) GizmoUtility.SetGizmoEnabled(Loud[i], true, false);
        _quietened.Clear();
        SceneView.RepaintAll();
    }

    private void LookDown(SceneView view)
    {
        if (_views.Any(state => state.View == view)) return;
        _views.Add(new ViewState { View = view, Rotation = view.rotation, Orthographic = view.orthographic, Locked = view.isRotationLocked, In2D = view.in2DMode });
        view.in2DMode = false;
        view.isRotationLocked = false;
        view.LookAtDirect(new Vector3(view.pivot.x, 0f, view.pivot.z), StraightDown);
        view.orthographic = true;
        view.isRotationLocked = true;
    }

    private static void LookAsBefore(ViewState state)
    {
        // Closed since.
        if (state.View == null) return;
        state.View.isRotationLocked = false;
        state.View.LookAtDirect(state.View.pivot, state.Rotation);
        state.View.orthographic = state.Orthographic;
        state.View.isRotationLocked = state.Locked;
        state.View.in2DMode = state.In2D;
    }

    // Unity says so while the scene is still opening, and a build has to wait until it's there.
    private static void OnSceneChanged(Scene from, Scene to)
    {
        FindLevel();
        EditorApplication.delayCall += () => { if (IsActive) OpenLevel(); };
    }

    private static void OnPlayModeChanged(PlayModeStateChange change) => FindLevel();
    private static void OnHierarchyChanged()
    {
        if (_root == null) FindLevel();
    }

    /// <summary>Finds the open scene's level and brings the scene up to its plan.</summary>
    private static void OpenLevel()
    {
        FindLevel();
        if (!CanEdit(out _)) return;
        LevelRebuild.SyncActiveScene();
        // What a build couldn't make isn't saved with the scene, and only a build can say.
        if (!LevelRebuild.KnowsProblemsOf(Plan)) LevelRebuild.Rebuild(Plan, LevelGroups.All, out _);
        // A rebuild asks for this itself. With nothing to rebuild, as after leaving Play, nobody would.
        if (!LevelProblems.HasChecked(Plan)) LevelProblems.RefreshSoon();
    }

    private static void FindLevel()
    {
        LevelPlan plan = LevelRebuild.PlanForActiveScene(out _whyNoPlan);
        if (plan != Plan)
        {
            CancelDrag();
            Selection.Clear();
        }
        Plan = plan;
        Catalog = LevelRebuild.Catalog(out string whyNoCatalog);
        if (Catalog == null) _whyNoPlan = whyNoCatalog;
        LevelRebuild.ActiveLevel(out _, out _root, out _);
        SceneView.RepaintAll();
    }

    /// <summary>Whether there is a level here to edit, and why not.</summary>
    public static bool CanEdit(out string why)
    {
        why = EditorApplication.isPlayingOrWillChangePlaymode ? "Leave Play mode to edit the level."
            : Plan == null || Catalog == null ? _whyNoPlan
            : _root == null ? $"{Plan.name} hasn't been built in this scene yet."
            : "";
        return why.Length == 0;
    }

    /// <summary>A plan for this scene that has never been built here. Building it can ask to remove an older level, so it waits to be told.</summary>
    public static bool IsUnbuilt => !EditorApplication.isPlayingOrWillChangePlaymode && Plan != null && Catalog != null && _root == null;

    public static void BuildFirst()
    {
        if (!LevelRebuild.Rebuild(Plan, LevelGroups.All, out string why)) Tell(why);
        FindLevel();
    }

    // ---------------------------------------------------------------- edits

    /// <summary>Follows an edit: says why it was refused or what it left out, and rebuilds what it changed.</summary>
    internal static void Edited(string why)
    {
        if (!string.IsNullOrEmpty(why))
        {
            Tell(why);
            Debug.LogWarning($"Level Editor: {why}");
        }
        if (Plan.Dirty != LevelGroups.None && !LevelRebuild.Rebuild(Plan, Plan.Dirty, out string cant)) Tell(cant);
        SceneView.RepaintAll();
    }

    /// <summary>Saves what is selected as a piece. A name that is taken asks first.</summary>
    internal static void SaveAsPiece(string name)
    {
        LevelPiece taken = LevelPieces.Find(name);
        if (taken != null && !EditorUtility.DisplayDialog("Save as piece", $"Replace \"{taken.name}\"? Levels already using it keep what they have.", "Replace", "Cancel")) return;
        LevelPiece saved = LevelPieces.Save(name, LevelPieces.Yours, LevelEdits.Copy(Plan, Selection), taken != null, out string why);
        if (saved == null || why != null) Edited(why);
        else Tell($"Saved \"{saved.name}\" under {saved.Category}.");
        LevelPalette.Forget();
    }

    private static void Tell(string why)
    {
        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.ShowNotification(new GUIContent(why), 3f);
    }

    private static void OnUndo()
    {
        CancelDrag();
        LevelDrawing.Forget();
        LevelStamping.Forget();
        if (Plan != null) Selection.RemoveAll(element => LevelGeometry.Anchor(Plan, element) == null);
        SceneView.RepaintAll();
    }

    internal static void Select(IEnumerable<LevelRef> elements)
    {
        Selection.Clear();
        Selection.AddRange(elements);
    }

    /// <summary>Frames a problem and selects what is there.</summary>
    internal static void Show(LevelProblem problem)
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;
        view.LookAt(problem.Where, StraightDown, 8f, true);
        bool found = LevelGeometry.Pick(Plan, Catalog, new Vector2(problem.Where.x, problem.Where.z), LevelPlan.Tick, out LevelRef hit);
        Select(found ? new[] { hit } : Array.Empty<LevelRef>());
    }

    // ---------------------------------------------------------------- the Scene view

    public override void OnToolGUI(EditorWindow window)
    {
        if (window is not SceneView view) return;
        // One opened since the tool was turned on.
        LookDown(view);
        // Unity keeps the tool chosen across a script reload without calling OnActivated again, and the reload has dropped
        // the keys, the event handlers and the plan. Turning on can rebuild the level, which has to wait until the view is drawn.
        if (_keys == null)
        {
            EditorApplication.delayCall += () => { if (this != null && ToolManager.IsActiveTool(this)) TurnOn(); };
            return;
        }
        // Unity's own picking goes on working where there is nothing here to edit.
        if (!CanEdit(out _)) return;

        Event e = Event.current;
        int id = GUIUtility.GetControlID(ControlHint, FocusType.Passive);
        if (e.isMouse) _cursor = FloorUnder(e.mousePosition);
        switch (e.GetTypeForControl(id))
        {
            case EventType.Layout:
                HandleUtility.AddDefaultControl(id);
                break;
            case EventType.MouseMove when Mode != LevelMode.Select:
                // What would be placed follows the cursor.
                LevelPlacing.Hover(e, _cursor);
                view.Repaint();
                break;
            // Alt is Unity's for moving the view, except over a room, where it cuts.
            case EventType.MouseDown when e.button == 0 && (!e.alt || Mode == LevelMode.Room) && HandleUtility.nearestControl == id:
                GUIUtility.hotControl = id;
                Press(e);
                e.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == id:
                Dragged(e);
                e.Use();
                break;
            case EventType.MouseUp when GUIUtility.hotControl == id:
                GUIUtility.hotControl = 0;
                Release(e);
                e.Use();
                break;
            case EventType.KeyDown when e.keyCode == KeyCode.Escape && !EditorGUIUtility.editingTextField && Cancel():
                e.Use();
                break;
            case EventType.ValidateCommand when IsOurs(e.commandName):
                e.Use();
                break;
            case EventType.ExecuteCommand when IsOurs(e.commandName):
                Command(e.commandName);
                e.Use();
                break;
            case EventType.Repaint:
                LevelAiDrawing.Draw();
                LevelDrawing.Draw(Plan, Catalog, Selection, _drag == Drag.Move ? _dragMetres : Vector2.zero, Mode == LevelMode.State);
                if (_drag == Drag.Box) LevelDrawing.Area(Between(_pressedAt, _cursor), Color.yellow);
                if (Mode != LevelMode.Select) LevelPlacing.Draw(Mode);
                break;
        }
    }

    private static Vector2 FloorUnder(Vector2 pixel)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(pixel);
        // The view is locked looking down, so the ray is as good as vertical.
        Vector3 at = ray.GetPoint(ray.origin.y / -ray.direction.y);
        return new Vector2(at.x, at.z);
    }

    internal static float Metres(float pixels) => pixels * HandleUtility.GetHandleSize(Vector3.zero) / 80f;

    internal static Rect Between(Vector2 a, Vector2 b)
    {
        Vector2 min = Vector2.Min(a, b);
        return new Rect(min, Vector2.Max(a, b) - min);
    }

    internal static SnapMode SnapOf(Event e) => !e.control ? SnapMode.Half : e.shift ? SnapMode.Free : SnapMode.Quarter;

    // ---------------------------------------------------------------- selecting and moving

    private static void Press(Event e)
    {
        if (Mode != LevelMode.Select)
        {
            LevelPlacing.Press(e, _cursor);
            return;
        }
        _drag = Drag.Pressed;
        _pressPixel = e.mousePosition;
        _pressedAt = _cursor;
        _pressed = LevelGeometry.Pick(Plan, Catalog, _cursor, Metres(LineReach), out LevelRef hit) ? hit : null;
    }

    private static void Dragged(Event e)
    {
        if (Mode != LevelMode.Select) LevelPlacing.Hover(e, _cursor);
        if (_drag == Drag.Pressed && Vector2.Distance(e.mousePosition, _pressPixel) >= DragStarts) _drag = StartDrag();
        if (_drag != Drag.Move) return;
        bool onTicks = Selection.Any(element => element.Kind is LevelElement.Room or LevelElement.Wall or LevelElement.Opening);
        LevelGeometry.DragStep(Corner(_pressed.Value), _cursor - _pressedAt, SnapOf(e), onTicks, out _dragTicks, out _dragMetres);
    }

    // A room's floor is most of what there is to press on, so an unselected one doesn't move: a drag across it draws a box.
    private static Drag StartDrag()
    {
        if (_pressed is not LevelRef pressed) return Drag.Box;
        if (Selection.Contains(pressed)) return Drag.Move;
        if (pressed.Kind == LevelElement.Room) return Drag.Box;
        Select(new[] { pressed });
        return Drag.Move;
    }

    // The point of a dragged thing that lands on the grid. A room's middle can lie between two ticks, so it's a corner.
    private static Vector2 Corner(LevelRef element) => element.Kind switch
    {
        LevelElement.Room => (Vector2)Plan.Rooms.Find(room => room.Id == element.Id).Rects[0].min * LevelPlan.Tick,
        LevelElement.Wall when Plan.Walls.Find(wall => wall.Id == element.Id) is LevelWall wall => LevelGeometry.EndOf(wall.AlongX, wall.At, wall.From),
        LevelElement.Opening when Plan.Openings.Find(door => door.Id == element.Id) is LevelOpening door => LevelGeometry.EndOf(door.AlongX, door.At, door.From),
        _ => LevelGeometry.Anchor(Plan, element).Value,
    };

    private static void Release(Event e)
    {
        if (Mode != LevelMode.Select)
        {
            LevelPlacing.Release(e, _cursor, Mode);
            return;
        }
        Drag drag = _drag;
        Vector2Int ticks = _dragTicks;
        Vector2 metres = _dragMetres;
        CancelDrag();
        switch (drag)
        {
            case Drag.Pressed:
                Click(e.shift);
                break;
            case Drag.Box:
                List<LevelRef> boxed = LevelGeometry.BoxSelect(Plan, Between(_pressedAt, _cursor));
                Select(e.shift ? Selection.Union(boxed).ToList() : boxed);
                break;
            case Drag.Move:
                LevelEdits.Move(Plan, Selection, ticks, metres, out string why, Catalog);
                Edited(why);
                break;
        }
        SceneView.RepaintAll();
    }

    private static void Click(bool adding)
    {
        if (!adding) Selection.Clear();
        if (_pressed is LevelRef pressed && !Selection.Remove(pressed)) Selection.Add(pressed);
    }

    private static void CancelDrag()
    {
        LevelPlacing.Cancel();
        _drag = Drag.None;
        _dragTicks = Vector2Int.zero;
        _dragMetres = Vector2.zero;
    }

    // ---------------------------------------------------------------- copy, paste, delete

    // Unity sends these for its own Edit menu and keys, so whatever keys the user has for them work here too.
    private static bool IsOurs(string command) =>
        !EditorGUIUtility.editingTextField && command is "Copy" or "Paste" or "Duplicate" or "Delete" or "SoftDelete";

    private static void Command(string command)
    {
        switch (command)
        {
            case "Copy":
                _clipboard = LevelEdits.Copy(Plan, Selection);
                if (_clipboard.IsEmpty) Edited("Nothing that can be copied is selected.");
                break;
            case "Paste":
                Paste(_clipboard, LevelStamping.Corner(_clipboard.Size, _cursor));
                break;
            case "Duplicate":
                Duplicate();
                break;
            default:
                Delete();
                break;
        }
    }

    private static void Duplicate()
    {
        LevelClipboard copy = LevelEdits.Copy(Plan, Selection);
        // A room can't be half a metre over its own floor, so its copy goes beside it.
        bool rooms = Selection.Any(element => element.Kind == LevelElement.Room);
        if (rooms) Paste(copy, copy.Anchor + new Vector2Int(copy.Size.x, 0));
        else Pasted(LevelEdits.Duplicate(Plan, Selection, out string why, Catalog), why);
    }

    private static void Paste(LevelClipboard clipboard, Vector2Int at) => Pasted(LevelEdits.Paste(Plan, clipboard, at, out string why, Catalog), why);

    private static void Pasted(List<LevelRef> made, string why)
    {
        if (made.Count > 0) Select(made);
        Edited(why);
    }

    internal static void Delete()
    {
        if (LevelEdits.Delete(Plan, Selection, out string why)) Selection.Clear();
        Edited(why);
    }

    // ---------------------------------------------------------------- keys

    /// <summary>Where the tool's keys work. Unity puts a context's keys before its own, so R and F don't switch its tools here.</summary>
    internal sealed class Keys : IShortcutContext
    {
        // Only over the Scene view: Backspace in the Hierarchy isn't meant for the level.
        public bool active => IsActive && EditorWindow.focusedWindow is SceneView && CanEdit(out _);
    }

    [Shortcut("Ruby Level Editor/Select", typeof(Keys), KeyCode.Alpha1)] private static void SelectKey() => Mode = LevelMode.Select;
    [Shortcut("Ruby Level Editor/Room", typeof(Keys), KeyCode.Alpha2)] private static void RoomKey() => Mode = LevelMode.Room;
    [Shortcut("Ruby Level Editor/Wall", typeof(Keys), KeyCode.Alpha3)] private static void WallKey() => Mode = LevelMode.Wall;
    [Shortcut("Ruby Level Editor/Opening", typeof(Keys), KeyCode.Alpha4)] private static void OpeningKey() => Mode = LevelMode.Opening;
    [Shortcut("Ruby Level Editor/Item", typeof(Keys), KeyCode.Alpha5)] private static void ItemKey() => Mode = LevelMode.Item;
    [Shortcut("Ruby Level Editor/Enemy", typeof(Keys), KeyCode.Alpha6)] private static void EnemyKey() => Mode = LevelMode.Enemy;
    [Shortcut("Ruby Level Editor/Marker", typeof(Keys), KeyCode.Alpha7)] private static void MarkerKey() => Mode = LevelMode.Marker;
    [Shortcut("Ruby Level Editor/Ask", typeof(Keys), KeyCode.Alpha8)] private static void AskKey() => Mode = LevelMode.Ask;
    [Shortcut("Ruby Level Editor/Stamp", typeof(Keys), KeyCode.Alpha9)] private static void StampKey() => Mode = LevelMode.Stamp;
    [Shortcut("Ruby Level Editor/State", typeof(Keys), KeyCode.Alpha0)] private static void StateKey() => Mode = LevelMode.State;

    [Shortcut("Ruby Level Editor/Turn", typeof(Keys), KeyCode.R)]
    private static void TurnKey()
    {
        switch (Mode)
        {
            case LevelMode.Item: LevelPlacing.TurnItem(); return;
            case LevelMode.Stamp: LevelStamping.Turn(); return;
        }
        LevelEdits.Turn(Plan, Selection, out string why, Catalog);
        Edited(why);
    }

    [Shortcut("Ruby Level Editor/Mirror", typeof(Keys), KeyCode.F)]
    private static void MirrorKey()
    {
        switch (Mode)
        {
            case LevelMode.Item: LevelPlacing.MirrorItem(); return;
            case LevelMode.Stamp: LevelStamping.Mirror(); return;
        }
        LevelEdits.Mirror(Plan, Selection, out string why, Catalog);
        Edited(why);
    }

    [Shortcut("Ruby Level Editor/Delete", typeof(Keys), KeyCode.Backspace)] private static void DeleteKey()
    {
        // While a route is being drawn it takes back the last point; the Delete key still removes the enemy.
        if (Mode == LevelMode.Enemy && LevelPlacing.ChosenEnemy is LevelEnemy enemy)
        {
            LevelEdits.RemoveLastRoutePoint(Plan, enemy, out string why);
            Edited(why);
        }
        else Delete();
    }

    [Shortcut("Ruby Level Editor/Play From Here", typeof(Keys), KeyCode.P)]
    private static void PlayHereKey()
    {
        if (!LevelPlay.PlayFrom(new Vector3(_cursor.x, 0f, _cursor.y), out string why)) Edited(why);
    }

    // An event rather than a shortcut: Unity won't bind Escape to one. Drops the drag, then the selection, then the mode;
    // false when none was left, and then Unity's own Escape leaves the tool.
    private static bool Cancel()
    {
        if (_drag != Drag.None || LevelPlacing.IsPressed) GUIUtility.hotControl = 0;
        else if (Selection.Count > 0) Selection.Clear();
        else if (Mode != LevelMode.Select) Mode = LevelMode.Select;
        else return false;
        CancelDrag();
        SceneView.RepaintAll();
        return true;
    }
}
