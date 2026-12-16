using UnityEngine;

// Part of JobBoard (the fields and shared primitives are in JobBoard.cs). Incidents: what an enemy senses or brings from a lost fight, matched to an open job or started as one.
public partial class JobBoard
{
    /// <summary>
    /// The one decision for an enemy who senses something worth investigating and may act on it
    /// (Idle, Patrol, or searching at a lower priority). Returns the job they are now in, or null when
    /// it's left alone. An enemy already on a job is dealt with at its own place first
    /// (HandleAtOwnJob); this is for a thing **elsewhere**. In order:
    /// 1. **An open job is handling this** (Covers: its place is within Job Match Radius, or, for a
    ///    Search, the thing is in a room its search area marks, which wins over a nearer place matched by
    ///    radius alone; a Check searches no room and matches by distance only). **A serious thing on a
    ///    running Search** (Serious) goes the way it does for a member who notices it (TakeSerious: the job
    ///    rises, grows there and signals or moves its source, a gunshot in the area making them look again),
    ///    so what the team does doesn't depend on whether a member or a passer-by heard it first. Otherwise a
    ///    thing in a room a Search marks raises it where it is and never moves it, a Search moved elsewhere
    ///    keeps its area and what it has seen, and a Check is moved to a more serious thing farther off than GroupJob's SamePlace
    ///    (GroupJob.Upgrade). A more serious
    ///    thing upgrades it, a find or a flying enemy turns a check into a search, and a stronger reason (an attack,
    ///    where the job is a problem) raises it for every member even at the same priority. If it is
    ///    still recruiting and has room they join, taking themselves off any job they were on. Otherwise
    ///    they leave it alone: they never just stand there as a second job on the same thing. One
    ///    already on a job **stays on it** (the return is their own job) and the caller makes the thing
    ///    a distraction, so they are never left in Searching with no job.
    /// 2. **Nothing is.** They start a job and become its lead, and call in the free enemies near
    ///    them, nearest first, up to the cap. A find (a body, a loose gun) is already found, and an
    ///    enemy thrown past them needs no checking, so each starts a Search; anything else is a Check, for
    ///    a checker to go and see.
    /// Every decision logs a line naming the job, so what the squad did is readable in the Console.
    /// </summary>
    public GroupJob Handle(EnemyController who, Incident incident)
    {
        JobKind kind = incident.MakesSearch ? JobKind.Search : JobKind.Check;
        GroupJob own = who.Job;

        GroupJob match = FindMatch(incident.Point);
        if (match != null)
        {
            bool restarted = false;
            // Through Upgrade, a serious thing a passer-by heard first moved the Search to it and left the
            // members who heard it too nothing to do, while a member hearing it first signalled the team. One
            // path for both. Its refusals (a Distraction Gap, a spot the area can't take) are logged there, and
            // the job has still risen.
            if (match.Kind == JobKind.Search && Serious(incident)) TakeSerious(match, who, incident);
            else if (match.Kind == JobKind.Search && match.Step != JobStep.Done) JoinRunningSearch(match, who, incident);
            else if (Converts(match, incident)) restarted = Upgrade(match, incident, kind);
            else Elevate(match, incident.Reason, $"{who.name} senses {incident}");
            if (match.Recruiting)
            {
                // Decided before they are taken off their job: the destination is certain by now.
                if (own != null && own != match) Leave(who);
                if (!JoinMember(match, who))
                {
                    // Refused (JoinMember has said why), but an upgrade may still have sent the job back to Go.
                    ChooseAfterRestart(match, restarted);
                    return who.Job;
                }
                DebugLog.Info($"{who.name} joins {match}.", who);
                // After they have joined, so they are counted, and after the line saying so, so a new checker
                // reads as the result of their joining. A restart that landed in Go has no checker yet and
                // chooses here for the same reason.
                if (restarted) ChooseAfterRestart(match, true);
                else ReconsiderOnJoin(match);
                return match;
            }

            string why = WhyNotRecruiting(match);
            if (own != null)
            {
                // A team that is full or past recruiting can't take them, and dropping them from their own
                // job here left them in Searching with no job. The full-team rule is for enemies who
                // aren't on a job already.
                DebugLog.Info($"{who.name} stays on {own}: {incident} is {match}'s, and {why}.", who);
                ChooseAfterRestart(match, restarted);
                return own;
            }
            DebugLog.Info($"{who.name} leaves {incident} to {match}: {why}.", who);
            ChooseAfterRestart(match, restarted);
            return null;
        }

        if (own != null) Leave(who);
        return StartJob(who, incident, kind);
    }

