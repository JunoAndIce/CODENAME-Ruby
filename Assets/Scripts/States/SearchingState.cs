using UnityEngine;

/// <summary>How far through a search they are: going there, looking about (a short look, or a room search they couldn't
/// get into), clearing a room search's area, standing down, done.</summary>
public enum SearchStep { Walk, Look, Clear, StandDown, Done }

/// <summary>
/// Went to look for something they saw or heard themselves: Ruby, after a lost fight or a gunshot, or something odd
/// (spec 2026-12-16-searches-without-jobs). Nobody sends them and nobody follows them. It comes in two sizes.
/// **A short look** (a thud, a crate landing, the whip, to someone who doesn't know Ruby is about): they walk to within
/// Search Reach of the spot, stand puzzled there (the Confused beat), look about for Look Time and stand down.
/// **A room search** (anything that makes a search, and any attack): the area is the room the spot lies in, whole, or
/// outside every room the ground round it up to room doorways (SearchArea). They walk to its source, within Search Start
/// Radius (WalkToSource), stand puzzled, then clear it: creep toward the nearest point nobody has looked at yet with their
/// view sweeping (Roam). Searchers whose spot lies in one live area share its record (RoomSearch), so what one sees the
/// others don't walk to, but each ends on their own: once nothing is unseen and Search Minimum Time has passed since they
/// themselves arrived, they stand down.
/// A walk in that fails still ends in the Confused beat where they stopped, so the player sees them come to look.
/// After a lost fight they search round where they guess she went, starting where they stand when they are inside that
/// area. Which patrol they go back to is the table's business (EnemyController.IsAggressive).
/// </summary>
public class SearchingState : EnemyStateBase
{
    public override string Mark => "?";

    private Vector3 _target;       // the spot they search: where the thing was, or a lost fight's area spot
    private StimulusResponse _reason;
    private int _priority;
    private bool _roomSearch;      // the size: a room search, or a short look
    private RoomSearch _search;    // a room search's shared record, from Begin until they leave the state or start another
    private SearchStep _step;
    private float _stepTimer;      // seconds in the current step. The walk there isn't part of the search: the look is.
    private float _lookLength;     // the Look step's length: Look Time, or Search Minimum Time for a room search they couldn't get into
    private float _lookBaseYaw;    // where they faced when the look began; the sweep turns about it
    // The look's base is read when it starts moving them, not when it is set: a Confused beat in front of it turns them
    // first, and a base read before that turn swung them back to where they faced before it.
    private bool _lookBaseSet;
    // The line about a stall short of the source is said once per walk, not every step.
    private bool _loggedBlocked;
    // A walk-in point found from their own reachable ground (RoomSearch.TryGetSearchStart's last resort), which the record
    // doesn't keep for the others. Kept here so it floods once per search and not on every step of the walk in.
    private bool _hasOwnStart;
    private Vector3 _ownStart;
    // A lost fight's search starts where they stand when they are inside its area and carries on outward (spec
    // 2026-12-11-search-onward-after-hunt): they reached their place in the hunt, and a walk back read as robotic.
    private bool _startHere;
    private bool _checksSpot;           // sent to where Ruby went down (SearchRequest.ChecksSpot): walks to the spot itself
    private bool _walkedIn;             // took a step of their walk in (PlaysConfusedOnArrival)
    private bool _afterLostFight;       // searching because a fight lost Ruby (SearchRequest.AfterLostFight)
    private Vector3? _onward;          // the way on from where they stand: their first claim lies that way (SearchCoverage.LiesOnward)
    private bool _firstPickOnward;

    // Clearing, from the moment they reach a room search's source: they creep toward what nobody has looked at yet,
    // or look about if nothing is free. Reset by Begin, so a new spot starts them over.
    private enum RoamPhase { Pick, Walk, Look }
    private RoamPhase _roamPhase;
    private Vector3 _roamSpot;
    private float _roamLookTimer;
    private float _roamLookLength;
    private float _roamBaseYaw;
    private float _coverageTimer;  // until their next look at what nobody has seen: each scan, not each step
    private float _roamWalkTimer;  // the walk to this spot, so a walk that never gets there ends
    private bool _rechecking;      // the walk is a re-check of seen ground while their minimum runs, not a claim on an unseen point

    public SearchingState(EnemyController enemy) : base(enemy) { }

