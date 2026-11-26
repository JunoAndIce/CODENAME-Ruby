using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where an officer takes cover round Ruby's hiding place (spec 2026-11-25-crate-fight, "Officer cover"). Stand is the
/// spot itself; Peek is where they watch from. Low cover (a crate between her muzzle and their eye) shields and sees
/// from Stand alone, so Peek is Stand. Tall cover (a wall corner, a stack) shields at Stand and sees only from a step to
/// one side, so Peek is that step. Nothing is tagged: live rays decide which, so a crate pushed, thrown or destroyed
/// stops being cover the next time it is judged.
/// </summary>
public struct CoverSpot
{
    public Vector3 Stand;
    public Vector3 Peek;
    public bool Low;

    /// <summary>
    /// Consecutive picks that found it no longer shielding or seeing. A held spot survives one (the pocket's exits move
    /// with the watch, and one miss is not cover lost) and is dropped on the second.
    /// </summary>
    public int Misses;

    /// <summary>
    /// Chosen for a new look (CoverAsk.Look), and judged by that rule while it is held on the way there: it sees the ground nobody
    /// sees now, which the hold's cells (the ordinary rule) needn't include. Judged the ordinary way on the next pick, the look
    /// spot could fail and lose to a spot like the one they just left, and the walk would turn round a second after it began.
    /// EnemyCover ends it on arrival (standing there they see those cells, so they are hidden no longer and the rule would fail
    /// every look spot the moment someone stood at it) or on a sign of her.
    /// </summary>
    public bool ForLook;
}

/// <summary>
/// What a pick is asked for, beyond the default of "good cover near where they stand". The roles fill it (Watcher: the far
/// half; an extra Holder: a side; a Watcher out of patience: a new look); an officer with no role asks for nothing but a
/// spot to avoid.
/// </summary>
public struct CoverAsk
{
    /// <summary>The side wanted round the pocket's centre, in degrees (Atan2(dz, dx), as firing spots measure angles). Null: any.</summary>
    public float? Bearing;

    /// <summary>Only the far half of the gun's band round the pocket: the lone officer never closes in.</summary>
    public bool FarHalf;

    /// <summary>A spot they just failed to reach: left alone, or the pick would choose it again.</summary>
    public Vector3? Avoid;

    /// <summary>
    /// A new look (Cover Patience): a spot other than the one they hold that shields them and sees the ground nobody sees now
    /// (the pocket's hidden cells), not the cells it was held for, which they already watch. The spot they hold gets no
    /// incumbent's bonus and isn't released when nothing passes (NoNewLook): they keep it.
    /// </summary>
    public bool Look;
}

/// <summary>Why a cover pick has no answer, for the caller to say. None when it found one.</summary>
public enum CoverFailure
{
    None,
    NoPlayer,        // a fault: nothing to build the chase field on
    NoGun,           // ruled: the band is the gun's
    NoMuzzleHeight,  // a fault, already warned once per fight: Ruby's muzzle is unknown, so nothing can be shielded from it
    NoGrid,          // a fault: they or the pocket stand off every grid
    NoExits,         // a fault: hidden ground nobody could step out of (enclosed), so nothing to shield from
    PocketSeen,      // ruled: no ground is hidden right now (she is in sight, or the watch covers it all), so no exits to judge
    CutOff,          // ruled: they aren't on the chase field, so no spot is ground they can walk to
    NoNewLook,       // ruled (a new look was asked for): no other spot shields and sees the hidden ground, so they keep the one they hold
    NoneShields      // ruled (the user's pick A, "no cover"): every candidate either failed a filter, a shield or a sight
}

/// <summary>
/// The cover picker, a static class with reused buffers like FiringSpots: it runs for every holding officer about once
/// a second, so it allocates nothing. It claims the spot in the fight but never walks anyone (EnemyCover does).
/// Candidates come from rings round the pocket's centre across the gun's band, are scored, and only the best few get
/// rays (the budget of the spec: a few per officer per pick, never every cell). A spot counts as shielded when the lines
/// from the exits on the officer's side of the pocket and from its middle are blocked (IsShielded), not from every exit.
/// </summary>
public static class CoverSpots
{
    private const int Angles = 16;
    private const int Rings = 3;
    private const int TestBudget = 4;         // candidates that get the shield and sight rays per pick
    private const int ExitBudget = 6;         // hold cells a sight test looks at, spread round the pocket
    private const int SideBins = 3;           // exits on the officer's side a shield test uses: one per 60 degree bin of that half
    private const int MissLimit = 1;          // consecutive misses a held spot survives

