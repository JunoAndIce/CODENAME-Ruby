using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The drawing modes: what the palette has chosen, and what a press, drag and release put in the plan. What would be made
/// is drawn before it is, red where it would be refused.
/// </summary>
internal static class LevelPlacing
{
    // How far from a wall the cursor still means that wall (m): under the half metre things are drawn on.
    private const float WallReach = 0.45f;
    // Openings are hung on a wall and nowhere else, so they reach further for one.
    private const float OpeningReach = 1f;
    private const float FacingStep = 15f;

    private static readonly Color Fine = Color.yellow, Refused = new(1f, 0.25f, 0.2f);

    public static WallKind Wall = WallKind.Glass;
    public static OpeningKind Opening;
    public static string ItemId;
    public static EnemyKind Enemy;
    public static MarkerKind Marker;

    private static float _itemYaw;
    private static bool _itemMirror;

    /// <summary>Whether a drag in Item mode strews the picked thing about instead of placing one.</summary>
    public static bool Scatters;
    // How far the mouse goes before the brush takes a point (m).
    private const float BrushStep = 0.15f;
    private static readonly List<Vector2> _stroke = new();
    private static List<LevelItem> _strewn = new();
    // A new one for each drag, or every drag would come out alike.
    private static int _strokeSeed;

    public static bool IsPressed { get; private set; }
    private static bool _dragging, _shift, _alt;
    private static Vector2 _pressPixel, _from, _cursor;
    private static SnapMode _snap;

    private static LevelPlan Plan => LevelTool.Plan;

    // ---------------------------------------------------------------- the mouse

    public static void Hover(Event e, Vector2 cursor)
    {
        _cursor = cursor;
        _snap = LevelTool.SnapOf(e);
        if (IsPressed && Vector2.Distance(e.mousePosition, _pressPixel) >= LevelTool.DragStarts) _dragging = true;
        if (IsPressed && _stroke.Count > 0 && Vector2.Distance(_stroke[^1], cursor) >= BrushStep) Brush(cursor);
    }

    public static void Press(Event e, Vector2 cursor)
    {
        IsPressed = true;
        _dragging = false;
        _shift = e.shift;
        _alt = e.alt;
        _pressPixel = e.mousePosition;
        _from = cursor;
        if (LevelTool.Mode == LevelMode.Item && Scatters) Brush(cursor);
        Hover(e, cursor);
    }

    public static void Cancel()
    {
        IsPressed = _dragging = false;
        if (_stroke.Count > 0) _strokeSeed++;
        _stroke.Clear();
        _strewn.Clear();
    }

    public static void Release(Event e, Vector2 cursor, LevelMode mode)
    {
        // Escape can have let go of it already.
        if (!IsPressed) return;
        Hover(e, cursor);
        string why = mode switch
        {
            LevelMode.Room => PlaceRoom(),
            LevelMode.Wall => PlaceWall(),
            LevelMode.Opening => PlaceOpening(),
            LevelMode.Item => PlaceItem(),
            LevelMode.Enemy => PlaceEnemy(),
            LevelMode.Marker => PlaceMarker(),
            LevelMode.Stamp => PlaceStamp(),
            LevelMode.State => PickState(),
            _ => Ask(),
        };
        Cancel();
        LevelTool.Edited(why);
    }

    // ---------------------------------------------------------------- rooms

    private static LevelRoom ChosenRoom => LevelTool.Selection.Count == 1 && LevelTool.Selection[0].Kind == LevelElement.Room
        ? Plan.Rooms.Find(room => room.Id == LevelTool.Selection[0].Id) : null;

    private static string PlaceRoom()
    {
        if (!_dragging)
        {
            LevelTool.Select(PickRoom(Plan, _cursor, LevelTool.Selection, false));
            return "";
        }
        string why;
        if (_shift || _alt)
        {
            if (ChosenRoom is not LevelRoom chosen) return "Click a room first. Then Shift-drag adds to it and Alt-drag cuts it.";
            if (_alt) LevelEdits.CutRect(Plan, chosen, Drawn(), out why, LevelTool.Catalog);
            else LevelEdits.AddRect(Plan, chosen, Drawn(), out why);
        }
        else if (LevelEdits.AddRoom(Plan, Drawn(), LevelEdits.NextRoomName(Plan), out LevelRoom made, out why))
            LevelTool.Select(new[] { new LevelRef(LevelElement.Room, made.Id) });
        return why;
    }

    /// <summary>The rooms picked after a click there: that one, whatever stands in it, or with `adding` that one as well or no longer.</summary>
    internal static List<LevelRef> PickRoom(LevelPlan plan, Vector2 at, IEnumerable<LevelRef> now, bool adding)
    {
        List<LevelRef> picked = adding ? now.Where(element => element.Kind == LevelElement.Room).ToList() : new List<LevelRef>();
        if (LevelGeometry.RoomAt(plan, at) is not LevelRoom under) return picked;
        var room = new LevelRef(LevelElement.Room, under.Id);
        if (!picked.Remove(room)) picked.Add(room);
        return picked;
    }

