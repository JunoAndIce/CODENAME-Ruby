using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The squad's group jobs: starts, matches, upgrades and advances them, calls members in, and takes
/// them off. A plain class that Intel owns and ticks, like KnowledgePool; Intel forwards what the
/// enemies call. The job clock lives here, so a team looks, gestures and finishes together. A log
/// about the squad as a whole (a raise, a step, a find) names Intel as its context, the object a
/// designer clicks through to; one about an enemy names that enemy. Split by concern: this file holds the
/// fields, the clock, and the primitives every part uses (start, join, leave, cover, raise, upgrade); the rest
/// are JobBoard.Calling, .Checker, .Incidents, .Serious, .Noticed and .Merging.
/// </summary>
public partial class JobBoard
{
    private readonly Intel _intel;

    // The open jobs. Live, not published: this is coordination and not knowledge, so two enemies who
    // hear one gunshot in the same frame must find each other's job instead of starting two.
    private readonly List<GroupJob> _jobs = new();
    // While Advance walks _jobs, a job that empties (AdvanceCall or AdvanceFill takes its last enemy) is only
    // marked here and removed after the walk: removing it mid-walk shifted the next job into its slot,
    // and that job missed a tick.
    private bool _advancing;
    private readonly List<GroupJob> _emptied = new();
    // Merge and fill run once per Intel Interval, on the board's own clock, so a squad's jobs are matched
    // and topped up about once a second, not every frame.
    private float _sinceMatch;

    public JobBoard(Intel intel) => _intel = intel;

    /// <summary>The open jobs, for the debug gizmo.</summary>
    public IReadOnlyList<GroupJob> Jobs => _jobs;

    // The jobs' one clock. A job, not its members, decides when each step ends, so a team looks
    // together, gestures together and a Check finishes on the same frame: members each timing their own
    // look is how one said all clear while another walked off aggressive. A Search's Done only ends its
    // search: each member finishes their own walk, then leaves. Go has no duration, because it waits for
    // people to reach the spot: the first arrival of a Check, every member of a Search (NoteArrived). A
    // Search's search has none either: it waits for its area to be cleared and Search Minimum Time to
    // pass (SearchIsOver), and no time cap cuts it short. Every other timed step ends once its recorded
    // length has passed, so a length of 0 ends it at once, as it does without a job.
    public void Advance(float dt)
    {
        _advancing = true;
        try
        {
            for (int i = 0; i < _jobs.Count; i++)
            {
                GroupJob job = _jobs[i];
                if (job.Lead == null || job.Step == JobStep.Done) continue;

                job.Tick(dt);
                // Calling people in has its own timing (a reaction, then a call each), not one duration.
                if (job.Step == JobStep.Call)
                {
                    AdvanceCall(job);
                    continue;
                }

                // The whole area has been cleared and the minimum has passed, so there's nothing left to do.
                // Not waiting for a member still walking in: everyone stood sweeping an empty room until the
                // last was there.
                if (job.Kind == JobKind.Search && job.Step is JobStep.Go or JobStep.Search && SearchIsOver(job, out string how))
                {
                    AdvanceTo(job, JobStep.Done, how);
                    continue;
                }

                // Before the Go and length checks, so a job still walking gets its fill's calls too.
                AdvanceFill(job);
                // Both wait on something, not the clock: Go for arrivals, a Search for its area (above).
                if (job.Step is JobStep.Go or JobStep.Search) continue;
                if (job.StepElapsed < job.StepLength) continue;

                switch (job.Step)
                {
                    case JobStep.Gather:
                        AdvanceTo(job, JobStep.Go, "sets off");
                        break;
                    case JobStep.Look:
                        AdvanceTo(job, JobStep.StandDown, job.Reason == StimulusResponse.SearchForAttack ? "finds nothing, but stays wary" : "finds nothing and gestures: all clear");
                        break;
                    case JobStep.StandDown:
                        AdvanceTo(job, JobStep.Done, "stands down");
                        break;
                    case JobStep.Signal:
                        GoToSignalledThing(job);
                        break;
                }
            }
        }
        finally
        {
            _advancing = false;
            for (int i = 0; i < _emptied.Count; i++) _jobs.Remove(_emptied[i]);
            _emptied.Clear();
        }

        // After the walk, with _advancing false, so a job a merge or a fill empties closes at once.
        _sinceMatch += dt;
        if (_sinceMatch < _intel.IntelInterval) return;
        _sinceMatch = 0f;
        MergeOne();
        FillOpenJobs();
    }