    // Score terms, each 0 to 1, times its weight. The side a role wants counts most; low over tall comes after the rays.
    private const float BearingWeight = 3f;
    private const float LowWeight = 1.5f;
    private const float NearWeight = 1f;      // near where they stand: no running round her for a spot
    private const float BandWeight = 0.8f;    // the middle of their band
    private const float KeepFactor = 1.2f;    // a new spot must beat theirs by 20%, or they stay: near-equal spots flickered for firing spots

    private struct Candidate
    {
        public Vector3 Stand;
        public float Score;
    }

    private struct Passed
    {
        public CoverSpot Spot;
        public float Score;
    }

    private static readonly List<Candidate> Candidates = new();
    private static readonly List<Passed> Passers = new();
    private static readonly List<Vector3> Tested = new();   // the points a test uses, floor points
    private static readonly List<Vector3> Pool = new();     // what they are picked from
    private static readonly int[] SectorBest = new int[ExitBudget];
    private static readonly float[] SectorDistance = new float[ExitBudget];
    private static readonly RaycastHit[] Hits = new RaycastHit[16];

    /// <summary>
    /// Picks their cover round the pocket: a spot that shields them from it and still sees it, claimed in the fight, or
    /// false with the claim released and the caller saying what applies (no cover is a rule, not a fault).
    /// </summary>
    public static bool TryPick(EnemyController who, Fight fight, HidingPocket pocket, CoverAsk ask, out CoverSpot spot)
        => TryPick(who, fight, pocket, ask, out spot, out _);