    // Never while a beat runs: the table would cut it and snap them straight to Patrol or Idle.
    public bool Finished => !Enemy.Beat.Running && _step == SearchStep.Done;
    public StimulusResponse Reason => _reason;
    public int Priority => _priority;

    /// <summary>The point lies in the area of the room search they are on. False for a short look, which has no area.</summary>
    public bool InOwnArea(Vector3 point) => _roomSearch && _search != null && _search.Area.Contains(point);

    /// <summary>
    /// A gunshot inside the area they search: the record looks again (every point unseen), at most once per Distraction
    /// Gap so a burst is one look again, and their own minimum starts over if it is running. Each half is logged.
    /// </summary>
    public void LookAgainForGunshot(Vector3 point)
    {
        if (_search == null)
        {
            Debug.LogWarning($"{Enemy.name} was told to look again for a gunshot at {point} with no room search of their own: nothing to look again at. The caller checks InOwnArea first.", Enemy);
            return;
        }
        bool lookedAgain = _search.TryLookAgain(Time.time, Enemy.DistractionGap);
        bool restarted = _search.RestartClock(Enemy, Time.time);
        string area = lookedAgain
            ? "every point of it is unseen again"
            : $"it was made to look again under {Enemy.DistractionGap:0.#}s ago (Distraction Gap), so not again";
        string clock = restarted ? "their Search Minimum Time starts over" : "their minimum hasn't started yet (still walking in, or not clearing)";
        DebugLog.Info($"{Enemy.name} hears a gunshot at {point}, inside the area they are searching: {area}; {clock}.", Enemy);
    }

    private void Apply(SearchRequest request)
    {
        _target = request.Incident.Point;
        _reason = request.Incident.Reason;
        _priority = request.Incident.Priority;
        _roomSearch = request.Incident.MakesSearch || _reason == StimulusResponse.SearchForAttack || request.ChecksSpot;
    }

    /// <summary>Moves a search already in progress to a new spot and reason. It starts over from the walk, so the new spot gets its full look on arrival.</summary>
    public void Retarget(SearchRequest request)
    {
        Apply(request);
        Begin(request);
    }

    public override void Enter()
    {
        if (!Enemy.TakeSearchRequest(out SearchRequest request))
        {
            // Every way in asks first (EnemyController.RequestSearch), so this is a bug in whoever sent them.
            // They search where they stand at the lowest priority, so anything real outranks it.
            Debug.LogError($"{Enemy.name} entered Searching with nothing asked for: no one called RequestSearch first. They search where they stand, at the lowest priority.", Enemy);
            request = new SearchRequest(new Incident(Enemy.transform.position, StimulusResponse.SearchForProblem, BehaviourMap.MinPriority));
        }
        Apply(request);
        Begin(request);
        StartEntryBeat(request.AfterLostFight);
    }

    // They roll into the search (spec 2026-11-20-smooth-transitions). From calm they stop and take in what they are
    // going to check, seen or heard: the Notice beat. Having lost Ruby, after a hunt or a hold, they search at once
    // (the user, 2026-12-08: no pause after a hold or a hunt). Nothing else reaches Searching (the table and
    // BeginSearch), so anything else is a bug.
    private void StartEntryBeat(bool afterLostFight)
    {
        if (afterLostFight) return;
        if (Enemy.PreviousState is IdleState or PatrolState)
        {
            Enemy.Beat.Start(AnimBeat.Notice, _target, Enemy.NoticeTime);
            return;
        }
        Debug.LogWarning($"{Enemy.name} entered Searching from {Enemy.PreviousState?.GetType().Name ?? "nothing"}, which only Idle, Patrol and a lost fight should reach: they start with no beat.", Enemy);
    }

    public override void Exit()
    {
        // A search's disturbances end with it: a count left over made the next, unrelated search
        // aggro on its first one or two. (Within one search the counting is unchanged.)
        Enemy.Memory.ClearDistractions();
        LeaveRecord();
    }

