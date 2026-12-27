using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The Stamp mode: the chosen piece, how it is turned, and where the cursor puts it. The ghost and the click ask the same
/// question here, so what is drawn is what goes in.
/// </summary>
internal static class LevelStamping
{
    // How far from a wall the cursor still puts a wall piece on it (m).
    private const float WallReach = 1f;

    private static LevelPiece _piece;
    // Quarter turns, and then a mirroring of what they give.
    private static int _turns;
    private static bool _mirrored;
    private static bool _onWall;

    // The piece turned each way it has been needed. On a wall that runs the other way two of them are asked for at once.
    private static LevelClipboard _shapesOf;
    private static readonly LevelClipboard[] _shapes = new LevelClipboard[8];
    // Asked on every repaint, and it goes through every opening of the plan.
    private static (LevelPlan plan, int revision, LevelClipboard clip, Vector2Int at, bool fits, string why) _answer;
    // The last stamp, for as long as the plan is as it left it.
    private static (LevelPlan plan, int revision, LevelClipboard clip, Vector2Int at) _stamped;

    public static LevelPiece Piece
    {
        get => _piece;
        set
        {
            _piece = value;
            _turns = 0;
            _mirrored = _onWall = false;
        }
    }

    /// <summary>
    /// Forgets whether the ghost fits and what was last stamped. An undo can bring a revision number round again with
    /// another plan under it.
    /// </summary>
    public static void Forget()
    {
        _answer = default;
        _stamped = default;
    }

    /// <summary>A quarter turn clockwise. On a wall that would take it off the wall, so there it swaps sides instead.</summary>
    public static void Turn()
    {
        _turns = _onWall ? _turns + 2 : NextTurn;
        _turns &= 3;
        SceneView.RepaintAll();
    }

    public static void Mirror()
    {
        _mirrored = !_mirrored;
        SceneView.RepaintAll();
    }

    // What was mirrored after it was turned goes round clockwise when what is under the mirror goes the other way.
    private static int NextTurn => _turns + (_mirrored ? 3 : 1) & 3;

    /// <summary>A piece that is a change to a wall, such as a hole in it: walls on one line, and no room of its own.</summary>
    public static bool IsWallPiece(LevelClipboard clip) =>
        clip.Rooms.Count == 0 && clip.Walls.Count > 0 && clip.Walls.All(wall => wall.AlongX == clip.Walls[0].AlongX && wall.At == clip.Walls[0].At);

    /// <summary>The low corner that puts the middle of something that size under the cursor, on the half metre.</summary>
    public static Vector2Int Corner(Vector2Int size, Vector2 cursor)
    {
        Vector2 corner = cursor - (Vector2)size * (LevelPlan.Tick * 0.5f);
        return new Vector2Int(HalfMetre(corner.x), HalfMetre(corner.y));
    }

    // By its rooms, or its walls without one: something hung just outside a wall would otherwise put them a tick off the
    // half metre wherever it was stamped, and never in line with the room next door.
    private static Vector2Int Corner(LevelClipboard clip, Vector2 cursor)
    {
        Vector2Int low = clip.Rooms.Count > 0 ? new Vector2Int(clip.Rooms.Min(r => r.Rects.Min(q => q.xMin)), clip.Rooms.Min(r => r.Rects.Min(q => q.yMin)))
            : clip.Walls.Count > 0 ? new Vector2Int(clip.Walls.Min(w => w.AlongX ? w.From : w.At), clip.Walls.Min(w => w.AlongX ? w.At : w.From))
            : clip.Anchor;
        Vector2Int inside = low - clip.Anchor;
        return Corner(clip.Size, cursor + LevelPlan.Tick * (Vector2)inside) - inside;
    }

    private static int HalfMetre(float metres) => LevelGeometry.ToTicks(LevelGeometry.Snap(metres, SnapMode.Half));

    /// <summary>The chosen piece as it is turned, and the tick its low corner goes to.</summary>
    public static (LevelClipboard clip, Vector2Int atTicks) Placed(LevelPlan plan, Vector2 cursor)
    {
        (LevelClipboard clip, Vector2Int at, _) = Place(plan, cursor);
        return (clip, at);
    }