    /// <summary>The same, saying why when there is no answer.</summary>
    public static bool TryPick(EnemyController who, Fight fight, HidingPocket pocket, CoverAsk ask, out CoverSpot spot, out CoverFailure failure)
    {
        spot = default;
        failure = CoverFailure.None;
        if (who.PlayerTransform == null || who.Player == null) return Fail(fight, who, CoverFailure.NoPlayer, out failure);
        if (!FiringSpots.TryGetBand(who, out float bandNear, out float bandFar)) return Fail(fight, who, CoverFailure.NoGun, out failure);

        float muzzle = who.Player.MuzzleHeight;
        if (float.IsNaN(muzzle))
        {
            WarnNoMuzzle(fight);
            return Fail(fight, who, CoverFailure.NoMuzzleHeight, out failure);
        }

        // Nothing hidden at this moment (she popped out within reach, or a joiner's eyes cover the lot): no exits to judge, which
        // is not a fault and not cover lost. Their claim stays and the caller keeps what it has until the next pick.
        if (pocket.SeenWhole)
        {
            failure = CoverFailure.PocketSeen;
            return false;
        }

        Vector3 centre = pocket.Centre;
        PathGrid grid = PathGrid.At(who.transform.position);
        if (grid == null || !grid.Covers(centre)) return Fail(fight, who, CoverFailure.NoGrid, out failure);
        // Hidden ground with no way out of it (enclosed): a real hole in the pocket, so it warns.
        if (pocket.Exits.Count == 0) return Fail(fight, who, CoverFailure.NoExits, out failure);

        // The floor's shared chase field, as firing spots read it: "ground they can reach". It only refreshes when
        // read as a route, so ask it to. They must be on it too, or no spot is ground they can walk to.
        FlowField reach = grid.FieldToward(who.PlayerTransform, PropRule.Forceful);
        reach.Refresh();
        if (!reach.TryGetDistance(who.transform.position, out _)) return Fail(fight, who, CoverFailure.CutOff, out failure);

        float spacing = who.SpotSpacing;
        Vector3 here = who.transform.position;
        Candidates.Clear();

        // Their own spot is judged first, outside the ray budget, so cover that still holds is never lost to four nearer
        // spots that don't shield: it is the incumbent the others must beat by 20%. It is dropped (and its claim released
        // below, if nothing else passes) when it has gone bad: past the band (the pocket moved), no longer walkable,
        // reachable or unclaimed, or no longer shielding and seeing (a crate chained out of the way). Its band term is full:
        // a spot a hair off the ring mustn't lose to a fresh one.
        Passers.Clear();
        bool hasCurrent = fight.TryGetCover(who, out CoverSpot current);
        bool incumbentValid = false;
        // A new look leaves the spot they hold out: it must not win by being the incumbent, and the spot it asks for has to differ.
        if (hasCurrent && !ask.Look)
        {
            // A look spot held on the way is judged by the look's rule (current.ForLook) and kept outright while it passes: a
            // ring spot that beat it on score would turn the slow walk round.
            bool lookHeld = current.ForLook;
            float ring = PathGrid.FlatDistance(current.Stand, centre);
            if (FiringSpots.InKeepBand(ring, bandNear, bandFar, spacing * 0.5f)
                && TryScore(who, fight, grid, reach, current.Stand, centre, here, bandNear, bandFar, spacing, ask, true, out float score))
            {
                incumbentValid = true;
                if (TryJudge(who, grid, pocket, current.Stand, muzzle, fight, lookHeld, out CoverSpot kept))
                {
                    if (lookHeld)
                    {
                        spot = kept;
                        fight.ClaimCover(who, spot);
                        return true;
                    }
                    Passers.Add(new Passed { Spot = kept, Score = (score + (kept.Low ? LowWeight : 0f)) * KeepFactor });
                }
            }
        }

        // A band narrower than half a spacing is one ring: three would be the same spots evaluated three times.
        int rings = bandFar - bandNear < spacing * 0.5f ? 1 : Rings;
        for (int r = 0; r < rings; r++)
        {
            float radius = Mathf.Lerp(bandNear, bandFar, (r + 0.5f) / rings);
            for (int a = 0; a < Angles; a++)
            {
                float angle = a * (360f / Angles) * Mathf.Deg2Rad;
                Vector3 candidate = new(centre.x + Mathf.Cos(angle) * radius, here.y, centre.z + Mathf.Sin(angle) * radius);
                // While the pocket stands still their current spot is one of these points, and it is already judged.
                if (hasCurrent && PathGrid.FlatDistance(candidate, current.Stand) < 0.01f) continue;
                // One cheap ray first: most ring points in a room are open to the pocket, and ranking them by score alone
                // spent the whole budget on spots with no cover at all.
                if (TryScore(who, fight, grid, reach, candidate, centre, here, bandNear, bandFar, spacing, ask, false, out float score)
                    && IsShieldedFromNearestExit(candidate, pocket, muzzle))
                    Candidates.Add(new Candidate { Stand = candidate, Score = score });
            }
        }

        // The best few that passed the cheap ray get the full test, in order. Each that shields and sees is kept with low
        // cover's bonus; the best of those wins, so a low spot beats a tall one that scored a little higher before the rays.
        for (int attempt = 0; attempt < TestBudget; attempt++)
        {
            int best = -1;
            for (int i = 0; i < Candidates.Count; i++)
                if (Candidates[i].Score > float.NegativeInfinity && (best < 0 || Candidates[i].Score > Candidates[best].Score)) best = i;
            if (best < 0) break;

            Candidate pick = Candidates[best];
            if (TryJudge(who, grid, pocket, pick.Stand, muzzle, fight, ask.Look, out CoverSpot judged))
                Passers.Add(new Passed { Spot = judged, Score = pick.Score + (judged.Low ? LowWeight : 0f) });
            pick.Score = float.NegativeInfinity;
            Candidates[best] = pick;
        }

        int winner = -1;
        for (int i = 0; i < Passers.Count; i++)
            if (winner < 0 || Passers[i].Score > Passers[winner].Score) winner = i;
        if (winner < 0)
        {
            // Asked for a new look and none is to be had: their claim stands, and the caller says so.
            if (ask.Look)
            {
                failure = CoverFailure.NoNewLook;
                return false;
            }
            // Nothing passed, their own spot included. One miss on an otherwise valid spot isn't cover lost: the exits move
            // with the watch, and dropping at once sent them walking between spots and in and out of "no cover".
            if (incumbentValid && current.Misses < MissLimit)
            {
                spot = current;
                spot.Misses++;
                fight.ClaimCover(who, spot);
                return true;
            }
            return Fail(fight, who, CoverFailure.NoneShields, out failure);
        }

        spot = Passers[winner].Spot;
        fight.ClaimCover(who, spot);
        return true;
    }