    /// <summary>
    /// An enemy has just lost a fight and begun a search at `point` (SearchingState.Enter, on a request
    /// AggroState.Exit marked AfterLostFight). They are already searching, so a join retargets them and never
    /// reaches the machine's SetState. In order:
    /// 1. **A job is at that place:** if it's a Check or not yet an attack, they make it a Search for an
    ///    attack at a lost fight's priority, once per area (EnemyMemory.NoteRaisedAt, so the Aggro-and-back
    ///    flip can't raise it each time), and joins it if it has room. A full job dismisses them: they are wary
    ///    (the exit latched it), so they walk their Aggressive patrol, which is the spec's "the rest go to
    ///    Patrol Aggressive".
    /// 2. **None is:** they start a Search for an attack there, as lead, at the priority a search from
    ///    Aggro has, which outranks every row of the map. They call in the free enemies near them, and the
    ///    rest of the fight's enemies join as they lose her, up to the cap.
    ///
    /// Either way, the job they end up on grows to take in `guess`, where they guessed she was heading
    /// (EnemyAwareness.TryGetGuess; null when it is the vanish point itself), so the search covers where she went
    /// as well as where she vanished (spec 2026-11-18). Dismissed or refused, they are on no job and grow nothing.
    /// </summary>
    public void JoinFromAggro(EnemyController who, Vector3 point, Vector3? guess)
    {
        GroupJob job = FindMatch(point);
        if (job == null)
        {
            StartJob(who, new Incident(point, StimulusResponse.SearchForAttack, BehaviourMap.FromAggroPriority), JobKind.Search);
            who.Job?.MarkFromFight(who);
            GrowToGuess(who, guess);
            GrowToStand(who);
            return;
        }

        // A lost fight makes the job a Search for an attack, so the fighters search where she was last known
        // together; raising only the reason left a Check as one short look. It needs raising when it is a Check
        // or not yet an attack, and only then is the once-per-area record consulted, so a raise that would
        // change nothing doesn't use it up. Upgrade restarts a Check into a Search, re-follows the members,
        // latches them wary and lifts the priority to a lost fight's; the place doesn't move.
        if ((job.Kind == JobKind.Check || job.Reason != StimulusResponse.SearchForAttack)
            && who.Memory.NoteRaisedAt(job.Point, _intel.JobMatchRadius))
        {
            DebugLog.Info($"{who.name} has just lost Ruby near {job}: it becomes a search for an attack.", who);
            bool restarted = Upgrade(job, new Incident(job.Point, StimulusResponse.SearchForAttack, BehaviourMap.FromAggroPriority), JobKind.Search);
            ChooseAfterRestart(job, restarted);
        }

        // A full job takes them anyway, in the place of a member who came over a noise: they saw her go and that
        // member didn't (MakeRoomForFighter). Only when everyone but the lead came from a fight too are they turned away.
        if (job.IsFull && job.AtRecruitingStep) MakeRoomForFighter(job, who);
        if (!job.Recruiting)
        {
            string why = WhyNotRecruiting(job);
            who.Searching.Dismiss($"{job} can't take them ({why}{(job.IsFull ? ", and everyone on it but the lead came from the fight too" : "")}), so they go back to patrol, aggressively");
            return;
        }
        // Refused (JoinMember has said why): nothing more to do. They are on no job, and keep their own search.
        if (!JoinMember(job, who)) return;
        job.MarkFromFight(who);
        DebugLog.Info($"{who.name} joins {job}.", who);
        ReconsiderOnJoin(job);
        GrowToGuess(who, guess);
        GrowToStand(who);
    }