    // The room it was pressed on: a click that slipped a little still means that one.
    private static string PickState()
    {
        LevelTool.Select(PickRoom(Plan, _from, LevelTool.Selection, _shift));
        return "";
    }

    private static RectInt Drawn()
    {
        Vector2Int a = Ticks(_from), b = Ticks(_cursor);
        Vector2Int min = Vector2Int.Min(a, b);
        return new RectInt(min, Vector2Int.Max(a, b) - min);
    }

    private static void DrawRoom()
    {
        if (!_dragging)
        {
            LevelDrawing.Point(Snapped(_cursor));
            return;
        }
        RectInt rect = Drawn();
        int own = _shift && ChosenRoom is LevelRoom chosen ? chosen.Id : -1;
        bool refused = !_alt && (LevelGeometry.Overlaps(Plan, rect, own, out _) || !_shift && Mathf.Min(rect.width, rect.height) < LevelEdits.MinRoomTicks);
        Rect area = new((Vector2)rect.min * LevelPlan.Tick, (Vector2)rect.size * LevelPlan.Tick);
        LevelDrawing.Area(area, refused || _alt ? Refused : Fine);
        LevelDrawing.Label(area.center, $"{(_alt ? "cut " : _shift ? "add " : "")}{area.width:0.##} x {area.height:0.##} m");
    }

    // ---------------------------------------------------------------- walls

    private static string PlaceWall()
    {
        if (!_dragging) return "Drag along a wall to paint it, or over open floor to build one.";
        WallLine(out bool alongX, out int at, out int from, out int to);
        LevelEdits.DrawWall(Plan, alongX, at, from, to, Wall, out string why);
        return why;
    }

    // The way the mouse went decides which way it runs, so a partition can be pulled straight out of a wall.
    private static void WallLine(out bool alongX, out int at, out int from, out int to)
    {
        Vector2 drag = _cursor - _from;
        alongX = Mathf.Abs(drag.x) >= Mathf.Abs(drag.y);
        Vector2Int start = Ticks(_from), end = Ticks(_cursor);
        at = LevelGeometry.WallNear(LevelDrawing.Runs(Plan), _from, WallReach, alongX, out WallRun wall) ? wall.At : alongX ? start.y : start.x;
        from = alongX ? start.x : start.y;
        to = alongX ? end.x : end.y;
    }

    private static void DrawWall()
    {
        if (!_dragging)
        {
            LevelDrawing.Point(Snapped(_cursor));
            return;
        }
        WallLine(out bool alongX, out int at, out int from, out int to);
        LevelDrawing.Line(LevelDrawing.ColourOf(Wall), 6f, alongX, at, from, to, Vector2.zero);
        int bare = LevelEdits.BareTicks(Plan, alongX, at, from, to);
        LevelDrawing.Label(LevelGeometry.EndOf(alongX, at, to), $"{Wall} {LevelGeometry.ToMetres(Mathf.Abs(to - from)):0.##} m"
            + (bare > 0 ? $", {LevelGeometry.ToMetres(bare):0.##} m of it with no wall to paint" : ""));
    }

    // ---------------------------------------------------------------- openings

    private static int DefaultTicks => Opening == OpeningKind.DoubleDoor ? 16 : 8;

    private static string PlaceOpening()
    {
        // On one already there, it chooses it, or there would be no way to remove one from this mode.
        if (OpeningUnder() is LevelOpening there)
        {
            LevelTool.Select(new[] { new LevelRef(LevelElement.Opening, there.Id) });
            return "";
        }
        if (OpeningSpan() is not LevelOpening span) return $"There is no wall within {OpeningReach:0.#} m of there. An opening goes in a wall.";
        if (LevelEdits.AddOpening(Plan, span.AlongX, span.At, span.From, span.To, Opening, out LevelOpening made, out string why))
            LevelTool.Select(new[] { new LevelRef(LevelElement.Opening, made.Id) });
        return why;
    }

    // None while dragging: a drag draws a new one.
    private static LevelOpening OpeningUnder() =>
        !_dragging && LevelGeometry.WallNear(LevelDrawing.Runs(Plan), _cursor, OpeningReach, null, out WallRun wall)
            ? LevelGeometry.OpeningOn(Plan, wall, wall.AlongX ? _cursor.x : _cursor.y) : null;

