using UnityEngine;

/// <summary>
/// Hunting the player. In sight, unarmed, the enemy chases her along the shared flow field; armed, it walks to a
/// firing spot of its own and holds there facing her, and with no spot keeps its gun's band: it closes in to Min
/// Distance, holds in the metre above that, and backs away inside it, still facing her. Firing happens alongside all
/// of these, not as its own state.
/// Out of sight they know her path, never her position (spec 2026-11-18): for the glimpse grace (EnemyAwareness,
/// 0.25 s) they hold their spot and face where they last saw her, and past it they walk to where they guess she went
/// (EnemyAwareness.TryGetGuess) and look round there. LostPlayer flips after Lose Sight Time without contact (their
/// own sight of her, or a fight mate's), not counting their walk there, so each searches in their own time after
/// arriving; or at once with nothing to go on. The table then sends them to search.
/// When their fight holds the place she ducked behind cover (FightBoard, HidingPocket) they hold it instead
/// (EnemyHold): Lose Sight Time waits, and while they hold it LostPlayer flips only when the fight finds it empty or
/// the check finds nothing (they search). The hold also ends without a search, back to this hunt with Lose Sight Time
/// counting again: when she's seen in the open, heard away from it, or when a new vanish runs on or can't be held.
/// Each enemy takes up a hold after a pause of their own (EnemyHold.CatchUp) and leaves one, to hunt or to search, at once.
/// Covering a way out of where she vanished while a fight mate has her, they face where she is and hold their gun
/// on it, not the outward look round; the outward look comes back once nobody has her.
/// Every read of sight here is EnemyVision.CanTrackPlayer, never CanSeePlayer: a provoked enemy who hasn't
/// laid eyes on Ruby (EnemyController.ProvokedUnseen) is out of sight to all of it, so they hunt what they were
/// told, hold no spot, fire at nothing, and their Lose Sight Time waits while they run there.
/// </summary>
public class AggroState : EnemyStateBase
{
    public override string Mark => "!";

    // "During aggro and rearm enemies should push objects out of the way if they can": light props only.
    public override PropRule PropRule => PropRule.Forceful;

    private const float HoldBand = 1f;       // metres above Min Distance where an armed enemy stands still: without it, it jitters between advancing and backing off
    private const float BackAwayStep = 2f;   // how far ahead a backing-away enemy looks for open floor
    private const float GuessMove = 0.5f;    // how far a guess must move from the last to be a new one

    private float _lostTimer;       // seconds since anyone in the fight had her in contact
    private bool _hadSight;
    private bool _loggedNothing;    // the nothing-to-go-on line is logged on its rising edge only

    // Their firing spot (see FiringSpots). The claim lives in the fight; this is their own side of it, and when they pick again.
    private readonly HeldSpot _spot = new();
    private readonly PickCadence _picks = new();
    private bool _runningHerDown;   // she is fleeing them: no spot, they chase on the move (FiringSpots.IsFleeing)

    // Looking round where they guessed she went (HuntGuess).
    private bool _looking;
    // They reached their place in the hunt (a way out, their guess, her spot at the end of a Converge) and nobody in the fight
    // had her then: the hunt is over and they search on from there (spec 2026-12-11-search-onward-after-hunt). Standing out
    // Lose Sight Time turning on the spot read as robotic (fight #7). Set only when nobody has her at the moment they arrive:
    // arriving while a mate has her leaves it false, so once the mate loses her Lose Sight Time counts as before, and the
    // fight gets its glimpse grace, its call-out and its pocket decision before anyone searches.
    private bool _arrivedClear;
    private Vector3 _arrivedFor;           // the place the arrival was for: a re-dealt one isn't reached (ArrivalStillCurrent)
    private bool _arrivedConverging;       // ...and whether it was the end of a Converge (her spot) or a hunt's way out or guess
    private Vector3 _arrivedOutward;       // a way out's outward heading, or zero: the way the search goes on (OnwardHeading)
    private Vector3 _heading;              // the flat way they last walked in the hunt, or zero: the way on from a guess or her spot
    private bool _facingHer;        // this step, at their slot, they face where a mate has her (HuntGuess): FixedTick holds the gun on _herAt
    private Vector3 _herAt;
    private bool _wasFacingHer;     // the last step did: the outward look turns back to its heading before it sweeps again
    private bool _turningOut;
    private bool _saidFaceHer;      // each said once per look (a slot reached), so a mate's flickering contact doesn't repeat them
    private bool _saidOutward;
    private float _noSlotLoggedFor = float.NaN;   // the fact they last said they hunt their own guess for (LogNoSlot)
    private Vector3 _lookAt;        // the guess they are looking round: one that moves by more than GuessMove sends them on
    private float _lookBaseYaw;
    private float _lookElapsed;

    // Converging on her (Converge): kept while every step converges, cleared by the first step that doesn't (Step), so a
    // plan rebuilt at each call-out carries on where they were instead of sending them back out to the rim.
    private const float ConvergeMove = 2f;   // how far her spot must move from where they reached it to send them on again
    private bool _convergeStep;              // the last step converged
    private bool _converging;   // converging on where the fight knows she is (Converge), since the step it began
    private bool _convergeIn;                // past their way in (or never needed it): pushing on to her spot
    private bool _convergeArrived;           // at her spot, looking round
    private Vector3 _convergeArrivedAt;

    // The walk out of sight to where they hunt her, their way out or their guess (see OnHuntWalk).
    private bool _chaseMoving;       // the last FixedTick's walk to the guess was under way: set there, read by Tick
    private float _huntWalk;         // how long Lose Sight Time has waited on walks since anyone last had her
    private bool _loggedRunLimit;

    // Planting to fire: how long their feet have been still (no walk asked for, and the slide to a stop over), counted after each
    // step's move. A shot waits for Plant Time of it (Planted), and one that comes due on the move stops them first.
    private float _stoodFor;

    public AggroState(EnemyController enemy) : base(enemy) { }

