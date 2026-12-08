using UnityEngine;

// Part of JobBoard (the fields and shared primitives are in JobBoard.cs). A member's ordinary distraction: the search grows there and one member goes to check it.
public partial class JobBoard
{
    /// <summary>
    /// Whether an open job other than `own` has this point: it is at that job's place (Covers) or inside its
    /// search area. Such an ordinary thing is that team's, so a member of `own` only turns toward it
    /// (EnemyReactions.Investigate) and never grows their own search into their ground. A serious thing ignores
    /// it: the team that noticed it goes, and the merge folds the two jobs. Allocation-free.
    /// </summary>
    public bool AnotherJobHas(GroupJob own, Vector3 point)
    {
        for (int i = 0; i < _jobs.Count; i++)
        {
            GroupJob job = _jobs[i];
            if (job == own || !job.IsOpen) continue;
            if (Covers(job, point) || InSearchArea(job, point)) return true;
        }
        return false;
    }

    // Two members noticing one thing within this long send one of them (spec: "noticed within half a second of
    // each other"). Longer apart, they are two noticings, and each who can goes.
    private const float SameThingWindow = 0.5f;

    /// <summary>
    /// The one entry for a job member's ordinary distraction (spec: "Distractions on a search"), after their own
    /// count has taken it (EnemyReactions.Distract). True when they are now out checking it; false when they only
    /// turn toward it, which the caller does, and every false says why in the log. In order:
    /// 1. **Not for one to check:** a serious thing (Serious: a gunshot, a killing, a body nobody had booked, an
    ///    enemy seen flying) is the whole team's or nobody's (Mobilise), so what reaches here of one is only what
    ///    Mobilise left over, and nobody scouts it. A body or gun lying there, or anything else that says nothing
    ///    of Ruby, is only for the books. A Done job has nothing to come back to. A spot off the job's floor
    ///    can't be walked to.
    /// 2. **The same thing** (decision 3): the same source object and kind, or with no source the same grid
    ///    cell, noticed by a member of this job within half a second. The first who noticed it went, so this one
    ///    turns and carries on. If the first couldn't go (the checker, say), this one goes in their place.
    /// 3. **A new thing grows the search** there at once (GroupJob.GrowAt), whoever goes and whether they get
    ///    there, and floods once for it: the same thing never grows again. A Check has no area to grow. A team
    ///    signalling grows too: the serious move it is about to make keeps the whole area.
    /// 4. **They go** to check it, alone, and come back (SearchingState.CheckForJob), unless the job isn't
    ///    under way yet (a Search going or searching, a Check going or looking) or they are a Check's checker, who
    ///    has the job's own spot to reach. Several members can be out on different things at once, and one
    ///    already out is sent on to the newer thing. Inside the search area as much as outside: they walk to
    ///    where it happened either way.
    /// Nothing here touches anyone's distraction count: sending a scout shares nothing.
    /// </summary>
    public bool Noticed(EnemyController who, Incident thing)
    {
        GroupJob job = who.Job;
        if (job == null)
        {
            Debug.LogError($"{who.name} noticed {thing} as a job member, but they are on no job: only a job member's distraction comes here (EnemyReactions.Distract). They only turn toward it.", who);
            return false;
        }
        bool serious = Serious(thing);
        if (serious || thing.SaysNothingOfRed)
        {
            DebugLog.Info($"{who.name} turns toward {thing}: {(serious ? "it is serious, which moves the whole team or nobody (Mobilise), never one" : "nothing about it leads to Ruby (a body or gun lying there, or nothing shows where it came from)")}, so nobody goes to check it.", who);
            return false;
        }
        if (job.Step == JobStep.Done)
        {
            DebugLog.Info($"{who.name} turns toward {thing}: {job} is over, so there is nothing to come back to.", who);
            return false;
        }
        if (!job.Area.IsOnFloor(thing.Point, out PathGrid floor))
        {
            Debug.LogWarning($"{who.name} noticed {thing}, which is on {PathGrid.NameOf(floor)} while {job} is on {PathGrid.NameOf(job.Area.Floor)}: nobody can walk there for the job and a search never spans floors, so they only turn toward it.", who);
            return false;
        }
        if (!floor.WorldToCell(thing.Point, out Vector2Int cell))
        {
            Debug.LogWarning($"{who.name} noticed {thing}, which is on {floor.name}, {job}'s own floor, but WorldToCell can't place the point in a cell there, so there is nothing to compare it by and they only turn toward it.", who);
            return false;
        }

        if (job.FindNoticing(thing.Source, thing.Kind, cell, Time.time - SameThingWindow, out int index, out EnemyController sent))
        {
            if (sent == who) return job.TryGetCheck(who, out _);
            if (sent != null)
            {
                DebugLog.Info($"{who.name} noticed {thing} too, but {sent.name} noticed it first and has gone to check it: {who.name} turns toward it and carries on.", who);
                return false;
            }
            // The first to notice it couldn't go. It has grown the search already, so this only sends.
            if (!CanCheck(job, who, out string notNow))
            {
                DebugLog.Info($"{who.name} noticed {thing} too, and nobody has gone to it, but they turn toward it instead: {notNow}.", who);
                return false;
            }
            job.MarkNoticingSent(index, who);
            SendToCheck(job, who, thing, "nobody who noticed it first could go");
            return true;
        }

        if (job.Kind == JobKind.Search) job.GrowAt(thing.Point, $"what {who.name} noticed ({thing})");

        bool go = CanCheck(job, who, out string whyNot);
        job.NoteNoticing(thing.Source, thing.Kind, cell, go ? who : null);
        if (!go)
        {
            DebugLog.Info($"{who.name} turns toward {thing}: {whyNot}.", who);
            return false;
        }
        SendToCheck(job, who, thing, job.Kind == JobKind.Check ? "a Check has no area to grow, so they look and come back" : "the search has grown there");
        return true;
    }

    // Whether a member may leave the job's work to check something: it is under way (a Search going or
    // searching; a Check going or looking, since after its look there is nothing to come back to and before Go
    // the team is still being called or gathered), and they aren't a Check's checker, who has its spot to reach.
    private static bool CanCheck(GroupJob job, EnemyController who, out string whyNot)
    {
        // A Search in Go isn't excluded for want of a member to wait on: it finishes from Go anyway, and a member
        // who hasn't arrived only keeps the step at Go a little longer, so one out checking can't stall it.
        bool underWay = job.Kind == JobKind.Search ? job.Step is JobStep.Go or JobStep.Search : job.Step is JobStep.Go or JobStep.Look;
        if (!underWay)
        {
            whyNot = $"{job} is in {job.Step}, and nobody leaves it to check something until it is under way";
            return false;
        }
        if (job.Checker == who)
        {
            whyNot = $"they are {job}'s checker, who has the job's own spot to reach";
            return false;
        }
        whyNot = null;
        return true;
    }

    private static void SendToCheck(GroupJob job, EnemyController who, Incident thing, string note)
    {
        bool already = job.TryGetCheck(who, out Vector3 was);
        job.SendToCheck(who, thing.Point);
        DebugLog.Info($"{job} sends {who.name} to check {thing} ({VelocityUtil.FlatDistance(who.transform.position, thing.Point):0.#} m away){(already ? $", on from what they were checking at {was}" : "")}; {note}.", who);
    }

    /// <summary>A member has finished checking what they were sent to: they return to their part in the job.</summary>
    public void CheckDone(GroupJob job, EnemyController who) => job.EndCheck(who);
}
