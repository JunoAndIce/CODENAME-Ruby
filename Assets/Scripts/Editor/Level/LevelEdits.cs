using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

public enum LevelElement { Room, Wall, Opening, Item, Enemy, Marker }

/// <summary>One thing in a plan, by id: a reference to the object itself would go stale at the next Undo.</summary>
public readonly struct LevelRef : IEquatable<LevelRef>
{
    public readonly LevelElement Kind;
    public readonly int Id;

    public LevelRef(LevelElement kind, int id)
    {
        Kind = kind;
        Id = id;
    }

    public bool Equals(LevelRef other) => Kind == other.Kind && Id == other.Id;
    public override bool Equals(object obj) => obj is LevelRef other && Equals(other);
    public override int GetHashCode() => (Kind, Id).GetHashCode();
    public override string ToString() => $"{Kind} {Id}";
}

/// <summary>
/// A copied part of a plan, with the glass and doors in its rooms' walls. Changing the plan afterwards doesn't change it.
/// Serializable, because a LevelPiece is one of these kept as an asset.
/// </summary>
[Serializable]
public sealed class LevelClipboard
{
    [SerializeField] internal List<LevelRoom> Rooms = new();
    [SerializeField] internal List<LevelWall> Walls = new();
    [SerializeField] internal List<WallPaint> Paints = new();
    [SerializeField] internal List<LevelOpening> Openings = new();
    [SerializeField] internal List<LevelItem> Items = new();
    [SerializeField] internal List<LevelEnemy> Enemies = new();
    [NonSerialized] internal int MarkersLeftOut;

    /// <summary>The tick its low corner was copied from. Pasting puts that corner somewhere else.</summary>
    [field: SerializeField] public Vector2Int Anchor { get; internal set; }
    /// <summary>How far it reaches from the anchor, in ticks.</summary>
    [field: SerializeField] public Vector2Int Size { get; internal set; }
    public bool IsEmpty => Rooms.Count + Walls.Count + Openings.Count + Items.Count + Enemies.Count == 0;
}

/// <summary>
/// Every way a plan is changed. Each edit is one Undo step, marks the groups that must be rebuilt, and either happens
/// whole or not at all: one that can't be done as asked changes nothing and says why.
/// </summary>
public static partial class LevelEdits
{
    public const int MinRoomTicks = 4;
    // The least doorway the grid lets an enemy through with its corner margin, 1.5 m.
    public const int MinOpeningTicks = 6;
    private static readonly Vector2Int DuplicateStep = new(2, 2);

    /// <summary>Changes the plan as one Undo step of its own. For an element's own fields; anything on the grid has its own edit.</summary>
    public static void Change(LevelPlan p, string label, LevelGroups groups, Action change)
    {
        // Two edits in one Editor event would otherwise undo together.
        Undo.IncrementCurrentGroup();
        Undo.RecordObject(p, label);
        change();
        p.MarkChanged(groups);
    }

    // ---- Rooms

    public static bool AddRoom(LevelPlan p, RectInt rect, string name, out LevelRoom room, out string why)
    {
        room = null;
        if (rect.width < MinRoomTicks || rect.height < MinRoomTicks)
            return Refuse(out why, $"A room must be at least {Metres(MinRoomTicks)} each way.");
        if (LevelGeometry.Overlaps(p, rect, -1, out LevelRoom other)) return Refuse(out why, OverlapMessage(name, other, rect));
        var made = new LevelRoom { Name = name, Rects = { rect } };
        Change(p, "Add room", LevelGroups.Shell, () =>
        {
            made.Id = p.NextId();
            p.Rooms.Add(made);
        });
        room = made;
        return Done(out why);
    }

    /// <summary>The first "Room n" no room has.</summary>
    internal static string NextRoomName(LevelPlan p)
    {
        int n = 1;
        while (p.Rooms.Any(room => room.Name == $"Room {n}")) n++;
        return $"Room {n}";
    }

    public static bool AddRect(LevelPlan p, LevelRoom room, RectInt rect, out string why)
    {
        if (rect.width <= 0 || rect.height <= 0) return Refuse(out why, "That rectangle has no floor.");
        if (LevelGeometry.Overlaps(p, rect, room.Id, out LevelRoom other)) return Refuse(out why, OverlapMessage(room.Name, other, rect));
        if (!room.Rects.Any(held => SharesAnEdgeOrFloor(held, rect)))
            return Refuse(out why, $"That rectangle doesn't touch {room.Name}. Draw it against the room, or as a room of its own.");
        if (room.Rects.Any(held => Holds(held, rect))) return Refuse(out why, $"{room.Name} already covers that.");
        Change(p, "Add to room", LevelGroups.Shell, () =>
        {
            room.Rects.RemoveAll(held => Holds(rect, held));
            room.Rects.Add(rect);
            DropWhatHasNoWall(p);
        });
        return Done(out why);
    }

    public static bool CutRect(LevelPlan p, LevelRoom room, RectInt rect, out string why, LevelCatalog catalog = null)
    {
        var left = new List<RectInt>();
        foreach (RectInt held in room.Rects) AddWithout(held, rect, left);
        if (left.Count == 0) return Refuse(out why, $"That would cut {room.Name} away entirely. Delete the room instead.");
        if (left.SequenceEqual(room.Rects)) return Refuse(out why, $"That doesn't touch {room.Name}'s floor.");
        Change(p, "Cut room", LevelGroups.Shell, () =>
        {
            room.Rects.Clear();
            room.Rects.AddRange(left);
            DropWhatHasNoWall(p);
            if (DropDressingOffTheFloor(p, room, rect, catalog)) p.MarkChanged(LevelGroups.Items);
        });
        return Done(out why);
    }

