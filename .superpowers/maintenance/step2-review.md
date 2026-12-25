# Cleanup step 2 review package: consolidate FiringSpots and CoverSpots (working tree vs bd84e8e; user's prefab/scene edits excluded)

 M Assets/Scripts/Enemies/CoverRoles.cs
 M Assets/Scripts/Enemies/CoverSpots.cs
 M Assets/Scripts/Enemies/EnemyCover.cs
 M Assets/Scripts/Enemies/Fight.cs
 M Assets/Scripts/Enemies/FiringSpots.cs
 M Assets/Scripts/States/AggroState.cs
 M docs/architecture/enemy-ai.md
?? Assets/Scripts/Enemies/SpotFrame.cs
?? Assets/Scripts/Enemies/SpotFrame.cs.meta

diff --git a/Assets/Scripts/Enemies/CoverRoles.cs b/Assets/Scripts/Enemies/CoverRoles.cs
index ad6eea3..d4dbfb1 100644
--- a/Assets/Scripts/Enemies/CoverRoles.cs
+++ b/Assets/Scripts/Enemies/CoverRoles.cs
@@ -84,33 +84,26 @@ public static void Deal(Fight fight, Intel intel)
 
         if (count == 1)
         {
             EnemyController lone = Able[0];
             fight.SetRole(lone, CoverRole.Watcher);
             WarnPatience(fight, lone, intel);
             DebugLog.Info($"{fight} deals roles for the pocket at {pocket.Fact.Position}: {lone.name} is the Watcher (one able of {fight.Count} in the fight).", intel);
             return;
         }
 
-        // The longest walk first, by the floor's chase field toward her: she is in the pocket, and it is the walk they would take.
-        // Cut off from it, they have the longest walk of all.
-        FlowField reach = null;
-        EnemyController any = Able[0];
-        if (any.PlayerTransform != null)
-        {
-            reach = fight.Floor.FieldToward(any.PlayerTransform, PropRule.Forceful);
-            reach.Refresh();
-        }
-        else if (fight.FirstWarning("no player for the walk"))
-        {
-            Debug.LogWarning($"{fight}: {any.name} has no player transform, so the walks to the pocket can't be measured: every walk counts as the longest, and the roles go by chance (said once per fight).", intel);
-        }
+        // The longest walk first, by the pocket's own reach (Fight.PocketReach): the walk they would take to it. Never the chase
+        // field toward her, which floods from where she really is: hidden, she may not be in the pocket at all. Cut off from it,
+        // they have the longest walk of all.
+        FlowField reach = fight.PocketReach(pocket);
+        if (reach == null && fight.FirstWarning("no floor for the walk"))
+            Debug.LogWarning($"{fight} has no floor, so the walks to the pocket can't be measured: every walk counts as the longest, and the roles go by chance (said once per fight).", intel);
         Walkers.Clear();
         foreach (EnemyController member in Able)
         {
             float walk = reach != null && reach.TryGetDistance(member.transform.position, out float metres) ? metres : float.PositiveInfinity;
             Walkers.Add(new Walker { Who = member, Walk = walk });
         }
         // Shortest first, so the end of the list is the Holder and the pair (the next step's) is its start.
         Walkers.Sort((a, b) => a.Walk.CompareTo(b.Walk));
 
         // TODO: the pair's tactic (spec 5, "Two" and "Three") deals the two nearest as Flankers or Charger and Coverer. Until then
diff --git a/Assets/Scripts/Enemies/CoverSpots.cs b/Assets/Scripts/Enemies/CoverSpots.cs
index 1a10902..9232f38 100644
--- a/Assets/Scripts/Enemies/CoverSpots.cs
+++ b/Assets/Scripts/Enemies/CoverSpots.cs
@@ -65,39 +65,42 @@ public enum CoverFailure
     NoExits,         // a fault: hidden ground nobody could step out of (enclosed), so nothing to shield from
     PocketSeen,      // ruled: no ground is hidden right now (she is in sight, or the watch covers it all), so no exits to judge
     CutOff,          // ruled: they aren't on the chase field, so no spot is ground they can walk to
     NoNewLook,       // ruled (a new look was asked for): no other spot shields and sees the hidden ground, so they keep the one they hold
     NoneShields      // ruled (the user's pick A, "no cover"): every candidate either failed a filter, a shield or a sight
 }
 
 /// <summary>
 /// The cover picker, a static class with reused buffers like FiringSpots: it runs for every holding officer about once
 /// a second, so it allocates nothing. It claims the spot in the fight but never walks anyone (EnemyCover does).
-/// Candidates come from rings round the pocket's centre across the gun's band, are scored, and only the best few get
+/// Candidates come from rings round the pocket's centre across the gun's band, are rejected and scored by the rules firing
+/// spots use too (SpotFrame: untaken ground, spread from mates, off a mate's line to the pocket), and only the best few get
 /// rays (the budget of the spec: a few per officer per pick, never every cell). A spot counts as shielded when the lines
 /// from the exits on the officer's side of the pocket and from its middle are blocked (IsShielded), not from every exit.
+/// Reach is the pocket's (Fight.PocketReach), never the chase field toward Ruby: she is hidden, and that field is where she
+/// really is.
 /// </summary>
 public static class CoverSpots
 {
-    private const int Angles = 16;
-    private const int Rings = 3;
     private const int TestBudget = 4;         // candidates that get the shield and sight rays per pick
     private const int ExitBudget = 6;         // hold cells a sight test looks at, spread round the pocket
     private const int SideBins = 3;           // exits on the officer's side a shield test uses: one per 60 degree bin of that half
     private const int MissLimit = 1;          // consecutive misses a held spot survives
 
-    // Score terms, each 0 to 1, times its weight. The side a role wants counts most; low over tall comes after the rays.
+    // Score terms on top of SpotFrame's, each 0 to 1, times its weight. The side a role wants counts most; low over tall comes
+    // after the rays.
     private const float BearingWeight = 3f;
     private const float LowWeight = 1.5f;
-    private const float NearWeight = 1f;      // near where they stand: no running round her for a spot
-    private const float BandWeight = 0.8f;    // the middle of their band
-    private const float KeepFactor = 1.2f;    // a new spot must beat theirs by 20%, or they stay: near-equal spots flickered for firing spots
+    // A new spot must beat theirs by this, or they stay: near-equal spots flickered. Added, as firing spots' is: it was 20% of
+    // the score, which a mate's line can now push below zero, where a factor would count against the spot they hold. Larger
+    // than firing spots' margin because cover scores run larger (the side and low cover on top).
+    private const float KeepMargin = 0.6f;
 
     private struct Candidate
     {
         public Vector3 Stand;
         public float Score;
     }
 
     private struct Passed
     {
         public CoverSpot Spot;
@@ -137,80 +140,79 @@ public static bool TryPick(EnemyController who, Fight fight, HidingPocket pocket
         // Nothing hidden at this moment (she popped out within reach, or a joiner's eyes cover the lot): no exits to judge, which
         // is not a fault and not cover lost. Their claim stays and the caller keeps what it has until the next pick.
         if (pocket.SeenWhole)
         {
             failure = CoverFailure.PocketSeen;
             return false;
         }
 
         Vector3 centre = pocket.Centre;
         PathGrid grid = PathGrid.At(who.transform.position);
-        if (grid == null || !grid.Covers(centre)) return Fail(fight, who, CoverFailure.NoGrid, out failure);
+        FlowField reach = fight.PocketReach(pocket);
+        if (grid == null || !grid.Covers(centre) || reach == null) return Fail(fight, who, CoverFailure.NoGrid, out failure);
         // Hidden ground with no way out of it (enclosed): a real hole in the pocket, so it warns.
         if (pocket.Exits.Count == 0) return Fail(fight, who, CoverFailure.NoExits, out failure);
 
-        // The floor's shared chase field, as firing spots read it: "ground they can reach". It only refreshes when
-        // read as a route, so ask it to. They must be on it too, or no spot is ground they can walk to.
-        FlowField reach = grid.FieldToward(who.PlayerTransform, PropRule.Forceful);
-        reach.Refresh();
+        // "Ground they can reach" is ground joined to the pocket. They must be on it too, or no spot is ground they can walk to.
         if (!reach.TryGetDistance(who.transform.position, out _)) return Fail(fight, who, CoverFailure.CutOff, out failure);
 
-        float spacing = who.SpotSpacing;
-        Vector3 here = who.transform.position;
+        var frame = new SpotFrame.Frame
+        {
+            Who = who, Fight = fight, Grid = grid, Reach = reach, Centre = centre, Here = who.transform.position,
+            Near = bandNear, Far = bandFar, Spacing = who.SpotSpacing, Avoid = ask.Avoid,
+        };
+        SpotFrame.CollectMates(frame);
         Candidates.Clear();
 
         // Their own spot is judged first, outside the ray budget, so cover that still holds is never lost to four nearer
-        // spots that don't shield: it is the incumbent the others must beat by 20%. It is dropped (and its claim released
+        // spots that don't shield: it is the incumbent the others must beat by Keep Margin. It is dropped (and its claim released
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
-            if (FiringSpots.InKeepBand(ring, bandNear, bandFar, spacing * 0.5f)
-                && TryScore(who, fight, grid, reach, current.Stand, centre, here, bandNear, bandFar, spacing, ask, true, out float score))
+            if (FiringSpots.InKeepBand(ring, bandNear, bandFar, frame.Spacing * 0.5f)
+                && TryScore(frame, current.Stand, ask, true, out float score))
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
-                    Passers.Add(new Passed { Spot = kept, Score = (score + (kept.Low ? LowWeight : 0f)) * KeepFactor });
+                    Passers.Add(new Passed { Spot = kept, Score = score + (kept.Low ? LowWeight : 0f) + KeepMargin });
                 }
             }
         }
 
