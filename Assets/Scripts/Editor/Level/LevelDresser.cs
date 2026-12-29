using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>What dressing a room came to: what goes in it, what found no room, and what is wrong with the arrangement.</summary>
public sealed class Dressed
{
    /// <summary>
    /// Not in the plan yet. Their ids count down from -2, only so that what stands on something can say what it is.
    /// </summary>
    public readonly List<LevelItem> Items = new();
    /// <summary>What the arrangement asked for and the room had no place for, a line for each reason.</summary>
    public readonly List<string> LeftOut = new();
    /// <summary>What can't be laid because the arrangement, a set or the room's kind is wrong.</summary>
    public readonly List<string> Faults = new();
}

/// <summary>
/// Fills a room by its state from hand-made sets. The same room with the same seed always comes out the same, and nothing
/// it lays covers what is there, stands in a doorway or shuts a way through. It only answers: LevelEdits puts it in.
/// </summary>
public static class LevelDresser
{
    // How many places a set is tried at before it is left out.
    private const int Tries = 120;
    // How many seeds a new one is chosen from: plenty for every arrangement to come up among them.
    private const int SeedsLookedAt = 64;

    /// <summary>What a room's state puts in it, or with `wolves` what they do. The two never depend on each other's dice.</summary>
    public static Dressed Dress(LevelPlan plan, LevelRoom room, LevelCatalog catalog, LevelDressing dressing, bool wolves)
    {
        var done = new Dressed();
        if (!IsDressed(room, wolves)) return done;
        Arrangement arrangement = ArrangementOf(room, dressing, wolves);
        if (arrangement == null)
        {
            done.Faults.Add($"Nothing is arranged for {(wolves ? "the Wolves in" : $"the state {room.State} in")} a room of the kind \"{room.Kind}\", so nothing is laid for it.");
            return done;
        }

        System.Random dice = Dice(room.Half(wolves).Seed, wolves);
        dice.Next();   // The first roll chose the arrangement.
        var floor = new LevelRoomFloor(plan, room, catalog);
        var leftOut = new List<(string why, int items)>();
        for (int i = 0; i < arrangement.Parts.Count; i++)
        {
            DressingPart part = arrangement.Parts[i];
            List<Shape> sets = SetsFor(part, $"\"{arrangement.Name}\", part {i + 1} ({part.Where})", room, catalog, dressing, done.Faults);
            if (sets.Count == 0) continue;
            int many = Mathf.Clamp(Mathf.RoundToInt(part.PerTenSquareMetres * floor.SquareMetres / 10f), part.AtLeast, Mathf.Max(part.AtLeast, part.AtMost));
            string full = null;
            // Of a part that keeps to one wall: the one its first set went against.
            WallStretch? along = null;
            for (int n = 0; n < many; n++)
            {
                Shuffle(sets, sets.Count, dice);
                sets = sets.OrderBy(set => set.IsLastChoice).ToList();
                // The floor only fills up, so once none of them fits the rest needn't be tried.
                string why = full;
                if (full == null && sets.Any(set => Lay(set, part, wolves, floor, dice, done.Items, ref along, ref why))) continue;
                full = why;
                leftOut.Add((why, sets[0].Items.Count));
            }
        }

        // Last, so it lies round what the room has and leaves ways to it.
        if (arrangement.State == RoomState.RubbleFilled && !wolves)
        {
            if (LevelRubble.Missing(catalog) is string missing) done.Faults.Add($"It isn't filled with rubble: the catalog has no \"{missing}\", or it has no prefab.");
            else
            {
                foreach (LevelItem item in LevelRubble.Fill(floor, arrangement, dice, catalog))
                {
                    item.Id = -2 - done.Items.Count;
                    done.Items.Add(item);
                }
                if (!done.Items.Exists(LevelRubble.IsHeap)) done.LeftOut.Add("The rubble is left out: there is no room for it beside the ways through.");
            }
        }

        foreach (LevelItem item in done.Items) (item.FromState, item.RoomId) = (true, room.Id);
        foreach (IGrouping<string, (string why, int items)> reason in leftOut.GroupBy(left => left.why))
        {
            int items = reason.Sum(left => left.items);
            done.LeftOut.Add(items == 1 ? $"1 item left out: {reason.Key.Replace("for them", "for it").Replace("they would", "it would").Replace("put them", "put it")}"
                : $"{items} items left out: {reason.Key}");
        }
        return done;
    }

