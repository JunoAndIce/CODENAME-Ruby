using System.Collections.Generic;
using UnityEngine;

/// <summary>One way out of where Ruby vanished: where to stand to cover it, and which way it leads.</summary>
public readonly struct HuntRoute
{
    /// <summary>Where to stand: a reached spot at the edge of the ground she could have got to.</summary>
    public readonly Vector3 Spot;

    /// <summary>Flat unit vector from the vanish point to Spot: the way an officer covering it looks.</summary>
    public readonly Vector3 Outward;

    /// <summary>0 is the most likely way (the one she was heading, when she had a heading).</summary>
    public readonly int Rank;

    public HuntRoute(Vector3 spot, Vector3 outward, int rank)
    {
        Spot = spot;
        Outward = outward;
        Rank = rank;
    }
}

/// <summary>
/// The ways out of where Ruby vanished, worked out once from one fact (spec 2026-11-20-covering-the-ways-out).
/// Every hunter used to walk to the one guess everyone told the same thing shares, so a floor's worth of officers
/// piled onto a spot and circled it, and when she turned the guess was somewhere she never went. This floods once
/// from the vanish point out to Guess Distance and reads the flood's rim: walls cut it into pieces, so a doorway or
/// a corridor end is its own way out, and an open room's arc is cut into directions. The way she was heading comes
/// first, scored exactly as the guess is (TryPickAlongHeading), so the two can't disagree.
///
/// A plain record: the fight keeps one and HuntAssigner hands its routes out. It moves nobody. Built only from a
/// fact a member knows, so it adds no knowledge: it is where she could have got to, not where she is.
/// </summary>
public class HuntPlan
{
    private const float RimBand = 1.5f;       // reached ground this close to the flood's edge is where paths leave the area
    public const float RouteWidth = 3f;       // rim within this of a route is the same way out (HuntAssigner keeps holders by it too)
    private const int MaxRoutes = 6;
    private const float GroundSpacing = 1f;   // the reached ground kept for spreading out, thinned to about this apart
    private const float LateralWeight = 0.5f; // how much straying sideways from her heading costs, against distance along it

    // One flood at a time, collected before anything is scored. Static: plans are built one after another from
    // FightBoard, and the warn-once sets belong to "the hunt plan", whichever fight asked.
    private static readonly FloorReach Reach = new();
    private static readonly List<Vector3> ReachedPoints = new();
    private static readonly List<float> ReachedMetres = new();
    private static readonly List<int> RimOrder = new();
    private static readonly Dictionary<Vector2Int, int> CellIndex = new();
    private static readonly HashSet<Vector2Int> RimCells = new();
    private static readonly HashSet<Vector2Int> Visited = new();
    private static readonly Stack<Vector2Int> Frontier = new();
    private static readonly List<List<int>> Pieces = new();
    private static readonly HashSet<Vector2Int> Watched = new();
    private static readonly List<Vector3> KeptPoints = new();
    private static readonly List<float> KeptMetres = new();
    private const float VanishSeedRadius = 1.5f; // ground this close to V is hers whatever sees it: she was just there
    private const float LostSightWindow = 0.5f;  // a member who lost her this long before the fact's time was watching as she went
    private static readonly List<EnemyController> Watchers = new();

    private readonly List<HuntRoute> _routes = new();
    private readonly List<Vector3> _ground = new();

    private HuntPlan(Vector3 from, Vector3 heading, float factTime)
    {
        From = from;
        Heading = heading;
        FactTime = factTime;
    }

    /// <summary>Where she vanished (V): the fact's position.</summary>
    public Vector3 From { get; }

    /// <summary>Her heading as a flat unit vector, or zero when she had none (standing still, or only heard).</summary>
    public Vector3 Heading { get; }

    /// <summary>The fact's time, which with From names the fact this plan was made from.</summary>
    public float FactTime { get; }

    /// <summary>The ways out, most likely first, at most six.</summary>
    public IReadOnlyList<HuntRoute> Routes => _routes;