-        // A band narrower than half a spacing is one ring: three would be the same spots evaluated three times.
-        int rings = bandFar - bandNear < spacing * 0.5f ? 1 : Rings;
+        int rings = SpotFrame.RingCount(frame);
         for (int r = 0; r < rings; r++)
         {
-            float radius = Mathf.Lerp(bandNear, bandFar, (r + 0.5f) / rings);
-            for (int a = 0; a < Angles; a++)
+            for (int a = 0; a < SpotFrame.Angles; a++)
             {
-                float angle = a * (360f / Angles) * Mathf.Deg2Rad;
-                Vector3 candidate = new(centre.x + Mathf.Cos(angle) * radius, here.y, centre.z + Mathf.Sin(angle) * radius);
+                Vector3 candidate = SpotFrame.RingPoint(frame, r, rings, a);
                 // While the pocket stands still their current spot is one of these points, and it is already judged.
                 if (hasCurrent && PathGrid.FlatDistance(candidate, current.Stand) < 0.01f) continue;
                 // One cheap ray first: most ring points in a room are open to the pocket, and ranking them by score alone
                 // spent the whole budget on spots with no cover at all.
-                if (TryScore(who, fight, grid, reach, candidate, centre, here, bandNear, bandFar, spacing, ask, false, out float score)
+                if (TryScore(frame, candidate, ask, false, out float score)
                     && IsShieldedFromNearestExit(candidate, pocket, muzzle))
                     Candidates.Add(new Candidate { Stand = candidate, Score = score });
             }
         }
 
         // The best few that passed the cheap ray get the full test, in order. Each that shields and sees is kept with low
         // cover's bonus; the best of those wins, so a low spot beats a tall one that scored a little higher before the rays.
         for (int attempt = 0; attempt < TestBudget; attempt++)
         {
             int best = -1;
@@ -343,59 +345,44 @@ private static bool TryJudge(EnemyController who, PathGrid grid, HidingPocket po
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
-            if (!IsWalkableAt(grid, peek) || !IsWalkableAt(grid, Vector3.Lerp(stand, peek, 0.5f))) continue;
+            if (!SpotFrame.IsWalkableAt(grid, peek) || !SpotFrame.IsWalkableAt(grid, Vector3.Lerp(stand, peek, 0.5f))) continue;
             if (!SeesPocket(who, peek, pocket, hiddenNow)) continue;
             spot.Peek = peek;
             return true;
         }
         return false;
     }
 
-    private static bool IsWalkableAt(PathGrid grid, Vector3 point) => grid.WorldToCell(point, out Vector2Int cell) && grid.IsWalkable(cell);
-
-    // What the stand scores, or false when it is rejected outright: not walkable, off the chase field, within the
-    // spacing of a mate's cover claim, a spot they just failed to reach, or the near half of the band when the far was asked for.
-    private static bool TryScore(EnemyController who, Fight fight, PathGrid grid, FlowField reach, Vector3 stand, Vector3 centre,
-        Vector3 here, float bandNear, float bandFar, float spacing, CoverAsk ask, bool keeping, out float score)
+    // What the stand scores, or false when it is rejected outright: SpotFrame's rules (not walkable, off the pocket's reach,
+    // ground a mate has taken, a spot they just failed to reach), or the near half of the band when the far was asked for.
+    private static bool TryScore(in SpotFrame.Frame f, Vector3 stand, CoverAsk ask, bool keeping, out float score)
     {
         score = 0f;
-        if (!IsWalkableAt(grid, stand)) return false;
-        if (!reach.TryGetDistance(stand, out _)) return false;
-        if (ask.Avoid.HasValue && PathGrid.FlatDistance(stand, ask.Avoid.Value) < spacing * 0.5f) return false;
-        if (fight.IsCoverClaimedNear(stand, spacing, who)) return false;
-
-        float ring = PathGrid.FlatDistance(stand, centre);
-        float mid = (bandNear + bandFar) * 0.5f;
-        if (ask.FarHalf && ring < mid) return false;
-
-        float range = who.Arms.HeldGun.Range;
-        float near = 1f - Mathf.Clamp01(PathGrid.FlatDistance(here, stand) / range);
-        // Floored at half a spacing: a gun whose Min Distance nears its Range has a collapsed band.
-        float half = Mathf.Max(spacing * 0.5f, (bandFar - bandNear) * 0.5f);
-        float band = keeping ? 1f : 1f - Mathf.Clamp01(Mathf.Abs(ring - mid) / half);
+        if (!SpotFrame.Admits(f, stand)) return false;
+        if (ask.FarHalf && PathGrid.FlatDistance(stand, f.Centre) < (f.Near + f.Far) * 0.5f) return false;
 
         float bearing = 0f;
         if (ask.Bearing.HasValue)
         {
-            float angle = Mathf.Atan2(stand.z - centre.z, stand.x - centre.x) * Mathf.Rad2Deg;
+            float angle = Mathf.Atan2(stand.z - f.Centre.z, stand.x - f.Centre.x) * Mathf.Rad2Deg;
             bearing = 1f - Mathf.Abs(Mathf.DeltaAngle(angle, ask.Bearing.Value)) / 180f;
         }
 
-        score = BearingWeight * bearing + NearWeight * near + BandWeight * band;
+        score = BearingWeight * bearing + SpotFrame.Score(f, stand, keeping);
         return true;
     }
 
     // Where she would shoot from, for a shield test, into Tested (live exits: they are where she could step out now): the
     // exit nearest the stand; of the exits on the stand's side of the pocket (90 degrees either side of the bearing from the
     // pocket's origin to the stand), the nearest to the stand in each of three 60 degree bins; and the pocket's centre.
     private static void PickShieldSources(Vector3 stand, HidingPocket pocket)
     {
         Tested.Clear();
         IReadOnlyList<PocketExit> exits = pocket.Exits;
diff --git a/Assets/Scripts/Enemies/EnemyCover.cs b/Assets/Scripts/Enemies/EnemyCover.cs
index fa1c436..337832d 100644
--- a/Assets/Scripts/Enemies/EnemyCover.cs
+++ b/Assets/Scripts/Enemies/EnemyCover.cs
@@ -680,21 +680,21 @@ private void Pick(Fight fight)
         SayNoCover(why);
         PickFiring(fight, avoid);
         RefreshAimTarget();
     }
 
     // No cover: a firing spot round the pocket's centre, with the clear line firing spots always need. In range they hold
     // there; out of range they walk toward it, slowly. The cover pick runs again at the next one.
     private void PickFiring(Fight fight, Vector3? avoid)
     {
         Vector3 centre = _pocket.Centre;
-        if (FiringSpots.TryPick(_enemy, fight, centre, out Vector3 spot, avoid))
+        if (FiringSpots.TryPick(_enemy, fight, centre, fight.PocketReach(_pocket), out Vector3 spot, avoid))
         {
             if (!_hasFiring || PathGrid.FlatDistance(spot, _firing) > 0.01f)
             {
                 if (_firingHold != _pocket.HoldId)
                 {
                     _firingHold = _pocket.HoldId;
                     DebugLog.Info($"{_enemy.name} has no cover and takes a firing spot {PathGrid.FlatDistance(spot, centre):0.#} m from the pocket.", _enemy);
                 }
                 _atFiring = false;
             }
diff --git a/Assets/Scripts/Enemies/Fight.cs b/Assets/Scripts/Enemies/Fight.cs
index fde4b7d..e105267 100644
--- a/Assets/Scripts/Enemies/Fight.cs
+++ b/Assets/Scripts/Enemies/Fight.cs
@@ -33,20 +33,24 @@ public class Fight
     private bool _hasHoldSkip;
     private int _holdSkipReason;
     private float _holdSkipTime;
     // The role each able officer holding the pocket was dealt (CoverRoles.Deal), and the side an extra Holder was asked to cover.
     // Apart from the cover claims: a hold's roles are dealt again when the headcount changes, its claims are not.
     private readonly Dictionary<EnemyController, CoverRole> _roles = new();
     private readonly Dictionary<EnemyController, float> _bearings = new();
     private bool _lastingLoss;
     private float _briefLossSince = float.NaN;
     private readonly HashSet<string> _warned = new();
+    // Reach round the pocket (PocketReach), kept for the fight's life so a new pocket re-floods it instead of allocating.
+    private FlowField _pocketReach;
+    private Vector3 _pocketReachFrom;
+    private bool _pocketReachFlooded;
 
     public Fight(int id, PathGrid floor)
     {
         Id = id;
         Floor = floor;
     }
 
     public int Id { get; }
 
     /// <summary>The floor the first member joined from. Null for a fight of one on no grid.</summary>
@@ -67,50 +71,88 @@ public bool FirstNoSpot()
     }
 
     /// <summary>They take a spot as their. Replaces the one they held.</summary>
     public void Claim(EnemyController who, Vector3 spot) => _claims[who] = spot;
 
     /// <summary>They give up their spot, if they held one. Safe on a destroyed member.</summary>
     public void Release(EnemyController who) => _claims.Remove(who);
 
     public bool TryGetClaim(EnemyController who, out Vector3 spot) => _claims.TryGetValue(who, out spot);
 
-    /// <summary>Whether a claim other than their own lies within spacing of a spot, measured flat.</summary>
-    public bool IsClaimedNear(Vector3 spot, float spacing, EnemyController except)
-    {
-        foreach (KeyValuePair<EnemyController, Vector3> claim in _claims)
-        {
-            if (claim.Key == null || claim.Key == except) continue;
-            if (PathGrid.FlatDistance(claim.Value, spot) < spacing) return true;
-        }
-        return false;
-    }
-
     /// <summary>They take a cover spot as theirs (CoverSpots.TryPick). Replaces the one they held.</summary>
     public void ClaimCover(EnemyController who, CoverSpot spot) => _cover[who] = spot;
 
     /// <summary>They give up their cover, if they held any. Safe on a destroyed member.</summary>
     public void ReleaseCover(EnemyController who) => _cover.Remove(who);
 
     public bool TryGetCover(EnemyController who, out CoverSpot spot) => _cover.TryGetValue(who, out spot);
 
-    /// <summary>Whether a cover claim other than theirs has its stand within spacing of a point, measured flat.</summary>
-    public bool IsCoverClaimedNear(Vector3 point, float spacing, EnemyController except)
+    /// <summary>
+    /// Whether ground a fight mate has taken lies within spacing of a point, measured flat: a firing spot or a cover stand
+    /// alike. Both pickers ask this one question. Each used to check only its own kind of claim, and in a hold the two live
+    /// side by side (an officer with no cover takes a firing spot round the pocket; one still catching up keeps the firing
+    /// spot they had), so two officers could walk to the same place.
+    /// </summary>
+    public bool IsTakenNear(Vector3 point, float spacing, EnemyController except)
     {
+        foreach (KeyValuePair<EnemyController, Vector3> claim in _claims)
+        {
+            if (claim.Key == null || claim.Key == except) continue;
+            if (PathGrid.FlatDistance(claim.Value, point) < spacing) return true;
+        }
         foreach (KeyValuePair<EnemyController, CoverSpot> claim in _cover)
         {
             if (claim.Key == null || claim.Key == except) continue;
             if (PathGrid.FlatDistance(claim.Value.Stand, point) < spacing) return true;
         }
         return false;
     }
 
+    /// <summary>
+    /// Where a member will shoot from, as the spot pickers spread round it: their cover's Peek (Stand, for low cover), else
+    /// their firing spot. False when they have claimed neither.
+    /// </summary>
+    public bool TryGetPlace(EnemyController who, out Vector3 place)
+    {
+        if (_cover.TryGetValue(who, out CoverSpot cover))
+        {
+            place = cover.Peek;
+            return true;
+        }
+        return _claims.TryGetValue(who, out place);
+    }
+
+    /// <summary>
+    /// "Ground they can reach" round a pocket: a field flooded from the pocket's Origin (where she went down, or the nearest
+    /// ground to it), with the chase field's rule and bound. The pocket pickers (cover, a firing spot when there is none) and
+    /// the role deal read it. They read the chase field toward Ruby's transform before, which is where she really is: while
+    /// she was hidden that leaked her true position into the roles (the longest walk went by her, not the pocket), and once
+    /// she slipped away the spots round an unchanged pocket fell off the field. Flooded again only when the pocket's Origin
+    /// moves (a new pocket); a prop moved or destroyed re-floods it on the field's own throttle. Null with no Floor.
+    /// </summary>
+    public FlowField PocketReach(HidingPocket pocket)
+    {
+        if (Floor == null) return null;
+        _pocketReach ??= new FlowField(Floor, PropRule.Forceful);
+        if (!_pocketReachFlooded || PathGrid.FlatDistance(_pocketReachFrom, pocket.Origin) > 0.01f)
+        {
+            _pocketReach.Flood(pocket.Origin);
+            _pocketReachFrom = pocket.Origin;
+            _pocketReachFlooded = true;
+        }
+        else
+        {
+            _pocketReach.Refresh();
+        }
+        return _pocketReach;
+    }
+
     /// <summary>
     /// Their role in the hold of the pocket, None for one who was dealt none (unarmed, not counted able, or not yet dealt in:
     /// an arrival waits for the next deal).
     /// </summary>
     public CoverRole RoleOf(EnemyController who) => who != null && _roles.TryGetValue(who, out CoverRole role) ? role : CoverRole.None;
 
     /// <summary>
     /// Deals them a role, and for an extra Holder the side (degrees round the pocket's centre, as CoverAsk.Bearing) they are to
     /// take cover on. None takes the role away. Only the dealer sets roles, so a deal's log is the whole story.
     /// </summary>
diff --git a/Assets/Scripts/Enemies/FiringSpots.cs b/Assets/Scripts/Enemies/FiringSpots.cs
index 785660f..2faa90b 100644
--- a/Assets/Scripts/Enemies/FiringSpots.cs
+++ b/Assets/Scripts/Enemies/FiringSpots.cs
@@ -1,225 +1,167 @@
 using System.Collections.Generic;
 using UnityEngine;
 
 /// <summary>
-/// Where an armed fighter stands to shoot Ruby: a spot of their own on rings round where they know she is, so a
-/// fight spreads into a loose crossfire instead of everyone closing along one line. A static class with
-/// reused buffers: it runs for every armed fighter about once a second, so it allocates nothing. It
-/// claims spots in the fight but never walks anyone; AggroState does that and asks again when the spot
-/// stops making sense.
+/// Where an armed fighter stands to shoot: a spot of their own on rings round a target, so a fight spreads into a loose
+/// crossfire instead of everyone closing along one line. The target is Ruby where they know she is (AggroState), or the pocket
+/// she hid in when they have no cover round it (EnemyCover). The rings, the rejection rules and the shared score terms are
+/// SpotFrame's, as cover's are; what is a firing spot's own is the clear shot, and not cutting the gun's Min Distance circle
+/// on the way. A static class with reused buffers: it runs for every armed fighter about once a second, so it allocates
+/// nothing. It claims spots in the fight but never walks anyone; its callers do, and ask again when the spot stops making sense.
 /// </summary>
 public static class FiringSpots
 {
-    private const int Angles = 16;
-    private const int Rings = 3;
     private const float RangeMargin = 1f;         // metres inside the gun's Range for the outer ring, so a spot there is in range
-
-    // Score terms, each 0 to 1, times its weight. Spreading round her counts most: it is what stops a clump.
-    private const float NearWeight = 1f;          // near where they stand: no running round her for a spot
-    private const float BandWeight = 0.8f;        // in the middle of their band
-    private const float SpreadWeight = 1.5f;      // a different angle from their fight mates'
-    private const float LineWeight = 1f;          // subtracted: not on a fight mate's line to her
-    private const float SpreadFullAngle = 60f;    // degrees from the nearest fight mate that count as fully spread
-    private const float LineWidth = 1.5f;         // metres either side of a fight mate's line that count as on it
-    private const float KeepMargin = 0.4f;        // a new spot must beat their current one by this, or they stay: near-equal spots flickered
-
+    // A new spot must beat their current one by this, or they stay: near-equal spots flickered. Added, not multiplied, so a
+    // score pushed below zero by a mate's line still gets the bonus.
+    private const float KeepMargin = 0.4f;
     private const int ShotBudget = 4;             // clear-shot rays per pick: the best few, never every candidate
 
     private struct Candidate
     {
         public Vector3 Spot;
         public float Score;
     }
 
     private static readonly List<Candidate> Candidates = new();
-    private static readonly List<Vector3> MateRefs = new();   // where each fight mate stands, or the spot they claimed
-    private static readonly List<float> MateAngles = new();
 
     /// <summary>
-    /// The gun's band, as a distance from Ruby: from its Min Distance out to Range less the range margin. False
+    /// The gun's band, as a distance from the target: from its Min Distance out to Range less the range margin. False
     /// with no gun, so the caller says what applies instead of this inventing one.
     /// </summary>
     public static bool TryGetBand(EnemyController who, out float near, out float far)
     {
         near = far = 0f;
         if (who.Arms == null || who.Arms.HeldGun == null) return false;
         Gun gun = who.Arms.HeldGun;
         near = gun.MinDistance;
         far = Mathf.Max(near, gun.Range - RangeMargin);
         return true;
     }
 
     /// <summary>
-    /// Picks their spot round Ruby. The caller passes her position only when they know where she is (in sight, or
-    /// just gone from it): nothing here reads her true position otherwise. The pick is claimed in the fight, so
-    /// nobody else takes it. False when no candidate is walkable, reachable, unclaimed and in a clear shot;
-    /// their claim is then released and the caller says what applies. avoid is a spot they just failed to reach.
+    /// The floor's shared chase field toward Ruby, refreshed: "ground they can reach" while they know where she is. Null when
+    /// they stand on no grid or have no player. Only for a pick round her: round a pocket, Fight.PocketReach, or the field
+    /// would read where she really is behind the cover.
+    /// </summary>
+    public static FlowField ChaseReach(EnemyController who)
+    {
+        if (who.PlayerTransform == null) return null;
+        PathGrid grid = PathGrid.At(who.transform.position);
+        if (grid == null) return null;
+        // Forceful, as Aggro's rule is. It only refreshes when read as a route, so ask it to.
+        FlowField field = grid.FieldToward(who.PlayerTransform, PropRule.Forceful);
+        field.Refresh();
+        return field;
+    }
+
+    /// <summary>
+    /// Picks their spot round target, on the reach field the caller chose for what it knows (ChaseReach round Ruby,
+    /// Fight.PocketReach round a pocket): nothing here reads her true position. The pick is claimed in the fight, so nobody
+    /// else takes it. False when no candidate is walkable, reachable, untaken and in a clear shot, or reach is null; their
+    /// claim is then released and the caller says what applies. avoid is a spot they just failed to reach.
     /// </summary>
-    public static bool TryPick(EnemyController who, Fight fight, Vector3 ruby, out Vector3 spot, Vector3? avoid = null)
+    public static bool TryPick(EnemyController who, Fight fight, Vector3 target, FlowField reach, out Vector3 spot, Vector3? avoid = null)
     {
         spot = default;
-        if (who.PlayerTransform == null || !TryGetBand(who, out float bandNear, out float bandFar))
-        {
-            fight.Release(who);
-            return false;
-        }
         PathGrid grid = PathGrid.At(who.transform.position);
-        if (grid == null || !grid.Covers(ruby))
+        if (reach == null || grid == null || !grid.Covers(target) || !TryGetBand(who, out float bandNear, out float bandFar))
         {
             fight.Release(who);
             return false;
         }
 
-        // The floor's shared chase field, the same one the hunt walks (Forceful, as Aggro's rule is): "ground
-        // they can reach" is what it reached, out to its own bound. It only refreshes when read as a route, so
-        // ask it to.
-        FlowField reach = grid.FieldToward(who.PlayerTransform, PropRule.Forceful);
-        reach.Refresh();
-
-        // They must be on the field too: ground joined to her says nothing of whether they can walk to it. A body
+        // They must be on the field too: ground joined to the target says nothing of whether they can walk to it. A body
         // beside a wall stands in a clearance-blocked cell; TryGetDistance snaps to walkable ground as the agent does.
         // Cut off, they take the no-spot rule on the once-a-second cadence, not four failed walks a second.
         if (!reach.TryGetDistance(who.transform.position, out _))
         {
             fight.Release(who);
             return false;
         }
 
-        float spacing = who.SpotSpacing;
-        Vector3 here = who.transform.position;
-        CollectMates(who, fight, ruby);
+        var frame = new SpotFrame.Frame
+        {
+            Who = who, Fight = fight, Grid = grid, Reach = reach, Centre = target, Here = who.transform.position,
+            Near = bandNear, Far = bandFar, Spacing = who.SpotSpacing, Avoid = avoid,
+        };
+        SpotFrame.CollectMates(frame);
         Candidates.Clear();
 
         bool hasCurrent = fight.TryGetClaim(who, out Vector3 current);
         if (hasCurrent)
         {
             // Their own spot is a candidate with a bonus, unless it has gone bad: past the band's far side by more
-            // than half a spacing (Ruby has moved), inside the gun's Min Distance (no slack there: they
-            // would walk in, be backed away, and walk in again), or no longer reachable. Within the slack its band
-            // term is full, so a collapsed band cannot make a spot a centimetre off the ring lose to a fresh one.
-            float ring = PathGrid.FlatDistance(current, ruby);
-            if (InKeepBand(ring, bandNear, bandFar, spacing * 0.5f)
-                && TryScore(who, fight, grid, reach, current, ruby, here, bandNear, bandFar, spacing, avoid, out float score, keeping: true))
+            // than half a spacing (the target has moved), inside the gun's Min Distance (no slack there: they
+            // would walk in, be backed away, and walk in again), or no longer reachable.
+            float ring = PathGrid.FlatDistance(current, target);
+            if (InKeepBand(ring, bandNear, bandFar, frame.Spacing * 0.5f) && TryScore(frame, current, keeping: true, out float score))
                 Candidates.Add(new Candidate { Spot = current, Score = score + KeepMargin });
         }
 
-        // A band narrower than half a spacing is one ring: three would be the same spots evaluated three times.
-        int rings = bandFar - bandNear < spacing * 0.5f ? 1 : Rings;
+        int rings = SpotFrame.RingCount(frame);
         for (int r = 0; r < rings; r++)
         {
-            float radius = Mathf.Lerp(bandNear, bandFar, (r + 0.5f) / rings);
-            for (int a = 0; a < Angles; a++)
+            for (int a = 0; a < SpotFrame.Angles; a++)
             {
-                float angle = a * (360f / Angles) * Mathf.Deg2Rad;
-                Vector3 candidate = new(ruby.x + Mathf.Cos(angle) * radius, here.y, ruby.z + Mathf.Sin(angle) * radius);
-                // While Ruby stands still their current spot is one of these points, and it is already in with its bonus.
+                Vector3 candidate = SpotFrame.RingPoint(frame, r, rings, a);
+                // While the target stands still their current spot is one of these points, and it is already in with its bonus.
                 if (hasCurrent && PathGrid.FlatDistance(candidate, current) < 0.01f) continue;
-                if (TryScore(who, fight, grid, reach, candidate, ruby, here, bandNear, bandFar, spacing, avoid, out float score))
+                if (TryScore(frame, candidate, keeping: false, out float score))
                     Candidates.Add(new Candidate { Spot = candidate, Score = score });
             }
         }
 
-        // The best few get the ray, in order: a wall between a spot and her rejects it and the next is tried.
+        // The best few get the ray, in order: a wall between a spot and the target rejects it and the next is tried.
         for (int attempt = 0; attempt < ShotBudget; attempt++)
         {
             int best = -1;
             for (int i = 0; i < Candidates.Count; i++)
                 if (Candidates[i].Score > float.NegativeInfinity && (best < 0 || Candidates[i].Score > Candidates[best].Score)) best = i;
             if (best < 0) break;
 
             Candidate pick = Candidates[best];
-            if (HasClearShot(who, pick.Spot, ruby))
+            if (HasClearShot(who, pick.Spot, target))
             {
                 spot = pick.Spot;
                 fight.Claim(who, spot);
                 return true;
             }
             pick.Score = float.NegativeInfinity;
             Candidates[best] = pick;
         }
 
         fight.Release(who);
         return false;
     }
 
     /// <summary>
-    /// Whether a spot they hold, at this distance from Ruby, still counts as in their band: up to half a spacing
+    /// Whether a spot they hold, at this distance from the target, still counts as in their band: up to half a spacing
     /// past the far side, but never inside the near side, the gun's Min Distance (inside it they are backed away,
-    /// so a spot there would loop). One test for the pick's keep and AggroState's re-pick, so the two cannot
-    /// disagree.
+    /// so a spot there would loop). One test for both pickers' keep and AggroState's re-pick, so they cannot disagree.
     /// </summary>
     public static bool InKeepBand(float ring, float near, float far, float slack) => ring >= near && ring <= far + slack;
 
-    /// <summary>Whether a straight line at eye height from a spot to Ruby crosses nothing solid but characters: the rule sight uses.</summary>
-    public static bool HasClearShot(EnemyController who, Vector3 spot, Vector3 ruby)
+    /// <summary>Whether a straight line at eye height from a spot to the target crosses nothing solid but characters: the rule sight uses.</summary>
+    public static bool HasClearShot(EnemyController who, Vector3 spot, Vector3 target)
     {
         Vector3 eye = new(spot.x, who.EyePosition.y, spot.z);
-        return who.Vision.HasClearSightFrom(eye, ruby, who.Player != null ? who.Player.transform : null);
+        return who.Vision.HasClearSightFrom(eye, target, who.Player != null ? who.Player.transform : null);
     }
 
-    // What the spot scores, or false when it is rejected outright: not walkable, off the chase field, within
-    // the spacing of another member's claim, or the spot they just failed to reach.
-    private static bool TryScore(EnemyController who, Fight fight, PathGrid grid, FlowField reach, Vector3 spot, Vector3 ruby,
-        Vector3 here, float bandNear, float bandFar, float spacing, Vector3? avoid, out float score, bool keeping = false)
+    // What the spot scores, or false when it is rejected outright: SpotFrame's rules, or a walk there that would cut the gun's
+    // Min Distance circle round the target.
+    private static bool TryScore(in SpotFrame.Frame f, Vector3 spot, bool keeping, out float score)
     {
         score = 0f;
-        if (!grid.WorldToCell(spot, out Vector2Int cell) || !grid.IsWalkable(cell)) return false;
-        if (!reach.TryGetDistance(spot, out _)) return false;
-        if (avoid.HasValue && PathGrid.FlatDistance(spot, avoid.Value) < spacing * 0.5f) return false;
-        if (fight.IsClaimedNear(spot, spacing, who)) return false;
+        if (!SpotFrame.Admits(f, spot)) return false;
         // A walk that cuts the gun's Min Distance circle round her would be turned back by backing away: the
         // straight line there must stay outside it. They are already inside it only while backing away, which is
         // not a walk to a spot.
-        float gunMin = who.Arms.HeldGun.MinDistance;
-        if (PathGrid.FlatDistance(here, ruby) >= gunMin && DistanceToSegment(ruby, here, spot) < gunMin) return false;
-
-        float range = who.Arms.HeldGun.Range;
-        float near = 1f - Mathf.Clamp01(PathGrid.FlatDistance(here, spot) / range);
-
-        float mid = (bandNear + bandFar) * 0.5f;
-        // Floored at half a spacing: a gun whose Min Distance nears its Range has a collapsed band, which would
-        // score every spot off the ring by a centimetre as zero.
-        float half = Mathf.Max(spacing * 0.5f, (bandFar - bandNear) * 0.5f);
-        float band = keeping ? 1f : 1f - Mathf.Clamp01(Mathf.Abs(PathGrid.FlatDistance(spot, ruby) - mid) / half);
-
-        float spotAngle = Mathf.Atan2(spot.z - ruby.z, spot.x - ruby.x) * Mathf.Rad2Deg;
-        float gap = 180f;
-        float line = 0f;
-        for (int i = 0; i < MateAngles.Count; i++)
-        {
-            gap = Mathf.Min(gap, Mathf.Abs(Mathf.DeltaAngle(spotAngle, MateAngles[i])));
-            float away = DistanceToSegment(spot, MateRefs[i], ruby);
-            line = Mathf.Max(line, 1f - Mathf.Clamp01(away / LineWidth));
-        }
-        float spread = Mathf.Clamp01(gap / SpreadFullAngle);
+        float gunMin = f.Near;
+        if (PathGrid.FlatDistance(f.Here, f.Centre) >= gunMin && SpotFrame.DistanceToSegment(f.Centre, f.Here, spot) < gunMin) return false;
 
-        score = NearWeight * near + BandWeight * band + SpreadWeight * spread - LineWeight * line;
+        score = SpotFrame.Score(f, spot, keeping);
         return true;
     }
-
-    // Each fight mate's reference point: the spot they claimed, else where they stand. Those still in the fight
-    // only: a destroyed member is skipped, and the board prunes the dead and downed within a frame.
-    private static void CollectMates(EnemyController who, Fight fight, Vector3 ruby)
-    {
-        MateRefs.Clear();
-        MateAngles.Clear();
-        IReadOnlyList<EnemyController> members = fight.Members;
-        for (int i = 0; i < members.Count; i++)
-        {
-            EnemyController mate = members[i];
-            if (mate == null || mate == who) continue;
-            Vector3 point = fight.TryGetClaim(mate, out Vector3 claimed) ? claimed : mate.transform.position;
-            MateRefs.Add(point);
-            MateAngles.Add(Mathf.Atan2(point.z - ruby.z, point.x - ruby.x) * Mathf.Rad2Deg);
-        }
-    }
-
-    private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
-    {
-        float abx = b.x - a.x, abz = b.z - a.z;
-        float lengthSqr = abx * abx + abz * abz;
-        float t = lengthSqr < 0.0001f ? 0f : Mathf.Clamp01(((point.x - a.x) * abx + (point.z - a.z) * abz) / lengthSqr);
-        float dx = point.x - (a.x + abx * t), dz = point.z - (a.z + abz * t);
-        return Mathf.Sqrt(dx * dx + dz * dz);
-    }
 }
diff --git a/Assets/Scripts/States/AggroState.cs b/Assets/Scripts/States/AggroState.cs
index 15aaa9e..024675c 100644
--- a/Assets/Scripts/States/AggroState.cs
+++ b/Assets/Scripts/States/AggroState.cs
@@ -544,21 +544,21 @@ private bool MoveToSpot(bool inSight, Vector3 her)
         }
         return true;
     }
 
     private void PickSpot(Fight fight, Vector3 ruby)
     {
         _lastPick = Time.time;
         _nextPick = Time.time + PickInterval * Random.Range(0.8f, 1.2f);
         _pickNow = false;
         Vector3? avoid = Time.time < _avoidUntil ? _avoid : (Vector3?)null;
-        if (FiringSpots.TryPick(Enemy, fight, ruby, out Vector3 spot, avoid))
+        if (FiringSpots.TryPick(Enemy, fight, ruby, FiringSpots.ChaseReach(Enemy), out Vector3 spot, avoid))
         {
             if (!_hasSpot || PathGrid.FlatDistance(spot, _spot) > 0.01f)
             {
                 DebugLog.Info($"{Enemy.name} takes a firing spot {PathGrid.FlatDistance(spot, ruby):0.#} m from Ruby.", Enemy);
                 _atSpot = false;
             }
             _spot = spot;
             _hasSpot = true;
             return;
         }
diff --git a/docs/architecture/enemy-ai.md b/docs/architecture/enemy-ai.md
index 9e2ffde..82da464 100644
--- a/docs/architecture/enemy-ai.md
+++ b/docs/architecture/enemy-ai.md
@@ -247,29 +247,32 @@ plan, with progress, lives in `docs/specs/2026-09-29-enemy-states-v2.md`.
   A provoked member who hasn't laid eyes on her gives their mates no contact (see **Aggro**).
   **No squads:** a main squad of up to four that closed in, and a standby squad that held back behind it
   and moved up when a main member fell, were built and taken out (user, 2026-11-07). Firing spots spread
   everyone round her (standby, then, on a slightly wider ring), so the squads never showed on screen, and a
   standby member moving up had nowhere new to walk.
   **Firing spots** (`FiringSpots`, a static picker, with claims kept in the `Fight`). An armed member
   with Ruby in sight, or in the glimpse grace, walks to a spot of their own and holds there facing her, firing
   as before, so a fight spreads into a loose crossfire instead of closing along one line. The pick is
   round where they know she is (her true position in sight, where they last saw her in the grace; past that they hunt the guess
   and hold no spot): 16 angles on 3 rings across the gun's band (its Min Distance out to
-  Range less a 1 m range margin). A candidate must be walkable and on the floor's shared chase field
-  (`FieldToward`, read with `TryGetDistance`: "ground they can reach", out to the field's own bound; it
-  refreshes only when read as a route, so the pick asks it to with `FlowField.Refresh`), with them on that
-  field too, not within Spot Spacing (2 m, on `EnemyController`) of another member's claim, and not
-  reached by a straight line that cuts the gun's Min Distance circle round her. Of those the score
-  favours a different angle from their fight mates' (the heaviest weight, which is what spreads them round
-  her), near where they stand, the middle of the band, and not on a mate's line to her; the best few (a
+  Range less a 1 m range margin). The rings, the outright rejections and the shared score terms are `SpotFrame`'s,
+  the same ones cover uses (below); the caller hands in the target and the reach field. Round Ruby that is the
+  floor's shared chase field (`FiringSpots.ChaseReach`: `FieldToward`, read with `TryGetDistance`: "ground they can
+  reach", out to the field's own bound; it refreshes only when read as a route, so it is asked to with
+  `FlowField.Refresh`). A candidate must be walkable and on that field, with them on it too, not within Spot
+  Spacing (2 m, on `EnemyController`) of ground a mate has taken (`Fight.IsTakenNear`: a firing spot or a cover
+  stand alike), and not reached by a straight line that cuts the gun's Min Distance circle round her. Of those the
+  score favours a different angle from their fight mates' (the heaviest weight, which is what spreads them round
+  her), near where they stand, the middle of the band, and not on a mate's line to her (a mate's place is their
+  cover's Peek or their firing spot, else where they stand: `Fight.TryGetPlace`); the best few (a
   budget of 4) then get an eye-height ray, anything solid but characters blocking it, as sight does. Their