    /// <summary>
    /// Whether a stand is shielded from the pocket (the user's pick 1B): no clear line reaches the officer at chest height
    /// (their root's height) from where she would shoot, raised to her muzzle height over her root there, something solid
    /// but a character being in the way of each. Those sources are the exits on the officer's side of the pocket (within
    /// 90 degrees either side of the bearing from the pocket's origin to the stand: up to three, one per 60 degree bin of
    /// that half, each the one nearest the stand, and always the single exit nearest the stand) and the pocket's centre.
    /// Not every exit: they ring the crate, and the far and side ones are where she would have to walk round it first,
    /// so no cover but a wall round her could shield from all of them; the near ones and the middle are where she shoots
    /// from when she steps out at the officer. No exit, or an unknown muzzle height (NaN), is not shielded: the second
    /// warns once per fight, as it means her gun was never found.
    /// </summary>
    public static bool IsShielded(Vector3 stand, HidingPocket pocket, float muzzleHeight, Fight fight = null)
    {
        if (float.IsNaN(muzzleHeight))
        {
            WarnNoMuzzle(fight);
            return false;
        }
        PickShieldSources(stand, pocket);
        if (Tested.Count == 0) return false;

        float herHeight = pocket.Fact.Position.y + muzzleHeight;
        for (int i = 0; i < Tested.Count; i++)
        {
            Vector3 from = new(Tested[i].x, herHeight, Tested[i].z);
            if (!IsBlocked(from, stand)) return false;
        }
        return true;
    }

    /// <summary>
    /// Whether an officer standing at a point has an eye-height line into the pocket: a clear line (the rule sight uses:
    /// anything solid but characters blocking it) to at least one of the hold's cells (at most six, spread round it), at
    /// the height of her root there. Those are fixed for the hold, growing only when a re-flood adds to them
    /// (HidingPocket.HoldCells), not the live exits: an exit is by definition a cell no
    /// watcher sees, this officer included, so an officer standing at a spot that sees into the pocket makes the cells they
    /// see no longer hidden, and the live exits left are ones they can't see. Judged against those, every spot failed the
    /// moment someone stood at it, and they walked from one to the next for good. One cell is enough to watch from:
    /// shielding needs its lines blocked, sight only one open.
    /// </summary>
    public static bool SeesPocket(EnemyController who, Vector3 from, HidingPocket pocket, bool hiddenNow = false)
    {
        PickCells(from, pocket, hiddenNow);
        if (Tested.Count == 0) return false;

        Vector3 eye = new(from.x, who.EyePosition.y, from.z);
        float herHeight = pocket.Fact.Position.y;
        for (int i = 0; i < Tested.Count; i++)
        {
            Vector3 exit = new(Tested[i].x, herHeight, Tested[i].z);
            if (who.Vision.HasClearSightFrom(eye, exit, null)) return true;
        }
        return false;
    }

    // The pre-filter: one ray from the pocket's exit nearest the stand (the likeliest line she shoots down), at her muzzle
    // height, to the stand at chest height, blocked by the rule IsShielded uses. A stand that fails it fails IsShielded too:
    // the exit nearest the stand is always one of the sources IsShielded tests.
    private static bool IsShieldedFromNearestExit(Vector3 stand, HidingPocket pocket, float muzzleHeight)
    {
        IReadOnlyList<PocketExit> exits = pocket.Exits;
        Vector3 nearest = pocket.Centre;
        float best = float.PositiveInfinity;
        for (int i = 0; i < exits.Count; i++)
        {
            float d = PathGrid.FlatDistance(exits[i].Cell, stand);
            if (d >= best) continue;
            best = d;
            nearest = exits[i].Cell;
        }
        return IsBlocked(new Vector3(nearest.x, pocket.Fact.Position.y + muzzleHeight, nearest.z), stand);
    }