    private static bool Holds(RectInt outer, RectInt inner) =>
        outer.xMin <= inner.xMin && outer.xMax >= inner.xMax && outer.yMin <= inner.yMin && outer.yMax >= inner.yMax;

    // Touching at a corner alone isn't enough: nobody could walk from one to the other.
    private static bool SharesAnEdgeOrFloor(RectInt a, RectInt b)
    {
        int x = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
        int z = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
        return x >= 0 && z >= 0 && x + z > 0;
    }

    // The rectangle less the cut: whole strips below and above it, and what is left beside it.
    internal static void AddWithout(RectInt rect, RectInt cut, List<RectInt> into)
    {
        if (!rect.Overlaps(cut))
        {
            into.Add(rect);
            return;
        }
        int x1 = Mathf.Max(rect.xMin, cut.xMin), x2 = Mathf.Min(rect.xMax, cut.xMax);
        int z1 = Mathf.Max(rect.yMin, cut.yMin), z2 = Mathf.Min(rect.yMax, cut.yMax);
        if (z1 > rect.yMin) into.Add(new RectInt(rect.xMin, rect.yMin, rect.width, z1 - rect.yMin));
        if (z2 < rect.yMax) into.Add(new RectInt(rect.xMin, z2, rect.width, rect.yMax - z2));
        if (x1 > rect.xMin) into.Add(new RectInt(rect.xMin, z1, x1 - rect.xMin, z2 - z1));
        if (x2 < rect.xMax) into.Add(new RectInt(x2, z1, rect.xMax - x2, z2 - z1));
    }

    // ---- Walls and openings

    /// <summary>Sets the kind of the walls along a line. Where there is no wall there is nothing to paint.</summary>
    public static void PaintWall(LevelPlan p, bool alongX, int at, int from, int to, WallKind kind)
    {
        Order(ref from, ref to);
        HashSet<(int x, int z, bool alongX)> walls = LevelGeometry.Segments(p);
        var painted = new HashSet<(int x, int z, bool alongX)>();
        for (int i = from; i < to; i++)
        {
            (int, int, bool) segment = Segment(alongX, at, i);
            if (walls.Contains(segment)) painted.Add(segment);
        }
        var now = p.Paints.Where(paint => painted.Contains(Segment(paint))).ToList();
        bool same = kind == WallKind.Solid ? now.Count == 0 : now.Count == painted.Count && now.All(paint => paint.Kind == kind);
        if (same) return;
        Change(p, "Paint wall", LevelGroups.Shell, () =>
        {
            p.Paints.RemoveAll(paint => painted.Contains(Segment(paint)));
            if (kind != WallKind.Solid) p.Paints.AddRange(painted.Select(segment => Paint(segment, kind)));
        });
    }

    public static bool AddWall(LevelPlan p, bool alongX, int at, int from, int to, out string why)
    {
        Order(ref from, ref to);
        if (from == to) return Refuse(out why, "That wall has no length.");
        HashSet<(int, int, bool)> walls = LevelGeometry.Segments(p);
        if (Enumerable.Range(from, to - from).All(i => walls.Contains(Segment(alongX, at, i))))
            return Refuse(out why, "There is a wall there already. Paint it to change its kind.");
        Change(p, "Add wall", LevelGroups.Shell, () =>
            p.Walls.Add(new LevelWall { Id = p.NextId(), AlongX = alongX, At = at, From = from, To = to }));
        return Done(out why);
    }

    /// <summary>
    /// One stroke of the wall tool: paints the walls along the line, or builds one of that kind where there are none. A
    /// stroke that runs past a wall's end only paints, and `why` says how much was left out: building the rest would leave a
    /// stub behind every time somebody paints a little too far.
    /// </summary>
    public static bool DrawWall(LevelPlan p, bool alongX, int at, int from, int to, WallKind kind, out string why)
    {
        Order(ref from, ref to);
        if (from == to) return Refuse(out why, "That wall has no length.");
        HashSet<(int, int, bool)> walls = LevelGeometry.Segments(p);
        List<(int, int, bool)> line = Enumerable.Range(from, to - from).Select(i => Segment(alongX, at, i)).ToList();
        if (line.Any(walls.Contains))
        {
            PaintWall(p, alongX, at, from, to, kind);
            int bare = BareTicks(p, alongX, at, from, to);
            why = bare > 0 ? $"{Metres(bare)} of that line has no wall and was left bare. Draw that part on its own to build one." : null;
            return true;
        }
        if (kind == WallKind.Open) return Refuse(out why, "There is no wall there to open.");
        Change(p, "Add wall", LevelGroups.Shell, () =>
        {
            p.Walls.Add(new LevelWall { Id = p.NextId(), AlongX = alongX, At = at, From = from, To = to });
            if (kind != WallKind.Solid) p.Paints.AddRange(line.Select(segment => Paint(segment, kind)));
        });
        return Done(out why);
    }

