using UnityEngine;

// Part of JobBoard (the fields and shared primitives are in JobBoard.cs). Serious things: the whole job goes, after a signal, and a gunshot in the area makes it look again.
public partial class JobBoard
{
    /// <summary>
    /// Whether a thing a searcher notices is **serious** (spec, "Distractions on a search"): the whole job goes,
    /// and nobody scouts it alone. In full:
    /// - a gunshot, or an enemy seen killed (Incident.Mobilises);
    /// - an enemy seen flying, alive or dead: a moving thing whose source is an enemy. The senses take each
    ///   throw once per Origin Lifetime per enemy (EnemySenses.Consider's record), which is "once per throw";
    /// - a body the squad hasn't booked: a dead enemy the published pool doesn't know. The senses book a body
    ///   as they notice it, and from the next publish on one who sees it only glances (EnemySenses.ScanCorpses),
    ///   which carries no source and so is never serious: a known corpse can't keep calling the team back.
    /// Anything else (a thud, the whip, a crate or gun thrown, a loose gun, an enemy standing on the chain) is
    /// ordinary. Allocation-free: one parent lookup, only for a thing with a source.
    /// </summary>
    public bool Serious(Incident thing)
    {
        if (thing.Mobilises) return true;
        EnemyController enemy = EnemyOf(thing.Source);
        if (enemy == null) return false;
        if (thing.Kind is StimulusKind.MovingObject or StimulusKind.FastObject) return true;
        return thing.Kind == StimulusKind.Body && enemy.Health.IsDead && !_intel.Published.KnowsBody(enemy);
    }

    // The enemy a source object belongs to, or null. A destroyed source reads as null through Unity's ==.
    private static EnemyController EnemyOf(Object source) =>
        source is Component component && component != null ? component.GetComponentInParent<EnemyController>() : null;

    /// <summary>
    /// A searcher notices a serious thing (Serious): the whole job goes (spec: "Serious: the whole job goes").
    /// True when it was taken; false leaves it to the caller as a
    /// distraction (they turn), and every false says why. The caller has already counted it toward their own
    /// distractions (EnemyReactions.Investigate), taken or not (user, 2026-11-11). In order:
    /// 1. **They have no running job** (a search of their own, or finishing their last walk after a search ended): a
    ///    gunshot or a killing (the only serious things the caller sends here without a job) goes to the squad
    ///    as any new thing does, and they join or lead a Search there (a running Search that has it takes it as
    ///    below, through Handle).
    /// Steps 2 to 5 are TakeSerious, which Handle uses too, for a serious thing a non-member brings to a running
    /// Search, so the job does the same whoever noticed it first.
    /// 2. **Off the job's floor:** refused with a warning, since a job never moves between floors. Another job's
    ///    ground doesn't stop it: the team goes, and the merge folds the two jobs.
    /// 3. **The job rises at once:** an attack, for every member, and at least the thing's priority. A gunshot
    ///    inside the area as it was before (InSearchArea) throws away what was seen, once per Distraction Gap,
    ///    because Ruby is right there. A body throws away nothing.
    /// 4. **The move:** the spot becomes the job's source, keeping the old area plus the new (a Search, which
    ///    grows there only now, once per spot: GroupJob.MoveSourceTo), or the Check becomes a Search there
    ///    (Upgrade), and every member walks to it, then spreads out as from any source. Calling or gathering, it
    ///    moves at once (they are standing already); otherwise the team **signals** first, stopped and facing it
    ///    for React Time, and goes when the beat ends (GoToSignalledThing). In Signal a newer serious thing
    ///    becomes where they go. A Search still calling, walking to or searching round that very source goes on
    ///    as it is.
    /// 5. **No yanking:** within the noticer's Distraction Gap of the last move, the job doesn't move again, and
    ///    doesn't grow either. A firefight, a tumbling body or a second sighting of a find still raises the job,
    ///    but is only a distraction for them. The rest who heard the same shot, in the same frame, find it done.
    /// </summary>
    public bool Mobilise(EnemyController who, Incident thing)
    {
        GroupJob job = who.Job;
        if (job == null || job.Step == JobStep.Done)
        {
            if (!thing.Mobilises)
            {
                Debug.LogError($"{who.name} brought {thing} to the job board as serious with no running job, but only a gunshot or a killing goes to the squad from there (EnemyReactions.Investigate): it is left to them as a distraction.", who);
                return false;
            }
            // Not taken if it left them where they were: a full team has the shot, and they carry on. The thing keeps
            // what makes it serious (its kind, source, mobilising), so a running Search that has it takes it as a
            // member's notice would (Handle, TakeSerious) instead of as a plain louder sound.
            Handle(who, new Incident(thing.Point, thing.Reason, thing.Priority, makesSearch: true, thing.SaysNothingOfRed, thing.Mobilises, thing.Kind, thing.Source));
            return who.Job != job;
        }

        return TakeSerious(job, who, thing);
    }

