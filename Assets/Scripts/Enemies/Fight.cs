using System.Collections.Generic;
using UnityEngine;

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
    private HidingPocket _checkedPocket;
    private bool _hasPocketDecision;
    private float _pocketDecisionTime;
    private bool _hasHoldSkip;
    private int _holdSkipReason;
    private float _holdSkipTime;
    // Members whose walk to check the pocket failed in this hold (BarFromLeading): the next pick passes them over, or the
    // same blocked lead would be picked again at once. Cleared with the hold.
    private readonly HashSet<EnemyController> _barred = new();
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

    /// <summary>
    /// They take a spot as theirs: a firing spot round Ruby, or where they stopped closing in on a pocket (EnemyHold). Replaces
    /// the one they held.
    /// </summary>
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

    /// <summary>
    /// Whether ground a fight mate has taken lies within spacing of a point, measured flat: a firing spot or a hold's stop
    /// alike, since both are claims. The firing spot picker and the hold's close-in ask this one question, so a member
    /// still on the firing spot they had and a mate closing in on a pocket can't end up on the same place.
    /// </summary>
    public bool IsTakenNear(Vector3 point, float spacing, EnemyController except)
    {
        foreach (KeyValuePair<EnemyController, Vector3> claim in _claims)
        {
            if (claim.Key == null || claim.Key == except) continue;
            if (VelocityUtil.FlatDistance(claim.Value, point) < spacing) return true;
        }
        return false;
    }

    /// <summary>
    /// "Ground they can reach" round a pocket: a field flooded from the pocket's Origin (where she went down, or the nearest
    /// ground to it), with the chase field's rule and bound. The pick of the check's lead reads it for each member's walk.
    /// The chase field toward Ruby's transform would read where she really is: while she was hidden that leaked her true
    /// position into the pick (the shortest walk went by her, not the pocket). Flooded again only when the pocket's Origin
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
            Debug.LogWarning($"{this}: no walkable ground near the pocket's origin {pocket.Origin} under the Forceful rule, so the pocket has no reach: nobody can have their walk to it measured (said once per pocket).");
        return null;
    }

    /// <summary>True the first time a warning with this key is asked for in this fight: a fault the dealer meets again each deal says so once.</summary>
    public bool FirstWarning(string key) => _warned.Add(key);

    /// <summary>True the first time it is asked of this pocket: the board checks a built pocket once, when it first sees it.</summary>
    public bool FirstSeenPocket(HidingPocket pocket)
    {
        if (_checkedPocket == pocket) return false;
        _checkedPocket = pocket;
        return true;
    }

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
    /// slipped out, or the check's lead stood where she went down and nobody has her: each holder searches after their own
    /// pause (EnemyHold, AggroState.LostPlayer). Written only by
    /// the board, so the table reads this frame's.
    /// </summary>
    public bool PocketFoundEmpty { get; private set; }

    /// <summary>
    /// The one holder who walks to where Ruby went down once the pocket is found empty, so the player sees someone go and
    /// stand there puzzled (AggroState.Exit's ChecksSpot request); the rest search from where they stand. Null when nobody
    /// can walk there (warned by the board). Outlives EndCheck: the board ends the check in the same advance that finds the
    /// pocket empty, before any holder has left Aggro to read this.
    /// </summary>
    public EnemyController EmptyPocketLead { get; private set; }

    /// <summary>
    /// Holds a pocket: a new one, or one re-flooded near the last (she vanished again near it). A re-flood keeps the
    /// hold's start (HidingPocket.HoldSince), so a holder still on an earlier fact of the same hold keeps knowing it. The
    /// board clears first for a new place, so only a re-flood finds a pocket here. A new pocket isn't known empty, and
    /// whoever was barred from leading may lead again: the walk is to a new place.
    /// </summary>
    public void SetPocket(HidingPocket pocket)
    {
        if (Pocket != null) pocket.ContinueHold(Pocket);
        Pocket = pocket;
        PocketFoundEmpty = false;
        EmptyPocketLead = null;
        // A fresh sighting is fresher than a noise heard before it: a stale wish must not start a check at once.
        NoiseStart = null;
        _barred.Clear();
    }

    /// <summary>
    /// Stops holding: she's in the open, it was found empty and its holders have left, or a new place couldn't be
    /// held. The check and who was barred from leading it go with it; each holder gives up the spot they stopped at when
    /// they act on the change (EnemyHold.CatchUp), which leaving a hold does at once.
    /// </summary>
    public void ClearPocket()
    {
        Pocket = null;
        PocketFoundEmpty = false;
        EmptyPocketLead = null;
        NoiseStart = null;
        EndCheck();
        _barred.Clear();
    }

    /// <summary>The pocket is empty, and lead (or nobody, null) walks to where she went down: see EmptyPocketLead.</summary>
    public void MarkPocketEmpty(EnemyController lead)
    {
        PocketFoundEmpty = true;
        EmptyPocketLead = lead;
    }

    /// <summary>
    /// The lead of the check (spec 2026-12-15-simple-hold): Hold Time ran out with ground still hidden, and the holder with the
    /// shortest walk goes to where she went down. The hold waits on them, with no time cap. Null with no check under way. Only
    /// the board sets it; the lead's EnemyHold reads it and walks.
    /// </summary>
    public EnemyController Checker { get; private set; }

    /// <summary>When the check began (or its lead was last replaced), for the overlay. NaN with none.</summary>
    public float CheckSince { get; private set; } = float.NaN;

    /// <summary>
    /// Names the check under way, new at each BeginCheck (a replaced lead's too), -1 with none. The lead keeps what it learns
    /// on its walk (EnemyHold.AtSpot, LeadFailed) for the id it learnt it in: without this, a lead picked again for a new check
    /// before their own tick noticed the change was judged by the last check's "standing there" and the pocket marked empty
    /// with nobody walking to it.
    /// </summary>
    public int CheckId { get; private set; } = -1;

    private int _checkCount;

    /// <summary>
    /// Why the check is wanted now without waiting for Hold Time: a noise of hers near the hold (spec 2026-12-15-simple-hold).
    /// Kept until the check begins or the hold ends, because the noise is heard once and nobody may have taken up the hold yet
    /// to lead. Null when none.
    /// </summary>
    public string NoiseStart { get; internal set; }

    internal void BeginCheck(EnemyController who)
    {
        NoiseStart = null;
        Checker = who;
        CheckSince = Time.time;
        CheckId = _checkCount++;
    }

    internal void EndCheck()
    {
        Checker = null;
        CheckSince = float.NaN;
        CheckId = -1;
    }

    /// <summary>Their walk to check this hold failed: the pick of a lead passes them over until the hold ends.</summary>
    public bool CannotLead(EnemyController who) => _barred.Contains(who);

    /// <summary>Bars them from leading this hold's check again (their walk there was blocked, or had no path).</summary>
    public void BarFromLeading(EnemyController who) => _barred.Add(who);

    /// <summary>
    /// When anyone in the fight last saw Ruby, as the board saw it in its advance. Hold Time, after which the check starts,
    /// counts from it (or from the pocket's own sighting, if that is newer), so a re-flood never restarts the clock on its
    /// own: only seeing her does. A noise of hers never does (spec 2026-12-15-simple-hold): a near one starts the check.
    /// </summary>
    public float LastContact { get; private set; } = float.NegativeInfinity;

    public void NoteContact(float time) => LastContact = Mathf.Max(LastContact, time);

    /// <summary>
    /// How long nobody in the fight has seen her, for Hold Time and its overlay: since the last contact
    /// the board saw, or the pocket's own sighting if that is newer. One formula, so the overlay can't drift from the rule.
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
