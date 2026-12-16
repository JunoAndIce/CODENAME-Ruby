using System.Collections.Generic;
using UnityEngine;

// Part of JobBoard (the fields and shared primitives are in JobBoard.cs). Calling people in: the lead's calls in the Call step and a fill's calls in any other, and finding the free enemies to call.
public partial class JobBoard
{
    private struct Candidate
    {
        public EnemyController Enemy;
        public float Metres;
    }
    private readonly List<Candidate> _candidates = new();
    // Its own reach, with warn-once sets of its own: a lead warns once about calling nobody, however often.
    private readonly FloorReach _calling = new();

    // The lead reacts to what they heard first, with nobody else on the job. Then they call the nearest
    // enemy: they turn to them and that enemy, only now added to the job, turns to face them. When that
    // call has had its time they call the next, and when nobody is left the team gathers or sets off.
    // Each enemy is checked again as they are called: in the second or so since the sound they may have
    // gone to Aggro, been grabbed, or been taken by another job, and a stale name must not be added.
    private void AdvanceCall(GroupJob job)
    {
        if (!job.Reacted)
        {
            if (job.StepElapsed < _intel.ReactTime) return;
            job.Reacted = true;
            job.RestartClock();
            DebugLog.Info($"{job.Lead.name} has reacted to {job.Reason} at {job.Point} and starts calling officers in.", job.Lead);
        }

        if (job.Callee != null)
        {
            if (job.StepElapsed < _intel.CallTime) return;
            job.Callee = null;
        }

        while (job.Pending.Count > 0)
        {
            EnemyController next = job.DequeueCall();
            if (job.IsFull) break;
            // Already on the job: they heard it themselves and joined, so there is nobody to call.
            if (next != null && job.Has(next)) continue;
            if (!CallIn(job, next)) continue;
            job.RestartClock();
            return;
        }

        // Nobody left to call: the team turns to the spot, or a lone enemy or a search goes straight there.
        job.Callee = null;
        if (job.Kind == JobKind.Check && job.Count > 1) AdvanceTo(job, JobStep.Gather, $"gathers: {job.Count} officers turn toward {job.Point}");
        else AdvanceTo(job, JobStep.Go, "sets off");
    }

    // The lead calls one enemy in: the one place a call is made and worded, for the Call step (AdvanceCall)
    // and a fill's calls in any other step (AdvanceFill). False, with the reason said, when they can't be
    // called (null, gone to Aggro, grabbed, taken by another job) or the job refused them. The caller
    // restarts whichever clock times the call.
    private bool CallIn(GroupJob job, EnemyController next)
    {
        if (next == null || !CanCall(job, next, job.Lead))
        {
            DebugLog.Info($"{job.Lead.name} doesn't call {(next != null ? next.name : "an officer who is gone")}: they are no longer free.", job.Lead);
            return false;
        }

        // A one-enemy job they were on is closed by taking them off it: they are better used here.
        Leave(next);
        job.Callee = next;
        if (!JoinMember(job, next))
        {
            job.Callee = null;
            return false;
        }
        DebugLog.Info($"{job.Lead.name} turns to {next.name} ({VelocityUtil.FlatDistance(job.Lead.transform.position, next.transform.position):0.#} m away) and calls them in.", job.Lead);
        return true;
    }

    // A fill's calls, in every step but Call: someone found after the job set off is called in by the
    // lead and not snapped onto the team. It runs on CallElapsed, a clock of its own, because the step's
    // clock (StepElapsed) times the Look and the Search, and restarting it here would stretch a search
    // for good. Callee waits out CallTime, then the next in the queue is called, one per call.
    private void AdvanceFill(GroupJob job)
    {
        if (job.Callee != null)
        {
            if (job.CallElapsed < _intel.CallTime) return;
            job.Callee = null;
        }

        while (job.Pending.Count > 0)
        {
            // Full, or a Check that has reached its look: nobody more is wanted, so the whole queue goes.
            if (!job.Recruiting)
            {
                DebugLog.Info($"{job.Lead.name} drops the {job.Pending.Count} call(s) they had queued: {job} can take no one more.", job.Lead);
                job.ClearCalls();
                return;
            }

            EnemyController next = job.DequeueCall();
            // Already on the job: they heard it themselves and joined, so there is nobody to call.
            if (next != null && job.Has(next)) continue;
            if (!CallIn(job, next)) continue;
            job.RestartCallClock();
            return;
        }
    }

