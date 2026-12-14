using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where a pair's double peek stands (spec 2026-11-25-crate-fight, 5): both settling into cover and holding her down, the Charger
/// rushing the corner, or the Charger there and the Coverer peeking after their Peek Delay. One phase per fight, set by the
/// board, so the two read the same one and can't each decide the charge has begun.
/// </summary>
public enum PeekPhase { Settling, Charging, Peeking }

/// <summary>
/// One fight: the enemies in Aggro (or Rearm, which hands back to it) on a floor, all equal. A plain record
/// the FightBoard fills and keeps; it decides nothing itself, so membership changes in one place only. It
/// holds the firing spots its members claim, and the place Ruby went down behind cover when it holds one. A
/// main squad of four with a standby squad holding back behind it was built and taken out (user, 2026-11-07):
/// firing spots spread everyone round Ruby, so the squads never showed on screen.
/// </summary>
public class Fight
{
    private readonly List<EnemyController> _members = new();
    // The firing spot each armed member has claimed. Cleared by the board when a member leaves, so a claim
    // can't outlive its owner.
    private readonly Dictionary<EnemyController, Vector3> _claims = new();
    // What each firing spot was picked round (Ruby, where they last saw her, or a pocket's centre), kept with the claim and
    // read only by the overlay, which draws the band there: the band is round the target, not round the officer.
    private readonly Dictionary<EnemyController, Vector3> _claimCentres = new();
    // The way out each member hunting out of sight was handed (HuntAssigner), from the plan below. Cleared by the
    // board when a member leaves or stops hunting, so a slot can't outlive its holder.
    private readonly Dictionary<EnemyController, HuntSlot> _slots = new();
    // Holders kept on a slot from an earlier plan because they haven't heard the current plan's fact yet.
    private readonly HashSet<EnemyController> _heldOver = new();
    private bool _hasFailedFact;
    private float _failedFactTime;
    private Vector3 _failedFactPosition;
    private bool _loggedNoSpot;
    // The cover each officer holding the pocket has claimed (CoverSpots), apart from the firing spots: cover is round
    // the pocket, firing spots round Ruby, and a hold ending must be able to drop the one without the other.
    private readonly Dictionary<EnemyController, CoverSpot> _cover = new();
    private bool _loggedNoMuzzle;
    private HidingPocket _checkedPocket;
    private int _unjudgedHold = -1;   // HoldId the found-or-popped-out warning was given for
    // The pop-out being watched for the leaving test (TrackPopOut): the hold it is in (-1 when none), the point she is
    // measured from, her distance from it at the last advance and when, and since when she has kept moving away (NaN
    // while she isn't).
    private int _popOutHold = -1;
    private Vector3 _popOutFrom;
    private float _popOutDistance;
    private float _popOutAt;
    private float _popOutAwaySince = float.NaN;
    private bool _hasPocketDecision;
    private float _pocketDecisionTime;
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
    // Reach round the pocket (PocketReach), kept for the fight's life so a new pocket re-floods it instead of allocating.
    private FlowField _pocketReach;
    private Vector3 _pocketReachFrom;
    private bool _pocketReachFlooded;

    public Fight(int id, PathGrid floor)
    {
        Id = id;
        Floor = floor;
    }

    public int Id { get; }

    /// <summary>The floor the first member joined from. Null for a fight of one on no grid.</summary>
    public PathGrid Floor { get; }

    public IReadOnlyList<EnemyController> Members => _members;
    public int Count => _members.Count;

    // Only the board changes membership, so the invariant (one fight per enemy) is kept in one class.
    internal List<EnemyController> MemberList => _members;

    /// <summary>Says once per fight that someone found no firing spot: true the first time only, so the log line isn't repeated every pick.</summary>
    public bool FirstNoSpot()
    {
        if (_loggedNoSpot) return false;
        _loggedNoSpot = true;
        return true;
    }

    /// <summary>They take a spot as their. Replaces the one they held.</summary>
    public void Claim(EnemyController who, Vector3 spot, Vector3 centre)
    {
        _claims[who] = spot;
        _claimCentres[who] = centre;
    }