    /// <summary>
    /// A lesser disturbance than their search: they turn toward it and the search waits for
    /// Distraction Time, then carries on where it was. It never changes what they are searching for.
    /// One merged into the last (the same thrown body thudding again) only turns them while they're
    /// already looking, and never starts a new pause or stacks one on a running pause.
    /// </summary>
    public void Distract(Vector3 point, bool newDisturbance)
    {
        EnemyBeat beat = Enemy.Beat;
        // The turn is the Notice beat, for Distraction Time: the same moment as noticing on the way in.
        if (!beat.Running)
        {
            if (newDisturbance) beat.Start(AnimBeat.Notice, point, Enemy.DistractionTime);
            return;
        }
        if (beat.Kind == AnimBeat.Notice)
        {
            if (newDisturbance) beat.Start(AnimBeat.Notice, point, Enemy.DistractionTime);
            else beat.Face(point);
            return;
        }
        // Nothing but an override or Ruby cuts a beat (user, 2026-11-20). It has still been counted toward their
        // limit by whoever called this; only the turn is skipped.
        DebugLog.Info($"{Enemy.name} is in their {beat.Kind} beat: they don't turn to the disturbance at {point}, though it counts.", Enemy);
    }

    private void Begin(SearchRequest request)
    {
        _stepTimer = 0f;
        _loggedBlocked = false;
        _hasOwnStart = false;   // found from where they stood then: a new search asks again
        _startHere = false;
        _checksSpot = request.ChecksSpot;
        _walkedIn = false;
        _afterLostFight = request.AfterLostFight;
        _onward = null;
        _firstPickOnward = false;
        _roamPhase = RoamPhase.Pick;
        _rechecking = false;
        // Off any record first: a new spot is a new search, which may lie in another area or none.
        LeaveRecord();

        if (_roomSearch && Enemy.Intel == null)
        {
            // Search Minimum Time and Search Start Radius are the squad's, and a scene with no Intel has already said so.
            _roomSearch = false;
            Debug.LogWarning($"{Enemy.name} has no Intel to keep a room search at {_target} ({_reason}): they only walk there and look, as for a short look.", Enemy);
        }

        if (!_roomSearch)
        {
            _step = SearchStep.Walk;
            return;
        }

        // The one sent to where she went down searches round that spot, the pocket's room, and walks all the way to it. Said
        // here and not as they leave the fight: one grabbed or knocked down on that tick leaves it too, and goes nowhere.
        if (_checksSpot)
            DebugLog.Info($"{Enemy.name} is the one sent to where Ruby went down, {_target}: they stand there puzzled, then search round it.", Enemy);
        if (request.AfterLostFight && !_checksSpot)
        {
            _target = AreaSpotAfterLostFight(request);
            _startHere = true;
            _onward = request.Onward;
        }
        _search = Enemy.Intel.JoinRoomSearch(Enemy, _target);
        _step = SearchStep.Walk;
    }

    private void LeaveRecord()
    {
        if (Enemy.Intel != null) Enemy.Intel.LeaveRoomSearch(Enemy);
        _search = null;
    }

    // Where a lost fight's room search is built (spec "After a lost fight"): round where they guess she went, since after a
    // hunt they have run on toward it and searching the vanish point's room would turn them round. The vanish point stands
    // in when there is no guess, or the guess can't be searched from: off every grid or on another floor (warned), or with
    // no ground round it they can reach. A guess inside a wall or a prop is moved to the nearest ground they can reach first.
    private Vector3 AreaSpotAfterLostFight(SearchRequest request)
    {
        Vector3 vanish = request.Incident.Point;
        if (!request.Guess.HasValue)
        {
            DebugLog.Info($"{Enemy.name} has no guess where Ruby went beyond where she vanished: they search round {vanish}.", Enemy);
            return vanish;
        }

        Vector3 guess = request.Guess.Value;
        PathGrid guessFloor = PathGrid.At(guess);
        PathGrid vanishFloor = PathGrid.At(vanish);
        if (guessFloor == null || guessFloor != vanishFloor)
        {
            string where = guessFloor == null ? "on no PathGrid" : $"on {PathGrid.NameOf(guessFloor)}, and she vanished on {PathGrid.NameOf(vanishFloor)}";
            Debug.LogWarning($"{Enemy.name}'s guess where Ruby went, {guess}, is {where}: they search round where she vanished, {vanish}, instead.", Enemy);
            return vanish;
        }

        GroundFound ground = Enemy.Navigator.FindGroundNear(guess, null, out Vector3 spot);
        if (ground == GroundFound.None)
        {
            DebugLog.Info($"{Enemy.name}'s guess where Ruby went, {guess}, has no ground round it they can reach: they search round where she vanished, {vanish}, instead.", Enemy);
            return vanish;
        }
        if (ground == GroundFound.Nearest)
            DebugLog.Info($"{Enemy.name} can't reach {guess}, where they guess Ruby went: their search is built round {spot}, the nearest they can get.", Enemy);
        DebugLog.Info($"{Enemy.name} searches round where they guess Ruby went, {spot} ({VelocityUtil.FlatDistance(spot, vanish):0.#} m on from where she vanished).", Enemy);
        return spot;
    }

