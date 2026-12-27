using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Draws a plan over the Scene view. What is being dragged is drawn where it would land.</summary>
internal static class LevelDrawing
{
    private static readonly Color Selected = new(1f, 0.85f, 0.1f);
    private static readonly Color RoomLine = new(1f, 1f, 1f, 0.35f);
    private static readonly Color OutsideLine = new(0.6f, 0.75f, 0.6f, 0.35f);
    internal static readonly Color DoorGreen = new(0.3f, 0.95f, 0.4f);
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
    // Each room's floor in rectangles that don't lie over each other, or a tint would show twice where they do.
    private static readonly Dictionary<int, List<RectInt>> _floors = new();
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
        _floors.Clear();
        foreach (LevelRoom room in plan.Rooms)
        {
            _outlines[room.Id] = LevelGeometry.Outline(room);
            _floors[room.Id] = Apart(room.Rects);
        }
    }

    /// <summary>The same floor as rectangles that don't lie over each other.</summary>
    internal static List<RectInt> Apart(IReadOnlyList<RectInt> rects)
    {
        var apart = new List<RectInt>();
        foreach (RectInt rect in rects)
        {
            var left = new List<RectInt> { rect };
            foreach (RectInt taken in apart.ToArray())
            {
                var smaller = new List<RectInt>();
                foreach (RectInt part in left) LevelEdits.AddWithout(part, taken, smaller);
                left = smaller;
            }
            apart.AddRange(left);
        }
        return apart;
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
        WallKind.Shattered => new Color(0.75f, 0.55f, 1f),
        WallKind.CavedIn => new Color(0.7f, 0.42f, 0.15f),
        _ => Color.white,
    };

    public static Color ColourOf(MarkerKind kind) => kind switch
    {
        MarkerKind.Start => new Color(1f, 0.2f, 0.2f),
        MarkerKind.Exit => new Color(0.2f, 0.9f, 0.3f),
        MarkerKind.LevelStart => Color.white,
        _ => new Color(0.6f, 0.6f, 0.6f),
    };

    /// <summary>Draws all of it, and the selection again on top, carried by `offset` (m). With `states`, what state each room is in too.</summary>
    public static void Draw(LevelPlan plan, LevelCatalog catalog, ICollection<LevelRef> selection, Vector2 offset, bool states)
    {
        WorkOut(plan);
        if (states) foreach (LevelRoom room in plan.Rooms) State(room);
        foreach (LevelRoom room in plan.Rooms) Room(room, room.Outside ? OutsideLine : RoomLine, Vector2.zero, false);
        foreach (WallRun run in _runs) Run(run);
        foreach (LevelItem item in plan.Items) Item(item, catalog, ItemLine, Vector2.zero);
        foreach (LevelOpening opening in plan.Openings) Opening(opening, DoorGreen, Vector2.zero);
        foreach (LevelEnemy enemy in plan.Enemies) Enemy(enemy, EnemyBlue, Vector2.zero);
        foreach (LevelMarker marker in plan.Markers) Marker(marker, ColourOf(marker.Kind), Vector2.zero);

        foreach (LevelRoom room in plan.Rooms) if (Has(LevelElement.Room, room.Id)) Room(room, Selected, offset, true);
        foreach (LevelWall wall in plan.Walls) if (Has(LevelElement.Wall, wall.Id)) Line(Selected, ThickLine, wall.AlongX, wall.At, wall.From, wall.To, offset);
        foreach (LevelItem item in plan.Items) if (Has(LevelElement.Item, item.Id) || Has(LevelElement.Item, item.On) || (item.FromState && Has(LevelElement.Room, item.RoomId))) Item(item, catalog, Selected, offset);
        foreach (LevelOpening opening in plan.Openings) if (Has(LevelElement.Opening, opening.Id)) Opening(opening, Selected, offset);
        foreach (LevelEnemy enemy in plan.Enemies) if (Has(LevelElement.Enemy, enemy.Id)) Enemy(enemy, Selected, offset);
        foreach (LevelMarker marker in plan.Markers) if (Has(LevelElement.Marker, marker.Id)) Marker(marker, Selected, offset);

        foreach (LevelRoom room in plan.Rooms) Name(room, states);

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

    // Darker the worse it is, and edged in the enemies' blue where the Wolves are.
    private static void State(LevelRoom room)
    {
        float dark = room.State switch { RoomState.Worn => 0.25f, RoomState.Wrecked => 0.45f, RoomState.RubbleFilled => 0.65f, _ => 0f };
        Handles.color = new Color(0.12f, 0.12f, 0.13f, dark);
        if (dark > 0f)
            foreach (RectInt rect in _floors[room.Id])
            {
                Vector2 min = LevelGeometry.EndOf(true, rect.yMin, rect.xMin), max = LevelGeometry.EndOf(true, rect.yMax, rect.xMax);
                Handles.DrawAAConvexPolygon(OnFloor(min), OnFloor(new Vector2(min.x, max.y)), OnFloor(max), OnFloor(new Vector2(max.x, min.y)));
            }
        if (!room.Wolves) return;
        Handles.color = EnemyBlue;
        foreach ((Vector2 from, Vector2 to) in _outlines[room.Id]) Handles.DrawAAPolyLine(2f * ThickLine, OnFloor(from), OnFloor(to));
    }

    private static void Name(LevelRoom room, bool states)
    {
        _name ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(1f, 1f, 1f, 0.8f) } };
        if (room.Rects.Count > 0) Handles.Label(OnFloor(room.Rects[0].center * LevelPlan.Tick), states ? $"{room.Name}\n{LevelStatePanel.Describe(room)}" : room.Name, _name);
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
        if (opening.Kind == OpeningKind.BlastHole)
        {
            Handles.DrawAAPolyLine(ThickLine, Jagged(from - across, from + across, inward).Select(OnFloor).ToArray());
            Handles.DrawAAPolyLine(ThickLine, Jagged(to - across, to + across, -inward).Select(OnFloor).ToArray());
            return;
        }
        Handles.DrawAAPolyLine(ThickLine, OnFloor(from - across + inward), OnFloor(from - across), OnFloor(from + across), OnFloor(from + across + inward));
        Handles.DrawAAPolyLine(ThickLine, OnFloor(to - across - inward), OnFloor(to - across), OnFloor(to + across), OnFloor(to + across - inward));
    }

    // Out to `tooth` and back, a few times over.
    private static Vector2[] Jagged(Vector2 from, Vector2 to, Vector2 tooth) =>
        Enumerable.Range(0, 7).Select(i => Vector2.Lerp(from, to, i / 6f) + (i % 2 == 1 ? tooth : Vector2.zero)).ToArray();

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

    // ---------------------------------------------------------------- pieces

    /// <summary>One line of a piece's drawing, in metres from its low corner. No colour means whatever plain is there.</summary>
    internal readonly struct Stroke
    {
        public readonly Color? Colour;
        public readonly float Width;
        public readonly Vector2 From, To;

        public Stroke(Color? colour, float width, Vector2 from, Vector2 to)
        {
            Colour = colour;
            Width = width;
            From = from;
            To = to;
        }
    }

    private static readonly Color OpenLine = new(0.6f, 0.6f, 0.6f, 0.6f);
    // By content, which a piece saved over gets a new one of.
    private static readonly Dictionary<LevelClipboard, List<Stroke>> _strokes = new();

    // A catalog entry's outline can change, and it is read from the prefab.
    [InitializeOnLoadMethod]
    private static void ForgetStrokesWhenAssetsChange() => EditorApplication.projectChanged += _strokes.Clear;

    /// <summary>A piece's drawing, the same for the ghost under the cursor and the small plan in the panel.</summary>
    internal static List<Stroke> Strokes(LevelClipboard clip, LevelCatalog catalog)
    {
        if (_strokes.TryGetValue(clip, out List<Stroke> known)) return known;
        var strokes = new List<Stroke>();
        Vector2 corner = (Vector2)clip.Anchor * LevelPlan.Tick;
        void Add(Color? colour, float width, Vector2 from, Vector2 to) => strokes.Add(new Stroke(colour, width, from - corner, to - corner));

        // As a plan of its own, so its walls join and take their kinds the way they will once stamped.
        LevelPlan plan = ScriptableObject.CreateInstance<LevelPlan>();
        plan.Rooms.AddRange(clip.Rooms);
        plan.Walls.AddRange(clip.Walls);
        plan.Paints.AddRange(clip.Paints);
        foreach (WallRun run in LevelGeometry.Runs(plan))
            Add(run.Kind switch { WallKind.Solid => null, WallKind.Open => OpenLine, _ => ColourOf(run.Kind) }, ThinLine,
                LevelGeometry.EndOf(run.AlongX, run.At, run.From), LevelGeometry.EndOf(run.AlongX, run.At, run.To));
        Object.DestroyImmediate(plan);

        foreach (LevelOpening opening in clip.Openings)
        {
            Vector2 from = LevelGeometry.EndOf(opening.AlongX, opening.At, opening.From), to = LevelGeometry.EndOf(opening.AlongX, opening.At, opening.To);
            Vector2[] line = opening.Kind == OpeningKind.BlastHole ? Jagged(from, to, (opening.AlongX ? Vector2.up : Vector2.right) * BracketReach) : new[] { from, to };
            for (int i = 1; i < line.Length; i++) Add(DoorGreen, ThickLine, line[i - 1], line[i]);
        }
        foreach (LevelItem item in clip.Items)
        {
            Vector2[] corners = LevelGeometry.Outline(item, catalog);
            for (int i = 0; i < corners.Length; i++) Add(ItemLine, ThinLine, corners[i], corners[(i + 1) % corners.Length]);
        }
        foreach (LevelEnemy enemy in clip.Enemies)
        {
            Add(EnemyBlue, ThickLine, enemy.Position, enemy.Position + Facing(enemy.Yaw) * FacingReach);
            for (int i = 0; i < 4; i++)
                Add(EnemyBlue, ThickLine, enemy.Position + Facing(i * 90f) * LevelGeometry.PostRadius, enemy.Position + Facing(i * 90f + 90f) * LevelGeometry.PostRadius);
            for (int i = 0; i < enemy.Route.Count; i++)
                Add(EnemyBlue, ThinLine, i == 0 ? enemy.Position : enemy.Route[i - 1], enemy.Route[i]);
        }
        return _strokes[clip] = strokes;
    }

    /// <summary>A piece where a click would put it, all in one colour where it would be refused.</summary>
    public static void Ghost(LevelClipboard clip, Vector2Int atTicks, LevelCatalog catalog, Color plain, bool fits)
    {
        Vector2 corner = (Vector2)atTicks * LevelPlan.Tick;
        foreach (LevelRoom room in clip.Rooms)
            foreach (RectInt rect in room.Rects)
                Area(new Rect(corner + (Vector2)(rect.min - clip.Anchor) * LevelPlan.Tick, (Vector2)rect.size * LevelPlan.Tick), new Color(plain.r, plain.g, plain.b, 0f));
        foreach (Stroke stroke in Strokes(clip, catalog))
        {
            Handles.color = fits ? stroke.Colour ?? plain : plain;
            Handles.DrawAAPolyLine(stroke.Width, OnFloor(corner + stroke.From), OnFloor(corner + stroke.To));
        }
    }

    /// <summary>A piece's plan in a square of a panel, up the screen as in the Scene view.</summary>
    public static void Thumbnail(Rect square, LevelClipboard clip, LevelCatalog catalog)
    {
        List<Stroke> strokes = Strokes(clip, catalog);
        if (strokes.Count == 0) return;
        const float margin = 3f;
        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        foreach (Stroke stroke in strokes)
        {
            min = Vector2.Min(min, Vector2.Min(stroke.From, stroke.To));
            max = Vector2.Max(max, Vector2.Max(stroke.From, stroke.To));
        }
        Vector2 size = max - min;
        float scale = (square.width - 2f * margin) / Mathf.Max(size.x, size.y, LevelPlan.Tick);
        foreach (Stroke stroke in strokes)
        {
            Handles.color = stroke.Colour ?? Color.white;
            Handles.DrawAAPolyLine(ThinLine, Pixel(stroke.From), Pixel(stroke.To));
        }
        Handles.color = Color.white;

        Vector3 Pixel(Vector2 at)
        {
            Vector2 fromMiddle = (at - (min + max) * 0.5f) * scale;
            return new Vector3(square.center.x + fromMiddle.x, square.center.y - fromMiddle.y);
        }
    }

    private static Vector2 Facing(float yaw) => LevelGeometry.Turned(Vector2.up, yaw);
    internal static Vector3 OnFloor(Vector2 at) => new(at.x, 0f, at.y);
}