    /// <summary>How many ticks of a line have no wall, when others do: what a stroke along it would leave out.</summary>
    public static int BareTicks(LevelPlan p, bool alongX, int at, int from, int to)
    {
        Order(ref from, ref to);
        HashSet<(int, int, bool)> walls = LevelGeometry.Segments(p);
        int bare = Enumerable.Range(from, to - from).Count(i => !walls.Contains(Segment(alongX, at, i)));
        return bare == to - from ? 0 : bare;
    }

    public static bool AddOpening(LevelPlan p, bool alongX, int at, int from, int to, OpeningKind kind, out LevelOpening opening, out string why)
    {
        opening = null;
        Order(ref from, ref to);
        if (to - from < MinOpeningTicks)
            return Refuse(out why, $"An opening must be at least {Metres(MinOpeningTicks)} wide, or an enemy can't get through it. That one is {Metres(to - from)}.");
        List<WallRun> runs = LevelGeometry.Runs(p);
        int run = runs.FindIndex(r => r.AlongX == alongX && r.At == at && r.From <= from && r.To >= to);
        if (run < 0) return Refuse(out why, "An opening must lie wholly in one stretch of wall of one kind.");
        if (LevelGeometry.LetsBodiesThrough(runs[run].Kind)) return Refuse(out why, "That stretch of wall is already open.");
        if (p.Openings.Any(o => o.AlongX == alongX && o.At == at && o.From < to && o.To > from))
            return Refuse(out why, "There is an opening there already. To remove it, click it and press Backspace.");
        var made = new LevelOpening { AlongX = alongX, At = at, From = from, To = to, Kind = kind };
        Change(p, "Add opening", LevelGroups.Shell, () =>
        {
            made.Id = p.NextId();
            p.Openings.Add(made);
        });
        opening = made;
        return Done(out why);
    }

    // Glass and doors go with the wall they were in. Left behind, they would turn up again in the next wall drawn there.
    private static void DropWhatHasNoWall(LevelPlan p)
    {
        HashSet<(int, int, bool)> walls = LevelGeometry.Segments(p);
        p.Paints.RemoveAll(paint => !walls.Contains(Segment(paint)));
        p.Openings.RemoveAll(o => !SegmentsOf(o).Any(walls.Contains));
    }

    // ---- Enemies, markers

    public static LevelEnemy AddEnemy(LevelPlan p, EnemyKind kind, Vector2 at, float yaw)
    {
        var enemy = new LevelEnemy { Kind = kind, Position = at, Yaw = yaw };
        Change(p, "Add enemy", LevelGroups.Enemies, () =>
        {
            enemy.Id = p.NextId();
            p.Enemies.Add(enemy);
        });
        return enemy;
    }

    public static void AddRoutePoint(LevelPlan p, LevelEnemy enemy, Vector2 at) =>
        Change(p, "Add route point", LevelGroups.Enemies, () => enemy.Route.Add(at));

    public static bool RemoveLastRoutePoint(LevelPlan p, LevelEnemy enemy, out string why)
    {
        if (enemy.Route.Count == 0) return Refuse(out why, "They have no route left to take back. Delete removes the enemy.");
        Change(p, "Remove route point", LevelGroups.Enemies, () => enemy.Route.RemoveAt(enemy.Route.Count - 1));
        return Done(out why);
    }

    /// <summary>Puts a kind's marker here. A level has one of each kind, so a second placing moves the first.</summary>
    public static void SetMarker(LevelPlan p, MarkerKind kind, Vector2 at, float yaw) => Change(p, "Set marker", LevelGroups.Markers, () =>
    {
        LevelMarker marker = p.Marker(kind);
        if (marker == null)
        {
            marker = new LevelMarker { Id = p.NextId(), Kind = kind };
            p.Markers.Add(marker);
        }
        marker.Position = at;
        marker.Yaw = yaw;
    });

    // ---- The selection

    /// <summary>
    /// Moves the selection: rooms, walls and openings by ticks, the rest by metres. A room or wall takes the glass and
    /// doors in it along; a wall it shared with a neighbour who stays keeps its glass there too. The catalog says what a
    /// small thing moved by itself comes to stand on.
    /// </summary>
    public static bool Move(LevelPlan p, IReadOnlyList<LevelRef> sel, Vector2Int ticks, Vector2 metres, out string why, LevelCatalog catalog = null)
    {
        if (ticks == Vector2Int.zero && metres == Vector2.zero) return Done(out why);
        return Carry(p, Gather(p, sel), Shift.By(ticks, metres), "Move", catalog, out why);
    }

    /// <summary>Turns the selection 90° clockwise, seen from above. Four turns bring it back where it was.</summary>
    public static bool Turn(LevelPlan p, IReadOnlyList<LevelRef> sel, out string why, LevelCatalog catalog = null)
    {
        Held held = Gather(p, sel);
        Vector2 centre = BoundsOf(held).center;
        return Carry(p, held, Shift.Turned(held.OnTicks ? TurnPivot(centre) : centre), "Turn", catalog, out why);
    }

    /// <summary>Mirrors the selection west to east about its middle.</summary>
    public static bool Mirror(LevelPlan p, IReadOnlyList<LevelRef> sel, out string why, LevelCatalog catalog = null)
    {
        Held held = Gather(p, sel);
        float sum = 2f * BoundsOf(held).center.x;
        // An item off the ticks can put the middle off them as well, and a room must land on them.
        if (held.OnTicks && !IsWhole(sum)) sum = 2f * Mathf.Round(sum * 0.5f);
        return Carry(p, held, Shift.Mirrored(sum), "Mirror", catalog, out why);
    }

