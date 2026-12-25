using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

/// <summary>
/// Patrol route authoring. With an enemy selected, each area of the route being edited (the Safe
/// route or the Aggressive one, picked with the toggle in the Inspector) gets a move
/// handle in the Scene view, plus a rim dot for a circle's radius or edge handles for a
/// rectangle, coloured by the same clearance test the PathGrid bake uses — so a point that
/// would trap the enemy shows up while it's placed, not at runtime. Aggressive points are
/// labelled "A0", "A1" and so on, so a warning about a point maps back to the right route.
///   Green: the centre is open.
///   Yellow: the centre is blocked, but part of the area is open; the enemy stops at the
///           nearest open spot.
///   Red:   nothing in the area is open; the point will be skipped at runtime.
///   Grey:  no PathGrid under the point, or none baked yet. Grids bake at Start, so outside Play
///          every point is grey; the colours show in Play.
/// </summary>
[CustomEditor(typeof(EnemyController))]
public class EnemyControllerEditor : Editor
{
    private const float NewPointSpacing = 2f;
    private const float DefaultRadius = 1f;
    private const float MinRadius = 0.25f;
    private const float MinSize = 0.5f;     // matches PatrolPoint._size's Min
    private const int LatticeSamples = 5;   // per side, for the clearance colour

    private static readonly Vector2 DefaultSize = new(2f, 2f);

    private static readonly Color OpenColour = new(0.25f, 0.9f, 0.35f);
    private static readonly Color PartialColour = new(1f, 0.7f, 0.1f);
    private static readonly Color ClosedColour = new(1f, 0.2f, 0.15f);
    private static readonly Color NoGridColour = new(0.6f, 0.6f, 0.6f);

    private static readonly string[] RouteNames = { "Safe", "Aggressive" };
    private static readonly string[] RoutePaths = { "_safeRoute", "_aggressiveRoute" };

    // Which route the handles and Add Patrol Point work on: 0 Safe, 1 Aggressive. Editor state only,
    // never saved on the enemy, and static so it holds when another enemy is selected.
    private static int s_editing;

    // The chosen route's points, looked up at each use. The choice is static, so every Editor
    // instance (a locked Inspector, a second window) sees a toggle made in another, and a cached
    // property would go on editing the route that was chosen when it was built.
    private SerializedProperty Points => serializedObject.FindProperty(RoutePaths[s_editing] + "._points");

    private PathGrid[] _grids;
    private BoxBoundsHandle _box;

    private void OnEnable()
    {
        // Its outline is drawn in the clearance colour, so the handle draws no wireframe of its own.
        _box = AreaHandles.NewEdgeHandle();
    }

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        EditorGUILayout.Space();
        EditorGUI.BeginChangeCheck();
        int chosen = GUILayout.Toolbar(s_editing, RouteNames);
        if (EditorGUI.EndChangeCheck())
        {
            s_editing = chosen;
            SceneView.RepaintAll();
        }

        // Without an Aggressive route there is a rule, not a fallback: say which one applies.
        var enemy = (EnemyController)target;
        if (!enemy.HasAggressiveRoute)
        {
            EditorGUILayout.HelpBox(enemy.SafeRoute.Count > 0
                ? "No Aggressive route: once aggressive, this enemy keeps walking their Safe route."
                : "No Aggressive route: once aggressive, this enemy stays at their post, alert.", MessageType.Info);
        }

        if (GUILayout.Button($"Add Patrol Point ({RouteNames[s_editing]} route)")) AddPoint();

