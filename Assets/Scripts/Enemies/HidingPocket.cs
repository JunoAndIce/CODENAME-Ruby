using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One way out of Ruby's hiding place: a pocket cell she could step out of it from. Watched when a watching member
/// (EnemyCover.Watching) has a clear line to it or to the ground it opens onto, so her leaving through it would be
/// seen. An exit cell is hidden by definition (it is part of the pocket), so a line to the cell alone would leave
/// every exit unwatched, even one bordering ground an officer is staring at.
/// </summary>
public struct PocketExit
{
    /// <summary>The pocket cell, on the floor.</summary>
    public Vector3 Cell;

    /// <summary>
    /// The hidden ground runs on past Pocket Reach here (a walkable cell beside it the flood didn't reach): behind a
    /// lone crate the shadow carries on, and nobody watches it until an officer moves to see it. Her way to slip off.
    /// </summary>
    public bool PastReach;

    /// <summary>
    /// The first watching member with a clear line to the ground it opens onto, or null. Only the overlay reads it, so
    /// it is worked out when the overlay asks (HidingPocket.WatchExits), never in a refresh.
    /// </summary>
    public EnemyController Watcher;

    public bool Watched => Watcher != null;

    public PocketExit(Vector3 cell, bool pastReach)
    {
        Cell = cell;
        PastReach = pastReach;
        Watcher = null;
    }
}

/// <summary>
/// Where Ruby went to ground behind cover in a fight's sight (spec 2026-11-25-crate-fight, "Her hiding place"): of
/// the ground within Pocket Reach (path metres) of where she vanished, what no member can see right now. Ducking
/// behind a crate a metre from an officer used to read exactly like running round a corner: gone after the glimpse
/// grace, the ways out covered, a search 4 s later. Now the fight holds this place instead, and its members know only
/// the place, never her live position.
///
/// A plain record the fight keeps, like HuntPlan; it moves nobody. Flooded once from one fact (collected, ended,
/// then worked out), and that ground is kept: each refresh re-tests sight over all of it, not only what was hidden at
/// the start, because officers move (a throw, a fall, a walk) and ground they saw becomes hidden. Kept to the cells
/// hidden when it was made, the pocket was "found empty" while she stood a step round the crate on ground that had
/// gone out of their sight since. Refreshed from FightBoard's advance (Intel runs first), never a state's Tick, so the
/// table's LostPlayer reads a result from this frame. Cells and exits are floor points (where she could stand);
/// sight and aim use them raised to the height of her root when she vanished, which is what sight of her aims at.
/// </summary>
public class HidingPocket
{
    // The spec's budget: the whole pocket is re-tested at most this often, or at once when who is watching changes.
    // Every cell every frame is a few hundred rays per officer per frame.
    private const float RefreshInterval = 0.2f;
    private const int StandSearch = 3;    // cells round a point WasHiddenAt looks for the pocket's ground: she presses closer to a crate than a body's clearance

    // One flood at a time, collected before anything is worked out. Static: pockets are built one after another from
    // FightBoard, and refreshes run one after another too.
    private static readonly FloorReach Reach = new();
    private static readonly List<Vector3> ReachedPoints = new();
    private static readonly List<float> ReachedMetres = new();
    private static readonly HashSet<int> Joined = new();
    private static readonly Stack<int> Frontier = new();
    private static readonly List<EnemyController> Eyes = new();

    // The flood's ground, kept: every walkable cell within reach of the start, on the floor.
    private PathGrid _grid;
    private readonly List<Vector3> _ground = new();
    private readonly List<Vector2Int> _groundCell = new();
    private readonly Dictionary<Vector2Int, int> _groundIndex = new();
    private readonly List<float> _groundMetres = new();   // path metres from the start to each ground cell
    private bool[] _hidden;               // per ground cell, as of the last test
    private EnemyController[] _seer;      // per ground cell, the first who saw it at the last test: asked first next time

    // The ground that was hidden when the hold began, plus whatever each re-flood of it found hidden then (ContinueHold):
    // what officer cover judges its sight against.
    private readonly List<Vector3> _holdCells = new();
    // Where she ducked down: this pocket's V, then the V of each earlier pocket of the same hold (ContinueHold), for Near.
    private readonly List<Vector3> _vanishes = new();

    private readonly List<Vector3> _cells = new();
    private readonly List<PocketExit> _exits = new();
    private readonly List<Vector3> _exitOpens = new();   // per exit past reach, the unreached ground it opens onto (else unused)
    private bool _exitsWatched;                          // WatchExits has run since the last Recompute
    // The past-reach edge of the hidden ground joined to where she vanished, as it was made: what "ran on" reads.
    // Other hidden ground in reach (behind another prop) isn't where her heading took her.
    private readonly List<Vector3> _runOnCells = new();
    private readonly List<EnemyController> _watchers = new();   // who was watching at the last refresh
    private readonly float _reach;
    private float _nextRefresh;
    private static int _nextHoldId;