    // The centre, brought onto the half metre (2 ticks) so that what was drawn on the half metre stays on it. A centre
    // midway on both axes turns the half-metre grid onto itself already. Midway on one, the grid points are taken in a
    // checkerboard, not by rounding: rounding picks another side after each turn, and the selection creeps away.
    private static Vector2 TurnPivot(Vector2 centre)
    {
        Vector2 half = centre * 0.5f;
        bool midX = IsWhole(half.x + 0.5f), midZ = IsWhole(half.y + 0.5f);
        if (midX && midZ) return centre;
        var pivot = new Vector2Int(Mathf.FloorToInt(half.x + (midX ? 0f : 0.5f)), Mathf.FloorToInt(half.y + (midZ ? 0f : 0.5f)));
        bool odd = ((pivot.x + pivot.y) & 1) != 0;
        if (midX && odd) pivot.x++;
        if (midZ && odd) pivot.y++;
        return (Vector2)pivot * 2f;
    }

    public static bool Delete(LevelPlan p, IReadOnlyList<LevelRef> sel, out string why)
    {
        Held held = GatherChosen(p, sel);
        if (held.IsEmpty) return Refuse(out why, "Nothing is selected.");
        if (held.Markers.Any(m => m.Kind == MarkerKind.Start))
            return Refuse(out why, "The Start marker can't be deleted: a level needs one. Move it instead.");
        Change(p, "Delete", held.Groups, () =>
        {
            p.Rooms.RemoveAll(held.Rooms.Contains);
            p.Walls.RemoveAll(held.Walls.Contains);
            p.Openings.RemoveAll(held.Openings.Contains);
            p.Items.RemoveAll(held.Items.Contains);
            p.Enemies.RemoveAll(held.Enemies.Contains);
            p.Markers.RemoveAll(held.Markers.Contains);
            if (held.Rooms.Count + held.Walls.Count > 0) DropWhatHasNoWall(p);
        });
        return Done(out why);
    }

    public static LevelClipboard Copy(LevelPlan p, IReadOnlyList<LevelRef> sel)
    {
        Held held = Gather(p, sel);
        var clip = new LevelClipboard { MarkersLeftOut = held.Markers.Count };
        clip.Rooms.AddRange(held.Rooms.Select(Clone));
        clip.Walls.AddRange(held.Walls.Select(Clone));
        clip.Openings.AddRange(held.Openings.Select(Clone));
        clip.Items.AddRange(held.Items.Select(Clone));
        clip.Enemies.AddRange(held.Enemies.Select(Clone));
        clip.Paints.AddRange(p.Paints.Where(paint => held.Segments.Contains(Segment(paint))));
        held.Markers.Clear();
        if (held.IsEmpty) return clip;
        Rect bounds = BoundsOf(held);
        clip.Anchor = Vector2Int.FloorToInt(bounds.min);
        clip.Size = Vector2Int.CeilToInt(bounds.max) - clip.Anchor;
        return clip;
    }

    /// <summary>
    /// Pastes with the copied part's low corner at a tick, and returns what was made. Nothing made and a why is a refusal;
    /// nothing made and no why is a wall that only changed the kind of one already there. Something made and a why as well
    /// means part of it was left out.
    /// </summary>
    public static List<LevelRef> Paste(LevelPlan p, LevelClipboard clip, Vector2Int atTicks, out string why, LevelCatalog catalog = null)
    {
        var made = new List<LevelRef>();
        why = clip.MarkersLeftOut > 0 ? "Markers aren't copied: a level has one of each." : null;
        if (clip.IsEmpty)
        {
            why ??= "Nothing has been copied.";
            return made;
        }

        if (!Fits(p, clip, atTicks, out string doesNotFit))
        {
            why = doesNotFit;
            return made;
        }

        Shift shift = To(clip, atTicks);
        LevelGroups groups = LevelGroups.None;
        if (clip.Rooms.Count + clip.Walls.Count + clip.Openings.Count > 0) groups |= LevelGroups.Shell;
        if (clip.Items.Count > 0) groups |= LevelGroups.Items;
        if (clip.Enemies.Count > 0) groups |= LevelGroups.Enemies;
        Change(p, "Paste", groups, () =>
        {
            // A stamped wall that lies along one already there is that wall, and brings only its kind.
            HashSet<(int, int, bool)> standing = LevelGeometry.Segments(p);
            var newRoomIds = new Dictionary<int, int>();
            foreach (LevelRoom source in clip.Rooms)
            {
                LevelRoom room = Clone(source);
                room.Id = newRoomIds[source.Id] = p.NextId();
                room.Name = FreeName(p, room.Name);
                shift.Apply(room);
                p.Rooms.Add(room);
                made.Add(new LevelRef(LevelElement.Room, room.Id));
            }
            foreach (LevelWall source in clip.Walls)
            {
                LevelWall wall = Clone(source);
                shift.Apply(wall);
                if (Enumerable.Range(wall.From, wall.To - wall.From).All(i => standing.Contains(Segment(wall.AlongX, wall.At, i)))) continue;
                wall.Id = p.NextId();
                p.Walls.Add(wall);
                made.Add(new LevelRef(LevelElement.Wall, wall.Id));
            }
            foreach (LevelOpening source in clip.Openings)
            {
                LevelOpening opening = Clone(source);
                shift.Apply(opening);
                if (p.Openings.Any(held => SamePlace(held, opening))) continue;
                opening.Id = p.NextId();
                p.Openings.Add(opening);
                made.Add(new LevelRef(LevelElement.Opening, opening.Id));
            }
            var newItems = new Dictionary<int, LevelItem>();
            foreach (LevelItem source in clip.Items)
            {
                LevelItem item = newItems[source.Id] = Clone(source);
                item.Id = p.NextId();
                // An item a state made belongs to the room it was copied with. Copied without it, it is one placed by hand.
                item.FromState = newRoomIds.TryGetValue(source.RoomId, out int roomId) && source.FromState;
                item.RoomId = item.FromState ? roomId : -1;
                item.ForWolves &= item.FromState;
                shift.Apply(item);
                p.Items.Add(item);
                made.Add(new LevelRef(LevelElement.Item, item.Id));
            }
            // Its table can come after it in the list.
            foreach (LevelItem item in newItems.Values)
            {
                if (newItems.TryGetValue(item.On, out LevelItem under)) item.On = under.Id;
                else Refoot(p, catalog, item);
                ClaimUnder(p, item);
            }
            foreach (LevelEnemy source in clip.Enemies)
            {
                LevelEnemy enemy = Clone(source);
                enemy.Id = p.NextId();
                shift.Apply(enemy);
                p.Enemies.Add(enemy);
                made.Add(new LevelRef(LevelElement.Enemy, enemy.Id));
            }
            Repaint(p, new HashSet<(int, int, bool)>(), clip.Paints.Select(shift.Moved).ToList());
        });
        return made;
    }