    // Drops the newest member of a full job who didn't come from a lost fight, so `fighter` can take the place. The
    // dropped one is dismissed to patrol: they only came over a noise, and the one who saw Ruby go knows more. Returns
    // the one dropped, or null when there was none to drop (everyone but the lead came from a fight).
    private EnemyController MakeRoomForFighter(GroupJob job, EnemyController fighter)
    {
        EnemyController bumped = job.Bumpable();
        if (bumped == null) return null;
        DebugLog.Info($"{job} is full, but {fighter.name} has just lost Ruby and {bumped.name} only came over a noise: {bumped.name} makes room.", fighter);
        Leave(bumped);
        bumped.Searching.Dismiss($"{fighter.name}, who has just lost Ruby, takes their place on {job}");
        return bumped;
    }

    // The Search they are on takes in where they stand, so they can start searching there and carry on outward (spec
    // 2026-12-11-search-onward-after-hunt: no walk back to where she vanished). A spot the area already has is left
    // alone; a Check has no area; GrowAt logs its own refusals, and SearchingState walks them to the source then.
    private static void GrowToStand(EnemyController who)
    {
        GroupJob job = who.Job;
        if (job == null || job.Kind != JobKind.Search) return;
        Vector3 here = who.transform.position;
        if (job.Area.Contains(here)) return;
        job.GrowAt(here, $"where {who.name} stood when they lost Ruby");
    }

    // The job they are on now (a join can be reconsidered onto another) takes in where they saw Ruby heading.
    // GrowAt logs its own refusals (off the grid, nothing new); a place the area already has is left alone.
    private static void GrowToGuess(EnemyController who, Vector3? guess)
    {
        if (!guess.HasValue) return;
        GroupJob job = who.Job;
        if (job == null) return;
        if (job.Kind != JobKind.Search)
        {
            // A Check searches no area, so there is nowhere to grow: it stayed a Check because this area was raised once already.
            DebugLog.Info($"{who.name} joined {job}, a Check, which has no search area: where they saw Ruby heading ({guess.Value}) isn't added.", who);
            return;
        }
        if (job.Area.TryGetPatchAt(guess.Value, out _)) return;
        job.GrowAt(guess.Value, $"where {who.name} saw Ruby heading");
    }

    /// <summary>
    /// Where a Search's members walk before they spread out to search (user: "walk to the source of the
    /// problem/attack THEN start searching"). One flood from the first member who asks (they must be on the
    /// job's floor: the caller checks), best first:
    /// 1. The job's place, when they can reach it.
    /// 2. Else the source patch's own ground (SearchArea.SourceGround, not the whole grown area, whose
    ///    other patches were flooded from other places) nearest the place that they can reach. That ground was
    ///    flooded from the place, so it is on the place's side of every wall: a source in a nook between a
    ///    crate and a thin wall starts the team in the nook's room, never in the corridor behind the wall.
    /// 3. Else the ground they can reach nearest it as the crow flies (within the navigator's Approach
    ///    Radius), but only with a clear eye-height line from it to the place, the test CanSeeSpot makes,
    ///    because that ground can lie behind a wall.
    /// Only 1 and 2 are kept on the job (keyed on its Point), so they flood once per place and not per step
    /// or per member: both are joined to the place, so anyone who can reach the place can reach them. 3 is
    /// worked out from their own reachable ground, which another member's may not share, so it is their alone:
    /// `forTeam` is false and the caller keeps it for them (SearchingState), and the next member asks again.
    /// False, with `why` saying so, when none of those holds: nothing is stored, the caller takes them off
    /// the job as for no path, and the next member asks again from where they stand.
    /// </summary>
    public bool TryGetSearchStart(GroupJob job, EnemyController who, out Vector3 start, out bool forTeam, out string why)
    {
        why = null;
        forTeam = true;
        if (job.TryGetStart(out start)) return true;

        GroundFound found = who.Navigator.FindGroundNear(job.Point, job.Area.SourceGround, out start);
        if (found == GroundFound.None)
        {
            why = $"no ground they can reach lies near the place {job.Point}, on its side or otherwise";
            return false;
        }
        if (found == GroundFound.Nearest && !who.CanSeeSpotFrom(start, job.Point))
        {
            why = $"the source at {job.Point} has no ground they can reach on its side: the nearest they can reach, {start}, is cut off from it (behind a wall)";
            return false;
        }

        // The nearest ground in sight was found from their own reachable region: a teammate cut off from it
        // would be sent to ground they can't reach and dropped from the job, so it isn't stored for the team.
        if (found == GroundFound.Nearest)
        {
            forTeam = false;
            DebugLog.Info($"{job}'s place {job.Point} has no way in that {who.name} can reach, on its side or otherwise, so they walk to the nearest ground in sight of it they can reach, {start} ({VelocityUtil.FlatDistance(job.Point, start):0.#} m off), and spread out from there. It is their alone, not kept for the team.", who);
            return true;
        }

        job.SetStart(start);
        if (found == GroundFound.Preferred)
            DebugLog.Info($"{job}'s place {job.Point} has no way in, so its members walk to the nearest of its area's ground they can reach, {start} ({VelocityUtil.FlatDistance(job.Point, start):0.#} m off), and spread out from there.", who);
        return true;
    }