    // A Search is over once everything in its area is cleared (seen, or dropped as unclearable) and Search
    // Minimum Time has passed since its coverage was built, which is when the first member reached its source or the
    // team began looking again after a gunshot. The minimum keeps a team busy in a room it saw at a glance
    // (spec: "emulate confusion or double checking"). An area with no ground has nothing to clear, so it
    // ends on the minimum alone, as its warning said. In Go nothing is built until someone reaches the source; in
    // the search itself it is built here if nobody has asked yet, so a search can never wait on a coverage
    // that doesn't exist. Why a search always ends: every member in the area keeps claiming unseen points
    // (nobody gives up), and every walk to one clears it, defers it or drops it (SearchingState.Roam). Seen,
    // or no path, Search Travel Limit, or reached unseen, and it is gone; blocked, and it waits, but a point
    // is blocked at most MaxBlocks times before it is dropped too. So the unseen points only run out.
    // A serious thing that moved the source kept the coverage, so in Go the search doesn't end until someone
    // has reached the new source (AwaitingSource): the team called to a body must get there first.
    private bool SearchIsOver(GroupJob job, out string how)
    {
        how = null;
        if (job.Step == JobStep.Go && job.AwaitingSource) return false;
        SearchCoverage coverage = job.Step == JobStep.Search ? CoverageOf(job) : job.Coverage;
        if (coverage == null) return false;

        if (coverage.HasGround && !coverage.AllSeen) return false;
        if (Time.time - coverage.StartedAt < _intel.SearchMinimumTime) return false;
        how = coverage.HasGround
            ? "has looked everywhere"
            : $"had no ground to clear and has looked about for Search Minimum Time ({_intel.SearchMinimumTime:0.#}s)";
        return true;
    }

    private void AdvanceTo(GroupJob job, JobStep step, string what)
    {
        job.SetStep(step, LengthOf(step, job.Lead));
        DebugLog.Info($"{job} {what}.", _intel);
        // The team has set off (from Gather, or from Call with nobody left to gather): this is the moment
        // the one who goes is chosen, straight after the line that says they have.
        if (step == JobStep.Go) ChooseChecker(job);
    }

    // What a step lasts, read from the lead's tuning at the moment it begins and then kept on the job
    // (StepLength): reading the current lead each tick changed a step's length when they left mid-step.
    // A Search's search has no length: it ends when its area is cleared and the minimum has passed
    // (SearchIsOver), never on a cap, so Search Duration has no say in it.
    private float LengthOf(JobStep step, EnemyController lead) => step switch
    {
        JobStep.Gather => _intel.GatherTime,
        JobStep.Look => lead.LookTime,
        JobStep.StandDown => lead.StandDownTime,
        _ => 0f,
    };

    /// <summary>
    /// A member has reached the spot, or stopped short of it. A Check moves on at the first arrival (the
    /// checker's). A Search counts a member as arrived once they reach its source (within Search Start
    /// Radius of it), and moves on when the last one has, so its search starts with the whole team there; the line names that last one.
    /// </summary>
    public void NoteArrived(GroupJob job, EnemyController who)
    {
        if (!job.NoteArrived(who, LengthOf(job.Kind == JobKind.Check ? JobStep.Look : JobStep.Search, job.Lead))) return;
        DebugLog.Info(job.Kind == JobKind.Check
            ? $"{who.name} reaches the spot: {job} looks."
            : $"{who.name} is the last to reach the source: {job} searches.", who);
    }

    /// <summary>
    /// Takes a member off a Search they can't reach (no path, or Search Travel Limit run out) and sends them
    /// back to their patrol: the line says who and why, they leave the job (which closes if they were the last,
    /// or starts its search if everyone left has arrived), and their search ends so the table takes them to
    /// Patrol, the Aggressive route if the search was an attack, since it made them wary. The caller must
    /// stop reading its job at once: their Job is null afterwards.
    /// </summary>
    public void DropFromSearch(EnemyController who, string why)
    {
        GroupJob job = who.Job;
        if (job == null) return;
        DebugLog.Info($"{who.name} is taken off {job}: {why}.", who);
        // Recorded first: the job's fill and call-in skip them, or they would be called straight back.
        job.NoteDropped(who);
        Leave(who);
        who.Searching.Dismiss(why);
    }