    /// <summary>
    /// Whether a paste there would go in, and why not. The same door in the same place in both is one door, which is how two
    /// rooms stamped side by side join up; any other overlap would leave half a door behind, or drop one unsaid. Nor may it
    /// leave a doorway the builder can't cut, its own or one that is there and could be cut before.
    /// </summary>
    public static bool Fits(LevelPlan p, LevelClipboard clip, Vector2Int atTicks, out string why)
    {
        Shift shift = To(clip, atTicks);
        foreach (LevelRoom room in clip.Rooms)
        {
            foreach (RectInt rect in room.Rects)
            {
                RectInt moved = shift.Rect(rect);
                if (LevelGeometry.Overlaps(p, moved, -1, out LevelRoom other)) return Refuse(out why, OverlapMessage(room.Name, other, moved));
            }
        }

        HashSet<(int, int, bool)> walls = LevelGeometry.Segments(p), ownWalls = LevelGeometry.Segments(clip.Rooms, clip.Walls);
        List<LevelRoom> stampedRooms = clip.Rooms.ConvertAll(Clone);
        List<LevelWall> stampedWalls = clip.Walls.ConvertAll(Clone);
        stampedRooms.ForEach(shift.Apply);
        stampedWalls.ForEach(shift.Apply);
        List<LevelRoom> roomsAfter = p.Rooms.Concat(stampedRooms).ToList();
        HashSet<(int, int, bool)> wallsAfter = LevelGeometry.Segments(stampedRooms, stampedWalls);
        wallsAfter.UnionWith(walls);
        Dictionary<(int, int, bool), WallKind> kinds = Kinds(p.Paints), ownKinds = Kinds(clip.Paints);
        var kindsAfter = new Dictionary<(int, int, bool), WallKind>(kinds);
        foreach (KeyValuePair<(int, int, bool), WallKind> paint in Kinds(clip.Paints.Select(shift.Moved))) kindsAfter[paint.Key] = paint.Value;

        foreach (LevelOpening source in clip.Openings)
        {
            LevelOpening opening = Clone(source);
            shift.Apply(opening);
            LevelOpening there = p.Openings.Find(held => held.AlongX == opening.AlongX && held.At == opening.At && held.From < opening.To && held.To > opening.From);
            if (there != null && !SamePlace(there, opening)) return Refuse(out why, "There is an opening there already, and this one would lie partly over it.");
            if (there != null && there.Kind != opening.Kind)
                return Refuse(out why, $"Its {LevelProblems.Name(opening.Kind)} would lie on a {LevelProblems.Name(there.Kind)} there already. Remove that one first.");
            // One that couldn't be cut in the piece either is in the problems list wherever it is stamped.
            if (LevelGeometry.FaultOf(source, clip.Rooms, ownWalls, ownKinds, out WallKind meant) is OpeningFault.TwoKinds or OpeningFault.WallEndsInIt) continue;
            OpeningFault fault = LevelGeometry.FaultOf(opening, roomsAfter, wallsAfter, kindsAfter, out WallKind now);
            if (fault != OpeningFault.None) return Refuse(out why, $"Its {LevelProblems.Name(opening.Kind)} {WhyNoGap(fault)}");
            if (LevelGeometry.LetsBodiesThrough(now) && !LevelGeometry.LetsBodiesThrough(meant)) return Refuse(out why, "That stretch of wall is already open.");
        }
        foreach (LevelOpening held in p.Openings)
        {
            if (LevelGeometry.FaultOf(held, p.Rooms, walls, kinds, out WallKind was) != OpeningFault.None) continue;
            string where = PoliceStationBuilder.Spot(PoliceStationBuilder.MiddleOf(held));
            OpeningFault fault = LevelGeometry.FaultOf(held, roomsAfter, wallsAfter, kindsAfter, out WallKind now);
            if (fault != OpeningFault.None) return Refuse(out why, $"The {LevelProblems.Name(held.Kind)} at {where} {WhyNoGap(fault)}");
            if (LevelGeometry.LetsBodiesThrough(now) && !LevelGeometry.LetsBodiesThrough(was))
                return Refuse(out why, $"The opening at {where} would be left in a wall that is already open. Remove the opening first.");
        }
        return Done(out why);
    }