-  current spot is kept unless a new one beats it by a margin. They re-picks about once a second
+  current spot is kept unless a new one beats it by 0.4 (added, not a factor). They re-picks about once a second
   (staggered), and at once when their spot falls inside the gun's Min Distance or more than half a spacing past the band's far side, a walk to
   it is refused, or they are backed away from her on the way there (either spot is left
   alone for 3 s); never sooner than 0.25 s after the last pick. A blocked shot no longer re-picks: losing the shot is the glimpse grace, which holds the spot, and past it they hold none. While Ruby runs, her spot leaves their band often, so
   re-picks then come about every 0.25 s rather than every second: bounded, and each costs an A\* re-plan. Backing away inside Min Distance is as
   before, and cornered they stand and fights. With no spot they keep the band behaviour, with a log line
   once per fight. Claims go when they leave Aggro (`AggroState.Exit`), loses their gun or knows nothing of
   her, and the board's prune is the guarantee that a claim never outlives its member. Selected, they draw
   their spot and a line to it. With `Intel` selected in Play, each fight rings its members in red with a
   line joining them. **There are no fire lanes:** nothing stops them firing through a fight mate, though
   bullets don't hit enemies on their feet and spot scoring keeps them off each other's lines to her.
@@ -381,41 +384,50 @@ plan, with progress, lives in `docs/specs/2026-09-29-enemy-states-v2.md`.
       (they walked from cover to cover and in and out of no cover, found in the play-test). One open line is enough to
       watch from; shielding needs every line shut.
     - **Low and tall.** Low cover shields and sees from the spot (`CoverSpot.Peek` is `Stand`). Tall cover shields at
       the spot and sees only from a **peek** a step (Peek Step, 1 m, on the controller) to one side across the line to
       the pocket, if that and the halfway point are walkable; one of the two sides is tried first by their name's hash,
       so two behind one stack don't lean the same way. At the peek they watch and fire, and they step back to the spot
       while the gun is reloading (`GunHolder.IsReloading`).
     - **The pick** is about once a second per officer (staggered 80 to 120%, never within 0.25 s of the last).
       Their **current spot is judged first, outside the ray budget**: still in the band, walkable, reachable and
       unclaimed, and the full test (shielded, then sees from the stand or the peek) still passes. If so it is the