    private HidingPocket(RubyFact fact, Vector3 origin, float reach)
    {
        Fact = fact;
        Origin = origin;
        _reach = reach;
        HoldSince = fact.Time;
        HoldId = ++_nextHoldId;
        _vanishes.Add(fact.Position);
    }

    /// <summary>The sighting she vanished from: its position is where she went down (V).</summary>
    public RubyFact Fact { get; }

    /// <summary>
    /// The time of the fact the fight's hold began from: this pocket's own, or, re-flooded near an earlier one (she
    /// popped out and ducked back), carried over from it, so one hold keeps one start however often it moves.
    /// </summary>
    public float HoldSince { get; private set; }

    /// <summary>
    /// This pocket replaces one held just before it near the same place (Fight.SetPocket, a re-flood): the hold goes
    /// on, so it keeps the earlier one's start.
    /// </summary>
    public void ContinueHold(HidingPocket previous)
    {
        HoldSince = Mathf.Min(HoldSince, previous.HoldSince);
        HoldId = previous.HoldId;

        // Where she ducked down carries over as HoldSince does: Near counts every place of this hold, so a holder still on an
        // earlier V's fact after a re-flood stays a holder.
        for (int i = 0; i < previous._vanishes.Count; i++)
            _vanishes.Add(previous._vanishes[i]);

        // The hold's ground carries over: this build's cells come from the eyes of the moment, officers already in cover
        // included, so everything they see is missing from it, and their cover would fail a sight test against it as it
        // did against the live exits. Union, skipping a cell both have.
        for (int i = 0; i < previous._holdCells.Count; i++)
        {
            bool known = false;
            for (int j = 0; j < _holdCells.Count && !known; j++)
                known = VelocityUtil.FlatDistance(_holdCells[j], previous._holdCells[i]) < 0.01f;
            if (!known) _holdCells.Add(previous._holdCells[i]);
        }
    }

    /// <summary>
    /// Which hold this pocket belongs to: its own, or, re-flooded, the one it continues. An officer acting on the hold
    /// in their own time (EnemyCover) reads a re-flood as the same hold, not a change to react to: nobody pauses or
    /// leaves their place for a pocket that only moved.
    /// </summary>
    public int HoldId { get; private set; }

    /// <summary>Where the flood started: V, or the nearest ground a member can reach when V is blocked on the grid.</summary>
    public Vector3 Origin { get; }

    /// <summary>
    /// The middle of the hidden ground she went into, at the height of her root when she vanished: where a holder
    /// aims. Of the cells hidden now, those joined (eight neighbours) to the hidden cell nearest where she vanished
    /// along the floor, worked out at each refresh, as the "ran on" test joins at the build. Not all the hidden ground:
    /// a second patch in reach (a doorway round the corner, the lee of another prop) pulled the middle between them,
    /// onto seen ground or into the crate, and every patch that flipped as officers moved jumped the aim. Kept where it
    /// was when nothing is hidden (the pocket is empty, and its holders are on their way to search).
    /// </summary>
    public Vector3 Centre { get; private set; }

    /// <summary>
    /// The cells that were hidden when the hold began, on the floor, plus those each re-flood of the hold found hidden
    /// (ContinueHold): fixed for the hold's life, unlike Cells and Exits, which follow what the watchers see now. A new
    /// hold (a new place) starts fresh. Officer cover judges what it sees against these: a spot seen into from is what
    /// makes cells seen, so against the live set a spot that sees the pocket would shrink it out from under itself and
    /// fail the same test next refresh, and a re-flood's own build, made with officers already in cover, leaves out
    /// everything they see.
    /// </summary>
    public IReadOnlyList<Vector3> HoldCells => _holdCells;

    /// <summary>The ground within reach that no member sees right now (as of the last Refresh), on the floor.</summary>
    public IReadOnlyList<Vector3> Cells => _cells;

    /// <summary>
    /// Of those, the cells beside ground a member sees, and those where the hidden ground runs on past reach. Their
    /// watchers are the overlay's: call WatchExits first to have them.
    /// </summary>
    public IReadOnlyList<PocketExit> Exits => _exits;

    /// <summary>After Refresh: no ground within reach is hidden from the watching members. She isn't in a cell anyone sees, so the pocket is empty.</summary>
    public bool SeenWhole { get; private set; }

    /// <summary>She was moving when she vanished: at least the speed the hunt follows a heading from.</summary>
    public bool Moving => VanishSpeed >= EnemyAwareness.MinHeadingSpeed;

    /// <summary>Her flat speed when she vanished, from the fact's heading.</summary>
    public float VanishSpeed => new Vector3(Fact.Velocity.x, 0f, Fact.Velocity.z).magnitude;

