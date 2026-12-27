using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Draws a plan over the Scene view. What is being dragged is drawn where it would land.</summary>
internal static class LevelDrawing
{
    private static readonly Color Selected = new(1f, 0.85f, 0.1f);
    private static readonly Color RoomLine = new(1f, 1f, 1f, 0.35f);
    private static readonly Color OutsideLine = new(0.6f, 0.75f, 0.6f, 0.35f);
    private static readonly Color DoorGreen = new(0.3f, 0.95f, 0.4f);
    private static readonly Color ItemLine = new(0.95f, 0.95f, 0.95f, 0.55f);
    private static readonly Color EnemyBlue = new(0.3f, 0.55f, 1f);

    private const float ThinLine = 2f, ThickLine = 4f;
    // How far a doorway's brackets and a facing tick reach (m).
    private const float BracketReach = 0.4f, FacingReach = 0.9f;

    // Working out the walls takes a while on a whole floor, and the view repaints with every move of the mouse.
    private static LevelPlan _cachedPlan;
    private static int _cachedRevision;
    private static List<WallRun> _runs;
    private static readonly Dictionary<int, List<(Vector2 from, Vector2 to)>> _outlines = new();
    private static GUIStyle _name;

    /// <summary>Forgets the worked-out walls. An undo can bring a revision number round again with other walls under it.</summary>
    public static void Forget() => _cachedPlan = null;

    private static void WorkOut(LevelPlan plan)
    {
        if (_cachedPlan == plan && _cachedRevision == plan.Revision) return;
        _cachedPlan = plan;
        _cachedRevision = plan.Revision;
        _runs = LevelGeometry.Runs(plan);
        _outlines.Clear();
        foreach (LevelRoom room in plan.Rooms) _outlines[room.Id] = LevelGeometry.Outline(room);
    }

    public static List<WallRun> Runs(LevelPlan plan)
    {
        WorkOut(plan);
        return _runs;
    }

    public static Color ColourOf(WallKind kind) => kind switch
    {
        WallKind.Glass => new Color(0.2f, 0.95f, 1f),
        WallKind.Frosted => new Color(0.6f, 0.68f, 0.8f),
        WallKind.Bars => new Color(0.45f, 0.5f, 0.55f),
        WallKind.Half => new Color(0.82f, 0.7f, 0.5f),
        _ => Color.white,
    };

    public static Color ColourOf(MarkerKind kind) => kind switch
    {
        MarkerKind.Start => new Color(1f, 0.2f, 0.2f),
        MarkerKind.Exit => new Color(0.2f, 0.9f, 0.3f),
        MarkerKind.LevelStart => Color.white,
        _ => new Color(0.6f, 0.6f, 0.6f),
    };

    /// <summary>Draws all of it, and the selection again on top, carried by `offset` (m).</summary>
    public static void Draw(LevelPlan plan, LevelCatalog catalog, ICollection<LevelRef> selection, Vector2 offset)
    {
        WorkOut(plan);
        foreach (LevelRoom room in plan.Rooms) Room(room, room.Outside ? OutsideLine : RoomLine, Vector2.zero, false);
        foreach (WallRun run in _runs) Run(run);
        foreach (LevelItem item in plan.Items) Item(item, catalog, ItemLine, Vector2.zero);
        foreach (LevelOpening opening in plan.Openings) Opening(opening, DoorGreen, Vector2.zero);
        foreach (LevelEnemy enemy in plan.Enemies) Enemy(enemy, EnemyBlue, Vector2.zero);
        foreach (LevelMarker marker in plan.Markers) Marker(marker, ColourOf(marker.Kind), Vector2.zero);

        foreach (LevelRoom room in plan.Rooms) if (Has(LevelElement.Room, room.Id)) Room(room, Selected, offset, true);
        foreach (LevelWall wall in plan.Walls) if (Has(LevelElement.Wall, wall.Id)) Line(Selected, ThickLine, wall.AlongX, wall.At, wall.From, wall.To, offset);
        foreach (LevelItem item in plan.Items) if (Has(LevelElement.Item, item.Id)) Item(item, catalog, Selected, offset);
        foreach (LevelOpening opening in plan.Openings) if (Has(LevelElement.Opening, opening.Id)) Opening(opening, Selected, offset);
        foreach (LevelEnemy enemy in plan.Enemies) if (Has(LevelElement.Enemy, enemy.Id)) Enemy(enemy, Selected, offset);
        foreach (LevelMarker marker in plan.Markers) if (Has(LevelElement.Marker, marker.Id)) Marker(marker, Selected, offset);

        foreach (LevelRoom room in plan.Rooms) Name(room);

        bool Has(LevelElement kind, int id) => selection.Contains(new LevelRef(kind, id));
    }

    /// <summary>A rectangle being drawn (m).</summary>
    public static void Area(Rect area, Color colour)
    {
        Vector3[] corners = { OnFloor(area.min), OnFloor(new Vector2(area.xMin, area.yMax)), OnFloor(area.max), OnFloor(new Vector2(area.xMax, area.yMin)) };
        Handles.color = Color.white;
        Handles.DrawSolidRectangleWithOutline(corners, new Color(colour.r, colour.g, colour.b, 0.12f), colour);
    }