    // The table reads this before the state's own Tick, so nothing here may rest on a flag a Tick or
    // FixedTick wrote earlier: a stale one ended fights on a frame they could see her. Contact and
    // sight are cached per frame, so the table and the state read the same fresh answer.
    public bool LostPlayer
    {
        get
        {
            if (Enemy.Vision.InContactWithPlayer()) return false;
            // Holding the place she went down behind cover: she isn't lost while they hold it, only once the fight has
            // found it empty (the check marks it so too). Their hold is caught up in FightBoard's advance this frame, from this frame's fight,
            // before the table reads it.
            if (Enemy.Hold.Holding) return Enemy.Hold.Searching;
            // A fight mate with her in contact keeps the whole fight going: they stay in, hunting what they
            // are told, instead of a member behind a wall giving up while another has her.
            if (MateInContact()) return false;
            if (_arrivedClear && ArrivalStillCurrent() && !FightStillDeciding()) return true;
            if (_lostTimer >= Enemy.LoseSightTime) return true;
            if (Enemy.Vision.CanTrackPlayer()) return false;
            return NothingToGoOn;
        }
    }

    // The fight hasn't settled what comes next for them: someone in it has only just lost her (in the glimpse grace, or with
    // their call-out still to come), the fight hasn't yet decided whether to hold the newest sighting a member in Aggro knows
    // of (FightBoard.DecidePocket, in Intel's advance at the start of a later frame), or they have a hold still to take up
    // after their own reaction pause (EnemyHold.HoldPending). A member already standing at their place (a guess a step away,
    // a way out beside them) would otherwise search before the fight could hold the crate she ducked behind; meanwhile the
    // arrival waits, and Lose Sight Time counts on as before. Read from the fight's own state, never a frame count: one
    // frame's hold-over depended on which officer updated first, and ran out inside the reaction pause (review, 2026-12-11).
    // The sightings are those DecidePocket weighs, so every one of them ends up decided and nobody waits for good.
    private bool FightStillDeciding()
    {
        if (Enemy.Hold.HoldPending) return true;
        Fight fight = Enemy.Fight;
        if (fight == null) return false;
        // A fight on no floor decides no hold at all (FightBoard skips HoldPocket), so nothing below would ever be decided
        // and every arrival would stand out Lose Sight Time (final review, 2026-12-11).
        if (fight.Floor == null) return false;
        foreach (EnemyController member in fight.Members)
        {
            if (member == null || member.Health.IsDead) continue;
            if (member.Awareness.VanishPending || member.Awareness.InGlimpseGrace) return true;
            if (member.CurrentState is not AggroState) continue;
            if (member.Awareness.TryGetNewestRedFact(out RubyFact fact) && fact.Source != Knowledge.Heard && !fight.PocketDecidedFor(fact))
                return true;
        }
        if (Enemy.Intel == null) return false;
        IntelSnapshot pool = Enemy.Intel.Published;
        // The pool is level-wide: Ruby seen and seen again on another floor keeps its report inside the glimpse grace, so
        // DecidePocket never settles it, and the arrival would wait for good. Floors are fought apart: it isn't this fight's.
        if (!pool.RedReported || PathGrid.At(pool.Red.Position) != fight.Floor) return false;
        return !fight.PocketDecidedFor(pool.Red);
    }

    // Their arrival is still for where the fight sends them now. A plan re-dealt at the start of this frame (a new way out, or
    // a Converge on newer news) would otherwise read as reached until their next physics step's HuntGuess cleared the flag,
    // and above the physics rate the table reads LostPlayer on frames with no physics step (review, 2026-12-11).
    private bool ArrivalStillCurrent()
    {
        HuntSlot slot = default;
        bool slotted = Enemy.Fight != null && Enemy.Fight.TryGetSlot(Enemy, out slot);
        bool converging = slotted && Enemy.Fight.Plan != null && Enemy.Fight.Plan.Converge;
        if (converging != _arrivedConverging) return false;
        if (converging) return VelocityUtil.FlatDistance(Enemy.Fight.Plan.From, _arrivedFor) <= ConvergeMove;
        Vector3 target;
        if (slotted) target = slot.Spot;
        else if (!Enemy.Awareness.TryGetGuess(out target)) return true;   // nothing newer to go to: where they reached stands
        return VelocityUtil.FlatDistance(target, _arrivedFor) <= GuessMove;
    }

    // Which way the search goes on from where they stand (SearchingState's first claim, SearchCoverage.LiesOnward). Down the way
    // out they reached; else the way they were last walking, on past a guess or her spot. "Away from where she vanished" pointed
    // back the way they came whenever they stopped Search Reach short of it (a Converge, a guess with no heading), so it is only
    // the last choice, and only from farther off than Search Reach. Null when there is nothing to go by.
    private Vector3? OnwardHeading(Vector3 known)
    {
        if (_arrivedClear && !_arrivedConverging && _arrivedOutward.sqrMagnitude > 0f) return _arrivedOutward;
        if (_heading.sqrMagnitude > 0f) return _heading;
        Vector3 away = Enemy.transform.position - known;
        away.y = 0f;
        return away.sqrMagnitude > Enemy.SearchReach * Enemy.SearchReach ? away.normalized : (Vector3?)null;
    }

    // Kept while they walk the hunt, so the search knows which way they were going once they stop.
    private void NoteHeading()
    {
        Vector3 velocity = Enemy.Body.linearVelocity;
        velocity.y = 0f;
        if (velocity.sqrMagnitude >= HeadingMinSpeed * HeadingMinSpeed) _heading = velocity.normalized;
    }
    private const float HeadingMinSpeed = 0.5f;   // slower is the slide to a stop, or a shove: no way to read off it

    // Neither they nor a fight mate has her: reaching their place in the hunt now ends it (_arrivedClear).
    private bool NobodyHasHer() => !Enemy.Vision.InContactWithPlayer() && !MateInContact();

    // A fight mate with her in contact: the fight goes on for them too.
    private bool MateInContact() => Enemy.Fight != null && Enemy.Intel.AnyInContact(Enemy.Fight, Enemy);

    // Out of sight and they know nothing of her: no rule but "search where they stand".
    private bool NothingToGoOn => !Enemy.Vision.CanTrackPlayer() && !Enemy.Awareness.TryGetNewestRed(out _);

    /// <summary>Armed, with Ruby in sight, in range and on her feet: it's shooting, so its body aims.</summary>
    public bool Firing { get; private set; }