    /// <summary>A copy of it a quarter turn clockwise, with its low corner where it was.</summary>
    public static LevelClipboard Turned(LevelClipboard clip)
    {
        LevelClipboard turned = Moved(Moved(clip, Shift.Turned(clip.Anchor)), Shift.By(new Vector2Int(0, clip.Size.x), new Vector2(0f, LevelGeometry.ToMetres(clip.Size.x))));
        turned.Size = new Vector2Int(clip.Size.y, clip.Size.x);
        return turned;
    }

    /// <summary>A copy of it flipped left to right, with its low corner where it was.</summary>
    public static LevelClipboard Mirrored(LevelClipboard clip) => Moved(clip, Shift.Mirrored(2 * clip.Anchor.x + clip.Size.x));

    private static LevelClipboard Moved(LevelClipboard clip, Shift shift)
    {
        LevelClipboard moved = Clone(clip);
        moved.MarkersLeftOut = clip.MarkersLeftOut;
        moved.Rooms.ForEach(shift.Apply);
        moved.Walls.ForEach(shift.Apply);
        moved.Openings.ForEach(shift.Apply);
        moved.Items.ForEach(shift.Apply);
        moved.Enemies.ForEach(shift.Apply);
        moved.Paints = moved.Paints.Select(shift.Moved).ToList();
        return moved;
    }

    /// <summary>The way from where it was copied to a tick.</summary>
    private static Shift To(LevelClipboard clip, Vector2Int atTicks) => Shift.By(atTicks - clip.Anchor, (Vector2)(atTicks - clip.Anchor) * LevelPlan.Tick);

    private static bool SamePlace(LevelOpening a, LevelOpening b) => a.AlongX == b.AlongX && a.At == b.At && a.From == b.From && a.To == b.To;

    private static Dictionary<(int, int, bool), WallKind> Kinds(IEnumerable<WallPaint> paints)
    {
        var kinds = new Dictionary<(int, int, bool), WallKind>();
        foreach (WallPaint paint in paints) kinds[Segment(paint)] = paint.Kind;
        return kinds;
    }

    private static string WhyNoGap(OpeningFault fault) => fault switch
    {
        OpeningFault.NoWall => "would have no wall to be cut in for its whole width.",
        OpeningFault.TwoKinds => "would lie across two kinds of wall. An opening must lie wholly in one stretch of wall of one kind.",
        OpeningFault.WallEndsInIt => "would have a wall or a room's end behind it, partway along. Move it clear of that.",
        _ => throw new System.ArgumentOutOfRangeException(nameof(fault), fault, "No reason is written for this fault."),
    };

    // The name, or with the first number no room has. A copy of "Cell 2" is "Cell 3", not "Cell 2 2".
    private static string FreeName(LevelPlan p, string name)
    {
        if (p.Rooms.All(room => room.Name != name)) return name;
        string bare = System.Text.RegularExpressions.Regex.Replace(name, @" \d+$", "");
        int n = 2;
        while (p.Rooms.Any(room => room.Name == $"{bare} {n}")) n++;
        return $"{bare} {n}";
    }

    public static List<LevelRef> Duplicate(LevelPlan p, IReadOnlyList<LevelRef> sel, out string why, LevelCatalog catalog = null)
    {
        LevelClipboard clip = Copy(p, sel);
        return Paste(p, clip, clip.Anchor + DuplicateStep, out why, catalog);
    }

    // ---- What a selection holds

    private sealed class Held
    {
        public readonly HashSet<LevelRoom> Rooms = new();
        public readonly HashSet<LevelWall> Walls = new();
        public readonly HashSet<LevelOpening> Openings = new();
        public readonly HashSet<LevelItem> Items = new();
        /// <summary>The items held only because of what they stand on or whose room it is. They don't count towards where the middle is.</summary>
        public readonly HashSet<LevelItem> Along = new();
        public readonly HashSet<LevelEnemy> Enemies = new();
        public readonly HashSet<LevelMarker> Markers = new();
        public HashSet<(int x, int z, bool alongX)> Segments = new();

        public bool OnTicks => Rooms.Count + Walls.Count + Openings.Count > 0;
        public bool IsEmpty => !OnTicks && Items.Count + Enemies.Count + Markers.Count == 0;

        public LevelGroups Groups =>
            (OnTicks ? LevelGroups.Shell : 0) | (Items.Count > 0 ? LevelGroups.Items : 0)
            | (Enemies.Count > 0 ? LevelGroups.Enemies : 0) | (Markers.Count > 0 ? LevelGroups.Markers : 0);
    }