    // A job always starts this one way: a sound's first listener (Handle), an extra a merge sent
    // elsewhere (MergeExtras) and an enemy who has lost a fight with no job at their spot (JoinFromAggro)
    // all lead a new job and call in the free enemies near them. They must be
    // off any job already. Returns the job, or the one they are on when it refused them. `area` is a search
    // area already built round the incident's point (an extra's spot was tested by building it), so the
    // job doesn't flood the same place twice; null builds it, as for every other job.
    private GroupJob StartJob(EnemyController who, Incident incident, JobKind kind, SearchArea area = null)
    {
        // Nothing can match a job on no grid (Covers needs a floor), so say so now rather than let
        // every later sound there start a job of its own without a word.
        if (PathGrid.At(incident.Point) == null)
            Debug.LogWarning($"{who.name} starts a job at {incident.Point}, which is on no PathGrid (off the floor, or outside its height band): no later sound there will join it, and they can't walk there.", who);
        var job = new GroupJob(kind, incident, _intel.JobCap, _intel, area);
        _jobs.Add(job);
        if (!JoinMember(job, who))
        {
            // Refused (the error is the signal): no empty job is left in the list.
            _jobs.Remove(job);
            return who.Job;
        }
        DebugLog.Info($"{who.name} starts {job} at {incident.Point}.", who);
        // They are the only one on the job for now. The enemies they will call are only found here, by
        // name, and are added one at a time once they have reacted (AdvanceCall), so none of them turns
        // the moment the sound is heard: each turns afterwards, in answer to the one who calls them.
        FindCallees(job, who);
        if (job.Pending.Count > 0)
        {
            job.SetStep(JobStep.Call, 0f);
            DebugLog.Info($"{who.name} will call in {job.Pending.Count} officer(s) once they have reacted.", who);
        }
        // A check of one has nobody to call or gather: they go straight there.
        else if (job.Kind == JobKind.Check)
        {
            job.SetStep(JobStep.Go, 0f);
            ChooseChecker(job);
        }
        return job;
    }

    /// <summary>
    /// Takes an enemy off their job: when they go to Aggro, are grabbed, ragdoll, die or are destroyed,
    /// or finishes. The next member leads if they were the lead, and a job with nobody
    /// in it closes and leaves nothing behind.
    /// </summary>
    public void Leave(EnemyController who)
    {
        GroupJob job = who.Job;
        if (job == null) return;

        bool wasChecker = job.Checker == who;
        job.Remove(who);
        if (job.Count == 0)
        {
            // Mid-walk it is removed after the walk (see _advancing); anywhere else it closes now.
            if (_advancing) _emptied.Add(job);
            else _jobs.Remove(job);
            _warnedNoChecker.Remove(job);
            DebugLog.Info($"{who.name} leaves {job}; it closes.", who);
            return;
        }
        DebugLog.Info($"{who.name} leaves {job}; {job.Lead.name} leads.", who);

        // A Search in Go waits for everyone on it, and the one who left may have been the last one it was
        // waiting for: without this it would wait for them for good. A job that emptied returned above,
        // so there is a Lead to read the length from.
        if (job.TryStartSearch(LengthOf(JobStep.Search, job.Lead)))
            DebugLog.Info($"{who.name} left, and everyone still on {job} has reached the spot: it searches.", who);

        // The checker went with the look half done: the nearest of the rest takes over, and the job
        // goes back to Go so they walk to the spot from where they are and look it over themselves. In Go the
        // nearest of the rest is chosen at once. Before Go there is no checker to lose (they are chosen as
        // the team sets off), and after the look nobody asks, so nothing is handed over and nothing logged.
        if (!wasChecker) return;
        if (job.Step == JobStep.Look)
        {
            job.SetStep(JobStep.Go, 0f);
            DebugLog.Info($"{job}: the checker is gone, so someone else goes to look.", who);
        }
        if (job.Step == JobStep.Go) ChooseChecker(job);
    }

    /// <summary>
    /// Whether a point is at a job's place, as a new disturbance is judged against it: the job is
    /// open and the point is within Job Match Radius of any of its places (a grown search has several, one
    /// per absorbed patch) on its floor, **or**, for a Search
    /// only, inside one of the rooms its search area marks (SearchArea.InRoom), however far from the
    /// place. The one test for FindMatch and for an enemy's own job, so they can't disagree. A more
    /// serious thing in a room a Search marks raises it where it is and never moves it (GroupJob.Upgrade).
    /// </summary>
    public bool Covers(GroupJob job, Vector3 point) => Covers(job, point, out _, out _);