    /// <summary>
    /// Turning and drawing on first sight of Ruby, coming in from calm (EnemyBeat): her window to act first. They
    /// don't fire or move under their own steam meanwhile. The table's hand-off to Rearm waits for it, so an
    /// unarmed officer still flinches and turns before going for a gun.
    /// </summary>
    public bool Drawing => Enemy.Beat.Running && Enemy.Beat.Kind == AnimBeat.Draw;

    /// <summary>
    /// The gun is up: firing, held on where they last saw her through the glimpse grace, on the pocket they hold, or on
    /// where a mate has her while they cover a way out. The stance reads this.
    /// </summary>
    public bool Aiming { get; private set; }

    /// <summary>
    /// True on a step they spent hunting out of sight (HuntGuess): past the glimpse grace, not drawing. What the
    /// fight's hunt plan reads to know who to hand a way out to (FightBoard.PlanHunt); false on every other branch.
    /// </summary>
    public bool HuntingOutOfSight { get; private set; }

    /// <summary>Where the gun points while Aiming: Ruby in sight, where they last saw her in the grace, the pocket, or where a mate has her.</summary>
    public Vector3 AimPoint { get; private set; }

    public override void Enter()
    {
        Firing = false;
        Aiming = false;
        HuntingOutOfSight = false;
        _convergeStep = false;
        EndConverge();
        _lostTimer = 0f;
        _loggedNothing = false;
        _hadSight = Enemy.Vision.CanTrackPlayer();
        _chaseMoving = false;
        _huntWalk = 0f;
        _loggedRunLimit = false;
        _stoodFor = 0f;
        _spot.Clear();
        _picks.Reset(ask: false);
        _runningHerDown = false;
        _looking = false;
        _arrivedClear = false;
        _heading = Vector3.zero;
        _facingHer = false;
        _wasFacingHer = false;
        _turningOut = false;
        Enemy.Hold.Reset();
        // Rearm hands back through here, so a re-join is a no-op that keeps their place. With no Intel
        // they fight alone, as already reported at Start.
        if (Enemy.Intel != null) Enemy.Intel.Join(Enemy);
        StartDraw();
    }

    // Only from calm (Idle, Patrol, Searching), word of mouth and a hit from calm included: back from Rearm or a fall,
    // or on a glimpse mid-fight, the gun is already up.
    private void StartDraw()
    {
        if (!Enemy.CameFromCalm)
        {
            DebugLog.Info($"{Enemy.name} comes into the hunt from {Enemy.PreviousState?.GetType().Name ?? "nothing"}: no draw, they are already up.", Enemy);
            return;
        }
        Enemy.Beat.Start(AnimBeat.Draw, DrawFacePoint(), Enemy.DrawTime);
    }

    // Ruby where they can see her. One provoked and still blind to her faces the newest place they know of her;
    // knowing nothing at all, they face the way they already were.
    private Vector3 DrawFacePoint()
    {
        if (Enemy.PlayerTransform != null && Enemy.Vision.CanTrackPlayer()) return Enemy.PlayerTransform.position;
        if (Enemy.Awareness.TryGetNewestRed(out Vector3 newest)) return newest;
        return Enemy.transform.position + Enemy.transform.forward;
    }

    // The search starts from what they knew, or from where they stand when they knew nothing. Exit also runs
    // on the way to Rearm, Grabbed, Ragdoll and Dead, which never reach Searching without a fresher
    // request (each comes back through Aggro), so the request is made only when the table is sending
    // them to Searching, which is LostPlayer: an unconditional one would sit pending after nearly every
    // fight and blind the guard in SearchingState.Enter. LostPlayer holds between the table's read and
    // here: same call, same frame, and sight and contact are cached per frame. A grab, knockdown or
    // death landing on the very tick they lost her still leaves one pending. It can't start a wrong
    // search: every way into Searching asks afresh first (BeginSearch, and this), overwriting it, and
    // they come back through Aggro before either, but until then the guard can't see a missing request.
    // The request is marked AfterLostFight, so SearchingState builds its room search round the guess and starts them
    // where they stand when they are inside it.
    public override void Exit()
    {
        Firing = false;
        Aiming = false;
        HuntingOutOfSight = false;
        // Rearming, grabbed or searching, they hold no spot (the board drops it too, if they leave the fight).
        ReleaseSpot();
        // Read before the cover is reset: a holder's LostPlayer is their cover's (found empty), and a reset cover would
        // read as not lost.
        bool lost = LostPlayer;
        bool foundEmpty = Enemy.Hold.Searching;
        HidingPocket heldPocket = Enemy.Hold.Pocket;
        // The one sent to where she went down (Fight.EmptyPocketLead), and the spot: theirs as the check's lead, else the
        // pocket's own. Read before the reset, which forgets the check spot.
        bool leadsCheck = foundEmpty && Enemy.Fight != null && Enemy.Fight.EmptyPocketLead == Enemy;
        Vector3 checkSpot = foundEmpty
            ? (Enemy.Hold.TryGetCheckSpot(out Vector3 spot) ? spot : heldPocket.Fact.Position)
            : Vector3.zero;
        Enemy.Hold.Reset();
        if (lost)
        {
            // The newest fact is the pocket's V (or a newer fact within reach of it), so the search below already
            // starts from the pocket.
            DebugLog.Info(foundEmpty
                ? $"{Enemy.name} has lost Ruby: the pocket where she went down, {heldPocket.Fact.Position}, was found empty: they search."
                : _arrivedClear
                ? $"{Enemy.name} has lost Ruby: they reached their place in the hunt and nobody has her: they search on from here."
                : _lostTimer >= Enemy.LoseSightTime
                ? $"{Enemy.name} has lost Ruby: nobody in their fight has seen her for {Enemy.LoseSightTime:0.#}s (Lose Sight Time)."
                : $"{Enemy.name} has lost Ruby: they know nothing of where she is.", Enemy);
            // They have been after her, whether or not they ever got a clear look. One who joined by word of
            // mouth and never saw her would otherwise lose the fight and go back to a Normal patrol.
            Enemy.Reactions.BecomeWary("they lost her in a fight");
            // A pocket found empty is searched round where she went down, by every holder: she hid there, so a guess of
            // where she was heading says nothing more.
            Vector3 known = foundEmpty ? heldPocket.Fact.Position
                : Enemy.Awareness.TryGetNewestRed(out Vector3 newest) ? newest : Enemy.transform.position;
            // Where they guessed she went, so the search covers it as well as where she vanished. Null when the guess
            // is the vanish point itself (no heading, nothing ahead): there is nothing more to take in.
            Vector3? guess = !foundEmpty && Enemy.Awareness.TryGetGuess(out Vector3 guessed) && VelocityUtil.FlatDistance(guessed, known) > GuessMove ? guessed : (Vector3?)null;
            // A spot with no way in would end the search in a failed walk before it began, so the search
            // starts from the ground nearest it. Its area still takes in where she was.
            if (Enemy.Navigator.FindGroundNear(known, null, out Vector3 reachable) == GroundFound.Nearest)
            {
                DebugLog.Info($"{Enemy.name} can't reach {known}, where they lost Ruby: the search starts from {reachable}, the nearest they can get.", Enemy);
                known = reachable;
            }
            if (leadsCheck)
            {
                Enemy.RequestSearch(new SearchRequest(new Incident(checkSpot, StimulusResponse.SearchForAttack, BehaviourMap.FromAggroPriority), afterLostFight: true, checksSpot: true));
            }
            else
            {
                if (foundEmpty)
                    DebugLog.Info($"{Enemy.name} isn't the one sent to where Ruby went down ({(Enemy.Fight?.EmptyPocketLead != null ? Enemy.Fight.EmptyPocketLead.name + " is" : "nobody is")}): they search round {known} from where they stand.", Enemy);
                Enemy.RequestSearch(new SearchRequest(new Incident(known, StimulusResponse.SearchForAttack, BehaviourMap.FromAggroPriority), afterLostFight: true, guess: guess, onward: OnwardHeading(known)));
            }
        }
    }