    /// <summary>A size or an angle beside what is being drawn.</summary>
    public static void Label(Vector2 at, string text) => Handles.Label(OnFloor(at), text, EditorStyles.whiteBoldLabel);

    /// <summary>Where the next press would land.</summary>
    public static void Point(Vector2 at)
    {
        Handles.color = Color.yellow;
        Handles.DrawSolidDisc(OnFloor(at), Vector3.up, 0.12f);
    }

    public static void Line(Color colour, float width, bool alongX, int at, int from, int to, Vector2 offset)
    {
        Handles.color = colour;
        Handles.DrawAAPolyLine(width, OnFloor(LevelGeometry.EndOf(alongX, at, from) + offset), OnFloor(LevelGeometry.EndOf(alongX, at, to) + offset));
    }

    private static void Room(LevelRoom room, Color colour, Vector2 offset, bool filled)
    {
        if (filled)
            foreach (RectInt rect in room.Rects)
                Area(new Rect((Vector2)rect.min * LevelPlan.Tick + offset, (Vector2)rect.size * LevelPlan.Tick), new Color(colour.r, colour.g, colour.b, 0f));
        Handles.color = colour;
        foreach ((Vector2 from, Vector2 to) in _outlines[room.Id])
            Handles.DrawAAPolyLine(filled ? ThickLine : ThinLine, OnFloor(from + offset), OnFloor(to + offset));
    }

    private static void Name(LevelRoom room)
    {
        _name ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(1f, 1f, 1f, 0.8f) } };
        if (room.Rects.Count > 0) Handles.Label(OnFloor(room.Rects[0].center * LevelPlan.Tick), room.Name, _name);
    }

    private static void Run(WallRun run)
    {
        // A solid wall shows itself.
        if (run.Kind == WallKind.Solid) return;
        if (run.Kind != WallKind.Open)
        {
            Line(ColourOf(run.Kind), ThinLine, run.AlongX, run.At, run.From, run.To, Vector2.zero);
            return;
        }
        Handles.color = ColourOf(run.Kind);
        Handles.DrawDottedLine(OnFloor(LevelGeometry.EndOf(run.AlongX, run.At, run.From)), OnFloor(LevelGeometry.EndOf(run.AlongX, run.At, run.To)), 4f);
    }

    public static void Opening(LevelOpening opening, Color colour, Vector2 offset)
    {
        Handles.color = colour;
        Vector2 across = (opening.AlongX ? Vector2.up : Vector2.right) * BracketReach;
        Vector2 inward = (opening.AlongX ? Vector2.right : Vector2.up) * (BracketReach * 0.5f);
        Vector2 from = LevelGeometry.EndOf(opening.AlongX, opening.At, opening.From) + offset, to = LevelGeometry.EndOf(opening.AlongX, opening.At, opening.To) + offset;
        Handles.DrawAAPolyLine(ThickLine, OnFloor(from - across + inward), OnFloor(from - across), OnFloor(from + across), OnFloor(from + across + inward));
        Handles.DrawAAPolyLine(ThickLine, OnFloor(to - across - inward), OnFloor(to - across), OnFloor(to + across), OnFloor(to + across - inward));
    }

    public static void Item(LevelItem item, LevelCatalog catalog, Color colour, Vector2 offset)
    {
        Vector2[] corners = LevelGeometry.Outline(item, catalog);
        Handles.color = colour;
        Handles.DrawAAPolyLine(ThinLine, OnFloor(corners[0] + offset), OnFloor(corners[1] + offset), OnFloor(corners[2] + offset),
            OnFloor(corners[3] + offset), OnFloor(corners[0] + offset));
    }

    public static void Enemy(LevelEnemy enemy, Color colour, Vector2 offset)
    {
        Vector2 at = enemy.Position + offset;
        Handles.color = new Color(colour.r, colour.g, colour.b, 0.5f);
        Handles.DrawSolidDisc(OnFloor(at), Vector3.up, LevelGeometry.PostRadius);
        Handles.color = colour;
        Handles.DrawAAPolyLine(ThickLine, OnFloor(at), OnFloor(at + Facing(enemy.Yaw) * FacingReach));
        for (int i = 0; i < enemy.Route.Count; i++)
        {
            Vector2 point = enemy.Route[i] + offset;
            Handles.DrawAAPolyLine(ThinLine, OnFloor(i == 0 ? at : enemy.Route[i - 1] + offset), OnFloor(point));
            Handles.DrawSolidDisc(OnFloor(point), Vector3.up, 0.15f);
        }
    }

    public static void Marker(LevelMarker marker, Color colour, Vector2 offset)
    {
        Vector2 at = marker.Position + offset;
        Handles.color = colour;
        Handles.DrawWireDisc(OnFloor(at), Vector3.up, LevelGeometry.PostRadius, ThickLine);
        Handles.DrawAAPolyLine(ThickLine, OnFloor(at + Facing(marker.Yaw) * LevelGeometry.PostRadius), OnFloor(at + Facing(marker.Yaw) * FacingReach));
    }

    private static Vector2 Facing(float yaw) => LevelGeometry.Turned(Vector2.up, yaw);
    internal static Vector3 OnFloor(Vector2 at) => new(at.x, 0f, at.y);
}