    private static Held GatherChosen(LevelPlan p, IReadOnlyList<LevelRef> sel)
    {
        var held = new Held();
        foreach (LevelRef chosen in sel)
        {
            switch (chosen.Kind)
            {
                case LevelElement.Room: Take(p.Rooms.Find(e => e.Id == chosen.Id), held.Rooms); break;
                case LevelElement.Wall: Take(p.Walls.Find(e => e.Id == chosen.Id), held.Walls); break;
                case LevelElement.Opening: Take(p.Openings.Find(e => e.Id == chosen.Id), held.Openings); break;
                case LevelElement.Item: Take(p.Items.Find(e => e.Id == chosen.Id), held.Items); break;
                case LevelElement.Enemy: Take(p.Enemies.Find(e => e.Id == chosen.Id), held.Enemies); break;
                case LevelElement.Marker: Take(p.Markers.Find(e => e.Id == chosen.Id), held.Markers); break;
            }
        }
        TakeAlong(p, held);
        return held;
    }

    // An Undo can take away something still selected.
    private static void Take<T>(T found, HashSet<T> into) where T : class
    {
        if (found != null) into.Add(found);
    }

    // What was chosen, with the openings in the chosen rooms' and walls' own walls.
    private static Held Gather(LevelPlan p, IReadOnlyList<LevelRef> sel)
    {
        Held held = GatherChosen(p, sel);
        held.Segments = LevelGeometry.Segments(held.Rooms, held.Walls);
        foreach (LevelOpening opening in p.Openings)
            if (SegmentsOf(opening).All(held.Segments.Contains)) held.Openings.Add(opening);
        return held;
    }