    public override void Tick()
    {
        // First, so a provoked enemy who has her in their view is cleared before anything below reads the flag.
        bool hasSight = Enemy.Vision.CanTrackPlayer();
        if (_hadSight && !hasSight)
        {
            Enemy.Vision.NoteLostSight();
            SightLoss loss = Enemy.Vision.FightLoss;
            string why = loss switch
            {
                SightLoss.Blocked => $"blocked by {(Enemy.Vision.SightBlocker != null ? Enemy.Vision.SightBlocker.name : "something")}",
                SightLoss.TooFar => $"farther than View Range ({Enemy.ViewRange:0.#} m)",
                SightLoss.OutOfView => "out of their view, and they hadn't kept track of her",
                SightLoss.OutOfHoldCone => "out of their cone while they hold where she hid (turned away, or she's behind them)",
                SightLoss.ProvokedUnseen => "provoked, and they haven't laid eyes on her yet",
                _ => $"for no reason sight can name ({loss}): a bug, since CanTrackPlayer is false",
            };
            DebugLog.Info($"{Enemy.name} lost sight of {Enemy.PlayerTransform.name} — {why}.", Enemy);
        }
        _hadSight = hasSight;

        bool nothing = NothingToGoOn;
        // With a mate in contact they don't search yet: they stay in, and the pool tells them where she is within an Intel Interval.
        if (nothing && !_loggedNothing)
            DebugLog.Info(MateInContact()
                ? $"{Enemy.name} knows nothing of where Ruby is, but a fight mate has her: they wait to be told."
                : $"{Enemy.name} has nothing to go on: they can't see Ruby and know nothing of where she is, so they search where they stand.", Enemy);
        _loggedNothing = nothing;

        // One timer: time since anyone in the fight had her in contact. The glimpse grace sits inside it, not on top,
        // and nothing pauses it but the walk to where they hunt her (OnHuntWalk) and holding the place she went down
        // (she's behind that crate, not lost, while the fight holds it). Aggro Time and Sight Follow Through used to be
        // two clocks, and the first ended the hunt while the second still had her.
        if (Enemy.Vision.InContactWithPlayer() || MateInContact())
        {
            _lostTimer = 0f;
            _huntWalk = 0f;
            _loggedRunLimit = false;
            _arrivedClear = false;
        }
        else if (!Enemy.Hold.Holding && !OnHuntWalk()) _lostTimer += Time.deltaTime;
    }

    // They don't give up on the way (spec: "They don't give up on the way"; for everyone since the user's ruling of
    // 2026-11-26): while the walk to their way out or their guess is under way, their Lose Sight Time waits, and once
    // they get there it counts. So each searches a Lose Sight Time after reaching their place, less what counted
    // before they set off (the glimpse grace), not all on one frame: counted from the fight's last contact alone,
    // every member ran out together, the one still walking included, and they turned to search as one, which reads
    // as inhuman. Only while the walk is under way: with no way there at all they count down where they stand.
    // Bounded by Search Travel Limit, as a walk to a search spot is, so someone standing in their way for good can't
    // keep them in Aggro for good: past it Lose Sight Time counts again, which is a rule and says so. The budget
    // starts over with each contact (a new loss of her is a new walk).
    private bool OnHuntWalk()
    {
        if (!_chaseMoving) return false;
        _huntWalk += Time.deltaTime;
        if (_huntWalk < Enemy.SearchTravelLimit) return true;
        if (!_loggedRunLimit)
        {
            _loggedRunLimit = true;
            DebugLog.Info($"{Enemy.name} has walked to where they hunt Ruby for {Enemy.SearchTravelLimit:0.#}s (Search Travel Limit) without getting there: their Lose Sight Time counts down again.", Enemy);
        }
        return false;
    }

    public override void FixedTick()
    {
        Step();
        // After the step's move, so the next step's shot reads how long they had stood before it. Stood means the slide
        // to a stop is over too: a shot from an officer still sliding isn't from a planted one.
        _stoodFor = Enemy.Movement.IntendedSpeed > 0f || Enemy.Movement.Speed > 0f ? 0f : _stoodFor + Time.fixedDeltaTime;
    }