    // Mobilise's steps 2 to 5 for a job that has a serious thing, whoever brought it: a member who noticed it
    // (Mobilise), or anyone whose thing a running Search covers (Handle). `who` names them in the log and their
    // Distraction Gap spaces the job's moves; nothing here makes them a member. True when the job took it.
    private bool TakeSerious(GroupJob job, EnemyController who, Incident thing)
    {
        // Another job's ground doesn't stop a serious thing (user, 2026-11-11): the team that noticed it goes, and
        // the next Intel Interval's merge folds the two jobs, as a gunshot always did.
        if (!job.Area.IsOnFloor(thing.Point, out PathGrid floor))
        {
            Debug.LogWarning($"{who.name} noticed {thing}, which is serious, but it is on {PathGrid.NameOf(floor)} while {job}'s search area is on {PathGrid.NameOf(job.Area.Floor)}: a job never moves between floors, so it stays where it is and they only turn toward it.", who);
            return false;
        }

        bool inArea = InSearchArea(job, thing.Point);
        Elevate(job, StimulusResponse.SearchForAttack, $"{who.name} noticed something serious, {thing}");
        job.RaisePriority(thing.Priority);
        // A gunshot inside the area throws away what was seen, once per Distraction Gap, whatever else the job does
        // with it: Ruby is right there.
        if (job.Kind == JobKind.Search && inArea && thing.Kind == StimulusKind.Gunshot) LookAgainForGunshot(job, who);

        // Every member hears one shot in the same frame, and one scan can see a killing and then the body it left:
        // the job has already moved, converted or signalled for this frame, and the rest find it done. Without it
        // they fall through to the Distraction Gap below and stand still while the others go.
        if (job.LastSeriousAt == Time.time) return true;

        // Already calling, walking in or searching round this very source: there is nowhere new to go, and a walk
        // started over for it would only lose ground (or, in the search, re-signal and restart the whole walk).
        if (job.Kind == JobKind.Search && job.Step is JobStep.Call or JobStep.Go or JobStep.Search
            && job.Area.TryGetPatchAt(thing.Point, out Vector3 patch) && patch == job.Point)
        {
            job.NoteSeriousTaken();
            DebugLog.Info($"{who.name} has something serious at {thing.Point}, but it is {job}'s source already and the team is {(job.Step == JobStep.Call ? "being called to it" : job.Step == JobStep.Go ? "walking there" : "searching there")}.", who);
            return true;
        }

        if (job.Step == JobStep.Signal)
        {
            if (!CanTakeSpot(job, thing, who)) return false;
            job.UpdateSignal(thing);
            job.NoteSeriousTaken();
            DebugLog.Info($"{who.name} has something serious at {thing.Point}: {job} is signalling, and goes there instead when the beat ends.", who);
            return true;
        }

        if (job.Step is JobStep.Call or JobStep.Gather)
        {
            if (!CanTakeSpot(job, thing, who)) return false;
            job.NoteSeriousTaken();
            job.NoteSeriousMove();
            DebugLog.Info($"{who.name} has something serious at {thing.Point}: {job} goes there instead.", who);
            MoveTo(job, thing, asCheck: job.Kind == JobKind.Check);
            return true;
        }

        // The team has only just been sent. A shot every second, or a body thudding about, must not stop them
        // every second.
        float since = Time.time - job.LastSeriousMoveAt;
        if (since < who.DistractionGap)
        {
            DebugLog.Info($"{who.name} has something serious at {thing.Point}, but {job} moved for something serious {since:0.#}s ago, within their Distraction Gap ({who.DistractionGap:0.#}s): it doesn't grow there or move again yet.", who);
            return false;
        }

        if (!CanTakeSpot(job, thing, who)) return false;
        job.NoteSeriousTaken();
        job.NoteSeriousMove();
        job.BeginSignal(thing, _intel.ReactTime);
        DebugLog.Info($"{who.name} has something serious at {thing.Point} and signals {job}: the team stops and faces it, then all go.", who);
        return true;
    }

    // A serious thing the job is about to go to (a signal or a move) grows a Search's area there, once per spot: a
    // patch already there (a second hearer, the same body seen again) floods nothing. Growing only here, and not
    // for every serious notice, keeps one left over inside a Distraction Gap from flooding a patch and restarting
    // Search Minimum Time. False, with a log line, when nothing open round the spot lets it be a source
    // (SearchArea has warned): the job stays put. A Check has no area to grow, and neither has a Check converted
    // during its beat: its Search is built at the thing when the beat ends (SignalledAsCheck), so a patch grown
    // into the Check's circle now would only be thrown away.
    private static bool CanTakeSpot(GroupJob job, Incident thing, EnemyController who)
    {
        if (job.Kind != JobKind.Search || (job.Step == JobStep.Signal && job.SignalledAsCheck)) return true;
        if (!job.Area.TryGetPatchAt(thing.Point, out _)) job.GrowAt(thing.Point, $"what {who.name} noticed ({thing})");
        if (job.Area.TryGetPatchAt(thing.Point, out _)) return true;
        DebugLog.Info($"{who.name} turns toward {thing}: it is serious, but its spot couldn't be taken into {job}'s search area, so the job can't go there and stays where it is.", who);
        return false;
    }