    // In ticks, by where things stand: an enemy's route turns round with them, it doesn't move the middle.
    private static Rect BoundsOf(Held held)
    {
        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        void Take(Vector2 point)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        void TakeLine(bool alongX, int at, int from, int to)
        {
            Take(alongX ? new Vector2(from, at) : new Vector2(at, from));
            Take(alongX ? new Vector2(to, at) : new Vector2(at, to));
        }

        foreach (LevelRoom room in held.Rooms)
        {
            foreach (RectInt rect in room.Rects)
            {
                Take(rect.min);
                Take(rect.max);
            }
        }
        foreach (LevelWall wall in held.Walls) TakeLine(wall.AlongX, wall.At, wall.From, wall.To);
        foreach (LevelOpening opening in held.Openings) TakeLine(opening.AlongX, opening.At, opening.From, opening.To);
        foreach (LevelItem item in held.Items)
            if (!held.Along.Contains(item)) Take(item.Position / LevelPlan.Tick);
        foreach (LevelEnemy enemy in held.Enemies) Take(enemy.Position / LevelPlan.Tick);
        foreach (LevelMarker marker in held.Markers) Take(marker.Position / LevelPlan.Tick);
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    // ---- Moving, turning and mirroring

    /// <summary>One way of moving things: where a point in ticks and one in metres go, and what a facing becomes.</summary>
    private sealed class Shift
    {
        private Func<Vector2, Vector2> _tick, _metre;
        private Func<float, float> _yaw = yaw => yaw;
        private bool _swapsAxes, _mirrors;

        public static Shift By(Vector2Int ticks, Vector2 metres) => new()
        {
            _tick = point => point + ticks,
            _metre = point => point + metres,
        };

        public static Shift Turned(Vector2 aboutTicks)
        {
            static Vector2 Turn(Vector2 point, Vector2 about) =>
                new(about.x + (point.y - about.y), about.y - (point.x - about.x));
            return new Shift
            {
                _tick = point => Turn(point, aboutTicks),
                _metre = point => Turn(point, aboutTicks * LevelPlan.Tick),
                _yaw = yaw => Mathf.Repeat(yaw + 90f, 360f),
                _swapsAxes = true,
            };
        }

        /// <param name="sum">Twice the line's X, in ticks: what a point's X and its image's add up to.</param>
        public static Shift Mirrored(float sum) => new()
        {
            _tick = point => new Vector2(sum - point.x, point.y),
            _metre = point => new Vector2(sum * LevelPlan.Tick - point.x, point.y),
            _yaw = yaw => -yaw,
            _mirrors = true,
        };

        public RectInt Rect(RectInt rect)
        {
            Vector2Int a = Tick(rect.min), b = Tick(rect.max);
            Vector2Int min = Vector2Int.Min(a, b);
            return new RectInt(min, Vector2Int.Max(a, b) - min);
        }

        public WallPaint Moved(WallPaint paint)
        {
            int at = paint.AlongX ? paint.Z : paint.X, from = paint.AlongX ? paint.X : paint.Z, to = from + 1;
            bool alongX = paint.AlongX;
            Line(ref alongX, ref at, ref from, ref to);
            return Paint(Segment(alongX, at, from), paint.Kind);
        }

        public void Apply(LevelRoom room)
        {
            for (int i = 0; i < room.Rects.Count; i++) room.Rects[i] = Rect(room.Rects[i]);
        }

        public void Apply(LevelWall wall) => Line(ref wall.AlongX, ref wall.At, ref wall.From, ref wall.To);
        public void Apply(LevelOpening opening) => Line(ref opening.AlongX, ref opening.At, ref opening.From, ref opening.To);

        public void Apply(LevelItem item)
        {
            item.Position = _metre(item.Position);
            item.Yaw = _yaw(item.Yaw);
            item.Mirror ^= _mirrors;
        }

        public void Apply(LevelEnemy enemy)
        {
            enemy.Position = _metre(enemy.Position);
            enemy.Yaw = _yaw(enemy.Yaw);
            for (int i = 0; i < enemy.Route.Count; i++) enemy.Route[i] = _metre(enemy.Route[i]);
        }

        public void Apply(LevelMarker marker)
        {
            marker.Position = _metre(marker.Position);
            marker.Yaw = _yaw(marker.Yaw);
        }

        private Vector2Int Tick(Vector2 point) => Vector2Int.RoundToInt(_tick(point));

        private void Line(ref bool alongX, ref int at, ref int from, ref int to)
        {
            Vector2Int a = Tick(alongX ? new Vector2(from, at) : new Vector2(at, from));
            Vector2Int b = Tick(alongX ? new Vector2(to, at) : new Vector2(at, to));
            alongX ^= _swapsAxes;
            at = alongX ? a.y : a.x;
            from = alongX ? Mathf.Min(a.x, b.x) : Mathf.Min(a.y, b.y);
            to = alongX ? Mathf.Max(a.x, b.x) : Mathf.Max(a.y, b.y);
        }
    }

    private static bool Carry(LevelPlan p, Held held, Shift shift, string verb, LevelCatalog catalog, out string why)
    {
        if (held.IsEmpty) return Refuse(out why, "Nothing is selected.");
        List<LevelRoom> staying = p.Rooms.Where(room => !held.Rooms.Contains(room)).ToList();
        foreach (LevelRoom room in held.Rooms)
        {
            foreach (LevelRoom other in staying)
            {
                // Two rooms that already lie over each other must be free to move apart.
                if (room.Rects.Any(rect => other.Rects.Any(rect.Overlaps))) continue;
                foreach (RectInt rect in room.Rects)
                    if (other.Rects.Any(shift.Rect(rect).Overlaps)) return Refuse(out why, OverlapMessage(room.Name, other, shift.Rect(rect)));
            }
        }

        Change(p, verb, held.Groups, () =>
        {
            // A wall shared with a room that stays is still its wall, so its glass stays there and goes along.
            HashSet<(int, int, bool)> left = LevelGeometry.Segments(staying, p.Walls.Where(wall => !held.Walls.Contains(wall)));
            List<WallPaint> moved = p.Paints.Where(paint => held.Segments.Contains(Segment(paint))).Select(shift.Moved).ToList();
            var gone = new HashSet<(int, int, bool)>(held.Segments);
            gone.ExceptWith(left);
            Repaint(p, gone, moved);

            foreach (LevelRoom room in held.Rooms) shift.Apply(room);
            foreach (LevelWall wall in held.Walls) shift.Apply(wall);
            foreach (LevelOpening opening in held.Openings) shift.Apply(opening);
            foreach (LevelItem item in held.Items) shift.Apply(item);
            foreach (LevelEnemy enemy in held.Enemies) shift.Apply(enemy);
            foreach (LevelMarker marker in held.Markers) shift.Apply(marker);
            foreach (LevelItem item in held.Items)
                if (item.FromState && !held.Along.Contains(item) && !held.Rooms.Any(room => room.Id == item.RoomId)) Claim(item);
            // Once everything has moved, or it could stand on what is about to leave. What went along with its table stays on it.
            var ids = new HashSet<int>(held.Items.Select(item => item.Id));
            foreach (LevelItem item in held.Items)
                if (!held.Along.Contains(item) || !ids.Contains(item.On)) Refoot(p, catalog, item);
            foreach (LevelItem item in held.Along)
                if (!held.Rooms.Any(room => room.Id == item.RoomId)) ClaimIfElsewhere(p, item);
        });
        return Done(out why);
    }

    private static void Repaint(LevelPlan p, HashSet<(int, int, bool)> gone, List<WallPaint> added)
    {
        gone.UnionWith(added.Select(Segment));
        p.Paints.RemoveAll(paint => gone.Contains(Segment(paint)));
        p.Paints.AddRange(added);
    }

    // ---- Small things

    private static (int x, int z, bool alongX) Segment(bool alongX, int at, int along) => alongX ? (along, at, true) : (at, along, false);
    private static (int x, int z, bool alongX) Segment(WallPaint paint) => (paint.X, paint.Z, paint.AlongX);

    private static WallPaint Paint((int x, int z, bool alongX) segment, WallKind kind) =>
        new() { X = segment.x, Z = segment.z, AlongX = segment.alongX, Kind = kind };

    private static IEnumerable<(int, int, bool)> SegmentsOf(LevelOpening o)
    {
        for (int i = o.From; i < o.To; i++) yield return Segment(o.AlongX, o.At, i);
    }

    internal static T Clone<T>(T source) => JsonUtility.FromJson<T>(JsonUtility.ToJson(source));
    private static bool IsWhole(float value) => Mathf.Abs(value - Mathf.Round(value)) < 1e-3f;

    private static void Order(ref int from, ref int to)
    {
        if (from > to) (from, to) = (to, from);
    }

    private static string Metres(int ticks) =>
        LevelGeometry.ToMetres(ticks).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " m";

    private static string OverlapMessage(string name, LevelRoom other, RectInt rect) =>
        $"{name} would lie over {other.Name}, round ({Metres(rect.xMin)}, {Metres(rect.yMin)}). Rooms can't overlap.";

    private static bool Refuse(out string why, string because)
    {
        why = because;
        return false;
    }

    private static bool Done(out string why)
    {
        why = null;
        return true;
    }
}