    private void Step()
    {
        _chaseMoving = false;   // only a walk to the guess, this step, sets it
        HuntingOutOfSight = false;   // only HuntGuess, this step, sets it
        // The last step didn't converge (in sight, holding, drawing, or the plan is a hunt again): a later converge starts
        // over.
        if (!_convergeStep) EndConverge();
        _convergeStep = false;
        if (Enemy.PlayerTransform == null)
        {
            Enemy.Stop();
            return;
        }

        if (Drawing)
        {
            // The beat turns them and runs their momentum down (EnemyBeat.FixedTick, after this); the hunt only keeps
            // it facing where they'd aim. Tick still counts sight, Lose Sight Time and knowledge meanwhile.
            Firing = false;
            Aiming = false;
            bool seen = Enemy.Vision.CanTrackPlayer();
            if (seen) Enemy.Beat.Face(Enemy.PlayerTransform.position);
            else if (Enemy.Awareness.InGlimpseGrace) Enemy.Beat.Face(Enemy.Awareness.LastSeenPosition);
            return;
        }

        bool inSight = Enemy.Vision.CanTrackPlayer();
        // Holding the place she went down behind cover (the fight decided it in Intel's advance): no firing spot, no
        // hunt, no walking to a guess. Their EnemyHold keeps them on the pocket, and the gun fires at her if she pops
        // out within reach of it, from where they are, so nobody shuffles out of place for a glimpse.
        if (Enemy.Hold.Holding)
        {
            ReleaseSpot();
            _looking = false;
            _arrivedClear = false;
            _heading = Vector3.zero;   // the way they walked before the hold isn't the way on from the pocket
            Enemy.Hold.FixedTick(inSight);
            HoldShoot(inSight);
            return;
        }

        bool armed = Enemy.IsArmed;
        float minDistance = armed ? Enemy.Arms.HeldGun.MinDistance : 0f;
        bool grace = !inSight && Enemy.Awareness.InGlimpseGrace;
        if (inSight)
        {
            _looking = false;
            _arrivedClear = false;
            // The way they hunted before they saw her again isn't the way on once they lose her: kept, a chase back the
            // other way ended in a search that walked them back over it (final review, 2026-12-11).
            _heading = Vector3.zero;
        }
        // Spots are for an armed fighter who knows where she is: in sight, or in the grace, which holds what they had.
        bool knowsHer = inSight || grace;
        if (!armed || !knowsHer || Enemy.Fight == null) ReleaseSpot();
        if (!knowsHer)
        {
            if (Enemy.Hold.TryGetPendingSpot(out Vector3 wentDown, out float speed))
            {
                MakeForHold(wentDown, speed, minDistance);
                Shoot(false);
                return;
            }
            HuntGuess();
            if (_facingHer) HoldGunOn(_herAt);
            else Shoot(false);
            return;
        }

        // In the grace, where they last saw her, never where she is now: from behind a wall that turned them to
        // track her, and with the camera straight down it read as seeing through walls.
        Vector3 her = inSight ? Enemy.PlayerTransform.position : Enemy.Awareness.LastSeenPosition;
        // A shot due while they move stops them, gun up on her, until they have stood Plant Time: their fire always
        // comes from a planted enemy, the tell a dodging player reads (the bullet-hell rule in CLAUDE.md). It holds
        // their move for that long, backing away too, and the band and the spot take over again once the shot is gone.
        if (inSight && ShotDue() && !Planted)
        {
            Enemy.Stop();
            Enemy.Movement.FaceTarget();
            Shoot(false);
            return;
        }
        Move move = Engage(armed, VelocityUtil.FlatDistance(Enemy.transform.position, her), minDistance);
        // Backing away is for someone they can see closing on them; in the grace they hold.
        if (move == Move.BackAway && grace) move = Move.Hold;
        // Backing away inside the gun's Min Distance stays as it is; everywhere else a spot of their own decides.
        // Backed away while still walking to a spot: that route cuts inside Min Distance, and walking in again
        // next step would loop. The spot is dropped and left alone for a while, and they pick another.
        if (move == Move.BackAway && _spot.Has && !_spot.At)
        {
            DebugLog.Info($"{Enemy.name} was backed away from Ruby on their way to their firing spot: they drop it and pick another.", Enemy);
            _picks.Failed(_spot.Spot);
            _spot.Release(Enemy);
        }
        RunHerDown(armed, her);
        // True while they have a spot, walking to it or standing on it: the spot decides their move, not the band.
        bool spotDecides = move != Move.BackAway && !_runningHerDown && armed && Enemy.Fight != null && MoveToSpot(inSight, her);
        switch (spotDecides ? Move.None : move)
        {
            case Move.None:
                break;

            case Move.Chase:
                if (inSight) Enemy.Movement.PathToPlayer(Enemy.ChaseSpeed);
                else WalkToLastSeen(her);
                break;

            case Move.Hold:
                Enemy.Stop();
                FaceHer(inSight, her);
                break;

            case Move.BackAway:
                if (Enemy.Navigator.TryFindSpotAway(Enemy.PlayerTransform.position, BackAwayStep, out Vector3 spot))
                {
                    Enemy.Movement.StepAway(spot, Enemy.ChaseSpeed);
                }
                else
                {
                    // Cornered: stand and fight rather than grind into the wall.
                    Enemy.Stop();
                    Enemy.Movement.FaceTarget();
                }
                break;
        }

        Shoot(grace);
    }

    // In the grace a chaser keeps on toward where they last saw her, so a flicker doesn't stop them dead. Its end is
    // a quarter second away, so a walk that can't go on just stands facing the spot.
    private void WalkToLastSeen(Vector3 lastSeen)
    {
        NavResult result = Enemy.Movement.WalkTo(lastSeen, Enemy.SearchReach, Enemy.ChaseSpeed);
        if (result == NavResult.Moving) return;
        Enemy.Stop();
        Enemy.Movement.FaceToward(lastSeen);
    }

    // The fight holds where she went down and they are still in their own pause to take it up: they keep making for it,
    // as they did in the grace, slowing to the hold's walk over the pause (EnemyHold.TryGetPendingSpot). Sent to a way out meanwhile (the hunt), they turned
    // their back on her, ran off, and turned round again when the pause ran out. Stopped at their gun's Min Distance,
    // where the hold would stop them too. A walk that can't go on stands facing it; the hold's own walk says why.
    private void MakeForHold(Vector3 wentDown, float speed, float minDistance)
    {
        _looking = false;
        _arrivedClear = false;
        _facingHer = false;
        NavResult result = Enemy.Movement.WalkTo(wentDown, Mathf.Max(Enemy.SearchReach, minDistance), speed);
        _chaseMoving = result == NavResult.Moving;
        if (_chaseMoving) return;
        Enemy.Stop();
        Enemy.Movement.TurnToward(wentDown);
    }