    /// <summary>Which arrangement a room's seed gives it, or null when none suits it.</summary>
    public static Arrangement ArrangementOf(LevelRoom room, LevelDressing dressing, bool wolves) => ArrangementOf(room, dressing, wolves, room.Half(wolves).Seed);

    /// <summary>
    /// A seed for that half of a room to be dressed by next: one that gives it another arrangement than it has, and one that
    /// as few other rooms as can be have.
    /// </summary>
    public static int NextSeed(LevelPlan plan, LevelRoom room, LevelDressing dressing, bool wolves)
    {
        // Past every other room's, so two that must share an arrangement still don't come out alike.
        int first = plan.Rooms.Max(other => other.Half(wolves).Seed) + 1, best = first;
        float least = float.MaxValue;
        for (int seed = first; seed < first + SeedsLookedAt; seed++)
        {
            float cost = Cost(seed);
            if (cost >= least) continue;
            least = cost;
            best = seed;
        }
        return best;

        float Cost(int seed)
        {
            if (ArrangementOf(room, dressing, wolves, seed) is not Arrangement next) return 0f;
            int others = plan.Rooms.Count(other => other != room && other.Half(wolves).Seed != 0 && IsDressed(other, wolves) && ArrangementOf(other, dressing, wolves) == next);
            bool again = room.Half(wolves).Seed != 0 && ArrangementOf(room, dressing, wolves) == next;
            return others + (again ? plan.Rooms.Count : 0f);
        }
    }

    /// <summary>Whether that half of a room's dressing is asked for.</summary>
    internal static bool IsDressed(LevelRoom room, bool wolves) => wolves ? room.Wolves : room.State != RoomState.Intact;

    private static Arrangement ArrangementOf(LevelRoom room, LevelDressing dressing, bool wolves, int seed)
    {
        List<Arrangement> suited = dressing.Arrangements.FindAll(a =>
            a.Wolves == wolves && (wolves || a.State == room.State) && (a.Kinds.Count == 0 || a.Kinds.Contains(room.Kind)));
        return suited.Count > 0 ? suited[Dice(seed, wolves).Next(suited.Count)] : null;
    }

    // Seeds are given out one after another, and System.Random begins much alike for neighbours.
    private static System.Random Dice(int seed, bool wolves) => new(unchecked((seed * 2 + (wolves ? 1 : 0)) * (int)2654435761u));

    // ---- Sets

    /// <summary>A set ready to be put down: its things and how far they reach.</summary>
    private sealed class Shape
    {
        public List<LevelItem> Items;
        public Rect Box;
        /// <summary>Only laid where there is no room for the others.</summary>
        public bool IsLastChoice;
    }

    private static List<Shape> SetsFor(DressingPart part, string name, LevelRoom room, LevelCatalog catalog, LevelDressing dressing, List<string> faults)
    {
        List<LevelPiece> from = part.AnyOf;
        if (part.TheKindsOwn)
        {
            RoomKind kind = dressing.Kinds.Find(k => k.Name == room.Kind);
            if (kind == null)
            {
                Fault($"Its kind \"{room.Kind}\" is one the dressing doesn't know, so nothing of its own lies about in it.");
                return new List<Shape>();
            }
            from = kind.LiesAbout;
            name = $"What lies about in \"{kind.Name}\"";
        }

        if (from.Count == 0) Fault($"{name}: no set is named, so nothing is laid for it.");
        else if (from.Contains(null) || part.OrElse.Contains(null)) Fault($"{name}: a set it names is missing.");
        var sets = new List<Shape>();
        foreach ((LevelPiece piece, bool isLastChoice) in from.Select(set => (set, false)).Concat(part.OrElse.Select(set => (set, true))))
        {
            if (piece == null) continue;
            LevelClipboard content = piece.Content;
            string gone = content.Items.Find(item => catalog.Find(item.CatalogId)?.Prefab == null)?.CatalogId;
            if (content.Items.Count == 0 || content.Rooms.Count + content.Walls.Count + content.Openings.Count + content.Enemies.Count > 0)
                Fault($"\"{piece.name}\" can't be laid: a set is made of items and nothing else.");
            else if (gone != null) Fault($"\"{piece.name}\" can't be laid: the catalog has no \"{gone}\", or it has no prefab.");
            else sets.Add(new Shape { Items = content.Items, Box = Around(content.Items, catalog), IsLastChoice = isLastChoice });
        }
        return sets;

        // Two parts can name the same broken set.
        void Fault(string fault)
        {
            if (!faults.Contains(fault)) faults.Add(fault);
        }
    }