    // `distance` is to the nearest of the job's places either way; `inRoom` says the point is in a room a Search marks, which
    // FindMatch ranks ahead of a match by Job Match Radius alone.
    private bool Covers(GroupJob job, Vector3 point, out float distance, out bool inRoom)
    {
        distance = VelocityUtil.FlatDistance(job.Point, point);
        if (job.Area != null)
            for (int i = 0; i < job.Area.Places.Count; i++)
                distance = Mathf.Min(distance, VelocityUtil.FlatDistance(job.Area.Places[i], point));
        inRoom = false;
        // One emptied mid-walk is only waiting to be removed.
        if (!job.IsOpen) return false;

        // Something in a room a Search marks is the Search's: two teams must not search one office apart
        // (spec, piece 7: "something sensed in a room a job is searching goes to that job"). InRoom tests
        // the room's own floor. Only a Search: a Check is one look at one spot and searches no room, so
        // taking things in its marked rooms swallowed them into a job that never looked at them. A Check
        // matches by Job Match Radius on its floor only.
        inRoom = job.Kind == JobKind.Search && job.Area != null && job.Area.InRoom(point);
        if (inRoom) return true;
        if (distance > _intel.JobMatchRadius) return false;

        // Floors are independent, so a sound upstairs is never the place of a job downstairs, however
        // near they are in the plan. A point on no grid is nobody's place: Hear warns about a sound
        // there, and a job started off the grid warns when it starts (StartJob).
        PathGrid floor = PathGrid.At(job.Point);
        return floor != null && floor == PathGrid.At(point);
    }

    /// <summary>
    /// Whether a point is in the job's search area: within any patch's circle (the first is the place's
    /// Search Area Radius) on the area's floor, or inside one of the rooms the area marks
    /// (SearchArea.Contains). Read through the area and never as a distance to job.Point: that misses
    /// absorbed patches and the marked rooms, which reach as far as their walls. False with no area.
    /// </summary>
    private static bool InSearchArea(GroupJob job, Vector3 point) => job != null && job.Area != null && job.Area.Contains(point);

    /// <summary>What the job's team hasn't looked at yet, built the first time it's asked for, from the job's area (which has already flooded).</summary>
    public SearchCoverage CoverageOf(GroupJob job)
    {
        if (job.Coverage == null) job.SetCoverage(new SearchCoverage(job.Area, _intel));
        return job.Coverage;
    }

    // The open job that covers the point. A job whose marked room holds it comes first, however far its
    // place, because something sensed in a room a job is searching goes to that job (spec, piece 7): by
    // distance alone a job with a nearer place took a thud in another team's office. Between jobs that
    // both mark the room, or both match only by Job Match Radius, the nearer place wins.
    private GroupJob FindMatch(Vector3 point)
    {
        GroupJob best = null;
        bool bestInRoom = false;
        float bestDistance = float.MaxValue;
        foreach (GroupJob job in _jobs)
        {
            if (!Covers(job, point, out float distance, out bool inRoom)) continue;
            if (best != null && ((bestInRoom && !inRoom) || (bestInRoom == inRoom && distance >= bestDistance))) continue;
            best = job;
            bestInRoom = inRoom;
            bestDistance = distance;
        }
        return best;
    }

    // The team's reason only rises, and every member shares it, so they end together. An attack makes
    // them all wary now, not each when they happen to sense it: an enemy who latched wary on their
    // own reading walked off aggressive while the rest of their job said all clear.
    private void Elevate(GroupJob job, StimulusResponse reason, string why)
    {
        if (!job.Elevate(reason)) return;
        WaryAll(job);
        DebugLog.Info($"{job} is raised to {reason}: {why}.", _intel);
    }

    private static void WaryAll(GroupJob job)
    {
        foreach (EnemyController member in job.Members) member.Reactions.BecomeWary();
    }

    // Every member re-plans their walk for the job as it is now.
    private static void FollowAll(GroupJob job)
    {
        foreach (EnemyController member in job.Members) member.FollowJob(job);
    }