    private static LevelOpening OpeningSpan()
    {
        if (!LevelGeometry.WallNear(LevelDrawing.Runs(Plan), IsPressed ? _from : _cursor, OpeningReach, null, out WallRun wall)) return null;
        var span = new LevelOpening { AlongX = wall.AlongX, At = wall.At, Kind = Opening };
        float along = wall.AlongX ? _cursor.x : _cursor.y;
        if (_dragging)
        {
            int a = Tick(wall.AlongX ? _from.x : _from.y), b = Tick(along);
            span.From = Mathf.Min(a, b);
            span.To = Mathf.Max(a, b);
        }
        else
        {
            span.From = Tick(along - LevelGeometry.ToMetres(DefaultTicks) * 0.5f);
            span.To = span.From + DefaultTicks;
        }
        return span;
    }

    private static void DrawOpening()
    {
        if (OpeningUnder() is LevelOpening there)
        {
            bool chosen = LevelTool.Selection.Contains(new LevelRef(LevelElement.Opening, there.Id));
            LevelDrawing.Opening(there, Fine, Vector2.zero);
            LevelDrawing.Label(LevelGeometry.EndOf(there.AlongX, there.At, there.To), chosen ? "Backspace removes it" : "click to select");
            return;
        }
        if (OpeningSpan() is not LevelOpening span) return;
        int width = span.To - span.From;
        LevelDrawing.Opening(span, width < LevelEdits.MinOpeningTicks ? Refused : Fine, Vector2.zero);
        LevelDrawing.Label(LevelGeometry.EndOf(span.AlongX, span.At, span.To), $"{LevelGeometry.ToMetres(width):0.##} m");
    }

    // ---------------------------------------------------------------- items

    public static void TurnItem()
    {
        _itemYaw = Mathf.Repeat(_itemYaw + 90f, 360f);
        SceneView.RepaintAll();
    }

    public static void MirrorItem()
    {
        _itemMirror = !_itemMirror;
        SceneView.RepaintAll();
    }

    // Worked out here and not as it is drawn, which happens far more often.
    private static void Brush(Vector2 at)
    {
        _stroke.Add(at);
        _strewn = _shift ? LevelScatter.Under(Plan, ItemId, _stroke, LevelScatter.Width)
            : LevelScatter.Along(Plan, LevelTool.Catalog, ItemId, _stroke, LevelScatter.Density, LevelScatter.Width, _strokeSeed);
    }

    private static string PlaceStroke()
    {
        string why;
        if (_shift) LevelEdits.TakeUp(Plan, LevelTool.Catalog, ItemId, _stroke, LevelScatter.Width, out why);
        else LevelEdits.Scatter(Plan, LevelTool.Catalog, ItemId, _stroke, LevelScatter.Density, LevelScatter.Width, _strokeSeed, out why);
        return why;
    }

    private static void DrawStroke()
    {
        bool takesUp = IsPressed ? _shift : Event.current.shift;
        Handles.color = takesUp ? Refused : Fine;
        Handles.DrawWireDisc(LevelDrawing.OnFloor(_cursor), Vector3.up, LevelScatter.Width * 0.5f);
        foreach (LevelItem item in _strewn) LevelDrawing.Item(item, LevelTool.Catalog, takesUp ? Refused : Fine, Vector2.zero);
        if (IsPressed) LevelDrawing.Label(_cursor, $"{_strewn.Count}");
    }

    private static string PlaceItem()
    {
        if (_stroke.Count > 0) return PlaceStroke();
        if (LevelTool.Catalog.Find(ItemId) == null) return "Pick an item in the Level panel first.";
        Vector2 at = Snapped(_cursor);
        LevelItem made = LevelEdits.AddItem(Plan, ItemId, at, _itemYaw, _itemMirror, LevelEdits.Footing(Plan, LevelTool.Catalog, ItemId, at));
        LevelTool.Select(new[] { new LevelRef(LevelElement.Item, made.Id) });
        return "";
    }

    private static void DrawItem()
    {
        if (LevelTool.Catalog.Find(ItemId) == null) return;
        if (Scatters)
        {
            DrawStroke();
            return;
        }
        Vector2 at = Snapped(_cursor);
        LevelDrawing.Item(new LevelItem { CatalogId = ItemId, Position = at, Yaw = _itemYaw, Mirror = _itemMirror }, LevelTool.Catalog, Fine, Vector2.zero);
        int on = LevelEdits.Footing(Plan, LevelTool.Catalog, ItemId, at);
        if (on < 0) return;
        LevelItem top = Plan.Items.Find(item => item.Id == on);
        LevelDrawing.Item(top, LevelTool.Catalog, Fine, Vector2.zero);
        LevelDrawing.Label(at, $"on the {LevelTool.Catalog.Find(top.CatalogId).Name}");
    }

    // ---------------------------------------------------------------- enemies and markers

    /// <summary>The one enemy selected, whose route is being drawn.</summary>
    public static LevelEnemy ChosenEnemy => LevelTool.Selection.Count == 1 && LevelTool.Selection[0].Kind == LevelElement.Enemy
        ? Plan.Enemies.Find(enemy => enemy.Id == LevelTool.Selection[0].Id) : null;