    // Past the grace they know her path, not her position: they walk to where they guess she went and look round
    // there until Lose Sight Time ends the hunt or sight comes back. A newer fact (a mate's call-out, the pool) moves
    // the target and sends them on. The fight hands each hunter a way out of where she vanished (HuntAssigner, spec
    // 2026-11-20-covering-the-ways-out), so they split up instead of all walking to the one guess everyone told the
    // same thing shares, and look down the route they cover. Without a slot (they haven't heard the plan's fact yet,
    // or they fight alone on no grid) they hunt their own guess, which says so. One held up short for Stuck Time (the
    // navigator's Blocked) looks round where they stand rather than pushing at a mate's back, and one with no way
    // there at all does the same; both say so. Covering a way out while a mate has her, they face her instead
    // (FaceHerFromSlot).
    private void HuntGuess()
    {
        HuntingOutOfSight = true;
        _wasFacingHer = _facingHer;
        _facingHer = false;
        Vector3 target;
        HuntSlot slot = default;
        bool slotted = Enemy.Fight != null && Enemy.Fight.TryGetSlot(Enemy, out slot);
        if (slotted && Enemy.Fight.Plan != null && Enemy.Fight.Plan.Converge)
        {
            Converge(slot, Enemy.Fight.Plan.From);
            return;
        }
        if (slotted)
        {
            target = slot.Spot;
        }
        else
        {
            if (!Enemy.Awareness.TryGetGuess(out target))
            {
                Enemy.Stop();   // nothing to go on: LostPlayer ends the hunt and says so
                return;
            }
            LogNoSlot();
        }
        if (_looking && VelocityUtil.FlatDistance(target, _lookAt) > GuessMove)
        {
            _looking = false;
            _arrivedClear = false;
        }
        if (!_looking)
        {
            // Hunt Speed: the full rush is for when they see her, so an unseen Ruby has time to slip away. A provoked
            // enemy runs at what they were told at Chase Speed: they are fed up and going after her.
            float speed = Enemy.ProvokedUnseen ? Enemy.ChaseSpeed : Enemy.HuntSpeed;
            NavResult result = Enemy.Movement.WalkTo(target, Enemy.SearchReach, speed);
            if (result == NavResult.Moving)
            {
                _chaseMoving = true;
                NoteHeading();
                return;
            }
            string where = slotted ? $"{slot} in the hunt" : $"where they guessed Ruby went ({target})";
            // Reached a way out while a mate has her: that line is FaceHerFromSlot's, below, not "look outward round".
            bool arrivedFacingHer = result == NavResult.Arrived && slotted && MateInContact();
            if (!arrivedFacingHer)
                DebugLog.Info(result == NavResult.Arrived
                    ? $"{Enemy.name} reached {where} and look{(slotted ? " outward" : "")} round."
                    : $"{Enemy.name} can't get to {where} ({result}: {Enemy.Navigator.FailureReason}): they look round where they stand.", Enemy);
            _arrivedClear = result == NavResult.Arrived && NobodyHasHer();
            _arrivedFor = target;
            _arrivedConverging = false;
            _arrivedOutward = slotted ? slot.Outward : Vector3.zero;
            _looking = true;
            _lookAt = target;
            // Covering a way out they look down it, away from where she vanished, not back at the middle.
            _lookBaseYaw = slotted ? Quaternion.LookRotation(slot.Outward).eulerAngles.y : Enemy.transform.eulerAngles.y;
            _lookElapsed = 0f;
            _wasFacingHer = false;
            _turningOut = false;
            _saidFaceHer = false;
            _saidOutward = !arrivedFacingHer;
        }
        if (slotted && FaceHerFromSlot(slot)) return;

        // Faced her until a moment ago: turn back to the way out at Turn Speed, then sweep it from the start, so the
        // look neither snaps round nor picks up mid-sweep.
        if (_wasFacingHer) _turningOut = true;
        if (_turningOut)
        {
            Enemy.Stop();
            if (!Enemy.Movement.TurnToYaw(_lookBaseYaw)) return;
            _turningOut = false;
            _lookElapsed = 0f;
        }
        if (slotted && !_saidOutward)
        {
            _saidOutward = true;
            DebugLog.Info(MateInContact()
                ? $"{Enemy.name} covers {slot} in the hunt and looks outward round."
                : $"{Enemy.name} covers {slot} in the hunt: nobody in {Enemy.Fight} has Ruby now, so they look outward round.", Enemy);
        }
        LookRoundStep();
    }

    // One step of looking round from _lookBaseYaw. Looped: a mate in contact keeps the hunt going past one sweep, and a sweep
    // that ran out left them frozen facing wherever they arrived. Each sweep ends where it began, so the wrap doesn't jump.
    private void LookRoundStep()
    {
        _lookElapsed += Time.fixedDeltaTime;
        Enemy.Movement.LookAround(_lookBaseYaw, _lookElapsed % Enemy.LoseSightTime, Enemy.LoseSightTime);
    }