    // Whatever they had cleared may not be clear now: they look again, or a team that had seen it all would
    // finish straight through the shot. A new coverage's clock starts as it's built, so Search Minimum Time
    // starts over too. It is built at once from the job's area, which doesn't flood again. Nothing to throw
    // away before anyone has reached the source. Shots within a member's Distraction Gap count as one, so one shot heard
    // by the whole team, or a burst, starts them over once.
    private void LookAgainForGunshot(GroupJob job, EnemyController who)
    {
        if (job.Coverage == null || Time.time - job.LastLookedAgainAt < who.DistractionGap) return;

        job.NoteLookedAgain();
        job.SetCoverage(new SearchCoverage(job.Area, _intel));
        DebugLog.Info($"{who.name} has something serious in the search area: {job} throws away what it had seen and looks again.", who);
    }

    // The beat is over: everyone goes to the newest serious thing signalled. Mobilise refuses a thing off the
    // job's floor before it signals or updates a signal, so the floor test here is a guard: a job never moves
    // between floors (floors are independent), and leaving it in Signal would hold the team there for good.
    private void GoToSignalledThing(GroupJob job)
    {
        Incident thing = job.SignalledThing;
        if (!job.Area.IsOnFloor(thing.Point, out _))
        {
            Debug.LogError($"{job} signalled {thing}, which is on another floor from its search area (or on no grid), though Mobilise refuses those before signalling: a job doesn't move between floors, so it carries on from where it is instead.", _intel);
            ResumeWhereItIs(job);
            return;
        }

        DebugLog.Info($"{job} goes to {thing.Point}.", _intel);
        // The beat is over: out of Signal first, since Restart (a Check's Upgrade) and MoveSourceTo leave a Signal
        // running so that a pending one survives a mid-beat upgrade. A job that was a Check when the beat began is
        // made a Search at the thing even if something converted it during the beat (SignalledAsCheck).
        bool asCheck = job.Kind == JobKind.Check || job.SignalledAsCheck;
        job.SetStep(JobStep.Go, 0f);
        MoveTo(job, thing, asCheck);
    }

    // Where the job goes for a serious thing: now (still calling or gathering) or when the beat ends. A Check
    // becomes a Search there (Upgrade, which moves it when the spot is farther off than GroupJob's SamePlace): a Check searches
    // no room, so it has no area worth keeping. `asCheck` is a job that was a Check when its beat began and was
    // converted during it (the third look, a non-member's find, a join from Aggro): it too gets its Search built
    // at the thing (spec: "a serious one makes the Check a Search there"), not the Check's circle grown. A Search
    // moves its source there and keeps its whole area and what was seen (GroupJob.MoveSourceTo), and every
    // member, those out on a check included, walks there. A spot that can't be taken into the area (SearchArea
    // warned why) leaves the job where it is.
    private void MoveTo(GroupJob job, Incident thing, bool asCheck)
    {
        if (asCheck)
        {
            var search = new Incident(thing.Point, StimulusResponse.SearchForAttack, Mathf.Max(job.Priority, thing.Priority), makesSearch: true);
            ChooseAfterRestart(job, Upgrade(job, search, JobKind.Search, asCheck: true));
            return;
        }

        if (!job.MoveSourceTo(thing.Point, $"the serious thing it goes to ({thing})"))
        {
            Debug.LogWarning($"{job} can't move its source to {thing.Point}: the spot couldn't be taken into its search area (as warned), so it carries on from where it is.", _intel);
            ResumeWhereItIs(job);
            return;
        }
        DebugLog.Info($"{job}'s source moves to {job.Point}, keeping its whole search area ({job.Area.Places.Count} place(s), {job.Area.Rooms.Count} room(s)) and what it has seen: everyone walks there, then spreads out.", _intel);
        FollowAll(job);
    }

    // Out of Signal at the place the job already has, and the team walks to it again. A Search keeps its area
    // and what was seen (its source is always one of its patches, so MoveSourceTo to it always succeeds); a
    // Check has nothing seen to keep and starts its walk over.
    private void ResumeWhereItIs(GroupJob job)
    {
        // Restart and MoveSourceTo both leave a Signal running, so a job coming out of one for good must leave it first.
        if (job.Step == JobStep.Signal) job.SetStep(JobStep.Go, 0f);
        if (job.Kind == JobKind.Search && job.MoveSourceTo(job.Point, "its own source"))
        {
            FollowAll(job);
            return;
        }
        job.Restart(_intel.GatherTime);
        FollowAll(job);
        ChooseAfterRestart(job, true);
    }
}
