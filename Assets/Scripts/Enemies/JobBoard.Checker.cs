using System.Collections.Generic;
using UnityEngine;

// Part of JobBoard (the fields and shared primitives are in JobBoard.cs). A Check's checker: the one member who goes to the spot while the rest follow.
public partial class JobBoard
{
    // Jobs already reported for a Check going with no checker (CheckerOf): once each, not once a frame.
    private readonly HashSet<GroupJob> _warnedNoChecker = new();

    /// <summary>
    /// The member who goes to the spot while the rest follow: the one chosen when the team set off
    /// (ChooseChecker), kept until they leave or the job starts over, unless a nearer enemy joins in its
    /// first moments (ReconsiderOnJoin). Null for a Search, where everyone goes. A pure read: members ask
    /// from two update phases, so a choice made on a read would go to whoever asked first. A Check in Go or
    /// Look with nobody chosen means a path into Go forgot to choose, and every member would take it as
    /// "I walk": that is reported once per job, never quietly.
    /// </summary>
    public EnemyController CheckerOf(GroupJob job)
    {
        if (job.Kind != JobKind.Check) return null;
        if (job.Checker == null && (job.Step == JobStep.Go || job.Step == JobStep.Look) && _warnedNoChecker.Add(job))
            Debug.LogError($"{job} is in {job.Step} with no checker chosen: a path into Go didn't choose one, so every member would walk to the spot themselves.", _intel);
        return job.Checker;
    }

    // An upgrade that started the job over cleared its checker. Only one that landed in Go chooses now:
    // in Call or Gather the choice waits for the team to set off (AdvanceTo).
    private void ChooseAfterRestart(GroupJob job, bool restarted)
    {
        if (restarted && job.Step == JobStep.Go) ChooseChecker(job);
    }

    // The nearest member to the spot (flat) becomes the checker, once, when a Check enters Go or its
    // checker is lost in Go or Look. One that is already chosen is kept, except in the first moments of
    // Go (ReconsiderOnJoin). Nobody on the job (a closed one) chooses nobody.
    private void ChooseChecker(GroupJob job)
    {
        if (job.Kind != JobKind.Check || job.Checker != null) return;

        EnemyController nearest = NearestToSpot(job, out float best);
        job.SetChecker(nearest);
        if (nearest != null) LogChecker(job, nearest, best);
    }

    // A member out checking a distraction is away on a check of their own and has no business with the job's
    // spot, unless everyone is: then the nearest of them is chosen, and walks over once their check is done.
    private static EnemyController NearestToSpot(GroupJob job, out float best)
    {
        EnemyController nearest = NearestToSpot(job, skipChecking: true, out best);
        return nearest != null ? nearest : NearestToSpot(job, skipChecking: false, out best);
    }

    private static EnemyController NearestToSpot(GroupJob job, bool skipChecking, out float best)
    {
        EnemyController nearest = null;
        best = float.MaxValue;
        foreach (EnemyController member in job.Members)
        {
            if (skipChecking && job.TryGetCheck(member, out _)) continue;
            float distance = VelocityUtil.FlatDistance(member.transform.position, job.Point);
            if (distance >= best) continue;
            best = distance;
            nearest = member;
        }
        return nearest;
    }

    private static void LogChecker(GroupJob job, EnemyController nearest, float metres) =>
        DebugLog.Info($"{job}: {nearest.name} is nearest the spot ({metres:0.#} m) and goes to check it; {(job.Count > 1 ? "the others follow behind" : "they go alone")}.", nearest);

    // The choice is meant to see everyone who heard the same sound, but the first to hear one starts the
    // job and goes into Go before the rest of the listeners have been told, so a later listener who joins
    // may be nearer the spot than the one already chosen. So a join while the job has not yet ticked (the
    // step's clock is still zero: it has just entered Go, by any route) chooses again from the whole team,
    // and says so only when it changed. The window also takes in a join later in the frame or before the next
    // Intel update, which is accepted: nobody has gone far yet, and the one joining is nearer. Once the job
    // has ticked, a joiner keeps the checker, so the one already walking isn't swapped.
    // No checker at all isn't repaired here: that is a path into Go that forgot to choose, and filling it
    // in would hide it from CheckerOf's error.
    private void ReconsiderOnJoin(GroupJob job)
    {
        if (job.Kind != JobKind.Check || job.Step != JobStep.Go || job.Checker == null || job.StepElapsed != 0f) return;

        EnemyController nearest = NearestToSpot(job, out float best);
        if (nearest == null || nearest == job.Checker) return;
        job.SetChecker(nearest);
        LogChecker(job, nearest, best);
    }
}