        DrawBeatSlots(enemy);
    }

    // The beats their controller has no clip for. A rule, not a fault: they hold their stance and turn for the tuned
    // time, and saying so keeps it from passing for a bug.
    private static void DrawBeatSlots(EnemyController enemy)
    {
        Animator animator = enemy.GetComponentInChildren<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null)
        {
            EditorGUILayout.HelpBox($"{(animator == null ? "No Animator under this enemy" : "Their Animator has no controller")}: their beats (draw, notice, lose, stand down) can't animate.", MessageType.Warning);
            return;
        }
        var missing = BeatSlots.MissingIn(animator.runtimeAnimatorController);
        if (missing.Count == 0) return;
        EditorGUILayout.HelpBox($"No clip for these beats in {animator.runtimeAnimatorController.name}: {BeatSlots.Names(missing)}. They hold their stance and turn for the tuned time. Fill the slot in the animation set and press Build Controller.", MessageType.Info);
    }

    private void AddPoint()
    {
        serializedObject.Update();
        _grids = FindObjectsByType<PathGrid>();

        var enemy = (EnemyController)target;
        SerializedProperty points = Points;
        int count = points.arraySize;
        Vector3 position;
        if (count == 0)
        {
            position = enemy.transform.position + Flat(enemy.transform.forward) * NewPointSpacing;
        }
        else
        {
            // Continue the route's last heading, so a quick run of clicks lays out a line.
            Vector3 last = PositionOf(points, count - 1).vector3Value;
            Vector3 heading = count >= 2 ? Flat(last - PositionOf(points, count - 2).vector3Value) : Flat(enemy.transform.forward);
            position = last + heading * NewPointSpacing;
        }

        points.InsertArrayElementAtIndex(count);
        SerializedProperty point = points.GetArrayElementAtIndex(count);
        point.FindPropertyRelative("_position").vector3Value = OnFloor(position, position.y);
        // A new element copies the previous one; the first one gets zeros, not field defaults.
        if (count == 0)
        {
            point.FindPropertyRelative("_radius").floatValue = DefaultRadius;
            point.FindPropertyRelative("_size").vector2Value = DefaultSize;
            point.FindPropertyRelative("_pauseTime").floatValue = -1f;
        }
        serializedObject.ApplyModifiedProperties();   // records Undo
        SceneView.RepaintAll();
    }

    private void OnSceneGUI()
    {
        serializedObject.Update();
        _grids = FindObjectsByType<PathGrid>();

        SerializedProperty points = Points;
        for (int i = 0; i < points.arraySize; i++)
        {
            SerializedProperty point = points.GetArrayElementAtIndex(i);
            SerializedProperty position = point.FindPropertyRelative("_position");
            Vector3 centre = position.vector3Value;
            GridArea area = AreaOf(point);

            // Colouring runs the clearance test, so only on repaint, not on every input event.
            if (Event.current.type == EventType.Repaint)
            {
                Handles.color = AreaColour(GridUnder(centre), area);
                AreaHandles.DrawOutline(area);
                // The index is how runtime warnings ("point 3 skipped") map back to the scene.
                // Read from the route itself, so the label can't disagree with what runs.
                var enemy = (EnemyController)target;
                PatrolRoute route = s_editing == 0 ? enemy.SafeRoute : enemy.AggressiveRoute;
                string number = s_editing == 0 ? i.ToString() : $"A{i}";
                string label = route.Wanders ? $"{number} · wander" : number;
                Handles.Label(centre + Vector3.up * 0.6f, label, EditorStyles.boldLabel);
            }

            EditorGUI.BeginChangeCheck();
            Vector3 moved = Handles.PositionHandle(centre, Quaternion.identity);
            if (EditorGUI.EndChangeCheck()) position.vector3Value = OnFloor(moved, centre.y);

            if (area.Shape == AreaShape.Rectangle) EdgeHandles(point, area);
            else RadiusHandle(point, area);
        }

        serializedObject.ApplyModifiedProperties();
    }

    // A dot on a circle's rim sets its radius.
    private static void RadiusHandle(SerializedProperty point, GridArea area)
    {
        Vector3 rim = area.Centre + Vector3.right * area.HalfSize.x;
        Handles.color = Color.white;
        EditorGUI.BeginChangeCheck();
        Vector3 newRim = Handles.Slider(rim, Vector3.right, HandleUtility.GetHandleSize(rim) * 0.08f, Handles.DotHandleCap, 0f);
        if (EditorGUI.EndChangeCheck())
            point.FindPropertyRelative("_radius").floatValue = Mathf.Max(MinRadius, newRim.x - area.Centre.x);
    }

    // A handle on each edge, as on a Box Collider: dragging one moves just that edge, so a
    // rectangle can be fitted to a room wall by wall.
    private void EdgeHandles(SerializedProperty point, GridArea area)
    {
        if (!AreaHandles.EdgeHandles(_box, area, out Vector3 centre, out Vector2 size)) return;

        point.FindPropertyRelative("_position").vector3Value = OnFloor(centre, area.Centre.y);
        point.FindPropertyRelative("_size").vector2Value = new Vector2(Mathf.Max(MinSize, size.x), Mathf.Max(MinSize, size.y));
    }

    // The area as the runtime will build it (PatrolPoint.Area), from the fields being edited.
    private static GridArea AreaOf(SerializedProperty point)
    {
        Vector3 centre = point.FindPropertyRelative("_position").vector3Value;
        if (point.FindPropertyRelative("_shape").intValue == (int)AreaShape.Rectangle)
            return GridArea.Rectangle(centre, point.FindPropertyRelative("_size").vector2Value);
        return GridArea.Circle(centre, Mathf.Max(MinRadius, point.FindPropertyRelative("_radius").floatValue));
    }

    private Color AreaColour(PathGrid grid, GridArea area)
    {
        if (grid == null) return NoGridColour;
        if (grid.IsOpenSpot(area.Centre)) return OpenColour;

        // Centre blocked: is anything in the area open? A lattice across its bounds, trimmed to
        // the shape, stands in for the area.
        for (int iz = 0; iz < LatticeSamples; iz++)
        {
            for (int ix = 0; ix < LatticeSamples; ix++)
            {
                Vector3 sample = area.Centre + new Vector3(
                    Mathf.Lerp(-area.HalfSize.x, area.HalfSize.x, ix / (LatticeSamples - 1f)), 0f,
                    Mathf.Lerp(-area.HalfSize.y, area.HalfSize.y, iz / (LatticeSamples - 1f)));
                if (area.Contains(sample) && grid.IsOpenSpot(sample)) return PartialColour;
            }
        }
        return ClosedColour;
    }

    private PathGrid GridUnder(Vector3 point)
    {
        // Only a baked grid can answer: an unbaked one throws, and outside Play every grid is unbaked (it bakes at
        // Start). Asking anyway threw on every repaint, so the handles below the colouring never drew and no route
        // could be dragged in the editor. Unbaked reads as no grid: the outline goes grey.
        foreach (PathGrid grid in _grids)
            if (grid.IsBaked && grid.Covers(point)) return grid;
        return null;
    }

    // Points live on the floor of the grid under them; height is meaningless to the grid.
    // The grid is found at probeY (where the point was), so dragging the handle's Y arrow
    // can't lift a point out of its floor's band and off the grid.
    private Vector3 OnFloor(Vector3 point, float probeY)
    {
        PathGrid grid = GridUnder(new Vector3(point.x, probeY, point.z));
        if (grid != null) point.y = grid.transform.position.y;
        return point;
    }

    private static SerializedProperty PositionOf(SerializedProperty points, int index)
        => points.GetArrayElementAtIndex(index).FindPropertyRelative("_position");

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }
}