-      incumbent, and a new spot must beat its score by 20%; if not, it is dropped and replaced within about a second (a
+      incumbent, and a new spot must beat its score by 0.6 (added: a factor counted against a held spot whose score a
+      mate's line pushed below zero; larger than firing spots' 0.4 because cover scores run larger); if not, it is dropped and replaced within about a second (a
       crate chained out of the way). One miss on an otherwise valid spot doesn't drop it (`CoverSpot.Misses`) when no
       other spot passes: the exits move with the watch, and it goes on the second consecutive miss, or at once when a
       new spot passes. The ring candidates: 16 angles on 3 rings round the pocket's centre across the gun's band (Min
-      Distance out to Range less the range margin, as firing spots), each walkable, on the floor's chase field with them on
-      it too, not within Spot Spacing of a mate's *cover* claim, not the spot they just failed to reach (left alone 3 s),
-      and on the far half of the band when a role asks (`CoverAsk.FarHalf`). Each also gets **one cheap ray** (from the
+      Distance out to Range less the range margin, as firing spots: `SpotFrame`), each walkable, on the **pocket's reach**
+      with them on it too, not within Spot Spacing of ground a mate has taken (a cover stand or a firing spot alike:
+      `Fight.IsTakenNear`; it checked only cover claims before, and an officer with no cover could take a firing spot on
+      a mate's cover stand), not the spot they just failed to reach (left alone 3 s),
+      and on the far half of the band when a role asks (`CoverAsk.FarHalf`). The pocket's reach (`Fight.PocketReach`) is
+      a field the fight floods from the pocket's Origin and keeps, flooded again only for a new pocket (a prop moved re-floods
+      it on the field's throttle). It was the chase field toward Ruby, which floods from where she really is: while she
+      was hidden that leaked her true position into the pick and the role deal, and once she slipped away the spots
+      round an unchanged pocket fell off it. The no-cover firing spot (below) and the role deal read it too. Each also gets **one cheap ray** (from the
       pocket's exit nearest it, at Ruby's muzzle height, to its chest height, the `IsShielded` rule) and only those
       blocked go on: most ring points in a room are open to the pocket, and ranking by score alone spent the whole
       budget on spots with no cover. Score: the side a role wants round the centre (`CoverAsk.Bearing`, degrees by
-      `Atan2(dz, dx)`, the heaviest weight: an extra Holder's side, see **Roles**), near where they stand, the middle of the
-      band; the best 4 get the full test, and a spot that sees from the stand (low) scores a bonus over one that needs the
+      `Atan2(dz, dx)`, the heaviest weight: an extra Holder's side, see **Roles**), then `SpotFrame`'s terms as firing
+      spots score them: near where they stand, the middle of the band, spread round the pocket from their mates, and not
+      on a mate's line to it (new with the shared frame: Holders bunched on one side, and could stand in the line a mate
+      fires at the cover along); the best 4 get the full test, and a spot that sees from the stand (low) scores a bonus over one that needs the
       peek (tall). Nothing left after the cheap ray (and no incumbent) is `NoneShields`, the no-cover rule below.
     - **Slow moves.** They walk to the spot at Patrol Speed times **Cover Move Speed** (0.6, on the controller),
       body and gun turned on the pocket's nearest exit (or on Ruby when they have her in sight) the whole way, through
       `EnemyMovement.WalkFacing`, which holds the walking heading apart from the facing as the search sweep does. A route
       stops within 0.5 m of the goal, so the last 0.6 m is straight steps (`StepFacing`) to the exact spot, where the
       shield is judged; a step with no progress for 0.75 s is given up and they watch from where they stand, with a log
       line. A walk that is blocked or unreachable drops the spot, avoids it 3 s and picks again at once. A holder moves
       only after their pause (`CatchUp`) and stops when the hold ends; firing at her on sight is never delayed.
-    - **Claims** (`Fight.ClaimCover` and friends) are apart from the firing spots'. They go when the pocket is cleared
+    - **Claims** (`Fight.ClaimCover` and friends) are kept apart from the firing spots' (a hold ending drops one without the other), though both pickers check both. They go when the pocket is cleared
       (`ClearPocket`, which covers the pocket ending, being withdrawn and a new place replacing it), when a holder acts on
       a change in the hold (`ClearPlace`) or leaves Aggro (`Reset`), and when the board prunes a member. A re-flood of
       the same hold keeps them: the next pick re-judges each against the new exits.
     - **No cover** (the user's pick A; a rule, not a fault). When the pick has no answer (`NoCover`, logged once per
       officer per hold), they hold at a firing spot round the pocket's centre (`FiringSpots.TryPick`, the clear line it
       always asks) and look for cover again each second, walking slowly to it once found. A spot is in the gun's band,
       so out of range they walk slowly toward the nearest one that puts the pocket in range. With no firing spot either,
       in range they hold where they stand (logged); out of range they stand with the gun down, with one warning per
       officer per pocket. A pocket with nothing hidden at the moment (`SeenWhole`: she popped out within reach, or the members' eyes
       cover it all, as when an officer joins mid-hold) is `CoverFailure.PocketSeen`, a ruled moment: they keep their
@@ -517,21 +529,21 @@ plan, with progress, lives in `docs/specs/2026-09-29-enemy-states-v2.md`.
       shields them and sees the ground nobody sees now (`CoverAsk.Look`: `SeesPocket` against the pocket's hidden
       cells, not the hold's; the spot they hold is left out and isn't released when none else passes,
       `CoverFailure.NoNewLook`, logged), still in the far half. The claim carries `CoverSpot.ForLook`: while they walk
       there the next picks judge it by the look's own rule and keep it outright while it passes, since the ordinary
       rule (the hold's cells) could fail it and a ring spot like the one they left would turn the slow walk round;
       arriving (they see those cells, so they are hidden no more) or a sign of her ends the flag
       (`EnemyCover.EndLook`). With no cover a Watcher has nothing to move from: the look is skipped, logged once per
       hold and labelled in the overlay (`EnemyCover.NoLook`). It is a careful look from range, not a charge; it
       repeats at most once per Cover Patience. Cover Patience has to stay shorter than Hold Time: `CoverRoles.Deal`
       warns once per fight when it doesn't.
-    - **Two or more: the Holder.** The member with the longest walk to the pocket (the floor's chase field toward her; cut
+    - **Two or more: the Holder.** The member with the longest walk to the pocket (the pocket's reach, `Fight.PocketReach`; cut
       off counts as longest) is the Holder; until the pair's tactic is built (spec 5, "Two" and "Three") every other
       member is a Holder too, in cover firing at the pocket. From four on the extras (neither of the two nearest nor the
       longest walk) ask cover on a **bearing** spread toward the exits nobody watches (`Fight.TryGetBearing`, to
       `CoverAsk.Bearing`): each takes the unwatched exit farthest round from the sides already taken, starting with
       where the other officers stand. With every exit watched or none they ask any side, said in the log.
   - **Suppressing fire** (`EnemyCover.Suppressing`, `SuppressPoint`; `AggroState.HoldShoot`; spec 6). A second fire path
     beside `Shoot`, which fires only at her real position when she is tracked: a Watcher or a Holder at their cover's watch
     point (the stand for low cover, the peek for tall), holding the pocket (not once it is found empty), not looking away or
     facing a noise, not reloading, not tracking her, with Ruby on her feet (`PlayerIsUp`: knocked down or dead behind the
     crate, nobody keeps firing at it) and the point in range, aims at **`SuppressPoint`**, the pocket's exit nearest

## New file: Assets/Scripts/Enemies/SpotFrame.cs
```csharp
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The part of picking a place to stand that firing spots and cover share: candidates on rings round a centre across the gun's
/// band, the rules that reject one outright, and the score terms both use. What makes a place good for its purpose stays with
/// its picker: FiringSpots wants a clear shot at Ruby, CoverSpots wants a spot shielded from the pocket that still sees it.
/// The two were separate copies, and drifted: cover spots ignored firing claims (two officers walked to one place), and never
/// learnt the spread round her or keeping off a mate's line of fire, which mattered once Holders fire at the cover.
/// A static class with reused buffers, as the pickers are: one pick runs at a time, on the main thread, so the mates
/// collected for it stay valid until the next.
/// </summary>
public static class SpotFrame
{
    public const int Angles = 16;
    public const int Rings = 3;

    // Score terms, each 0 to 1, times its weight. Spreading round the centre counts most: it is what stops a clump.
    private const float NearWeight = 1f;          // near where they stand: no running round her for a spot
    private const float BandWeight = 0.8f;        // in the middle of their band
    private const float SpreadWeight = 1.5f;      // a different angle from their fight mates'
    private const float LineWeight = 1f;          // subtracted: not on a fight mate's line to the centre
    private const float SpreadFullAngle = 60f;    // degrees from the nearest fight mate that count as fully spread
    private const float LineWidth = 1.5f;         // metres either side of a fight mate's line that count as on it

    /// <summary>One pick's question: who, round what, on which ground, across which band.</summary>
    public struct Frame
    {
        public EnemyController Who;
        public Fight Fight;
        public PathGrid Grid;
        /// <summary>"Ground they can reach": a candidate off it is rejected. The caller picks it for what it knows (see FiringSpots, CoverSpots).</summary>
        public FlowField Reach;
        /// <summary>What the rings are round: Ruby in sight, or the pocket she hid in.</summary>
        public Vector3 Centre;
        public Vector3 Here;
        public float Near;
        public float Far;
        public float Spacing;
        /// <summary>A spot they just failed to reach: left alone, or the pick would choose it again.</summary>
        public Vector3? Avoid;
    }

    private static readonly List<Vector3> MatePlaces = new();   // where each fight mate stands, or the place they claimed
    private static readonly List<float> MateAngles = new();

    /// <summary>A band narrower than half a spacing is one ring: three would be the same spots evaluated three times.</summary>
    public static int RingCount(in Frame f) => f.Far - f.Near < f.Spacing * 0.5f ? 1 : Rings;

    /// <summary>The candidate on a ring (0 to rings - 1) at an angle step (0 to Angles - 1), at the height they stand.</summary>
    public static Vector3 RingPoint(in Frame f, int ring, int rings, int angle)
    {
        float radius = Mathf.Lerp(f.Near, f.Far, (ring + 0.5f) / rings);
        float a = angle * (360f / Angles) * Mathf.Deg2Rad;
        return new Vector3(f.Centre.x + Mathf.Cos(a) * radius, f.Here.y, f.Centre.z + Mathf.Sin(a) * radius);
    }

    /// <summary>
    /// Gathers each fight mate's place, for the spread and line terms: where they will shoot from (their cover's Peek, or their
    /// firing spot), else where they stand. Those still in the fight only: a destroyed member is skipped, and the board prunes
    /// the dead and downed within a frame. Call once per pick, before Score.
    /// </summary>
    public static void CollectMates(in Frame f)
    {
        MatePlaces.Clear();
        MateAngles.Clear();
        IReadOnlyList<EnemyController> members = f.Fight.Members;
        for (int i = 0; i < members.Count; i++)
        {
            EnemyController mate = members[i];
            if (mate == null || mate == f.Who) continue;
            Vector3 place = f.Fight.TryGetPlace(mate, out Vector3 claimed) ? claimed : mate.transform.position;
            MatePlaces.Add(place);
            MateAngles.Add(Mathf.Atan2(place.z - f.Centre.z, place.x - f.Centre.x) * Mathf.Rad2Deg);
        }
    }

    /// <summary>
    /// Whether a stand may be considered at all: walkable, on the reach field, not the spot they just failed to reach, and not
    /// within a spacing of ground a fight mate has taken, a firing spot or a cover stand alike.
    /// </summary>
    public static bool Admits(in Frame f, Vector3 stand)
    {
        if (!IsWalkableAt(f.Grid, stand)) return false;
        if (!f.Reach.TryGetDistance(stand, out _)) return false;
        if (f.Avoid.HasValue && PathGrid.FlatDistance(stand, f.Avoid.Value) < f.Spacing * 0.5f) return false;
        if (f.Fight.IsTakenNear(stand, f.Spacing, f.Who)) return false;
        return true;
    }

    /// <summary>
    /// The terms both pickers score: near where they stand, the middle of the band, spread from their mates round the centre,
    /// less being on a mate's line to it. keeping scores the spot they hold: its band term is full, so a spot a hair off the
    /// ring can't lose to a fresh one, and a collapsed band can't score it zero. CollectMates first.
    /// </summary>
    public static float Score(in Frame f, Vector3 stand, bool keeping)
    {
        float range = f.Who.Arms.HeldGun.Range;
        float near = 1f - Mathf.Clamp01(PathGrid.FlatDistance(f.Here, stand) / range);

        float mid = (f.Near + f.Far) * 0.5f;
        // Floored at half a spacing: a gun whose Min Distance nears its Range has a collapsed band, which would score every
        // spot off the ring by a centimetre as zero.
        float half = Mathf.Max(f.Spacing * 0.5f, (f.Far - f.Near) * 0.5f);
        float band = keeping ? 1f : 1f - Mathf.Clamp01(Mathf.Abs(PathGrid.FlatDistance(stand, f.Centre) - mid) / half);

        float angle = Mathf.Atan2(stand.z - f.Centre.z, stand.x - f.Centre.x) * Mathf.Rad2Deg;
        float gap = 180f;
        float line = 0f;
        for (int i = 0; i < MateAngles.Count; i++)
        {
            gap = Mathf.Min(gap, Mathf.Abs(Mathf.DeltaAngle(angle, MateAngles[i])));
            float away = DistanceToSegment(stand, MatePlaces[i], f.Centre);
            line = Mathf.Max(line, 1f - Mathf.Clamp01(away / LineWidth));
        }
        float spread = Mathf.Clamp01(gap / SpreadFullAngle);

        return NearWeight * near + BandWeight * band + SpreadWeight * spread - LineWeight * line;
    }

    public static bool IsWalkableAt(PathGrid grid, Vector3 point) => grid.WorldToCell(point, out Vector2Int cell) && grid.IsWalkable(cell);

    public static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        float abx = b.x - a.x, abz = b.z - a.z;
        float lengthSqr = abx * abx + abz * abz;
        float t = lengthSqr < 0.0001f ? 0f : Mathf.Clamp01(((point.x - a.x) * abx + (point.z - a.z) * abz) / lengthSqr);
        float dx = point.x - (a.x + abx * t), dz = point.z - (a.z + abz * t);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
```
