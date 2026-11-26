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
    private bool _hasPocketDecision;
    private float _pocketDecisionTime;
    private bool _hasHoldSkip;
    private int _holdSkipReason;
    private float _holdSkipTime;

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
    public void Claim(EnemyController who, Vector3 spot) => _claims[who] = spot;

    /// <summary>They give up their spot, if they held one. Safe on a destroyed member.</summary>
    public void Release(EnemyController who) => _claims.Remove(who);

    public bool TryGetClaim(EnemyController who, out Vector3 spot) => _claims.TryGetValue(who, out spot);

    /// <summary>Whether a claim other than their own lies within spacing of a spot, measured flat.</summary>
    public bool IsClaimedNear(Vector3 spot, float spacing, EnemyController except)
    {
        foreach (KeyValuePair<EnemyController, Vector3> claim in _claims)
        {
            if (claim.Key == null || claim.Key == except) continue;
            if (PathGrid.FlatDistance(claim.Value, spot) < spacing) return true;
        }
        return false;
    }

    /// <summary>They take a cover spot as theirs (CoverSpots.TryPick). Replaces the one they held.</summary>
    public void ClaimCover(EnemyController who, CoverSpot spot) => _cover[who] = spot;

    /// <summary>They give up their cover, if they held any. Safe on a destroyed member.</summary>
    public void ReleaseCover(EnemyController who) => _cover.Remove(who);

    public bool TryGetCover(EnemyController who, out CoverSpot spot) => _cover.TryGetValue(who, out spot);

    /// <summary>Whether a cover claim other than theirs has its stand within spacing of a point, measured flat.</summary>
    public bool IsCoverClaimedNear(Vector3 point, float spacing, EnemyController except)
    {
        foreach (KeyValuePair<EnemyController, CoverSpot> claim in _cover)
        {
            if (claim.Key == null || claim.Key == except) continue;
            if (PathGrid.FlatDistance(claim.Value.Stand, point) < spacing) return true;
        }
        return false;
    }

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

    public bool PlanFailedFor(RubyFact fact) => _hasFailedFact && fact.Time == _failedFactTime && PathGrid.FlatDistance(fact.Position, _failedFactPosition) <= 0.01f;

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
        // Cover is round the pocket: with it gone every claim is. Each holder drops their own side of it when they act on
        // the change (EnemyCover.CatchUp), after their pause.
        _cover.Clear();
    }

    public void MarkPocketEmpty() => PocketFoundEmpty = true;

    /// <summary>
    /// She was seen within reach of a pocket found empty while its holders were still taking that in, each in their own
    /// time: she is on it after all, so it isn't empty, and those who haven't gone to search yet keep holding it.
    /// </summary>
    public void WithdrawPocketEmpty() => PocketFoundEmpty = false;

    /// <summary>
    /// When anyone in the fight last had Ruby in contact, as the board saw it in its advance. The Hold Time backstop
    /// counts from it (or from the pocket's own sighting, if that is newer), so a re-flood never restarts the clock
    /// on its own: only seeing her does.
    /// </summary>
    public float LastContact { get; private set; } = float.NegativeInfinity;

    public void NoteContact(float time) => LastContact = time;

    /// <summary>
    /// How long nobody in the fight has seen her, for the Hold Time backstop and its overlay: since the last contact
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