    // Puts an enemy on a job. One who has seen Ruby knows she is about, so a job they are on is an
    // attack, as it would be if they had sensed the thing themselves (spec piece 2).
    // False when the job refused them (they are on another job: GroupJob.Add reports it), and then nothing else happens.
    // Every route onto a job comes through here, so this is the one place a look is counted and Ruby is
    // told of. Add returns true for someone already on the job, so whether this is a new assignment is
    // read first: a repeat join is not a new look and tells nobody anything new.
    private bool JoinMember(GroupJob job, EnemyController who)
    {
        bool isNew = !job.Has(who);
        if (!job.Add(who)) return false;
        bool followed = false;
        // Telling comes before the raise and the count so everyone's knowledge is settled before anyone moves
        // (FollowJob last).
        if (isNew) TellOfRed(job);
        if (who.Memory.HasSeenRed) Elevate(job, StimulusResponse.SearchForAttack, $"{who.name} has seen Ruby");
        if (isNew)
        {
            // >= and not ==: from their third look on, every job they are put on is a Search for an attack
            // (spec decision 2: "the third becomes a search for an attack"), another team's Check
            // included. Raising only the reason left a Check a Check, one quick look and all clear, and
            // == let the fourth look fall back to a plain problem. It goes through Upgrade so a Check
            // becomes a Search by the one path every other upgrade uses, at the job's own place (within
            // SamePlace, so it doesn't move), and every member goes wary together.
            int count = who.Memory.NoteSentToLook();
            DebugLog.Info($"{who.name} has been sent to look {count} time(s).", who);
            if (count >= who.SentToLookThreshold)
            {
                var attack = new Incident(job.Point, StimulusResponse.SearchForAttack, job.Priority, makesSearch: true);
                DebugLog.Info($"{job} is raised to a search for an attack: {who.name} has been sent to look {count} times.", _intel);
                // Upgrade follows every member when it restarts the job, them included, so they aren't
                // followed a second time below.
                followed = Upgrade(job, attack, JobKind.Search);
            }
        }
        if (!followed) who.FollowJob(job);
        // Checked here and not at Add: they are only put in Searching by FollowJob. Not at Leave either,
        // which SearchingState.Exit calls while the machine is still changing state. By now they are
        // searching, whether they entered it on a request or were retargeted.
        if (who.Job != null && !who.IsSearching)
            Debug.LogError($"{who.name} is on {who.Job} but is in a state other than Searching: a member of a job must be searching.", who);
        return true;
    }

    // Members who have seen Ruby tell the rest of the job where she was, as the newest of the seers' own
    // facts (the pool is not consulted: it is the seers' knowledge being passed on). Learn keeps the
    // newer by time, so a member with a fresher fact keeps it. Members who already know her are not
    // told again. Only HasSeenRed tells, never WasToldOfRed: a told enemy who could tell would carry
    // one sighting down every chain of jobs across the level, which is the removed level alert by
    // another door. Speech (Intel.Say) is separate and doesn't mark anyone told.
    private void TellOfRed(GroupJob job)
    {
        EnemyController seer = null;
        RubyFact newest = default;
        foreach (EnemyController member in job.Members)
        {
            if (!member.Memory.HasSeenRed || !member.Memory.TryGetNewestRed(null, out RubyFact fact)) continue;
            if (seer != null && fact.Time <= newest.Time) continue;
            seer = member;
            newest = fact;
        }
        if (seer == null) return;

        RubyFact told = newest.WithSource(Knowledge.Told);
        foreach (EnemyController member in job.Members)
        {
            if (member.Memory.KnowsRed) continue;
            member.Memory.Learn(told);
            member.Memory.BeToldOfRed();
            DebugLog.Info($"{seer.name} tells {member.name} they have seen Ruby near {newest.Position}.", member);
        }
    }

    // A more serious thing at a job's place: the reason and priority rise for everyone. If the place
    // moved (a Search's source, kept within its area, or a Check rebuilt at the new place) the team re-plans
    // its walk; at the same place it carries on. True when it did, which clears a Check's checker: a caller
    // whose job lands in Go chooses a new one (ChooseChecker), after its own log lines and any joining, so the
    // choice sees the whole team. `asCheck`: see GroupJob.Upgrade.
    private bool Upgrade(GroupJob job, Incident incident, JobKind kind, bool asCheck = false)
    {
        // Only a job that is a Check now converts here: one already a Search through a signalled Check (asCheck)
        // was announced when it converted, and saying so again logged the same conversion twice.
        bool wasCheck = job.Kind == JobKind.Check;
        bool restarted = job.Upgrade(incident, kind, _intel.GatherTime, asCheck);
        if (wasCheck && job.Kind == JobKind.Search)
            DebugLog.Info($"{job} found something at {incident.Point}: the check becomes a search, and everyone goes.", _intel);
        if (incident.Reason == StimulusResponse.SearchForAttack) WaryAll(job);
        if (!restarted) return false;
        FollowAll(job);
        return true;
    }
}