    // The fight knows where she is now and nobody hunting sees her (HuntPlan.Converge: the user's pick B, 2026-11-26, spec
    // 2026-11-26-converge). Each sets off at once (the user, 2026-12-08: no pause after a hold or a hunt) at Chase Speed to
    // their way in, a different one each (HuntAssigner), and on to her spot, so they come at her from two or three sides at once. Nobody waits for a mate. One already nearer her
    // than their way in goes straight for her. A way in they can't reach sends them straight for her too; her spot reached,
    // or unreachable, they look round there, and Lose Sight Time runs as for any hunt. Seeing her ends it (the fight).
    private void Converge(HuntSlot slot, Vector3 her)
    {
        _convergeStep = true;
        Vector3 position = Enemy.transform.position;
        if (!_converging)
        {
            _converging = true;
            _convergeIn = VelocityUtil.FlatDistance(position, her) <= VelocityUtil.FlatDistance(slot.Spot, her);
            _convergeArrived = false;
            _looking = false;
            _arrivedClear = false;
            DebugLog.Info(_convergeIn
                ? $"{Enemy.name} knows Ruby is at {her} and is nearer her than any way in: they go straight for her."
                : $"{Enemy.name} knows Ruby is at {her}: they come in by {slot}, then go for her.", Enemy);
        }

        // She has moved on since they reached her spot (newer news): go again.
        if (_convergeArrived && VelocityUtil.FlatDistance(her, _convergeArrivedAt) > ConvergeMove)
        {
            _convergeArrived = false;
            _convergeIn = true;
            _arrivedClear = false;
        }
        if (_convergeArrived)
        {
            Enemy.Stop();
            LookRoundStep();
            return;
        }

        Vector3 target = _convergeIn ? her : slot.Spot;
        NavResult result = Enemy.Movement.WalkTo(target, Enemy.SearchReach, Enemy.ChaseSpeed);
        if (result == NavResult.Moving)
        {
            _chaseMoving = true;
            NoteHeading();
            return;
        }
        if (!_convergeIn)
        {
            _convergeIn = true;
            DebugLog.Info(result == NavResult.Arrived
                ? $"{Enemy.name} comes in by {slot}: on to where Ruby is, {her}."
                : $"{Enemy.name} can't get to {slot} ({result}: {Enemy.Navigator.FailureReason}): they go straight for Ruby at {her}.", Enemy);
            return;
        }
        _convergeArrived = true;
        _convergeArrivedAt = her;
        _arrivedClear = result == NavResult.Arrived && NobodyHasHer();
        _arrivedFor = her;
        _arrivedConverging = true;
        _arrivedOutward = Vector3.zero;
        _lookBaseYaw = Enemy.transform.eulerAngles.y;
        _lookElapsed = 0f;
        DebugLog.Info(result == NavResult.Arrived
            ? $"{Enemy.name} reaches where Ruby was, {her}, and doesn't see her: they look round."
            : $"{Enemy.name} can't get to where Ruby is, {her} ({result}: {Enemy.Navigator.FailureReason}): they look round where they stand.", Enemy);
    }

    // Not converging any more: the next converge starts over. A look round her spot isn't carried into the hunt.
    private void EndConverge()
    {
        if (_converging)
        {
            _looking = false;
            _arrivedClear = false;
        }
        _converging = false;
        _convergeIn = false;
        _convergeArrived = false;
    }

    // Out of sight while a mate has her (the user's pick 2A, after step 2's second play-test: "they always turned away
    // from the crate and did the side to side sway in place"): covering a way out they face where she is now, and
    // FixedTick holds their gun on it, within range, instead of sweeping the way out. Where she is now, read from the
    // mate's live sight: the spec shares a fight mate's contact (it keeps the whole fight going), and 2A says "where she
    // is". The call-outs and the pool they would otherwise go by step about once a second, so the turn stepped with
    // them. They keep their slot: nobody moves for this, and getting a line on her is their own sight's job. Turned at Turn
    // Speed, so a mate's contact starting doesn't snap them round. False once nobody has her, and the outward look comes
    // back. FixedTick has already stood them still if she has no transform.
    private bool FaceHerFromSlot(HuntSlot slot)
    {
        if (!MateInContact()) return false;
        Vector3 her = Enemy.PlayerTransform.position;
        if (!_saidFaceHer)
        {
            _saidFaceHer = true;
            _saidOutward = false;
            DebugLog.Info($"{Enemy.name} covers {slot} in the hunt: a mate has Ruby, so they face where the mate sees her, {her}, and hold their gun on her instead of looking outward.", Enemy);
        }
        Enemy.Stop();
        Enemy.Movement.TurnToward(her);
        _facingHer = true;
        _herAt = her;
        return true;
    }