    /// <summary>
    /// Whether this pocket was made from that fact. Position as well as time, as HuntPlan.IsFrom: two facts in one
    /// frame (a sighting and a mate's call-out) can share a time.
    /// </summary>
    public bool IsFrom(RubyFact fact) => fact.Time == Fact.Time && VelocityUtil.FlatDistance(fact.Position, Fact.Position) <= 0.01f;

    /// <summary>
    /// Whether they know Ruby went down here: their newest fact about her is the one it was made from (they saw her
    /// vanish, or heard the call-out or the pool: no psychic knowledge), or any fact of any kind within reach of where she went down no
    /// older than the start of this hold (HoldSince). Any kind, not only their own sighting: a holder who only heard
    /// the pop-out called out would otherwise drop the hold, leave cover and shuffle for a glimpse a mate had, which
    /// the spec's pop-out rule forbids. From the hold's start, not this pocket's fact: a re-flood moves the pocket to
    /// her new V, and a holder beyond speech range, still on the old V's fact until the pool publishes (up to an Intel
    /// Interval), would otherwise drop out of cover every time it moved. A told or pooled fact near the pocket is
    /// still only what they know.
    /// </summary>
    public bool KnownBy(EnemyController who)
    {
        if (who == null || !who.Awareness.TryGetNewestRedFact(out RubyFact fact)) return false;
        if (IsFrom(fact)) return true;
        return fact.Time >= HoldSince && Near(fact.Position, _reach);
    }

    /// <summary>
    /// Whether a point lies within reach, measured flat, of where she ducked down: this pocket's V, or the V of an earlier
    /// pocket of the same hold (each re-flood ContinueHold joined carries its own). Not of the hidden ground: that grows
    /// with the watch and with the size of the crate (up to some 6 m from V at a 3 m reach), so "in it" reached metres into
    /// the open, and she counted as popped out but still in the pocket while standing in plain sight, which restarts Hold
    /// Time and kept the hold going for good. The earlier Vs count because a holder still on an earlier V's fact after a
    /// re-flood (KnownBy) would otherwise drop out of cover.
    /// </summary>
    public bool Near(Vector3 point, float reach)
    {
        for (int i = 0; i < _vanishes.Count; i++)
            if (VelocityUtil.FlatDistance(_vanishes[i], point) <= reach) return true;
        return false;
    }

    /// <summary>
    /// Whether the ground she stands on at point was hidden from every watcher at the last test (Refresh, or the build): the
    /// pocket's ground cell nearest point within StandSearch cells. Seen there means an officer's new angle found her (her hiding
    /// place is exposed); on ground already seen, she stepped out of it. Ruby pressed against a crate stands closer to it than an
    /// officer's clearance, off the walkable ground the flood kept, hence the search. False, with nothing in hidden, when no
    /// ground cell of the pocket lies that near (off the grid, or up on something): the caller can't tell and says so.
    /// </summary>
    public bool WasHiddenAt(Vector3 point, out bool hidden)
    {
        hidden = false;
        if (_grid == null || !_grid.WorldToCell(point, out Vector2Int at)) return false;
        int best = -1;
        float bestDistance = float.PositiveInfinity;
        for (int dx = -StandSearch; dx <= StandSearch; dx++)
            for (int dz = -StandSearch; dz <= StandSearch; dz++)
            {
                if (!_groundIndex.TryGetValue(new Vector2Int(at.x + dx, at.y + dz), out int i)) continue;
                float d = VelocityUtil.FlatDistance(_ground[i], point);
                if (d >= bestDistance) continue;
                bestDistance = d;
                best = i;
            }
        if (best < 0) return false;
        hidden = _hidden[best];
        return true;
    }