    /// <summary>They give up their spot, if they held one. Safe on a destroyed member.</summary>
    public void Release(EnemyController who)
    {
        _claims.Remove(who);
        _claimCentres.Remove(who);
    }

    public bool TryGetClaim(EnemyController who, out Vector3 spot) => _claims.TryGetValue(who, out spot);

    /// <summary>What their firing spot was picked round, for the overlay's band. False with no spot.</summary>
    public bool TryGetClaimCentre(EnemyController who, out Vector3 centre) => _claimCentres.TryGetValue(who, out centre);

    /// <summary>They take a cover spot as theirs (CoverSpots.TryPick). Replaces the one they held.</summary>
    public void ClaimCover(EnemyController who, CoverSpot spot) => _cover[who] = spot;

    /// <summary>They give up their cover, if they held any. Safe on a destroyed member.</summary>
    public void ReleaseCover(EnemyController who) => _cover.Remove(who);

    public bool TryGetCover(EnemyController who, out CoverSpot spot) => _cover.TryGetValue(who, out spot);

    /// <summary>
    /// Whether ground a fight mate has taken lies within spacing of a point, measured flat: a firing spot or a cover stand
    /// alike. Both pickers ask this one question. Each used to check only its own kind of claim, and in a hold the two live
    /// side by side (an officer with no cover takes a firing spot round the pocket; one still catching up keeps the firing
    /// spot they had), so two officers could walk to the same place.
    /// </summary>
    public bool IsTakenNear(Vector3 point, float spacing, EnemyController except)
    {
        foreach (KeyValuePair<EnemyController, Vector3> claim in _claims)
        {
            if (claim.Key == null || claim.Key == except) continue;
            if (VelocityUtil.FlatDistance(claim.Value, point) < spacing) return true;
        }
        foreach (KeyValuePair<EnemyController, CoverSpot> claim in _cover)
        {
            if (claim.Key == null || claim.Key == except) continue;
            if (VelocityUtil.FlatDistance(claim.Value.Stand, point) < spacing) return true;
        }
        return false;
    }

    /// <summary>
    /// Where a member will shoot from, as the spot pickers spread round it: their cover's Peek (Stand, for low cover), else
    /// their firing spot. False when they have claimed neither.
    /// </summary>
    public bool TryGetPlace(EnemyController who, out Vector3 place)
    {
        if (_cover.TryGetValue(who, out CoverSpot cover))
        {
            place = cover.Peek;
            return true;
        }
        return _claims.TryGetValue(who, out place);
    }

    /// <summary>
    /// "Ground they can reach" round a pocket: a field flooded from the pocket's Origin (where she went down, or the nearest
    /// ground to it), with the chase field's rule and bound. The pocket pickers (cover, a firing spot when there is none) and
    /// the role deal read it. They read the chase field toward Ruby's transform before, which is where she really is: while
    /// she was hidden that leaked her true position into the roles (the longest walk went by her, not the pocket), and once
    /// she slipped away the spots round an unchanged pocket fell off the field. Flooded again only when the pocket's Origin
    /// moves (a new pocket); a prop moved or destroyed re-floods it on the field's own throttle. Null with no Floor, or when
    /// no ground near the Origin is walkable under the chase field's rule (warned once per hold): an empty field would read
    /// as every officer cut off, a ruled case, and hide the fault.
    /// </summary>
    public FlowField PocketReach(HidingPocket pocket)
    {
        if (Floor == null) return null;
        _pocketReach ??= new FlowField(Floor, PropRule.Forceful, null);
        if (!_pocketReachFlooded || VelocityUtil.FlatDistance(_pocketReachFrom, pocket.Origin) > 0.01f)
        {
            _pocketReach.Flood(pocket.Origin, Floor.MaxFlowDistance);
            _pocketReachFrom = pocket.Origin;
            _pocketReachFlooded = true;
        }
        else
        {
            // A rebake can re-flood it here and lose the goal, so the check below covers this branch too.
            _pocketReach.Refresh(Time.time);
        }

        if (_pocketReach.HasGoal) return _pocketReach;
        if (FirstWarning($"pocket reach empty {pocket.HoldId}"))
            Debug.LogWarning($"{this}: no walkable ground near the pocket's origin {pocket.Origin} under the Forceful rule, so the pocket has no reach: nobody can take cover round it or have their walk measured (said once per pocket).");
        return null;
    }