    private void BeginLook(string why, float length)
    {
        _step = SearchStep.Look;
        _stepTimer = 0f;
        _lookLength = length;
        _lookBaseSet = false;
        DebugLog.Info($"{why}: looking around for {length:0.#}s ({_reason}).", Enemy);
    }

    public override void Tick()
    {
        // The search waits behind a beat (on the way in, arriving, a distraction, the stand-down), so they don't lose
        // search time to it. The beat times itself (EnemyBeat).
        if (Enemy.Beat.Running) return;

        switch (_step)
        {
            case SearchStep.Walk:
                _stepTimer += Time.deltaTime;
                // Keeps one they can't reach (blocked, a crowded doorway) from walking for good.
                if (_stepTimer >= Enemy.SearchTravelLimit)
                    WalkInFailed($"hasn't got there in {Enemy.SearchTravelLimit:0.#}s (Search Travel Limit)", warn: false);
                break;

            case SearchStep.Look:
                _stepTimer += Time.deltaTime;
                if (_stepTimer >= _lookLength) BeginStandDown();
                break;

            // Their own end: the record is all seen (or had no ground) and their own minimum has run. A re-check or a
            // look in progress has nothing to finish, and no walk to an unseen point can be, with nothing unseen.
            case SearchStep.Clear:
                if (!_search.IsDoneFor(Enemy, Time.time, Enemy.Intel.SearchMinimumTime)) break;
                _search.TryGetStartedAt(Enemy, out float started);
                DebugLog.Info($"{Enemy.name} has finished clearing round {_target}: {(_search.Coverage.HasGround ? "nothing in it is unseen" : "it had no ground to clear")}, and they have searched {Time.time - started:0.#}s (Search Minimum Time {Enemy.Intel.SearchMinimumTime:0.#}s).", Enemy);
                BeginStandDown();
                break;

            // The hold is the stand-down beat, Stand Down Time long, and this waits behind it above: reaching here,
            // it has played out. Timing it again here doubled the hold.
            case SearchStep.StandDown:
                Finish("stands down");
                break;
        }
    }

    private void BeginStandDown()
    {
        _step = SearchStep.StandDown;
        _stepTimer = 0f;
        DebugLog.Info($"{Enemy.name} finds nothing and gestures: all clear.", Enemy);
        Enemy.Beat.Start(AnimBeat.StandDown, _target, Enemy.StandDownTime);
    }

    private void Finish(string what)
    {
        _step = SearchStep.Done;
        DebugLog.Info($"{Enemy.name} {what}.", Enemy);
    }

    public override void FixedTick()
    {
        // The beat turns them and plants them (EnemyBeat.FixedTick, after this).
        if (Enemy.Beat.Running) return;

        switch (_step)
        {
            case SearchStep.Walk:
                if (_roomSearch && !_checksSpot) WalkToSource();
                else WalkToSpot();
                break;

            case SearchStep.Look:
                if (!_lookBaseSet)
                {
                    _lookBaseSet = true;
                    _lookBaseYaw = Enemy.transform.eulerAngles.y;
                }
                Enemy.Movement.LookAround(_lookBaseYaw, _stepTimer, _lookLength);
                break;

            case SearchStep.Clear:
                Roam(_search.Coverage);
                break;

            default:
                Enemy.Stop();
                break;
        }
    }

    // A short look's walk, and the walk of the one sent to where Ruby went down (who then clears round it). An area move,
    // not a point: enemies of equal weight block each other (the push rule), so two sent to one spot used to leave the
    // second pushing at the first until the travel limit. The navigator arrives once progress stalls inside the area,
    // which is how they end up beside the first enemy and look from there. A stall outside it is as close as they get,
    // and they look from there, as a short look always has.
    private void WalkToSpot()
    {
        NavResult result = Enemy.Movement.WalkTo(_target, Enemy.SearchReach, Enemy.SearchSpeed);
        switch (result)
        {
            case NavResult.Moving:
                _walkedIn = true;
                return;
            case NavResult.Arrived:
                Arrive($"{Enemy.name} reaches the spot they came to check, {_target}");
                return;
            case NavResult.Unreachable:
                WalkInFailed($"can't reach the spot they came to check, {_target} ({Enemy.Navigator.FailureReason})", warn: true);
                return;
            default:
                WalkInFailed($"is blocked {VelocityUtil.FlatDistance(Enemy.transform.position, _target):0.#} m short of the spot they came to check, {_target} ({Enemy.Navigator.FailureReason})", warn: false);
                return;
        }
    }