    /// <summary>
    /// Floods from where she vanished out to reach path metres, keeps that ground, and works out what of it is hidden.
    /// False, with a warning naming the case, when it can't be held: V on no grid or off the fight's floor (floors are
    /// fought apart), no ground in reach, or nothing hidden in reach (nowhere near for her to be). A V that is blocked
    /// on the grid (tight against a wall) floods from the nearest ground a member can reach, and says so.
    /// </summary>
    public static bool TryBuild(RubyFact vanish, Fight fight, float reach, Intel intel, out HidingPocket pocket)
    {
        pocket = null;
        Vector3 v = vanish.Position;
        PathGrid grid = PathGrid.At(v);
        if (grid == null)
        {
            Debug.LogWarning($"{fight} can't hold where Ruby went down, {v}: it is on no PathGrid. They cover the ways out instead.", intel);
            return false;
        }
        if (grid != fight.Floor)
        {
            Debug.LogWarning($"{fight} can't hold where Ruby went down, {v}: it is on {grid.name}, not the fight's floor ({(fight.Floor != null ? fight.Floor.name : "none")}). Floors are fought apart, so they cover the ways out instead.", intel);
            return false;
        }

        CollectEyes(fight.Members, false);
        // With nobody to see, every cell counts as hidden and the pocket means nothing: a hold of it froze a provoked
        // officer, the fight's only member, for the whole Hold Time. FightBoard leaves such fights out before asking.
        if (Eyes.Count == 0)
        {
            Debug.LogWarning($"{fight} can't hold where Ruby went down, {v}: nobody in it can see (none in Aggro who isn't provoked and still blind to her), so nothing is hidden from anyone. They cover the ways out instead.", intel);
            return false;
        }

        // Her cell can be blocked on the grid (her body against a wall, where no officer fits): flooding from it would
        // snap somewhere arbitrary or reach nothing. As AggroState.Exit does for a search, the nearest ground a member
        // can reach stands in for it. Asked before the flood: it floods the member's own field, not the scratch one.
        Vector3 origin = v;
        if (grid.WorldToCell(v, out Vector2Int vCell) && !grid.IsWalkable(vCell, PropRule.Careful))
        {
            EnemyController asker = Nearest(Eyes, v);
            if (asker == null || !asker.Navigator.TryNearestReachable(v, out Vector3 reachable))
            {
                Debug.LogWarning($"{fight} can't hold where Ruby went down, {v}: it is blocked on the grid (tight against something) and {(asker == null ? "no member in Aggro is left to reach ground near it" : $"{asker.name} can reach no ground near it")}. They cover the ways out instead.", intel);
                return false;
            }
            origin = reachable;
            DebugLog.Info($"Ruby went down at {v}, blocked on the grid (tight against something): the pocket floods from {origin}, the nearest ground {asker.name} can reach.", intel);
        }

        FloorReach.Status status = Reach.Begin(origin, reach);
        if (status != FloorReach.Status.Reached)
        {
            Debug.LogWarning($"{fight} can't hold where Ruby went down, {v}: {(status == FloorReach.Status.NoGrid ? $"the flood's start, {origin}, is on no PathGrid" : $"no walkable ground is within reach of {origin}")}. They cover the ways out instead.", intel);
            return false;
        }
        // Collected while the scratch field is ours, worked out after End: nothing may flood in between.
        ReachedPoints.Clear();
        ReachedMetres.Clear();
        Reach.Field.CollectReached(ReachedPoints, ReachedMetres);
        Reach.End("the hiding pocket", intel);

        var built = new HidingPocket(vanish, origin, reach);
        built.KeepGround(grid);
        built.TestSight(Eyes, false);

        int seed = built.NearestHidden();
        if (seed < 0)
        {
            Debug.LogWarning($"{fight} can't hold where Ruby went down, {v}: every cell within {reach:0.#} m of it is in some member's sight, so there is nowhere near for her to be. They cover the ways out instead.", intel);
            return false;
        }
        for (int i = 0; i < built._ground.Count; i++)
            if (built._hidden[i]) built._holdCells.Add(built._ground[i]);
        built.FindRunOn(seed);
        built.Recompute();
        // The build was a full test with the members' eyes: it stands as the first refresh while the same eyes watch.
        built._watchers.AddRange(Eyes);
        built._nextRefresh = Time.time + RefreshInterval;

        pocket = built;
        DebugLog.Info($"{fight}'s pocket where Ruby went down, {v}: {built._cells.Count} of {built._ground.Count} cell(s) within {reach:0.#} m hidden, {built._exits.Count} exit(s), {built._runOnCells.Count} where the hidden ground she went into runs on past reach.", intel);
        // Whether she can slip out where officers can't follow, for the play-test of a pocket held while she had gone. Compiles away with the line.
        DebugLog.Info($"{fight}'s pocket where Ruby went down, {v}, at her width: {built.DescribeRubyWays(Nearest(Eyes, v))}.", intel);
        return true;
    }

    private void KeepGround(PathGrid grid)
    {
        _grid = grid;
        for (int i = 0; i < ReachedPoints.Count; i++)
        {
            if (!grid.WorldToCell(ReachedPoints[i], out Vector2Int cell) || _groundIndex.ContainsKey(cell)) continue;
            _groundIndex[cell] = _ground.Count;
            _ground.Add(ReachedPoints[i]);
            _groundCell.Add(cell);
            _groundMetres.Add(ReachedMetres[i]);
        }
        _hidden = new bool[_ground.Count];
        _seer = new EnemyController[_ground.Count];
    }

    // V is where she was last seen, so at a crate's edge its own cell is often still in view: the hidden ground she
    // went into is what lies nearest it along the floor, which is V's own cell whenever that is hidden. -1: none is.
    private int NearestHidden()
    {
        int seed = -1;
        for (int i = 0; i < _ground.Count; i++)
            if (_hidden[i] && (seed < 0 || _groundMetres[i] < _groundMetres[seed])) seed = i;
        return seed;
    }

    // The hidden ground joined to the seed through eight neighbours, into the static Joined.
    private void JoinHidden(int seed)
    {
        Joined.Clear();
        Frontier.Clear();
        Joined.Add(seed);
        Frontier.Push(seed);
        while (Frontier.Count > 0)
        {
            Vector2Int cell = _groundCell[Frontier.Pop()];
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    if (_groundIndex.TryGetValue(new Vector2Int(cell.x + dx, cell.y + dz), out int j) && _hidden[j] && Joined.Add(j))
                        Frontier.Push(j);
                }
        }
    }