    /// <summary>
    /// Their role in the hold of the pocket, None for one who was dealt none (unarmed, not counted able, or not yet dealt in:
    /// an arrival waits for the next deal).
    /// </summary>
    public CoverRole RoleOf(EnemyController who) => who != null && _roles.TryGetValue(who, out CoverRole role) ? role : CoverRole.None;

    /// <summary>
    /// Deals them a role, and for an extra Holder the side (degrees round the pocket's centre, as CoverAsk.Bearing) they are to
    /// take cover on. None takes the role away. Only the dealer sets roles, so a deal's log is the whole story.
    /// </summary>
    public void SetRole(EnemyController who, CoverRole role, float? bearing = null)
    {
        if (role == CoverRole.None)
        {
            _roles.Remove(who);
            _bearings.Remove(who);
            return;
        }
        _roles[who] = role;
        if (bearing.HasValue) _bearings[who] = bearing.Value;
        else _bearings.Remove(who);
    }

    /// <summary>The side they were asked to cover, if the deal gave them one.</summary>
    public bool TryGetBearing(EnemyController who, out float degrees) => _bearings.TryGetValue(who, out degrees);

    /// <summary>Who holds a role, for the dealer and the overlay.</summary>
    public IReadOnlyDictionary<EnemyController, CoverRole> Roles => _roles;

    /// <summary>
    /// A member left the fight (dead, grabbed, knocked down, searching): their role goes with them, and the loss is lasting,
    /// so the board deals again at once. Kept here and not in the board so a role can't outlive its holder, as claims can't.
    /// </summary>
    public void LoseRole(EnemyController who)
    {
        if (!_roles.Remove(who)) return;
        _bearings.Remove(who);
        _lastingLoss = true;
    }

    // True once after a lasting loss, for the board's decision: it re-deals at once and the flag starts over.
    internal bool TakeLastingLoss()
    {
        bool lasting = _lastingLoss;
        _lastingLoss = false;
        return lasting;
    }

    /// <summary>When a role-holder stopped being able without leaving the fight (rearming, provoked, out of range), or NaN while none is gone.</summary>
    internal float BriefLossSince
    {
        get => _briefLossSince;
        set => _briefLossSince = value;
    }

    /// <summary>When roles were last dealt, for the once-a-second limit on an arrival's deal. Negative infinity before the first.</summary>
    public float LastDeal { get; private set; } = float.NegativeInfinity;

    /// <summary>How many were able at the last deal, -1 before any: what the count changed from.</summary>
    public int DealtCount { get; private set; } = -1;

    /// <summary>The hold (HidingPocket.HoldId) the last deal was for, 0 before any: a new hold deals at once, a re-flood of it doesn't.</summary>
    public int DealtHold { get; private set; }

    /// <summary>
    /// Starts a deal: every role goes except those in keep (a charge under way is never dealt again unless the charger is the one
    /// lost), and the deal is stamped, so a loss waiting out its second and the arrival limit start from it.
    /// </summary>
    internal void BeginDeal(int holdId, int count, List<EnemyController> keep)
    {
        var kept = new List<KeyValuePair<EnemyController, CoverRole>>();
        foreach (EnemyController who in keep) kept.Add(new KeyValuePair<EnemyController, CoverRole>(who, _roles[who]));
        _roles.Clear();
        _bearings.Clear();
        foreach (KeyValuePair<EnemyController, CoverRole> pair in kept) _roles[pair.Key] = pair.Value;
        _lastingLoss = false;
        _briefLossSince = float.NaN;
        LastDeal = Time.time;
        DealtCount = count;
        DealtHold = holdId;
    }