    private static Rect Around(List<LevelItem> items, LevelCatalog catalog)
    {
        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        foreach (LevelItem item in items)
        {
            var box = FloorBox.Of(item, catalog);
            min = Vector2.Min(min, box.Centre - box.Reach);
            max = Vector2.Max(max, box.Centre + box.Reach);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    // ---- Places

    /// <summary>One way of putting a set down: mirrored, then turned clockwise, then moved.</summary>
    private readonly struct Place
    {
        public readonly bool Mirrored;
        public readonly int Turns;
        public readonly Vector2 By;
        /// <summary>The wall it is against, in a set that goes along one.</summary>
        public readonly WallStretch? Wall;

        public Place(bool mirrored, int turns, Vector2 by, WallStretch? wall = null) => (Mirrored, Turns, By, Wall) = (mirrored, turns, by, wall);

        public LevelItem Put(LevelItem item, int id, int on)
        {
            Vector2 at = Mirrored ? new Vector2(-item.Position.x, item.Position.y) : item.Position;
            return new LevelItem
            {
                Id = id, On = on, CatalogId = item.CatalogId, Scale = item.Scale, Mirror = item.Mirror ^ Mirrored,
                Position = By + LevelGeometry.Turned(at, Turns * 90f), Yaw = Mathf.Repeat((Mirrored ? -item.Yaw : item.Yaw) + Turns * 90f, 360f),
            };
        }
    }

    // Stands a set in one of its places. When none will do, `why` is the reason of the one that came closest.
    private static bool Lay(Shape set, DressingPart part, bool wolves, LevelRoomFloor floor, System.Random dice, List<LevelItem> made, ref WallStretch? along, ref string why)
    {
        List<Place> places = PlacesFor(set.Box, part.Where, floor, dice);
        if (along is WallStretch one) places.RemoveAll(place => place.Wall is WallStretch wall && !wall.IsOnOneWallWith(one));
        if (places.Count == 0) why ??= part.Where == Spot.Doorway && floor.Ways.All(way => way.Opening == null) ? "there is no doorway to put them by" : LevelRoomFloor.NoRoom;
        int tries = Mathf.Min(Tries, places.Count);
        Shuffle(places, tries, dice);
        for (int i = 0; i < tries; i++)
        {
            var items = new List<LevelItem>();
            int first = -2 - made.Count;
            foreach (LevelItem item in set.Items)
                items.Add(places[i].Put(item, first - items.Count, item.On < 0 ? -1 : first - set.Items.FindIndex(under => under.Id == item.On)));
            foreach (LevelItem item in items) item.ForWolves = wolves;
            if (floor.Take(items, out string because))
            {
                made.AddRange(items);
                if (part.AlongOneWall) along ??= places[i].Wall;
                return true;
            }
            if (why == null || why == LevelRoomFloor.NoRoom) why = because;
        }
        return false;
    }

    private static List<Place> PlacesFor(Rect box, Spot where, LevelRoomFloor floor, System.Random dice)
    {
        var places = new List<Place>();
        // Every place either way round would be twice the work, and the dice choose anyway.
        bool mirrored = dice.Next(2) == 1;
        switch (where)
        {
            case Spot.Wall:
                foreach (WallStretch wall in floor.Stretches)
                {
                    Rect turned = Turned(box, mirrored, wall.Turns);
                    float length = wall.AlongX ? turned.width : turned.height;
                    // Its low end from one end of the wall to the other, on the quarter metre.
                    for (float from = LevelGeometry.ToMetres(wall.From); from + length <= LevelGeometry.ToMetres(wall.To) + 0.001f; from += LevelPlan.Tick)
                        places.Add(new Place(mirrored, wall.Turns, Against(wall, turned, from), wall));
                }
                break;

            case Spot.Corner:
                // Saved with its back to the south and its side to the west, so each mirroring has one turn for each corner.
                foreach (WallStretch back in floor.Stretches)
                    foreach (WallStretch side in floor.Stretches)
                    {
                        if (back.AlongX == side.AlongX || !Meet(back, side) || (back.Turns + 1 & 3) != side.Turns == !mirrored) continue;
                        Rect turned = Turned(box, mirrored, back.Turns);
                        places.Add(new Place(mirrored, back.Turns, Against(back, turned, side.Side > 0 ? side.Face : side.Face - (back.AlongX ? turned.width : turned.height))));
                    }
                break;

            case Spot.Doorway:
                foreach (WallStretch wall in floor.Stretches)
                    foreach (LevelOpening opening in floor.Ways.Select(way => way.Opening).Where(o => o != null && o.Kind != OpeningKind.Locked).Distinct())
                    {
                        if (opening.AlongX != wall.AlongX || opening.At != wall.At) continue;
                        bool above = wall.From == opening.To;
                        if (!above && wall.To != opening.From) continue;
                        // The end nearest the doorway is always the same one.
                        bool flip = above != (wall.Turns is 0 or 3);
                        Rect turned = Turned(box, flip, wall.Turns);
                        float length = wall.AlongX ? turned.width : turned.height;
                        for (int off = 0; off < 3; off++)
                            places.Add(new Place(flip, wall.Turns, Against(wall, turned,
                                above ? LevelGeometry.ToMetres(opening.To + off) : LevelGeometry.ToMetres(opening.From - off) - length)));
                    }
                break;

            case Spot.Middle:
                float furthest = floor.Cells.Max(cell => floor.ToWall(floor.MiddleOf(cell)));
                foreach (int cell in floor.Cells)
                {
                    Vector2 at = floor.MiddleOf(cell);
                    if (floor.ToWall(at) < furthest * 0.5f) continue;
                    int turns = dice.Next(4);
                    places.Add(new Place(mirrored, turns, at - Turned(box, mirrored, turns).center));
                }
                break;

            default: throw new ArgumentOutOfRangeException(nameof(where), where, "Nothing says where that is.");
        }
        return places;
    }

    // What moves a turned set so that its back is on the wall and its low end at that point along it.
    private static Vector2 Against(WallStretch wall, Rect turned, float from)
    {
        float across = wall.Side > 0 ? wall.Face - (wall.AlongX ? turned.yMin : turned.xMin) : wall.Face - (wall.AlongX ? turned.yMax : turned.xMax);
        return wall.AlongX ? new Vector2(from - turned.xMin, across) : new Vector2(across, from - turned.yMin);
    }

    // Whether two walls make a corner that the room is inside of, rather than one that juts into it.
    private static bool Meet(WallStretch a, WallStretch b) =>
        (a.Side > 0 ? b.From == a.At : b.To == a.At) && (b.Side > 0 ? a.From == b.At : a.To == b.At);

    private static Rect Turned(Rect box, bool mirrored, int turns)
    {
        if (mirrored) box = Rect.MinMaxRect(-box.xMax, box.yMin, -box.xMin, box.yMax);
        Vector2 a = LevelGeometry.Turned(box.min, turns * 90f), b = LevelGeometry.Turned(box.max, turns * 90f);
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    // Puts a random choice of that many first, in random order.
    private static void Shuffle<T>(List<T> list, int first, System.Random dice)
    {
        for (int i = 0; i < first; i++)
        {
            int j = dice.Next(i, list.Count);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