    // Each interval, every open job that is recruiting and has room looks again for free enemies near
    // its lead, as it did when it began, and queues them to be called (AdvanceFill). Skipped while a call
    // is under way or queued, for a job in Call (which is calling already) and one with no lead. Free
    // enemies are checked cheaply first, so a full team or a level with nobody free costs no flood.
    private void FillOpenJobs()
    {
        for (int i = 0; i < _jobs.Count; i++)
        {
            GroupJob job = _jobs[i];
            if (!job.Recruiting || job.Step == JobStep.Call || job.Lead == null || job.Pending.Count > 0 || job.Callee != null) continue;
            if (!AnyoneFree(job)) continue;

            FindCallees(job, job.Lead);
            if (job.Pending.Count > 0)
                DebugLog.Info($"{job.Lead.name} will call in {job.Pending.Count} more officer(s) to join {job}.", job.Lead);
        }
    }

    // Whether any enemy at all could be called onto the job, before FindCallees floods to measure who.
    private bool AnyoneFree(GroupJob job)
    {
        IReadOnlyList<EnemyController> enemies = _intel.Enemies;
        for (int i = 0; i < enemies.Count; i++)
            if (CanCall(job, enemies[i], job.Lead)) return true;
        return false;
    }

    // Whether an enemy could be called onto the job: not the lead calling, free at its priority, and not one the job
    // dropped for not reaching the spot. Their own stimulus (Handle) can still put a dropped one on it: that is a new
    // thing they heard or saw, and stimuli are bounded. The one test for CallIn, AnyoneFree and FindCallees.
    private static bool CanCall(GroupJob job, EnemyController enemy, EnemyController lead) =>
        enemy != lead && enemy.Reactions.CanJoinJob(job.Priority) && !job.WasDropped(enemy);

    // Finds the free enemies within Speech Range of the lead, nearest first, up to the cap, and queues
    // them on the job to be called. Nobody is added or moved here. The flood is read to the end
    // before anything else, because FloodFrom's field is overwritten by the next flood.
    private void FindCallees(GroupJob job, EnemyController lead)
    {
        if (job.IsFull) return;

        FloorReach.Status status = _calling.Begin(lead.transform.position, _intel.SpeechRange);
        if (status == FloorReach.Status.NoGrid)
        {
            if (_calling.FirstNoGrid(lead))
                Debug.LogWarning($"{lead.name} is on no PathGrid, so they can't call anyone in: the officers they'd recruit are found along the floor, which needs a grid. They work alone.", lead);
            return;
        }
        if (status == FloorReach.Status.NoReach)
        {
            if (_calling.FirstNoReach(lead))
                Debug.LogWarning($"{lead.name} can't call anyone in: no walkable ground is within reach of where they stand (against a blocked cell?). They work alone.", lead);
            return;
        }

        _candidates.Clear();
        IReadOnlyList<EnemyController> enemies = _intel.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyController enemy = enemies[i];
            if (!CanCall(job, enemy, lead)) continue;
            // An enemy off the grid is no candidate and, unlike a listener, is not warned about.
            if (_calling.Measure(enemy, _intel.SpeechRange, out float metres) != FloorReach.Standing.InRange) continue;
            _candidates.Add(new Candidate { Enemy = enemy, Metres = metres });
        }
        _calling.End("calling people in", lead);
        if (_candidates.Count == 0) return;

        _candidates.Sort((a, b) => a.Metres.CompareTo(b.Metres));
        int room = job.Cap - job.Count;
        for (int i = 0; i < _candidates.Count && i < room; i++) job.QueueCall(_candidates[i].Enemy);
    }
}