    // A thing at a job's place changes the job when it is more serious, or when it makes a search and the
    // job is only a check: a body or a gun is found, and an enemy has been thrown, whatever its priority,
    // so the check is over.
    private static bool Converts(GroupJob job, Incident incident) =>
        incident.Priority > job.Priority || (incident.MakesSearch && job.Kind == JobKind.Check);

    /// <summary>
    /// A member's stimulus **at their own job's place** (the caller has tested Covers), before anything
    /// else: a more serious thing upgrades the job, and a find or a flying enemy turns a check into a search, for every
    /// member, so the team never splits on it. Only a Check member's comes here: a serious thing (Serious) on a
    /// running job goes to Mobilise first, and anything else a member of a running Search notices is ordinary at any
    /// priority (EnemyReactions.Investigate: one goes, the search grows, it counts), so what this converts is a
    /// Check, for a loose gun found or anything at Alarm Speed. True when the job took it, so they needn't be distracted;
    /// false when it changed nothing, and the caller makes it a distraction. An attack is raised for
    /// the team through RaiseJobAt, before this is reached. A glance (walkThere false, a find already
    /// on the books) never changes the job: it isn't worth a walk, so it only raises and distracts.
    /// </summary>
    public bool HandleAtOwnJob(EnemyController who, SearchRequest request)
    {
        Incident incident = request.Incident;
        GroupJob own = who.Job;
        if (own == null || !request.WalkThere || !Covers(own, incident.Point) || !Converts(own, incident)) return false;

        bool restarted = Upgrade(own, incident, incident.MakesSearch ? JobKind.Search : JobKind.Check);
        DebugLog.Info($"{who.name} upgrades {own}: {incident}.", who);
        ChooseAfterRestart(own, restarted);
        return true;
    }

    /// <summary>
    /// A member has learned something that makes the whole job an attack, at its place (an attack
    /// sensed, or a glance at a known body): the job's reason rises and everyone goes wary together,
    /// so they can't latch wary alone while the job says all clear. False when the point is elsewhere or
    /// they have no job; they are then wary on their own account, as they would be off a job.
    /// </summary>
    public bool RaiseJobAt(EnemyController who, Vector3 point, string why)
    {
        GroupJob job = who.Job;
        if (job == null || !Covers(job, point)) return false;
        Elevate(job, StimulusResponse.SearchForAttack, why);
        return true;
    }

    // An ordinary thing a non-member brings to a running Search (user, 2026-11-11: an ordinary thing is ordinary at
    // any priority). It never moves the team's source, because whether the team moved would then depend on whether
    // a member or a passer-by heard it first: a member's notice (Distract, Noticed) only grows the search. So the
    // job rises (the reason through Elevate, the priority through RaisePriority, which moves nothing) and grows
    // there, and the caller lets them join. GrowAt keeps its own refusals and logs (a spot off the grid, a patch
    // already there floods nothing).
    private void JoinRunningSearch(GroupJob job, EnemyController who, Incident incident)
    {
        Elevate(job, incident.Reason, $"{who.name} senses {incident}");
        job.RaisePriority(incident.Priority);
        DebugLog.Info($"{who.name} senses {incident}, which isn't serious: it joins {job}'s search where it is rather than moving it.", who);
        job.GrowAt(incident.Point, $"what {who.name} sensed ({incident})");
    }

    // Why a job that isn't Recruiting can't take someone, for the line that says so.
    private static string WhyNotRecruiting(GroupJob job) => job.IsFull ? "it is full" : "it has gone past needing anyone";
}