    // Once per fact: hunting their own guess is a rule (no plan covers what they know), not a fallback, so it shows.
    private void LogNoSlot()
    {
        if (!Enemy.Awareness.TryGetNewestRedFact(out RubyFact fact) || fact.Time == _noSlotLoggedFor) return;
        _noSlotLoggedFor = fact.Time;
        DebugLog.Info($"{Enemy.name} has no slot in {(Enemy.Fight != null ? $"{Enemy.Fight}'s plan" : "a fight (they fight alone)")}: they hunt their own guess.", Enemy);
    }

    // Faces her in sight, and where they last saw her in the grace.
    private void FaceHer(bool inSight, Vector3 her)
    {
        if (inSight) Enemy.Movement.FaceTarget();
        else Enemy.Movement.FaceToward(her);
    }

    // Walks to their firing spot and holds there facing her, picking a new one when it is due. False when they have
    // none (the pick found nothing, or the walk could not get there), and the band behaviour applies this step.
    // `her` is where she is in sight and where they last saw her in the grace. A blocked shot no longer re-picks at
    // once: losing the shot is the grace, which holds the spot, and past it they hold none.
    private bool MoveToSpot(bool inSight, Vector3 her)
    {
        Fight fight = Enemy.Fight;

        // In the grace only a walk that failed picks again: a scheduled pick filters by the chase field, which floods
        // from her live cell, so it read where she really is and could drop the spot the grace exists to hold.
        if ((inSight || _picks.Asked) && _picks.Ready)
        {
            // At once: asked for, or Ruby has moved so their spot is past half a spacing outside their band.
            // Otherwise about once a second.
            bool due = _picks.Asked || _picks.Scheduled || (_spot.Has && OutsideBand(her));
            if (due) PickSpot(fight, her);
        }
        if (!_spot.Has) return false;

        if (!_spot.StillAt(Enemy.transform.position))
        {
            NavResult result = Enemy.Movement.WalkTo(_spot.Spot, HeldSpot.Reach, Enemy.ChaseSpeed);
            if (result == NavResult.Arrived) _spot.Arrived();
            else if (result == NavResult.Blocked || result == NavResult.Unreachable)
            {
                DebugLog.Info($"{Enemy.name} cannot get to their firing spot ({result}: {Enemy.Navigator.FailureReason}): they drop it and pick another.", Enemy);
                _picks.Failed(_spot.Spot);
                _spot.Release(Enemy);
                return false;
            }
        }
        if (_spot.At)
        {
            Enemy.Stop();
            FaceHer(inSight, her);
        }
        return true;
    }

    private void PickSpot(Fight fight, Vector3 ruby)
    {
        Vector3? avoid = _picks.Begin();
        if (FiringSpots.TryPick(Enemy, fight, ruby, FiringSpots.ChaseReach(Enemy), out Vector3 spot, avoid))
        {
            if (_spot.Take(spot))
                DebugLog.Info($"{Enemy.name} takes a firing spot {VelocityUtil.FlatDistance(spot, ruby):0.#} m from Ruby.", Enemy);
            return;
        }

        _spot.Clear();
        // A stated rule, not a quiet fallback: with no spot they keep their band. Once per fight, or a walled-off
        // Ruby would log it every second for everyone.
        if (fight.FirstNoSpot())
            DebugLog.Info($"{Enemy.name} found no firing spot (none walkable, reachable, unclaimed and in a clear shot, or they are cut off from her) in {fight}: they keep their band.", Enemy);
    }

    // Ruby has moved so their spot is inside the gun's Min Distance, or more than half a spacing past their band's
    // far side. Half a spacing of slack so they don't shuffle each time she steps away.
    private bool OutsideBand(Vector3 ruby)
    {
        if (!FiringSpots.TryGetBand(Enemy, out float near, out float far)) return false;
        float ring = VelocityUtil.FlatDistance(_spot.Spot, ruby);
        return !FiringSpots.InKeepBand(ring, near, far, Enemy.SpotSpacing * 0.5f);
    }

    private void ReleaseSpot() => _spot.Release(Enemy);

    // While she runs from them they drop their spot and chase, the band closing them in and the gun firing on the move:
    // a spot is picked round where she is, so it fell behind her and they stood on it watching her go. In the grace
    // this reads the velocity she was last seen at, so they keep after where she was heading. Once she stops running a
    // spot is picked at once, as for any spot that stopped making sense.
    private void RunHerDown(bool armed, Vector3 her)
    {
        // Unarmed they chase anyway and hold no spot: nothing to switch, nothing to say.
        if (!armed)
        {
            _runningHerDown = false;
            return;
        }
        bool fleeing = FiringSpots.IsFleeing(Enemy.transform.position, her, Enemy.Awareness.LastSeenVelocity, Enemy.FleeSpeed);
        if (fleeing == _runningHerDown) return;
        _runningHerDown = fleeing;
        float opening = Vector3.Dot(VelocityUtil.Flatten(Enemy.Awareness.LastSeenVelocity), VelocityUtil.Flatten(her - Enemy.transform.position).normalized);
        if (fleeing)
        {
            ReleaseSpot();
            DebugLog.Info($"{Enemy.name} sees Ruby running from them ({opening:0.#} m/s away, Flee Speed {Enemy.FleeSpeed:0.#}): they drop their firing spot and run her down.", Enemy);
        }
        else
        {
            _picks.Ask();
            DebugLog.Info($"{Enemy.name} sees Ruby stop running from them ({opening:0.#} m/s away): they take a firing spot again.", Enemy);
        }
    }

    private enum Move { None, Chase, Hold, BackAway }

    // Called in sight or in the grace only. Unarmed, or out of the gun's band, they close in; armed and in it, the
    // band decides.
    private static Move Engage(bool armed, float distance, float minDistance)
    {
        if (!armed || distance > minDistance + HoldBand) return Move.Chase;
        return distance < minDistance ? Move.BackAway : Move.Hold;
    }

    // In the grace they keep the gun up on where they last saw her and don't fire: lowering it on each flicker of
    // the sight ray flicked the arm and the stance between Aim and Rest at a crate's edge.
    //
    // Here, and in every other way they shoot, a reload comes first and takes the gun down: the stance reads Aiming, so
    // the arm drops with no new clip, and comes back up when the rounds do. Aiming through it would show an enemy who
    // can't fire.
    private void Shoot(bool grace)
    {
        Firing = false;
        Aiming = false;
        if (!Enemy.IsArmed) return;
        if (Enemy.Arms.IsReloading) return;

        if (grace)
        {
            Vector3 lastSeen = Enemy.Awareness.LastSeenPosition;
            Aiming = Enemy.Arms.InRange(lastSeen);
            AimPoint = lastSeen;
            return;
        }

        FireAtHer();
    }

    // Holding a pocket (EnemyHold): at her when they have her, as Shoot fires; otherwise the gun held on the pocket, never
    // fired (spec 2026-12-15-simple-hold: nobody fires at a place where they can't see her), and never on where she really
    // is behind the crate. Within range only, as everywhere in the hunt: beyond it the gun stays down.
    private void HoldShoot(bool inSight)
    {
        Firing = false;
        Aiming = false;
        if (!Enemy.IsArmed) return;
        if (Enemy.Arms.IsReloading) return;
        if (inSight && FireAtHer()) return;

        AimPoint = Enemy.Hold.AimPoint;
        Aiming = Enemy.Hold.Aims && Enemy.Arms.InRange(AimPoint);
    }

    // Covering a way out while a mate has her (FaceHerFromSlot): the gun held on where the mate sees her, never fired
    // (they can't see her themselves: a shot comes only with their own sight, through Shoot). Within range only, as
    // everywhere in the hunt: beyond it the gun stays down.
    private void HoldGunOn(Vector3 point)
    {
        Firing = false;
        Aiming = false;
        if (!Enemy.IsArmed) return;
        if (Enemy.Arms.IsReloading) return;

        AimPoint = point;
        Aiming = Enemy.Arms.InRange(point);
    }

    // Tracked, on her feet and in range: the gun on her and a shot when its cooldown allows and they are planted.
    // Only within range: beyond it they run with the gun down. False, with nothing aimed, otherwise; the caller decides what the arm does then. Armed only: the caller checks.
    private bool FireAtHer()
    {
        Vector3 player = Enemy.PlayerTransform.position;
        Firing = CanFireAtHer();
        Aiming = Firing;
        AimPoint = player;
        if (!Firing) return false;

        if (Planted && Enemy.Arms.TryFireAt(player)) Enemy.Movement.SteadyForShot();
        return true;
    }

    private bool CanFireAtHer() => Enemy.Vision.CanTrackPlayer() && Enemy.PlayerIsUp && Enemy.Arms.InRange(Enemy.PlayerTransform.position);

    // The gun would shoot her now if they stood still: armed, ready (cooldown, rounds, no reload) and FireAtHer's tests.
    private bool ShotDue() => Enemy.IsArmed && Enemy.Arms.Ready && CanFireAtHer();

    // Stood still for Plant Time: every shot they fire waits for it (FireAtHer). Holding a pocket nothing stops them for
    // it, since EnemyHold owns their feet there: they fire once they stand.
    private bool Planted => _stoodFor >= Enemy.PlantTime;
}