    // Shields and sees, at the stand or from a peek beside it. False when the stand fails either. `hiddenNow` is a new look: it
    // must see the cells nobody sees now, not the cells the hold began with.
    private static bool TryJudge(EnemyController who, PathGrid grid, HidingPocket pocket, Vector3 stand, float muzzle, Fight fight, bool hiddenNow, out CoverSpot spot)
    {
        spot = new CoverSpot { Stand = stand, Peek = stand, ForLook = hiddenNow };
        if (!IsShielded(stand, pocket, muzzle, fight)) return false;
        if (SeesPocket(who, stand, pocket, hiddenNow))
        {
            spot.Low = true;
            return true;
        }

        // Tall: a step to one side across the line to the pocket. The side tried first differs from officer to officer,
        // so two behind the same stack don't both lean the same way.
        Vector3 toward = pocket.Centre - stand;
        toward.y = 0f;
        if (toward.sqrMagnitude < 0.0001f) return false;
        toward.Normalize();
        Vector3 across = new Vector3(-toward.z, 0f, toward.x) * who.PeekStep;
        float first = (who.name.GetHashCode() & 1) == 0 ? 1f : -1f;
        for (int s = 0; s < 2; s++)
        {
            Vector3 peek = stand + across * (s == 0 ? first : -first);
            // Walkable at the point and halfway: the step is taken in a straight line, never along a route.
            if (!IsWalkableAt(grid, peek) || !IsWalkableAt(grid, Vector3.Lerp(stand, peek, 0.5f))) continue;
            if (!SeesPocket(who, peek, pocket, hiddenNow)) continue;
            spot.Peek = peek;
            return true;
        }
        return false;
    }

    private static bool IsWalkableAt(PathGrid grid, Vector3 point) => grid.WorldToCell(point, out Vector2Int cell) && grid.IsWalkable(cell);

    // What the stand scores, or false when it is rejected outright: not walkable, off the chase field, within the
    // spacing of a mate's cover claim, a spot they just failed to reach, or the near half of the band when the far was asked for.
    private static bool TryScore(EnemyController who, Fight fight, PathGrid grid, FlowField reach, Vector3 stand, Vector3 centre,
        Vector3 here, float bandNear, float bandFar, float spacing, CoverAsk ask, bool keeping, out float score)
    {
        score = 0f;
        if (!IsWalkableAt(grid, stand)) return false;
        if (!reach.TryGetDistance(stand, out _)) return false;
        if (ask.Avoid.HasValue && PathGrid.FlatDistance(stand, ask.Avoid.Value) < spacing * 0.5f) return false;
        if (fight.IsCoverClaimedNear(stand, spacing, who)) return false;

        float ring = PathGrid.FlatDistance(stand, centre);
        float mid = (bandNear + bandFar) * 0.5f;
        if (ask.FarHalf && ring < mid) return false;

        float range = who.Arms.HeldGun.Range;
        float near = 1f - Mathf.Clamp01(PathGrid.FlatDistance(here, stand) / range);
        // Floored at half a spacing: a gun whose Min Distance nears its Range has a collapsed band.
        float half = Mathf.Max(spacing * 0.5f, (bandFar - bandNear) * 0.5f);
        float band = keeping ? 1f : 1f - Mathf.Clamp01(Mathf.Abs(ring - mid) / half);

        float bearing = 0f;
        if (ask.Bearing.HasValue)
        {
            float angle = Mathf.Atan2(stand.z - centre.z, stand.x - centre.x) * Mathf.Rad2Deg;
            bearing = 1f - Mathf.Abs(Mathf.DeltaAngle(angle, ask.Bearing.Value)) / 180f;
        }

        score = BearingWeight * bearing + NearWeight * near + BandWeight * band;
        return true;
    }

    // Where she would shoot from, for a shield test, into Tested (live exits: they are where she could step out now): the
    // exit nearest the stand; of the exits on the stand's side of the pocket (90 degrees either side of the bearing from the
    // pocket's origin to the stand), the nearest to the stand in each of three 60 degree bins; and the pocket's centre.
    private static void PickShieldSources(Vector3 stand, HidingPocket pocket)
    {
        Tested.Clear();
        IReadOnlyList<PocketExit> exits = pocket.Exits;
        if (exits.Count == 0) return;

        Vector3 origin = pocket.Origin;
        float toStand = Mathf.Atan2(stand.z - origin.z, stand.x - origin.x) * Mathf.Rad2Deg;
        int nearest = -1;
        float nearestDistance = float.PositiveInfinity;
        for (int b = 0; b < SideBins; b++)
        {
            SectorBest[b] = -1;
            SectorDistance[b] = float.PositiveInfinity;
        }
        for (int i = 0; i < exits.Count; i++)
        {
            Vector3 cell = exits[i].Cell;
            float distance = PathGrid.FlatDistance(cell, stand);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = i;
            }
            float delta = Mathf.DeltaAngle(toStand, Mathf.Atan2(cell.z - origin.z, cell.x - origin.x) * Mathf.Rad2Deg);
            if (Mathf.Abs(delta) > 90f) continue;
            int bin = Mathf.Min(SideBins - 1, Mathf.FloorToInt((delta + 90f) / (180f / SideBins)));
            if (distance >= SectorDistance[bin]) continue;
            SectorDistance[bin] = distance;
            SectorBest[bin] = i;
        }