    /// <summary>The ground she could have reached, thinned to about a metre apart: where hunters past the routes spread.</summary>
    public IReadOnlyList<Vector3> Ground => _ground;


    /// <summary>True when the flood never reached Guess Distance: she vanished somewhere with no way on, and everyone spreads through it.</summary>
    public bool DeadEnd { get; private set; }

    /// <summary>
    /// Made from news of where she is now, not where she vanished (the user's pick B, 2026-11-26, spec 2026-11-26-converge):
    /// her gunshot or whip heard, a grab seen, or a mate who has her in sight. The routes are then ways in, not ways out:
    /// each hunter runs to theirs at Chase Speed and pushes on to From (AggroState.Converge), so they come at her from several
    /// sides instead of standing at the rim looking away from her.
    /// </summary>
    public bool Converge { get; private set; }

    /// <summary>
    /// Whether this plan was made from that fact. Position as well as time: two facts in one frame (a sighting and a
    /// mate's call-out) can share a time.
    /// </summary>
    public bool IsFrom(RubyFact fact) => fact.Time == FactTime && VelocityUtil.FlatDistance(fact.Position, From) <= 0.01f;

    /// <summary>
    /// The guess at where she went (EnemyAwareness.TryGetGuess) and the plan's first route. With a sight test, the
    /// nearest point along her heading, within the band ahead of her, that nobody sees: where she first dropped out of
    /// view, right behind the crate she ducked behind. Ground in their sight is where she can't be, and the furthest
    /// point ahead (the old rule alone) sent hunters past the crate to stand at the wall beyond it. Nothing hidden
    /// ahead means she got past the flood's reach, so the rule is then the furthest point along her heading, less half
    /// its sideways stray, and `hidden` is false for the caller to say so. Without a sight test, that rule alone.
    /// False when nothing lies ahead.
    /// </summary>
    public static bool TryPickAlongHeading(List<Vector3> points, Vector3 from, Vector3 direction, System.Predicate<Vector3> seen, out Vector3 best, out bool hidden)
    {
        best = from;
        hidden = false;
        if (seen != null)
        {
            // Nearest along first, so the sight rays stop at the first hidden point: the ahead band is the part the
            // furthest-point score counts as ahead (it scores above zero), not everything in front of her.
            Ahead.Clear();
            for (int i = 0; i < points.Count; i++)
            {
                Along(points[i], from, direction, out float along, out float lateral);
                if (along > 0f && along - LateralWeight * lateral > 0f) Ahead.Add(i);
            }
            Ahead.Sort((a, b) => AlongOf(points[a], from, direction).CompareTo(AlongOf(points[b], from, direction)));
            foreach (int i in Ahead)
            {
                if (seen(points[i])) continue;
                best = points[i];
                hidden = true;
                return true;
            }
        }

        bool found = false;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < points.Count; i++)
        {
            Along(points[i], from, direction, out float along, out float lateral);
            if (along <= 0f) continue;
            float score = along - LateralWeight * lateral;
            if (score <= bestScore) continue;
            bestScore = score;
            best = points[i];
            found = true;
        }
        return found;
    }

    private static readonly List<int> Ahead = new();

    private static void Along(Vector3 point, Vector3 from, Vector3 direction, out float along, out float lateral)
    {
        Vector3 offset = point - from;
        offset.y = 0f;
        along = Vector3.Dot(offset, direction);
        lateral = (offset - direction * along).magnitude;
    }

    private static float AlongOf(Vector3 point, Vector3 from, Vector3 direction)
    {
        Along(point, from, direction, out float along, out _);
        return along;
    }

    /// <summary>
    /// Floods once from the fact out to guessDistance path metres and works out the ways out. False, with nothing to
    /// hand out, when the fact is on no grid (a warning, once per context) or has no walkable ground round it (a log
    /// line): the hunters then hunt their own guess. With the previous plan given, its ways out that still have rim
    /// within a route's width are kept first, so a call-out that moves the vanish point a little doesn't swap which
    /// six openings are covered (and send their holders across the room).
    /// </summary>
    public static bool TryBuild(RubyFact fact, float guessDistance, Object logContext, out HuntPlan plan) => TryBuild(fact, guessDistance, null, false, null, logContext, out plan);

    public static bool TryBuild(RubyFact fact, float guessDistance, HuntPlan previous, Object logContext, out HuntPlan plan) => TryBuild(fact, guessDistance, previous, false, null, logContext, out plan);

    /// <summary>
    /// As above; converge marks a plan made from news of where she is now (Converge). The flood and the routes are the
    /// same. `eyes` are those whose sight rules ground out for the heading route (HidingPocket.CollectEyes): with none,
    /// it is the furthest point along her heading.
    /// </summary>
    public static bool TryBuild(RubyFact fact, float guessDistance, HuntPlan previous, bool converge, IReadOnlyList<EnemyController> eyes, Object logContext, out HuntPlan plan)
    {
        plan = null;
        Vector3 from = fact.Position;
        FloorReach.Status status = Reach.Begin(from, guessDistance);
        if (status == FloorReach.Status.NoGrid)
        {
            if (Reach.FirstNoGrid(logContext))
                Debug.LogWarning($"No hunt plan can be made from where Ruby vanished, {from}: it is on no PathGrid. The hunters each hunt their own guess.", logContext);
            return false;
        }
        if (status == FloorReach.Status.NoReach)
        {
            DebugLog.Info($"No hunt plan from where Ruby vanished, {from}: no walkable ground in reach there (tight behind something?). The hunters each hunt their own guess.", logContext);
            return false;
        }
        // Collected while the scratch field is ours, worked out after End: nothing may flood in between.
        ReachedPoints.Clear();
        ReachedMetres.Clear();
        Reach.Field.CollectReached(ReachedPoints, ReachedMetres);
        Reach.End("the hunt plan", logContext);

        Vector3 heading = fact.Velocity;
        heading.y = 0f;
        // The same threshold as the guess: slower than this she was standing still.
        heading = heading.magnitude < EnemyAwareness.MinHeadingSpeed ? Vector3.zero : heading.normalized;

        plan = new HuntPlan(from, heading, fact.Time) { Converge = converge };
        PathGrid grid = PathGrid.At(from);
        System.Predicate<Vector3> seen = HidingPocket.SightTest(eyes, from.y);
        // A converge plan's routes are ways in to where a mate sees her, so ground in sight is exactly where they go.
        System.Predicate<Vector3> watched = converge ? null : WatchedAsSheWent(eyes, fact.Time, from.y);
        if (watched != null) KeepUnwatched(grid, from, watched, logContext);
        else Watched.Clear();
        plan.FindRoutes(grid, guessDistance, previous, seen, logContext);
        plan.ThinGround();
        plan.Log(guessDistance, logContext);
        return true;
    }

    private void FindRoutes(PathGrid grid, float guessDistance, HuntPlan previous, System.Predicate<Vector3> seen, Object logContext)
    {
        FindRim(grid, guessDistance);
        DeadEnd = RimOrder.Count == 0;

        if (Heading != Vector3.zero && TryPickAlongHeading(ReachedPoints, From, Heading, seen, out Vector3 ahead, out bool hidden))
        {
            _routes.Add(new HuntRoute(ahead, OutwardTo(ahead), 0));
            if (!hidden)
                DebugLog.Info($"Hunt plan from {From}: {(seen == null ? "nobody's sight to judge by" : "every point ahead of her is in the fight's sight")}, so the heading route is the furthest point along her heading, {ahead}.", logContext);
        }

        // The last plan's ways out that are still open, in their old order: the rim point nearest each old spot,
        // within a route's width of it. The heading route is worked out afresh above.
        if (previous != null)
        {
            foreach (HuntRoute old in previous.Routes)
            {
                if (_routes.Count >= MaxRoutes) break;
                if (old.Rank == 0 && previous.Heading != Vector3.zero) continue;
                int nearest = -1;
                float best = RouteWidth;
                foreach (int i in RimOrder)
                {
                    float d = VelocityUtil.FlatDistance(ReachedPoints[i], old.Spot);
                    if (d >= best || NearRoute(ReachedPoints[i])) continue;
                    best = d;
                    nearest = i;
                }
                if (nearest >= 0) _routes.Add(new HuntRoute(ReachedPoints[nearest], OutwardTo(ReachedPoints[nearest]), _routes.Count));
            }
        }

        // Every opening gets a way out before any gets a second: ranked one by one, the open ground ahead of her took
        // all six and a room's other door got none. An opening's spot is its middle (the rim point nearest the
        // piece's centre: for an arc, its midpoint), and the openings are ranked along her heading, or with none by
        // size, the widest first. One already within a route's width of the heading route counts as covered.
        Pieces.Sort((a, b) => PieceRank(b).CompareTo(PieceRank(a)));
        foreach (List<int> piece in Pieces)
        {
            if (_routes.Count >= MaxRoutes) break;
            if (PieceCovered(piece)) continue;
            Vector3 middle = Middle(piece);
            _routes.Add(new HuntRoute(middle, OutwardTo(middle), _routes.Count));
        }

        // Then wide openings (an open room's arc) are cut into directions, most likely first: the best rim point not
        // within a route's width of one already taken becomes the next way out.
        Vector3 from = From;
        Vector3 heading = Heading;
        if (heading != Vector3.zero)
            RimOrder.Sort((a, b) => Vector3.Dot(Flat(ReachedPoints[b] - from).normalized, heading).CompareTo(Vector3.Dot(Flat(ReachedPoints[a] - from).normalized, heading)));
        else
            RimOrder.Sort((a, b) => VelocityUtil.FlatDistance(ReachedPoints[b], from).CompareTo(VelocityUtil.FlatDistance(ReachedPoints[a], from)));
        foreach (int i in RimOrder)
        {
            if (_routes.Count >= MaxRoutes) break;
            Vector3 point = ReachedPoints[i];
            if (NearRoute(point)) continue;
            _routes.Add(new HuntRoute(point, OutwardTo(point), _routes.Count));
        }
    }

    // The rim: reached ground near the flood's edge with walkable ground beyond it that the flood didn't reach, so
    // where it ran out of length and a path carries on out of the area. A room's far corner can lie as far along a
    // path and still lead nowhere; its neighbours are all reached or walls, so it isn't rim. Walls leave no rim, so
    // what's left falls into pieces at doorways and corridor ends, joined cell to cell into Pieces.
    private void FindRim(PathGrid grid, float guessDistance)
    {
        RimOrder.Clear();
        Pieces.Clear();
        CellIndex.Clear();
        for (int i = 0; i < ReachedPoints.Count; i++)
            if (grid.WorldToCell(ReachedPoints[i], out Vector2Int cell)) CellIndex[cell] = i;

        float rimFrom = guessDistance - RimBand;
        RimCells.Clear();
        foreach (KeyValuePair<Vector2Int, int> pair in CellIndex)
        {
            if (ReachedMetres[pair.Value] < rimFrom || !OpenBeyond(grid, pair.Key)) continue;
            RimCells.Add(pair.Key);
            RimOrder.Add(pair.Value);
        }

        // Pieces: rim cells joined through their eight neighbours.
        Visited.Clear();
        foreach (Vector2Int seed in RimCells)
        {
            if (!Visited.Add(seed)) continue;
            var piece = new List<int>();
            Frontier.Clear();
            Frontier.Push(seed);
            while (Frontier.Count > 0)
            {
                Vector2Int cell = Frontier.Pop();
                piece.Add(CellIndex[cell]);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        var next = new Vector2Int(cell.x + dx, cell.y + dz);
                        if (RimCells.Contains(next) && Visited.Add(next)) Frontier.Push(next);
                    }
            }
            Pieces.Add(piece);
        }
    }

    /// <summary>
    /// Cuts the reached ground down to what she could get to without crossing ground the fight's eyes see: walked out
    /// from V cell to cell, stopping at each watched cell (the user's pick, 2026-12-14). Without it the flood ran out of
    /// a walled-off office, back through the doorway the chasers were watching, and its "ways out" were the hall's exits
    /// behind them: nobody went into the office, and the one who held its door found nobody and gave up (play-test
    /// 2026-12-14, Office 5). Watched cells are kept in Watched so the rim doesn't read them as open ground beyond.
    /// Ground within VanishSeedRadius of V always counts: she was just seen there. Raycasts only along the walk's front,
    /// so ground behind a watched doorway is never asked.
    /// </summary>
    /// <summary>
    /// Whether a floor point was in sight of a member as she went: from where each member's eye was when they lost her
    /// (EnemyVision.LostSightEye), and only those who lost her within LostSightWindow of the fact, in their view as they
    /// faced then (EnemyVision.SawFromLostSight: the close circle, or the cone out to View Range).
    /// Not where they stand now: the plan is made after the call-out, when the chasers have run up to the corner, and
    /// from there they saw the ground she had already run through. Judged that way the cut took 46 to 98% of the reached
    /// ground and left one way out on the vanish point itself, which the nearest hunter reached at once and gave up at
    /// (play-test 2026-12-14). Null when nobody lost her then: nothing was watched, so nothing is cut.
    /// </summary>
    private static System.Predicate<Vector3> WatchedAsSheWent(IReadOnlyList<EnemyController> eyes, float factTime, float height)
    {
        Watchers.Clear();
        if (eyes != null)
            for (int i = 0; i < eyes.Count; i++)
                if (eyes[i] != null && eyes[i].Vision.LostSightAt >= factTime - LostSightWindow) Watchers.Add(eyes[i]);
        if (Watchers.Count == 0) return null;
        return point =>
        {
            point.y = height;
            for (int i = 0; i < Watchers.Count; i++)
            {
                EnemyController member = Watchers[i];
                Vector3 eye = member.Vision.LostSightEye;
                if (!member.Vision.SawFromLostSight(point)) continue;
                if (member.Vision.HasClearSightFrom(eye, point, null)) return true;
            }
            return false;
        };
    }

    private static void KeepUnwatched(PathGrid grid, Vector3 from, System.Predicate<Vector3> seen, Object logContext)
    {
        Watched.Clear();
        CellIndex.Clear();
        for (int i = 0; i < ReachedPoints.Count; i++)
            if (grid.WorldToCell(ReachedPoints[i], out Vector2Int cell)) CellIndex[cell] = i;

        Visited.Clear();
        Frontier.Clear();
        foreach (KeyValuePair<Vector2Int, int> pair in CellIndex)
            if (VelocityUtil.FlatDistance(ReachedPoints[pair.Value], from) <= VanishSeedRadius && Visited.Add(pair.Key))
                Frontier.Push(pair.Key);
        if (Frontier.Count == 0) return;

        while (Frontier.Count > 0)
        {
            Vector2Int cell = Frontier.Pop();
            foreach (Vector2Int step in PathGrid.Steps)
            {
                Vector2Int next = cell + step;
                if (Visited.Contains(next) || Watched.Contains(next) || !CellIndex.TryGetValue(next, out int i)) continue;
                if (seen(ReachedPoints[i]))
                {
                    Watched.Add(next);
                    continue;
                }
                Visited.Add(next);
                Frontier.Push(next);
            }
        }
        if (Watched.Count == 0) return;

        int before = ReachedPoints.Count;
        KeptPoints.Clear();
        KeptMetres.Clear();
        for (int i = 0; i < ReachedPoints.Count; i++)
        {
            if (!grid.WorldToCell(ReachedPoints[i], out Vector2Int cell) || !Visited.Contains(cell)) continue;
            KeptPoints.Add(ReachedPoints[i]);
            KeptMetres.Add(ReachedMetres[i]);
        }
        ReachedPoints.Clear();
        ReachedPoints.AddRange(KeptPoints);
        ReachedMetres.Clear();
        ReachedMetres.AddRange(KeptMetres);
        DebugLog.Info($"Hunt plan from {from}: {before - ReachedPoints.Count} of {before} reached cell(s) lie past ground the fight sees ({Watched.Count} watched cell(s), by {Watchers.Count} who lost her then, from where they stood): she'd have been seen going that way, so they're no way out.", logContext);
    }

    private static bool OpenBeyond(PathGrid grid, Vector2Int cell)
    {
        foreach (Vector2Int step in PathGrid.Steps)
        {
            Vector2Int next = cell + step;
            if (!CellIndex.ContainsKey(next) && !Watched.Contains(next) && grid.IsWalkable(next, PropRule.Careful)) return true;
        }
        return false;
    }

    private float PieceRank(List<int> piece)
    {
        if (Heading == Vector3.zero) return piece.Count;
        return Vector3.Dot(Flat(Middle(piece) - From).normalized, Heading);
    }

    private bool PieceCovered(List<int> piece)
    {
        foreach (int i in piece)
            if (NearRoute(ReachedPoints[i])) return true;
        return false;
    }

    private static Vector3 Middle(List<int> piece)
    {
        Vector3 centre = Vector3.zero;
        foreach (int i in piece) centre += ReachedPoints[i];
        centre /= piece.Count;
        Vector3 middle = ReachedPoints[piece[0]];
        float best = float.MaxValue;
        foreach (int i in piece)
        {
            float d = VelocityUtil.FlatDistance(ReachedPoints[i], centre);
            if (d >= best) continue;
            best = d;
            middle = ReachedPoints[i];
        }
        return middle;
    }

    private bool NearRoute(Vector3 point)
    {
        foreach (HuntRoute route in _routes)
            if (VelocityUtil.FlatDistance(route.Spot, point) < RouteWidth) return true;
        return false;
    }

    // Nearest the vanish point first, so the kept points fill out from where she was.
    private void ThinGround()
    {
        RimOrder.Clear();
        for (int i = 0; i < ReachedPoints.Count; i++) RimOrder.Add(i);
        RimOrder.Sort((a, b) => ReachedMetres[a].CompareTo(ReachedMetres[b]));
        foreach (int i in RimOrder)
        {
            Vector3 point = ReachedPoints[i];
            bool crowded = false;
            foreach (Vector3 kept in _ground)
            {
                if (VelocityUtil.FlatDistance(kept, point) >= GroundSpacing) continue;
                crowded = true;
                break;
            }
            if (crowded) continue;
            _ground.Add(point);
        }
    }

    private void Log(float guessDistance, Object logContext)
    {
        if (DeadEnd)
            DebugLog.Info($"Ruby vanished into a dead end: no way out within {guessDistance:0.#} m of {From}; everyone hunting spreads through it{(_routes.Count > 0 ? ", but for one on the way she was heading" : "")}.", logContext);
#if RUBY_DEBUG_LOGS
        var routes = new System.Text.StringBuilder();
        foreach (HuntRoute route in _routes) routes.Append($" {route.Rank}:{route.Spot}");
        DebugLog.Info($"{(Converge ? "Converge plan on where Ruby is" : "Hunt plan from")} {From} ({(Heading == Vector3.zero ? "no heading" : $"heading {Heading}")}): {_routes.Count} way(s) {(Converge ? "in" : "out")}{routes}; {_ground.Count} spread point(s).", logContext);
#endif
    }

    // From the vanish point to a spot, flat. A spot on the vanish point itself has no direction of its own: it looks
    // the way she was heading, or straight ahead with no heading.
    public Vector3 OutwardTo(Vector3 spot)
    {
        Vector3 outward = Flat(spot - From);
        if (outward.sqrMagnitude > 0.0001f) return outward.normalized;
        return Heading != Vector3.zero ? Heading : Vector3.forward;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }
}