    // A room search's walk to the source, so they read as going to the problem and working outward from it (user: "walk
    // to the source of the problem/attack THEN start searching"). The source is the spot, or the area's ground nearest it
    // they can reach, or, failing both, ground in sight of it that they alone can reach (RoomSearch.TryGetSearchStart).
    // They have arrived within Search Start Radius of it: at once with a clear line to it (eye height, never through a
    // wall), or when the walk says so, which includes stalling anywhere inside that circle, so several sent to one source
    // stop where the first ones stand instead of pushing at them for good. A stall short of the circle isn't a failure:
    // they keep trying until Search Travel Limit (Tick).
    private void WalkToSource()
    {
        // Floors are independent, and the cells a flood reads are found by X and Z only, so one on another floor could
        // read the source as reachable from their own floor. Checked first, on every walk-in step.
        if (!_search.Area.IsOnFloor(Enemy.transform.position, out PathGrid ownFloor))
        {
            WalkInFailed($"can't reach the room search round {_target}: they are on {PathGrid.NameOf(ownFloor)} and its spot is on {PathGrid.NameOf(_search.Area.Floor)}", warn: true);
            return;
        }

        if (_startHere)
        {
            _startHere = false;
            Vector3 here = Enemy.transform.position;
            if (_search.Area.Contains(here))
            {
                // No Confused beat and no turn to the spot: they never arrived anywhere, they carry on outward.
                _firstPickOnward = _onward.HasValue;
                StartClearing(_onward.HasValue
                    ? $"{Enemy.name} starts searching where they stand, after losing Ruby, heading {_onward.Value}"
                    : $"{Enemy.name} starts searching where they stand, after losing Ruby; nothing says which way they were going, so their first claim is the nearest");
                return;
            }
            DebugLog.Info($"{Enemy.name} lost Ruby outside the area they search round {_target} (they stand at {here}): they walk in.", Enemy);
        }

        Vector3 source;
        if (_hasOwnStart) source = _ownStart;
        else
        {
            if (!_search.TryGetSearchStart(Enemy, _target, out source, out bool forOthers, out string why))
            {
                WalkInFailed($"can't reach the source of their room search: {why}", warn: true);
                return;
            }
            _hasOwnStart = !forOthers;
            if (_hasOwnStart) _ownStart = source;
        }

        float radius = Enemy.Intel.SearchStartRadius;
        Vector3 position = Enemy.transform.position;
        if (VelocityUtil.FlatDistance(position, source) <= radius && Enemy.CanSeeSpot(source))
        {
            Arrive($"{Enemy.name} reaches the source of their room search, {source}");
            return;
        }

        NavResult result = Enemy.Movement.WalkTo(source, radius, Enemy.SearchSpeed);
        switch (result)
        {
            case NavResult.Moving:
                _walkedIn = true;
                return;
            case NavResult.Arrived:
                Arrive($"{Enemy.name} reaches the source of their room search, {source}");
                return;
            case NavResult.Unreachable:
                WalkInFailed($"can't reach the source of their room search, {source} ({Enemy.Navigator.FailureReason})", warn: true);
                return;
            default:
                if (!_loggedBlocked)
                    DebugLog.Info($"{Enemy.name} is blocked {VelocityUtil.FlatDistance(position, source):0.#} m from the source of their room search, outside Search Start Radius; they keep trying.", Enemy);
                _loggedBlocked = true;
                return;
        }
    }

    // They are as close as they will get: they stand puzzled facing the spot (the Confused beat turns them, so there is no
    // snap), and the search waits behind it. Then a short look looks about, and a room search starts clearing, with their
    // own minimum counting from now. Who skips it: PlaysConfusedOnArrival.
    private void Arrive(string why)
    {
        string then;
        if (PlaysConfusedOnArrival(_walkedIn, _checksSpot, _afterLostFight))
        {
            Enemy.Beat.Start(AnimBeat.Confused, _target, Enemy.ConfusedTime);
            then = $"{why}, and stands puzzled for {Enemy.ConfusedTime:0.#}s";
        }
        else then = $"{why} without walking in, after losing Ruby: no puzzled beat, they go straight on";
        if (_roomSearch) StartClearing(then);
        else BeginLook(then, Enemy.LookTime);
    }