    // Of the hidden ground joined to the seed, the cells beside walkable ground the flood never reached: where the
    // ground she went into runs on past reach, for RanOn.
    private void FindRunOn(int seed)
    {
        JoinHidden(seed);
        foreach (int i in Joined)
        {
            Vector2Int cell = _groundCell[i];
            bool runsOn = false;
            for (int dx = -1; dx <= 1 && !runsOn; dx++)
                for (int dz = -1; dz <= 1 && !runsOn; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var next = new Vector2Int(cell.x + dx, cell.y + dz);
                    if (!_groundIndex.ContainsKey(next) && _grid.IsWalkable(next, PropRule.Careful)) runsOn = true;
                }
            if (runsOn) _runOnCells.Add(_ground[i]);
        }
    }

    /// <summary>
    /// Whether she ran on rather than hid (spec, "Hid, or ran on"): she was moving when she vanished and her heading at
    /// V leads into hidden ground that runs on past reach, a past-reach edge cell of the ground she went into within
    /// runOnAngle of it as seen from V. Holding then froze officers on a wall corner she had sprinted past. Gives that
    /// cell and its angle, for the log. Stopped, or heading into the closed part of the pocket (a crate against a
    /// wall), she hid.
    /// </summary>
    public bool RanOn(float runOnAngle, out Vector3 through, out float angle)
    {
        through = default;
        angle = float.PositiveInfinity;
        if (!Moving) return false;
        Vector3 heading = Fact.Velocity;
        heading.y = 0f;

        bool found = false;
        foreach (Vector3 cell in _runOnCells)
        {
            Vector3 toCell = cell - Fact.Position;
            toCell.y = 0f;
            if (toCell.sqrMagnitude < 0.0001f) continue;   // on V itself: no direction to compare
            float a = Vector3.Angle(heading, toCell);
            if (a > runOnAngle || a >= angle) continue;
            angle = a;
            through = cell;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// Re-tests sight over all the ground within reach from the members who are watching (EnemyCover.Watching), a cell
    /// counting as seen only in the watcher's view cone as well as in clear line (EnemyVision.InCone), each
    /// cell stopping at its first watcher (the one who saw it last time is asked first). The cells nobody sees are the
    /// pocket now: Cells, Exits and Centre follow them, and SeenWhole is true when none is left. At most every 0.2 s,
    /// or at once when who is watching changed since the last refresh. Exit watchers aren't worked out here: only the
    /// overlay reads them (WatchExits).
    /// </summary>
    public void Refresh(IReadOnlyList<EnemyController> members)
    {
        CollectEyes(members, true);
        if (SameWatchers() && Time.time < _nextRefresh) return;
        _nextRefresh = Time.time + RefreshInterval;
        _watchers.Clear();
        _watchers.AddRange(Eyes);
        TestSight(Eyes, true);
        Recompute();
    }

    // Each ground cell's first seer among the eyes, or none: hidden. A refresh asks for the cone as well as the line
    // (inCone): an officer who has turned away sees nothing behind them, so what they face is all they watch. The build
    // doesn't: it judges where she was while the fight had eyes on her, which all-round Aggro sight made.
    private void TestSight(List<EnemyController> eyes, bool inCone)
    {
        float height = Fact.Position.y;
        for (int i = 0; i < _ground.Count; i++)
        {
            Vector3 point = Raise(_ground[i], height);
            EnemyController last = _seer[i];
            EnemyController seer = null;
            // The last seer usually still sees it: a seen cell costs one ray, not one per member.
            if (last != null && eyes.Contains(last) && Sees(last, point, inCone)) seer = last;
            else TrySeen(eyes, point, last, inCone, out seer);
            _seer[i] = seer;
            _hidden[i] = seer == null;
        }
    }

    // The pocket from the hidden ground: its cells, its exits, and its centre. A border exit's watcher is whoever sees
    // the ground it opens onto, found in the test, so free; a past-reach exit's costs rays, and only the overlay reads
    // it, so it waits for WatchExits.
    private void Recompute()
    {
        float height = Fact.Position.y;
        _cells.Clear();
        _exits.Clear();
        _exitOpens.Clear();
        _exitsWatched = false;
        for (int i = 0; i < _ground.Count; i++)
        {
            if (!_hidden[i]) continue;
            _cells.Add(_ground[i]);

            Vector2Int cell = _groundCell[i];
            int seen = -1;
            bool runsOn = false;
            Vector2Int open = default;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var next = new Vector2Int(cell.x + dx, cell.y + dz);
                    if (_groundIndex.TryGetValue(next, out int j))
                    {
                        if (!_hidden[j] && seen < 0) seen = j;
                    }
                    else if (!runsOn && _grid.IsWalkable(next, PropRule.Careful))
                    {
                        runsOn = true;
                        open = next;
                    }
                }
            if (!runsOn && seen < 0) continue;

            var exit = new PocketExit(_ground[i], runsOn);
            if (!runsOn) exit.Watcher = _seer[seen];
            _exits.Add(exit);
            _exitOpens.Add(runsOn ? Raise(_grid.StandPoint(open, PropRule.Careful), height) : default);
        }
        SeenWhole = _cells.Count == 0;

        int seed = NearestHidden();
        if (seed < 0) return;
        JoinHidden(seed);
        Vector3 sum = Vector3.zero;
        foreach (int i in Joined) sum += _ground[i];
        Vector3 centre = sum / Joined.Count;
        centre.y = height;
        Centre = centre;
    }

    /// <summary>
    /// Works out who watches each way out past reach, from the members watching at the last refresh: rays, so only when
    /// the overlay draws (Intel's gizmo), at most once per refresh, and never in a build without it.
    /// </summary>
    public void WatchExits()
    {
        if (_exitsWatched) return;
        _exitsWatched = true;
        for (int k = 0; k < _exits.Count; k++)
        {
            PocketExit exit = _exits[k];
            if (!exit.PastReach) continue;
            TrySeen(_watchers, _exitOpens[k], null, true, out exit.Watcher);
            _exits[k] = exit;
        }
    }

    // A change in who is watching re-tests at once: waiting out the budget would show a stale watch for a fifth of a
    // second after a mate looked away or joined.
    private bool SameWatchers()
    {
        if (Eyes.Count != _watchers.Count) return false;
        for (int i = 0; i < Eyes.Count; i++)
            if (!_watchers.Contains(Eyes[i])) return false;
        return true;
    }

    // Who can see into the pocket: members alive and in Aggro (a member rearming, grabbed or down has their eyes
    // elsewhere), not provoked and still blind to her (the rule contact uses: StillProvokedUnseen, so one who counts no
    // contact with her doesn't count her hiding place seen either), and for a refresh only those watching.
    private static void CollectEyes(IReadOnlyList<EnemyController> members, bool watchingOnly) => CollectEyes(members, watchingOnly, Eyes);

    /// <summary>
    /// The members whose sight says where Ruby can't be, into `into` (cleared first): the pocket's eyes, and the guess's
    /// at where she went (HuntPlan.TryPickAlongHeading), so the two agree on who sees what.
    /// </summary>
    public static void CollectEyes(IReadOnlyList<EnemyController> members, bool watchingOnly, List<EnemyController> into)
    {
        into.Clear();
        for (int i = 0; i < members.Count; i++)
        {
            EnemyController member = members[i];
            if (member == null || member.Health.IsDead || member.CurrentState is not AggroState) continue;
            if (member.Vision.StillProvokedUnseen()) continue;
            if (watchingOnly && !member.Cover.Watching) continue;
            into.Add(member);
        }
    }

    /// <summary>
    /// Whether any of the eyes has a clear line to a floor point raised to `height` (her root's when she vanished), as
    /// the pocket's build judges it: all round, since Aggro sight is. Null when there are no eyes, so the caller can say
    /// it had nothing to judge by.
    /// </summary>
    public static System.Predicate<Vector3> SightTest(IReadOnlyList<EnemyController> eyes, float height)
    {
        if (eyes == null || eyes.Count == 0) return null;
        return point =>
        {
            Vector3 raised = Raise(point, height);
            for (int i = 0; i < eyes.Count; i++)
                if (eyes[i] != null && Sees(eyes[i], raised, false)) return true;
            return false;
        };
    }

    // The first of them with a clear eye line to the point, anything solid but characters blocking it, as sight is.
    // `skip` has already been asked.
    private static bool TrySeen(List<EnemyController> eyes, Vector3 point, EnemyController skip, bool inCone, out EnemyController seer)
    {
        for (int i = 0; i < eyes.Count; i++)
        {
            EnemyController member = eyes[i];
            // Destroyed since the list was made (the overlay reads the last refresh's watchers): nobody to ask.
            if (member == null || member == skip || !Sees(member, point, inCone)) continue;
            seer = member;
            return true;
        }
        seer = null;
        return false;
    }

    private const float RubyFloorLift = 0.05f;   // her test capsule floats this far off the floor, so the floor itself isn't a hit
    private static readonly Collider[] RubyHits = new Collider[16];

    /// <summary>
    /// For the log when a pocket is built: whether Ruby, at her own width, can get out of it where the officers' map says
    /// nobody can. The map is sized for officers and keeps a skin round props, so a gap she shoved open between a crate and
    /// a wall can be shut to them and open to her: she walked out of a pocket judged closed while one officer held it with
    /// fire for the whole Hold Time (play-test 2026-12-12). Walks the cells from where she went down out to the pocket's
    /// reach, a cell open to her when a capsule her size there touches nothing solid but characters, and counts the cells
    /// she reaches that officers can stand on but their flood never reached (her ways out), and the cells she crossed that
    /// are blocked to them (the gaps). The grid as it is now, props where they lie, since her shoving makes these gaps.
    /// A physics query per cell, so call it only inside a DebugLog line, which compiles away with its arguments.
    /// </summary>
    public string DescribeRubyWays(EnemyController asker)
    {
        PlayerController ruby = asker != null ? asker.Player : null;
        if (ruby == null) return "no Ruby to measure (the asker has no player)";
        if (!ruby.TryGetComponent(out CapsuleCollider capsule)) return $"no capsule on {ruby.name} to measure her width by";
        Vector3 scale = capsule.transform.lossyScale;
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float height = Mathf.Max(capsule.height * Mathf.Abs(scale.y), 2f * radius);
        if (!_grid.WorldToCell(Fact.Position, out Vector2Int start)) return $"where she went down, {Fact.Position}, is off the grid";

        float cellSize = _grid.CellSize;
        var metres = new Dictionary<Vector2Int, float> { [start] = 0f };
        var open = new Dictionary<Vector2Int, bool>();
        // Whether her best way to a cell crossed one blocked to officers: only those count as ways out, so a cell the two
        // floods split on at the rim (the corner rules differ) isn't taken for a gap.
        var viaGap = new Dictionary<Vector2Int, bool> { [start] = false };
        var queue = new SortedSet<(float metres, int x, int y)> { (0f, start.x, start.y) };
        int ways = 0, gaps = 0;
        Vector3 nearestWay = default;
        float nearestWayMetres = float.PositiveInfinity;

        bool OpenToRuby(Vector2Int cell)
        {
            if (open.TryGetValue(cell, out bool known)) return known;
            Vector3 floor = _grid.CellToWorld(cell);
            Vector3 bottom = floor + Vector3.up * (RubyFloorLift + radius);
            Vector3 top = floor + Vector3.up * (RubyFloorLift + height - radius);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, RubyHits, ~0, QueryTriggerInteraction.Ignore);
            bool clear = true;
            for (int i = 0; i < count && clear; i++)
            {
                Rigidbody body = RubyHits[i].attachedRigidbody;
                bool character = body != null && (body.GetComponentInParent<PlayerController>() != null || body.GetComponentInParent<EnemyController>() != null);
                if (!character) clear = false;
            }
            open[cell] = clear;
            return clear;
        }

        while (queue.Count > 0)
        {
            var (here, x, y) = queue.Min;
            queue.Remove(queue.Min);
            var cell = new Vector2Int(x, y);
            if (here > metres[cell]) continue;

            bool officersStand = _grid.IsWalkable(cell, PropRule.Careful);
            if (!officersStand) gaps++;
            else if (viaGap[cell] && !_groundIndex.ContainsKey(cell))
            {
                ways++;
                if (here < nearestWayMetres) { nearestWayMetres = here; nearestWay = _grid.CellToWorld(cell); }
            }

            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var next = new Vector2Int(x + dx, y + dz);
                    if (!_grid.InBounds(next) || !OpenToRuby(next)) continue;
                    // No squeezing diagonally past a corner: both cells beside the step must be open to her too.
                    if (dx != 0 && dz != 0 && (!OpenToRuby(new Vector2Int(x + dx, y)) || !OpenToRuby(new Vector2Int(x, y + dz)))) continue;
                    float step = (dx != 0 && dz != 0 ? 1.41421356f : 1f) * cellSize;
                    float total = here + step;
                    if (total > _reach) continue;
                    if (metres.TryGetValue(next, out float best) && best <= total) continue;
                    metres[next] = total;
                    viaGap[next] = viaGap[cell] || !officersStand;
                    queue.Add((total, next.x, next.y));
                }
        }