    /// <summary>True the first time a warning with this key is asked for in this fight: a fault the dealer meets again each deal says so once.</summary>
    public bool FirstWarning(string key) => _warned.Add(key);

    /// <summary>Says once per fight that Ruby's muzzle height is unknown (nothing can be shielded from it): true the first time only.</summary>
    public bool FirstNoMuzzle()
    {
        if (_loggedNoMuzzle) return false;
        _loggedNoMuzzle = true;
        return true;
    }

    /// <summary>True the first time it is asked of this pocket: the board checks a built pocket once, when it first sees it.</summary>
    public bool FirstSeenPocket(HidingPocket pocket)
    {
        if (_checkedPocket == pocket) return false;
        _checkedPocket = pocket;
        return true;
    }

    /// <summary>
    /// True the first time it is asked in this hold (HoldId, so a re-flood is the same hold): the board warns once when it
    /// can't tell whether she was found or popped out.
    /// </summary>
    public bool FirstUnjudgedSighting(HidingPocket pocket)
    {
        if (_unjudgedHold == pocket.HoldId) return false;
        _unjudgedHold = pocket.HoldId;
        return true;
    }

    /// <summary>
    /// Follows Ruby through a pop-out, one call per advance while she is seen on ground of the pocket a watcher already saw:
    /// whether she keeps moving away from the hidden ground she went into (its centre when the pop-out began, fixed so a
    /// refresh that shrinks the hidden ground under her doesn't read as her moving), at least MinHeadingSpeed between two
    /// advances. away is how long she has kept that up, 0 while she isn't: a peek stops or turns back, a run-past keeps
    /// going. True on the call that starts a pop-out, for the board's log. Only positions she is seen at, never her velocity.
    /// </summary>
    public bool TrackPopOut(HidingPocket pocket, Vector3 her, float now, out float away)
    {
        away = 0f;
        if (_popOutHold != pocket.HoldId)
        {
            _popOutHold = pocket.HoldId;
            _popOutFrom = pocket.Centre;
            _popOutDistance = VelocityUtil.FlatDistance(her, _popOutFrom);
            _popOutAt = now;
            _popOutAwaySince = float.NaN;
            return true;
        }
        float distance = VelocityUtil.FlatDistance(her, _popOutFrom);
        float dt = now - _popOutAt;
        if (dt > 0f)
        {
            bool movingAway = (distance - _popOutDistance) / dt >= EnemyAwareness.MinHeadingSpeed;
            if (!movingAway) _popOutAwaySince = float.NaN;
            else if (float.IsNaN(_popOutAwaySince)) _popOutAwaySince = _popOutAt;
            _popOutDistance = distance;
            _popOutAt = now;
        }
        if (!float.IsNaN(_popOutAwaySince)) away = now - _popOutAwaySince;
        return false;
    }

    /// <summary>The point TrackPopOut measures her from, and her distance from it at the last call: for the board's log.</summary>
    public Vector3 PopOutFrom => _popOutFrom;
    public float PopOutDistance => _popOutDistance;

    /// <summary>She is out of sight, back on hidden ground, or the hold is over: the next pop-out starts afresh.</summary>
    public void EndPopOut() => _popOutHold = -1;

    /// <summary>The ways out of where Ruby was last known to vanish, made from the newest fact a hunter holds. Null when there is none.</summary>
    public HuntPlan Plan { get; private set; }

    /// <summary>Takes a new plan. The slots stay: HuntAssigner reads the old ones to keep holders on routes near them.</summary>
    public void SetPlan(HuntPlan plan) => Plan = plan;

    public IReadOnlyDictionary<EnemyController, HuntSlot> Slots => _slots;

    public bool TryGetSlot(EnemyController who, out HuntSlot slot) => _slots.TryGetValue(who, out slot);

    /// <summary>A slot from the current plan: it is no longer held over.</summary>
    public void SetSlot(EnemyController who, HuntSlot slot)
    {
        _slots[who] = slot;
        _heldOver.Remove(who);
    }