    /// <summary>Whether a click there would stamp it, and why not.</summary>
    public static bool Fits(LevelPlan plan, Vector2 cursor, out string why)
    {
        (LevelClipboard clip, Vector2Int at, string tooLong) = Place(plan, cursor);
        why = tooLong;
        if (tooLong != null) return false;
        if (_answer.plan != plan || _answer.revision != plan.Revision || _answer.clip != clip || _answer.at != at)
        {
            bool fits = LevelEdits.Fits(plan, clip, at, out string because);
            _answer = (plan, plan.Revision, clip, at, fits, because);
        }
        why = _answer.why;
        return _answer.fits;
    }

    /// <summary>
    /// Whether to draw the ghost. Not where it has just been stamped: it would call what it made in the way, and a stamp
    /// that worked would look refused.
    /// </summary>
    public static bool Showing(LevelPlan plan, Vector2 cursor)
    {
        if (Piece == null) return false;
        (LevelClipboard clip, Vector2Int at) = Placed(plan, cursor);
        return _stamped != (plan, plan.Revision, clip, at);
    }

    /// <summary>Puts the piece in the plan and returns what was made. As with a paste, nothing made and a why is a refusal.</summary>
    public static List<LevelRef> Stamp(LevelPlan plan, Vector2 cursor, out string why, LevelCatalog catalog = null)
    {
        why = "Pick a piece in the Level panel first.";
        if (Piece == null || !Fits(plan, cursor, out why)) return new List<LevelRef>();
        (LevelClipboard clip, Vector2Int at) = Placed(plan, cursor);
        List<LevelRef> made = LevelEdits.Paste(plan, clip, at, out why, catalog);
        if (made.Count > 0) _stamped = (plan, plan.Revision, clip, at);
        return made;
    }

    private static (LevelClipboard clip, Vector2Int at, string tooLong) Place(LevelPlan plan, Vector2 cursor)
    {
        LevelClipboard clip = Shape(_turns);
        _onWall = false;
        if (!IsWallPiece(clip) || !LevelGeometry.WallNear(LevelDrawing.Runs(plan), cursor, WallReach, null, out WallRun run))
            return (clip, Corner(clip, cursor), null);

        _onWall = true;
        if (clip.Walls[0].AlongX != run.AlongX) clip = Shape(NextTurn);
        (int from, int to) wall = WholeWall(LevelDrawing.Runs(plan), run);
        int low = clip.Walls.Min(part => part.From), length = clip.Walls.Max(part => part.To) - low;
        int start = HalfMetre((run.AlongX ? cursor.x : cursor.y) - LevelGeometry.ToMetres(length) * 0.5f);
        bool tooLong = length > wall.to - wall.from;
        if (!tooLong) start = Mathf.Clamp(start, wall.from, wall.to - length);

        // From the piece's own wall to its low corner: what it leaves lying beside the wall can reach past it.
        int along = start - (low - (run.AlongX ? clip.Anchor.x : clip.Anchor.y));
        int across = run.At - (clip.Walls[0].At - (run.AlongX ? clip.Anchor.y : clip.Anchor.x));
        return (clip, run.AlongX ? new Vector2Int(along, across) : new Vector2Int(across, along),
            tooLong ? $"It needs {LevelGeometry.ToMetres(length):0.##} m of wall, and this one is {LevelGeometry.ToMetres(wall.to - wall.from):0.##} m long." : null);
    }

    // A run ends where the wall changes kind or gains a room behind it. The wall itself goes on.
    private static (int from, int to) WholeWall(List<WallRun> runs, WallRun run)
    {
        (int from, int to) = (run.From, run.To);
        List<WallRun> line = runs.FindAll(other => other.AlongX == run.AlongX && other.At == run.At);
        while (line.FindIndex(other => other.To == from) is int before && before >= 0) from = line[before].From;
        while (line.FindIndex(other => other.From == to) is int after && after >= 0) to = line[after].To;
        return (from, to);
    }

    private static LevelClipboard Shape(int turns)
    {
        if (_shapesOf != Piece.Content)
        {
            _shapesOf = Piece.Content;
            Array.Clear(_shapes, 0, _shapes.Length);
        }
        int way = turns + (_mirrored ? 4 : 0);
        if (_shapes[way] != null) return _shapes[way];
        LevelClipboard shape = Piece.Content;
        for (int i = 0; i < turns; i++) shape = LevelEdits.Turned(shape);
        if (_mirrored) shape = LevelEdits.Mirrored(shape);
        return _shapes[way] = shape;
    }
}