        string size = $"her width {2f * radius:0.##} m";
        if (ways == 0)
            return $"no way out for her that the officers' map lacks ({size}; {metres.Count} cell(s) she can reach within {_reach:0.#} m, {gaps} of them blocked to officers)";
        return $"{ways} cell(s) she can reach within {_reach:0.#} m that the officers' flood never reached, the nearest {nearestWay} ({nearestWayMetres:0.#} m along her way), "
            + $"through {gaps} cell(s) blocked to officers but open to her ({size}): a way out only she fits";
    }

    // A cell whose path metres from the start run past its straight distance by more than this was reached round
    // something (a wall's end, a crate), not across open floor. A grid path runs up to about 8% long on open ground.
    private const float RoundFactor = 1.1f;
    private const float RoundSlack = 0.5f;

    /// <summary>
    /// For the log when a hold runs out with ground still hidden: how much, round where, and why each cell is hidden
    /// from the fight's eyes now. Blocked: no eye has a clear line to it at all, and the nearest eye's line names what
    /// stops it. Unwatched: someone has a clear line but nobody watching faces it (looking away, turned, reloading,
    /// not holding). Also how many were reached only round something, and how many lie against a blocked cell. Casts
    /// a ray per hidden cell per eye, so call it only inside a DebugLog line, which compiles away with its arguments.
    /// </summary>
    public string DescribeHidden(IReadOnlyList<EnemyController> members)
    {
        CollectEyes(members, true);
        int watching = Eyes.Count;
        CollectEyes(members, false);
        if (_cells.Count == 0) return "no cell is hidden";

        float height = Fact.Position.y;
        int blocked = 0, unwatched = 0, round = 0, againstSomething = 0;
        float farthest = 0f;
        Vector3 sum = Vector3.zero;
        var blockers = new Dictionary<string, int>();
        for (int i = 0; i < _ground.Count; i++)
        {
            if (!_hidden[i]) continue;
            Vector3 ground = _ground[i];
            sum += ground;
            float straight = VelocityUtil.FlatDistance(Origin, ground);
            farthest = Mathf.Max(farthest, straight);
            if (_groundMetres[i] > straight * RoundFactor + RoundSlack) round++;

            Vector2Int cell = _groundCell[i];
            bool against = false;
            for (int dx = -1; dx <= 1 && !against; dx++)
                for (int dz = -1; dz <= 1 && !against; dz++)
                    if ((dx != 0 || dz != 0) && !_grid.IsWalkable(new Vector2Int(cell.x + dx, cell.y + dz), PropRule.Careful)) against = true;
            if (against) againstSomething++;

            Vector3 point = Raise(ground, height);
            bool anyLine = false;
            foreach (EnemyController eye in Eyes)
                if (eye != null && Sees(eye, point, false)) { anyLine = true; break; }
            if (anyLine) { unwatched++; continue; }

            blocked++;
            EnemyController nearest = Nearest(Eyes, ground);
            Collider blocker = nearest != null ? nearest.Vision.BlockerOf(nearest.EyePosition, point) : null;
            string name = blocker != null ? blocker.name : "nothing named";
            blockers[name] = blockers.TryGetValue(name, out int n) ? n + 1 : 1;
        }

        var ranked = new List<KeyValuePair<string, int>>(blockers);
        ranked.Sort((a, b) => b.Value.CompareTo(a.Value));
        var named = new System.Text.StringBuilder();
        for (int k = 0; k < ranked.Count && k < 3; k++)
            named.Append(k == 0 ? "" : ", ").Append(ranked[k].Key).Append(" ×").Append(ranked[k].Value);
        if (ranked.Count > 3) named.Append($", and {ranked.Count - 3} more");

        Vector3 centre = sum / _cells.Count;
        return $"{_cells.Count} of {_ground.Count} cell(s) still hidden at the last check, round {centre} (up to {farthest:0.#} m from the start, {Origin}); "
            + $"{blocked} blocked from every eye ({(blocked > 0 ? $"the nearest eye's line stopped by {named}" : "none")}), "
            + $"{unwatched} in someone's clear line but faced by nobody watching ({watching} of {Eyes.Count} eyes watching now); "
            + $"{round} reached only round something (path much longer than the straight line), {againstSomething} against a blocked cell";
    }

    // A clear line from their eyes to the point, and, when asked, the point in their view cone as well.
    private static bool Sees(EnemyController member, Vector3 point, bool inCone)
        => (!inCone || member.Vision.InCone(point)) && member.Vision.HasClearSightFrom(member.EyePosition, point, null);

    private static EnemyController Nearest(List<EnemyController> members, Vector3 point)
    {
        EnemyController nearest = null;
        float best = float.PositiveInfinity;
        foreach (EnemyController member in members)
        {
            float d = VelocityUtil.FlatDistance(member.transform.position, point);
            if (d >= best) continue;
            best = d;
            nearest = member;
        }
        return nearest;
    }

    private static Vector3 Raise(Vector3 floorPoint, float height)
    {
        floorPoint.y = height;
        return floorPoint;
    }
}