    /// <summary>
    /// They keep the slot they hold from an earlier plan: they haven't heard this plan's fact, and standing where they
    /// were beats walking back to the one guess everyone shared. Replaced by a real slot once they hear it.
    /// </summary>
    public void HoldOver(EnemyController who) => _heldOver.Add(who);

    public bool IsHeldOver(EnemyController who) => _heldOver.Contains(who);

    /// <summary>They give up their way out, if they held one. Safe on a destroyed member.</summary>
    public void ReleaseSlot(EnemyController who)
    {
        _slots.Remove(who);
        _heldOver.Remove(who);
    }

    /// <summary>No plan could be made from this fact (said at the time): don't try again until the fact changes, or it floods and logs every frame.</summary>
    public void NotePlanFailed(RubyFact fact)
    {
        _hasFailedFact = true;
        _failedFactTime = fact.Time;
        _failedFactPosition = fact.Position;
    }

    public bool PlanFailedFor(RubyFact fact) => _hasFailedFact && fact.Time == _failedFactTime && VelocityUtil.FlatDistance(fact.Position, _failedFactPosition) <= 0.01f;

    /// <summary>
    /// The place Ruby went down behind cover that the fight holds (HidingPocket), or null. Only the board sets it, in
    /// its advance, so every member and the table read the same pocket on the same frame.
    /// </summary>
    public HidingPocket Pocket { get; private set; }

    /// <summary>
    /// No ground within Pocket Reach of where she went down is hidden from the members any more and nobody has her: she
    /// slipped out, and each holder searches after their own pause (EnemyCover, AggroState.LostPlayer). Written only by
    /// the board, so the table reads this frame's.
    /// </summary>
    public bool PocketFoundEmpty { get; private set; }

    /// <summary>
    /// Holds a pocket: a new one, or one re-flooded near the last (she popped out and ducked back). Cover claims and
    /// roles stay, so a pocket that only moved doesn't send anyone out of cover, and a re-flood keeps the hold's start
    /// (HidingPocket.HoldSince), so a holder still on an earlier fact of the same hold keeps knowing it. The board
    /// clears first for a new place, so only a re-flood finds a pocket here. A new pocket isn't known empty.
    /// </summary>
    public void SetPocket(HidingPocket pocket)
    {
        if (Pocket != null) pocket.ContinueHold(Pocket);
        Pocket = pocket;
        PocketFoundEmpty = false;
    }

    /// <summary>
    /// Stops holding: she's in the open, it was found empty and its holders have left, or a new place couldn't be
    /// held. Cover claims go with it (and roles, once the fight hands them out): they belong to this pocket. The hold's
    /// start goes too: the next pocket set begins a hold of its own.
    /// </summary>
    public void ClearPocket()
    {
        Pocket = null;
        PocketFoundEmpty = false;
        // Roles are dealt for a hold, and the next pocket's first deal is a new one.
        _roles.Clear();
        _bearings.Clear();
        _lastingLoss = false;
        _briefLossSince = float.NaN;
        DealtCount = -1;
        DealtHold = 0;
        SetPeek(PeekPhase.Settling, null, float.NaN);
        EndCheck();
        // Cover is round the pocket: with it gone every claim is. Each holder drops their own side of it when they act on
        // the change (EnemyCover.CatchUp), after their pause.
        _cover.Clear();
    }

    public void MarkPocketEmpty() => PocketFoundEmpty = true;

    /// <summary>The double peek's phase (FightBoard sets it). Settling whenever no Charger is dealt.</summary>
    public PeekPhase Peek { get; private set; }

    /// <summary>When the phase began; in Settling, when both of the pair first stood in place (NaN until they have).</summary>
    public float PeekSince { get; private set; } = float.NaN;

    /// <summary>The Charger the phase is for: a new Charger starts the peek over from Settling.</summary>
    public EnemyController PeekCharger { get; private set; }

    /// <summary>Moves the double peek on, or starts it over for a new Charger (null: no peek, Settling). Only the board calls it.</summary>
    internal void SetPeek(PeekPhase phase, EnemyController charger, float since)
    {
        Peek = phase;
        PeekCharger = charger;
        PeekSince = since;
    }