    private static string PlaceEnemy()
    {
        if (_shift)
        {
            if (ChosenEnemy is not LevelEnemy chosen) return "Click an enemy first. Then each Shift+click adds a point to their route.";
            LevelEdits.AddRoutePoint(Plan, chosen, Snapped(_cursor));
            return "";
        }
        // On one already there, it chooses them: nobody means to stand two in one spot.
        if (LevelGeometry.Pick(Plan, LevelTool.Catalog, _from, 0f, out LevelRef hit) && hit.Kind == LevelElement.Enemy)
        {
            LevelTool.Select(new[] { hit });
            return "";
        }
        LevelEnemy made = LevelEdits.AddEnemy(Plan, Enemy, Snapped(_from), Facing(0f));
        LevelTool.Select(new[] { new LevelRef(LevelElement.Enemy, made.Id) });
        return "";
    }

    private static void DrawEnemy()
    {
        if (_shift && IsPressed || !IsPressed && Event.current.shift)
        {
            if (ChosenEnemy is not LevelEnemy chosen) return;
            Vector2 last = chosen.Route.Count > 0 ? chosen.Route[chosen.Route.Count - 1] : chosen.Position, next = Snapped(_cursor);
            Handles.color = Fine;
            Handles.DrawDottedLine(LevelDrawing.OnFloor(last), LevelDrawing.OnFloor(next), 4f);
            LevelDrawing.Point(next);
            return;
        }
        LevelDrawing.Enemy(new LevelEnemy { Position = Standing, Yaw = Facing(0f) }, Fine, Vector2.zero);
    }

    private static string PlaceMarker()
    {
        LevelEdits.SetMarker(Plan, Marker, Snapped(_from), Facing(Plan.Marker(Marker)?.Yaw ?? 0f));
        LevelTool.Select(new[] { new LevelRef(LevelElement.Marker, Plan.Marker(Marker).Id) });
        return "";
    }

    private static void DrawMarker() =>
        LevelDrawing.Marker(new LevelMarker { Kind = Marker, Position = Standing, Yaw = Facing(Plan.Marker(Marker)?.Yaw ?? 0f) }, LevelDrawing.ColourOf(Marker), Vector2.zero);

    // Where they were pressed down; the drag from there only turns them.
    private static Vector2 Standing => Snapped(IsPressed ? _from : _cursor);

    private static float Facing(float undragged)
    {
        if (!_dragging) return undragged;
        Vector2 towards = _cursor - Snapped(_from);
        float yaw = Mathf.Atan2(towards.x, towards.y) * Mathf.Rad2Deg;
        return Mathf.Repeat(_snap == SnapMode.Free ? yaw : Mathf.Round(yaw / FacingStep) * FacingStep, 360f);
    }

    // ---------------------------------------------------------------- asking

    // ---------------------------------------------------------------- pieces

    private static string PlaceStamp()
    {
        List<LevelRef> made = LevelStamping.Stamp(Plan, _cursor, out string why, LevelTool.Catalog);
        if (made.Count > 0) LevelTool.Select(made);
        return why;
    }

    private static void DrawStamp()
    {
        if (!LevelStamping.Showing(Plan, _cursor)) return;
        bool fits = LevelStamping.Fits(Plan, _cursor, out string why);
        (LevelClipboard clip, Vector2Int at) = LevelStamping.Placed(Plan, _cursor);
        LevelDrawing.Ghost(clip, at, LevelTool.Catalog, fits ? Fine : Refused, fits);
        if (!fits) LevelDrawing.Label(_cursor, why);
    }

    // The one mode that leaves the plan alone.
    private static string Ask()
    {
        LevelAi.Ask(_cursor);
        return "";
    }

    // ---------------------------------------------------------------- shared

    public static void Draw(LevelMode mode)
    {
        switch (mode)
        {
            case LevelMode.Room: DrawRoom(); break;
            case LevelMode.Wall: DrawWall(); break;
            case LevelMode.Opening: DrawOpening(); break;
            case LevelMode.Item: DrawItem(); break;
            case LevelMode.Enemy: DrawEnemy(); break;
            case LevelMode.Marker: DrawMarker(); break;
            case LevelMode.Stamp: DrawStamp(); break;
            case LevelMode.Ask: LevelDrawing.Point(_cursor); break;
        }
    }

    private static Vector2 Snapped(Vector2 at) => new(LevelGeometry.Snap(at.x, _snap), LevelGeometry.Snap(at.y, _snap));
    private static int Tick(float metres) => LevelGeometry.ToTicks(LevelGeometry.Snap(metres, _snap));
    private static Vector2Int Ticks(Vector2 at) => new(Tick(at.x), Tick(at.y));
}