        Tested.Add(exits[nearest].Cell);
        for (int b = 0; b < SideBins; b++)
            if (SectorBest[b] >= 0 && SectorBest[b] != nearest) Tested.Add(exits[SectorBest[b]].Cell);
        Tested.Add(pocket.Centre);
    }

    // The cells a sight test looks at, into Tested: those hidden when the hold began and at each re-flood of it, which don't move
    // with the watch (see HidingPocket.HoldCells); or, for a new look, the ground nobody sees now.
    private static void PickCells(Vector3 point, HidingPocket pocket, bool hiddenNow)
    {
        Pool.Clear();
        IReadOnlyList<Vector3> hold = hiddenNow ? pocket.Cells : pocket.HoldCells;
        for (int i = 0; i < hold.Count; i++) Pool.Add(hold[i]);
        Spread(point, pocket.Origin);
    }

    // Of the pool, into Tested: all of it up to the budget, else six sectors round the pocket's origin (frozen, so the sectors
    // don't turn as the pocket's centre moves), each sector's point nearest the officer, so every side of the pocket is tried
    // and the nearest on each.
    private static void Spread(Vector3 point, Vector3 origin)
    {
        Tested.Clear();
        if (Pool.Count <= ExitBudget)
        {
            Tested.AddRange(Pool);
            return;
        }

        for (int s = 0; s < ExitBudget; s++)
        {
            SectorBest[s] = -1;
            SectorDistance[s] = float.PositiveInfinity;
        }
        for (int i = 0; i < Pool.Count; i++)
        {
            Vector3 cell = Pool[i];
            float angle = Mathf.Atan2(cell.z - origin.z, cell.x - origin.x);
            int sector = Mathf.Min(ExitBudget - 1, Mathf.FloorToInt((angle + Mathf.PI) / (Mathf.PI * 2f) * ExitBudget));
            float distance = PathGrid.FlatDistance(cell, point);
            if (distance >= SectorDistance[sector]) continue;
            SectorDistance[sector] = distance;
            SectorBest[sector] = i;
        }
        for (int s = 0; s < ExitBudget; s++)
            if (SectorBest[s] >= 0) Tested.Add(Pool[SectorBest[s]]);
    }

    // Whether anything solid but a character lies on the line: the rule sight uses, judged by the colliders really there.
    private static bool IsBlocked(Vector3 from, Vector3 to)
    {
        Vector3 line = to - from;
        float distance = line.magnitude;
        if (distance < 0.01f) return false;
        int count = Physics.RaycastNonAlloc(from, line / distance, Hits, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!IsCharacter(Hits[i].collider)) return true;
        return false;
    }

    // Characters are shot through and seen past, ragdoll bones included, as EnemyVision treats them.
    private static bool IsCharacter(Collider collider)
    {
        Rigidbody body = collider.attachedRigidbody;
        return body != null && (body.GetComponentInParent<PlayerController>() != null || body.GetComponentInParent<EnemyController>() != null);
    }

    private static bool Fail(Fight fight, EnemyController who, CoverFailure why, out CoverFailure failure)
    {
        fight.ReleaseCover(who);
        failure = why;
        return false;
    }

    // Once per fight: every officer would say it every pick.
    private static void WarnNoMuzzle(Fight fight)
    {
        if (fight != null && !fight.FirstNoMuzzle()) return;
        Debug.LogWarning("Ruby's muzzle height is unknown (her PlayerController found no GunController): officers can't tell what shields them from her, so none takes cover (said once per fight).");
    }
}