    /// <summary>
    /// She was seen within reach of a pocket found empty while its holders were still taking that in, each in their own
    /// time: she is on it after all, so it isn't empty, and those who haven't gone to search yet keep holding it.
    /// </summary>
    public void WithdrawPocketEmpty() => PocketFoundEmpty = false;

    /// <summary>
    /// The holder sent to look round the pocket's corner before the hold gives up (the user's pick, 2026-12-14): Hold Time ran
    /// out with ground still hidden, and nobody hunts on until someone has looked. Null with no check under way. Only the
    /// board sets it; the checker's EnemyCover reads it and walks.
    /// </summary>
    public EnemyController Checker { get; private set; }

    /// <summary>When the check began, for its time limit.</summary>
    public float CheckSince { get; private set; } = float.NaN;

    /// <summary>When the checker was first seen done (at the corner, or gave the walk up): NaN until then.</summary>
    public float CheckedAt { get; internal set; } = float.NaN;

    /// <summary>The check ran for this hold already: a hold checks once, and Hold Time running out again lets go of it.</summary>
    public int CheckedHold { get; private set; } = -1;

    internal void BeginCheck(EnemyController who, int holdId)
    {
        Checker = who;
        CheckSince = Time.time;
        CheckedAt = float.NaN;
        CheckedHold = holdId;
    }

    /// <summary>Ends the check. again: it was called off by a sign of her, so the next time Hold Time runs out checks afresh.</summary>
    internal void EndCheck(bool again = false)
    {
        if (again) CheckedHold = -1;
        Checker = null;
        CheckSince = float.NaN;
        CheckedAt = float.NaN;
    }

    /// <summary>
    /// When anyone in the fight last had a sign of Ruby, as the board saw it in its advance: her in contact, or a noise of
    /// hers a holder heard (the user's pick, 2026-11-26). The Hold Time backstop counts from it (or from the pocket's own
    /// sighting, if that is newer), so a re-flood never restarts the clock on its own: only a sign of her does. Never
    /// officers' own fire: EnemySenses decides what is hers.
    /// </summary>
    public float LastContact { get; private set; } = float.NegativeInfinity;

    public void NoteContact(float time) => NoteSign(time);

    /// <summary>A sign of her (contact, or a noise of hers heard): the newest one counts, so a late-arriving older noise can't wind the clock back.</summary>
    public void NoteSign(float time) => LastContact = Mathf.Max(LastContact, time);

    /// <summary>
    /// How long nobody in the fight has had a sign of her, for the Hold Time backstop and its overlay: since the last contact
    /// or noise of hers the board saw, or the pocket's own sighting if that is newer. One formula, so the overlay can't drift from the rule.
    /// </summary>
    public float Unseen(HidingPocket pocket) => Time.time - Mathf.Max(LastContact, pocket.Fact.Time);

    /// <summary>
    /// True the first time the board puts off or skips deciding a hold for this reason and this sighting, so each
    /// "why not yet" is said once and not every frame. Starts over with every decision.
    /// </summary>
    public bool FirstHoldSkip(int reason, float factTime)
    {
        if (_hasHoldSkip && reason == _holdSkipReason && factTime == _holdSkipTime) return false;
        _hasHoldSkip = true;
        _holdSkipReason = reason;
        _holdSkipTime = factTime;
        return true;
    }

    /// <summary>
    /// The fight has decided whether to hold where she went down for this sighting (held it, too far, or no pocket
    /// could be made). Remembered past ClearPocket: a pocket found empty would otherwise be held again from the same
    /// sighting the moment it was dropped, and a "too far" would flood and log every frame.
    /// </summary>
    public void NotePocketDecided(RubyFact fact)
    {
        _hasPocketDecision = true;
        _pocketDecisionTime = fact.Time;
        _hasHoldSkip = false;
    }

    /// <summary>Whether a sighting is no newer than the last one the fight decided a hold for.</summary>
    public bool PocketDecidedFor(RubyFact fact) => _hasPocketDecision && fact.Time <= _pocketDecisionTime;

    public override string ToString() => $"fight #{Id}";
}