    /// <summary>
    /// Whether one arriving at what they came to search stands puzzled there. Only a holder who lost the fight and arrived
    /// without a step goes straight on: the holders round an empty pocket all played the beat with the one sent to where
    /// Ruby went down, on one frame, and hid the one moment meant to show someone checking her spot. The one sent there
    /// always plays it, and anyone else came to check something, even from a step away, so they show it; a crowd who
    /// heard one shot from beside its source starts apart, each after their own Reaction Time (PendingReaction).
    /// </summary>
    public static bool PlaysConfusedOnArrival(bool walkedIn, bool checksSpot, bool afterLostFight) =>
        walkedIn || checksSpot || !afterLostFight;

    // The walk in ended short: no path, another floor, no ground near the source (warned), Search Travel Limit or a short
    // look's stall (logged). They still stand puzzled where they stopped, facing the spot, so the player sees them come to
    // look. Then a short look looks from there; a room search they stopped inside clears from there; one they stopped
    // outside looks about for Search Minimum Time and stands down, claiming nothing, so every point past what stopped them
    // stays for whoever can get there instead of each being walked at, deferred and dropped.
    private void WalkInFailed(string why, bool warn)
    {
        Enemy.Beat.Start(AnimBeat.Confused, _target, Enemy.ConfusedTime);
        bool inside = _roomSearch && _search.Area.Contains(Enemy.transform.position);
        string then = !_roomSearch ? "they stand puzzled there and look from where they stopped"
            : inside ? "they stopped inside its area, so they stand puzzled and clear it from there"
            : "they stopped outside its area, so they stand puzzled, look about for Search Minimum Time and stand down, claiming nothing";
        if (warn) Debug.LogWarning($"{Enemy.name} {why}; {then}.", Enemy);
        else DebugLog.Info($"{Enemy.name} {why}; {then}.", Enemy);

        if (!_roomSearch) BeginLook($"{Enemy.name} looks from where they stopped", Enemy.LookTime);
        else if (inside) StartClearing($"{Enemy.name} clears from where they stopped");
        else BeginLook($"{Enemy.name} looks about from outside the area", Enemy.Intel.SearchMinimumTime);
    }

    private void StartClearing(string why)
    {
        _step = SearchStep.Clear;
        _roamPhase = RoamPhase.Pick;
        _rechecking = false;
        _search.StartClock(Enemy, Time.time);
        DebugLog.Info($"{why}. They clear it ({_search.UserCount} on it).", Enemy);
    }

    // Clears the area: they head for the nearest place nobody has looked at, creeping with their view sweeping across
    // their way, and move on as soon as anyone has seen it, so they only walk as far as they need to see round the crate.
    // With nothing free to head for while their minimum runs, they re-check: walk to a spot across the area and sweep
    // it, which is what keeps them busy through Search Minimum Time in a room seen at a glance. Only when there is no spot
    // for that either do they look about where they stand. Every walk to a claimed point clears it, defers it or drops
    // it: seen; dropped with a warning (no path, Search Travel Limit, or reached and still not seen); or, blocked on the
    // way, deferred behind the other points, and dropped once it has been blocked three times. So no point can hold the
    // search open for good. Their end is Tick's test, which takes them out of this step.
    private void Roam(SearchCoverage coverage)
    {
        _coverageTimer -= Time.fixedDeltaTime;
        if (_coverageTimer <= 0f)
        {
            _coverageTimer = Enemy.ScanInterval;
            coverage.Look(Enemy);
        }

        switch (_roamPhase)
        {
            case RoamPhase.Pick:
                _rechecking = false;
                Vector3? onward = _firstPickOnward ? _onward : null;
                _firstPickOnward = false;
                if (!coverage.TryClaimNearest(Enemy, out _roamSpot, onward))
                {
                    if (!coverage.TryClaimRecheck(Enemy, out _roamSpot))
                    {
                        BeginRoamLook();
                        return;
                    }
                    _rechecking = true;
                }
                _roamPhase = RoamPhase.Walk;
                _roamWalkTimer = 0f;
                goto case RoamPhase.Walk;

            case RoamPhase.Walk:
                if (_rechecking)
                {
                    RecheckWalk();
                    return;
                }
                // Someone has seen it, them included, which is the usual way a walk ends.
                if (!coverage.IsUnseen(_roamSpot))
                {
                    _roamPhase = RoamPhase.Pick;
                    goto case RoamPhase.Pick;
                }
                // A walk that keeps "making progress" without getting there would keep them searching for good.
                _roamWalkTimer += Time.fixedDeltaTime;
                if (_roamWalkTimer >= Enemy.SearchTravelLimit)
                {
                    string limit = $"{Enemy.name} didn't reach it in Search Travel Limit ({Enemy.SearchTravelLimit:0.#}s)";
                    // Stalled where they can see it (another searcher in a doorway, say): it's cleared, not dropped.
                    if (!coverage.TrySee(Enemy, _roamSpot)) coverage.Drop(_roamSpot, limit, Enemy);
                    _roamPhase = RoamPhase.Pick;
                    return;
                }
                NavResult result = Enemy.Movement.SweepTo(_roamSpot, Enemy.SearchCreepSpeed);
                if (result == NavResult.Moving) return;
                if (result == NavResult.Arrived)
                {
                    // Standing there, they get one direct look before giving up on it: a scan's round may not have reached it yet.
                    if (coverage.IsUnseen(_roamSpot) && !coverage.TrySee(Enemy, _roamSpot))
                        coverage.Drop(_roamSpot, $"{Enemy.name} reached it and still couldn't see it", Enemy);
                    _roamPhase = RoamPhase.Pick;
                    return;
                }
                _roamPhase = RoamPhase.Pick;
                // Stopped where they can see it (often another searcher in a doorway): it's cleared, with nothing to report.
                if (coverage.TrySee(Enemy, _roamSpot)) return;
                if (result == NavResult.Blocked)
                {
                    // Something was in the way, a crate being pushed or another searcher, which says nothing about the
                    // point itself. Dropping it counted a moving crate as a wall: three blocks once dropped a whole search.
                    if (!coverage.Defer(Enemy, _roamSpot, $"{Enemy.name} couldn't get to it ({Enemy.Navigator.FailureReason})", Enemy))
                        DebugLog.Info($"{Enemy.name} was blocked on their way to {_roamSpot} ({Enemy.Navigator.FailureReason}); they leave it for later.", Enemy);
                    // A look about before they pick again, not a pick in the same step. It gives whatever blocked them
                    // time to move, and the gap makes their next walk a resumed one, which resets the navigator's stuck
                    // watchdog: picked again at once, a walk to the same point came back Blocked in the very next step,
                    // and three such blocks dropped the point after one real one.
                    BeginRoamLook();
                    return;
                }
                coverage.Drop(_roamSpot, $"{Enemy.name} has no way there ({Enemy.Navigator.FailureReason})", Enemy);
                return;

            case RoamPhase.Look:
                _roamLookTimer += Time.fixedDeltaTime;
                Enemy.Movement.LookAround(_roamBaseYaw, _roamLookTimer, _roamLookLength);
                if (_roamLookTimer >= _roamLookLength) _roamPhase = RoamPhase.Pick;
                return;
        }
    }

    // A re-check: walk to a spot of seen ground and sweep on the way. Nothing to clear, so nothing is dropped:
    // it ends on arrival, or, when they can't get there or run out Search Travel Limit, with a look about where they
    // stand before they pick again. Looking first, and not picking again at once, keeps an area that offers them nowhere
    // to go from having them re-plan every step.
    private void RecheckWalk()
    {
        _roamWalkTimer += Time.fixedDeltaTime;
        NavResult result = _roamWalkTimer >= Enemy.SearchTravelLimit ? NavResult.Blocked : Enemy.Movement.SweepTo(_roamSpot, Enemy.SearchCreepSpeed);
        if (result == NavResult.Moving) return;
        _rechecking = false;
        if (result == NavResult.Arrived)
        {
            _roamPhase = RoamPhase.Pick;
            return;
        }
        DebugLog.Info($"{Enemy.name} couldn't get to their re-check spot at {_roamSpot}; they look about where they are.", Enemy);
        BeginRoamLook();
    }

    private void BeginRoamLook()
    {
        _roamPhase = RoamPhase.Look;
        _roamLookTimer = 0f;
        _roamBaseYaw = Enemy.transform.eulerAngles.y;
        _roamLookLength = Enemy.LookTime;
    }
}
