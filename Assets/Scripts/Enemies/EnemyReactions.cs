using UnityEngine;

/// <summary>
/// How one enemy reacts to what it senses: whether a disturbance is a problem or an attack, what they
/// do with it in each state, and when the jig is up. Kept out of EnemyController so the controller
/// doesn't carry the most order-sensitive decisions in the enemy. The tuning (the Distraction and
/// Attack Near fields) and the state machine stay on the controller and are read on every call, so
/// retuning in the Inspector during Play keeps working. SetState stays there too, behind Alert
/// and BeginSearch.
/// </summary>
public class EnemyReactions
{
    private readonly EnemyController _enemy;
    private readonly PendingReaction _pending = new();

    public EnemyReactions(EnemyController enemy)
    {
        _enemy = enemy;
    }

    /// <summary>
    /// They saw or heard something worth searching themselves (spec 2026-12-16-searches-without-jobs, "Who goes"): only
    /// those who sensed it go, each on their own, and nobody is sent or called in. Idle and patrolling enemies start
    /// searching there. One already searching takes it mid-search (WhileSearching). Aggro and the states that can't act
    /// on it ignore it: they already know where Ruby is. A problem is an attack to someone who knows she's about
    /// (ShouldSearchForAttack), and an attack makes them wary for good, taken or not, so it always ends on an aggressive
    /// patrol. True when it was taken; every decision is logged.
    /// </summary>
    public bool Investigate(Incident incident)
    {
        if (incident.Reason == StimulusResponse.Ignore)
        {
            DebugLog.Stimulus($"{_enemy.name} ignores {incident}: the map says to ignore it.", _enemy);
            return false;
        }
        if (incident.Reason == StimulusResponse.SearchForProblem && ShouldSearchForAttack(incident.Point, out string why))
        {
            DebugLog.Info($"{_enemy.name} treats the problem at {incident.Point} as an attack: {why}.", _enemy);
            incident = incident.WithReason(StimulusResponse.SearchForAttack);
        }
        if (incident.Reason == StimulusResponse.SearchForAttack) BecomeWary($"they were sent after an attack ({incident})");
        if (_enemy.IsOverridden || _enemy.CurrentState is RearmState or AggroState)
        {
            DebugLog.Stimulus($"{_enemy.name} ignores {incident} (priority {incident.Priority}): they are in {_enemy.CurrentState.GetType().Name}.", _enemy);
            return false;
        }

        if (_enemy.CurrentState is SearchingState) return WhileSearching(incident);

        // Each waits their own Reaction Time, carrying on as they were (Tick), so a squad that heard one sound doesn't
        // turn to it on one frame.
        bool waiting = _pending.IsWaiting;
        float pause = Random.Range(_enemy.ReactionTimeMin, _enemy.ReactionTimeMax);
        if (_pending.Offer(incident, IsSerious(incident), Time.time, pause))
            DebugLog.Info(waiting
                ? $"{_enemy.name} will react to {incident} instead, priority {incident.Priority}: it outranks what they were about to react to, and comes as soon ({_pending.DueAt - Time.time:0.##}s)."
                : $"{_enemy.name} notices {incident}, priority {incident.Priority}: they react in {pause:0.##}s (Reaction Time), carrying on meanwhile.", _enemy);
        else
            DebugLog.Info($"{_enemy.name} also notices {incident}, priority {incident.Priority}: they are about to react to {_pending.Incident} (priority {_pending.Incident.Priority}), which it doesn't outrank.", _enemy);
        return true;
    }

    /// <summary>
    /// Every frame, before the state: a reaction whose Reaction Time has run out starts their search, if they are still
    /// where a search starts from (Idle or Patrol, able to act). Anything that took them elsewhere in the wait (a fight,
    /// the chain) has already decided for them, and the reaction is dropped with a line saying so.
    /// </summary>
    public void Tick()
    {
        if (!_pending.TryTakeDue(Time.time, out Incident incident)) return;
        if (_enemy.IsOverridden || _enemy.CurrentState is not (IdleState or PatrolState))
        {
            DebugLog.Info($"{_enemy.name} drops their reaction to {incident}: they are in {_enemy.CurrentState?.GetType().Name} by now.", _enemy);
            return;
        }
        NoteFollowed(incident);
        _enemy.BeginSearch(new SearchRequest(incident), $"checks {incident.Reason} at {incident.Point}");
        DebugLog.Info($"{_enemy.name} starts a search at {incident.Point}: {incident.Reason} at priority {incident.Priority}.", _enemy);
    }

    // Something new while they search (spec "Something new mid-search"). Their own count takes it first, whatever it is:
    // at the threshold they go after Ruby. Then a serious thing moves their search there whatever its priority, except
    // inside the area they already search (a gunshot there has the area looked at again; anything else serious only turns
    // them, they are already searching that room) and within Distraction Gap of the last serious move (a firefight's shots
    // would yank them back and forth). Else a strictly higher priority moves them, and anything else only turns them while
    // the search waits behind it. The thud of a throw they saw, and are searching the origin of, only turns them whatever
    // its priority. Nobody is sent to check anything for anyone else.
    private bool WhileSearching(Incident incident)
    {
        bool fresh = CountDistraction(incident, out bool hadEnough, out string tally);
        if (hadEnough) return true;

        SearchingState searching = _enemy.Searching;
        if (IsSerious(incident))
        {
            if (searching.InOwnArea(incident.Point))
            {
                NoteFollowed(incident);
                if (incident.Kind == StimulusKind.Gunshot) searching.LookAgainForGunshot(incident.Point);
                searching.Distract(incident.Point, fresh);
                DebugLog.Info($"{_enemy.name} {(fresh ? "turns to" : "glances again at")} {incident} (serious, inside the area they already search): {tally}.", _enemy);
                return true;
            }
            float since = Time.time - _lastSeriousRetargetAt;
            if (since < _enemy.DistractionGap)
            {
                searching.Distract(incident.Point, fresh);
                DebugLog.Info($"{_enemy.name} {(fresh ? "turns to" : "glances again at")} {incident} (serious, but their search moved for something serious {since:0.#}s ago, under Distraction Gap): {tally}.", _enemy);
                return true;
            }
            _lastSeriousRetargetAt = Time.time;
            NoteFollowed(incident);
            searching.Retarget(new SearchRequest(incident));
            DebugLog.Info($"{_enemy.name} moves their search to {incident.Point}: {incident} is serious, whatever its priority ({tally}).", _enemy);
            return true;
        }

        // They know where that came from: they are searching there. Its thud outranks the sight of a crate, and drew them off
        // to where it landed.
        if (incident.Kind == StimulusKind.Impact && Stimuli.Rules != null
            && _enemy.Memory.IsFollowingThrow(incident.ThrowId, Time.time, Stimuli.Rules.OriginLifetime))
        {
            searching.Distract(incident.Point, fresh);
            DebugLog.Info($"{_enemy.name} {(fresh ? "turns to" : "glances again at")} {incident} (the thud of a throw they saw, and are searching where it came from): {tally}.", _enemy);
            return true;
        }

        if (incident.Priority > searching.Priority)
        {
            // Read before Retarget, which replaces it with the incident's own.
            int outranked = searching.Priority;
            searching.Retarget(new SearchRequest(incident));
            DebugLog.Info($"{_enemy.name} moves their search to {incident.Point}: {incident.Reason} at priority {incident.Priority} outranks their search's {outranked} ({tally}).", _enemy);
            return true;
        }

        searching.Distract(incident.Point, fresh);
        DebugLog.Info($"{_enemy.name} {(fresh ? "is distracted by" : "glances again at")} {incident} (priority {incident.Priority}, their search is {searching.Priority}): {tally}.", _enemy);
        return true;
    }

    // When their search last moved for a serious thing: within Distraction Gap of it, the next serious thing only turns them.
    private float _lastSeriousRetargetAt = float.NegativeInfinity;

    /// <summary>
    /// Serious enough to move a search whatever its priority: a gunshot or a killing (Mobilises), anything seen flying that
    /// shows where it was thrown from, an enemy seen flying even when nothing does, or a body of the dead. A body only
    /// reaches here when it is new to them: ScanCorpses remembers it first, so one they already know never comes back as
    /// serious.
    /// </summary>
    public static bool IsSerious(Incident thing)
    {
        if (thing.Mobilises || thing.SeenThrown) return true;
        EnemyController enemy = thing.Source is Component c && c != null ? c.GetComponentInParent<EnemyController>() : null;
        if (enemy == null) return false;
        if (thing.Kind is StimulusKind.MovingObject or StimulusKind.FastObject) return true;
        return thing.Kind == StimulusKind.Body && enemy.Health.IsDead;
    }

    // They are acting on this: going to its point, or already searching there. When they saw what was thrown or killed, the
    // rest of it is no news to them (EnemyMemory.NoteThrowFollowed). Only here, not where it is sensed: one they couldn't act
    // on (in a fight, or just after another serious thing) leaves the body to be found.
    private void NoteFollowed(Incident incident)
    {
        bool sawKilled = incident.Mobilises && incident.Kind == StimulusKind.Body;
        if (!incident.SeenThrown && !sawKilled) return;
        EnemyController body = incident.Source is Component c && c != null ? c.GetComponentInParent<EnemyController>() : null;
        _enemy.Memory.NoteThrowFollowed(incident.ThrowId, body, Time.time);
        if (body != null && body.Health.IsDead) _enemy.Memory.RememberBody(body);
    }

    /// <summary>
    /// Latches them wary. The one place that writes EnemyMemory.Wary, so there is one place to change
    /// or log it, and an enemy can't latch wary by a route nobody can find.
    /// </summary>
    public void BecomeWary(string why) => _enemy.Memory.BecomeWary(why);

    /// <summary>
    /// They see the chain drag or throw an enemy: someone is plainly on the other end of it, so they go
    /// for her. Taught where she is right now, which is also the chain's source: they don't go on knowing
    /// where she goes after they look away. A grab that isn't moving, a knockdown or a death is searched
    /// instead (EnemySenses).
    /// </summary>
    internal void SeeAttack(EnemyController victim, string how)
    {
        Vector3 ruby = _enemy.Player.transform.position;
        _enemy.Memory.Learn(new RubyFact(ruby, Time.time, Knowledge.Heard));
        // A holder's fact alone no longer ends their hold (HoldRules.ActsOnHold): the board judges this sign of her instead.
        _enemy.Hold?.OnSeenAttack(ruby, $"{victim.name} {how}");
        BecomeWary($"they saw {victim.name} {how}");
        if (_enemy.Alert($"saw {victim.name} {how}"))
            DebugLog.Info($"{_enemy.name} sees {victim.name} {how}: they go for Ruby at {ruby}.", _enemy);
    }

    // What counts toward their limit is whether Ruby is doing something, not how serious it is: a low-priority thud
    // during a body search is one more thing thrown at them, on the walk there as much as once they've arrived. A body or
    // gun lying there isn't her doing anything: they turn to look, and it doesn't count. The count is their own, always.
    // Their own count of a distraction, taken before anything else is decided. Returns whether it is fresh (the turn and the log read that:
    // either clock). `hadEnough` is the threshold: the count has cleared and GoAfterRed has run. `tally` is the log's word on
    // the count. A throw they have already counted doesn't count again, whether they hear or see it (spec
    // 2026-12-11-count-a-throw-once): one throw provoked Enemy (3) on its own, by two thuds and its corpse (play-test 2026-12-11).
    private bool CountDistraction(Incident incident, out bool hadEnough, out string tally)
    {
        bool sameThrow = !incident.SaysNothingOfRed && _enemy.Memory.HasCountedThrow(incident.ThrowId, Time.time, _enemy.DistractionMemory);
        bool counts = !incident.SaysNothingOfRed && !sameThrow && !incident.ByMate;
        int count = _enemy.Memory.NoteDistraction(Time.time, _enemy.DistractionMemory, _enemy.DistractionGap, counts, out bool isNew, out bool counted);
        if (counted) _enemy.Memory.NoteThrowCounted(incident.ThrowId, Time.time);
        tally = incident.SaysNothingOfRed ? "not counted, it isn't Ruby doing anything"
            : sameThrow ? "not counted, the same throw as one they already counted"
            : incident.ByMate ? "not counted, a squadmate's shot"
            : $"{count} of {_enemy.DistractionThreshold}";
        // The threshold reads the counted clock; the turn and the log read either, so a thud that only counted still turns them.
        hadEnough = counted && count >= _enemy.DistractionThreshold;
        if (hadEnough)
        {
            _enemy.Memory.ClearDistractions();
            GoAfterRed(count, incident);
        }
        return isNew || counted;
    }

    // They are going after her and not after the last thing she threw, so they are taught where she is right
    // now, once: going to where a crate landed would have them charge the crate. They don't go on knowing
    // where she goes after this. With no Ruby in the scene there is no one to go after.
    //
    // They see her only with their own eyes until she is in their view (EnemyController.ProvokedUnseen; spec: "At
    // their own limit they run at Ruby, and see her only with their own eyes"), so a provoked enemy who hasn't
    // looked at her can be slipped past from behind and can't spread her position on hearsay. Set before
    // Alert, so AggroState.Enter already reads them as blind. Only here: word of mouth, a hit, getting up and
    // seeing the chain drag someone all keep Aggro's all-round sight.
    private void GoAfterRed(int count, Incident last)
    {
        PlayerController ruby = _enemy.Player;
        if (ruby == null)
        {
            Debug.LogWarning($"{_enemy.name} has had enough of being provoked, but the scene has no player to go after, so they carry on searching.", _enemy);
            return;
        }

        _enemy.Memory.Learn(new RubyFact(ruby.transform.position, Time.time, Knowledge.Heard));
        DebugLog.Info($"{_enemy.name}: Enemies have been disturbed too much! ({count} disturbances in {_enemy.DistractionMemory:0.#}s, the last {last}); they go after Ruby at {ruby.transform.position}, and sees her only once she is in their view.", _enemy);
        _enemy.ProvokedUnseen = true;
        if (_enemy.Alert("provoked too often: goes after Ruby")) return;

        // Investigate only counts in Searching, so Alert can't refuse them; if a later route ever calls this
        // where it can, the flag mustn't wait on a state change that isn't coming.
        _enemy.ProvokedUnseen = false;
        Debug.LogWarning($"{_enemy.name} has had enough of being provoked, but can't go after Ruby from {_enemy.CurrentState?.GetType().Name}: they stay where they are.", _enemy);
    }

    // A disturbance is an attack, not just a problem, to someone who knows she's about from what they know themselves
    // (spec "Bodies, guns and what a search knows"): they have seen her, or their own newest news of her is recent and
    // close to it. The squad's pool isn't read: a thud is an attack only to someone who has a reason of their own. The age
    // is the fact's own time, so an old fact can't turn every later thud into an attack for good.
    private bool ShouldSearchForAttack(Vector3 point, out string why)
    {
        if (_enemy.Memory.HasSeenRed)
        {
            why = "they have seen Ruby";
            return true;
        }

        if (_enemy.Memory.TryGetNewestRed(IntelSnapshot.Empty, out RubyFact fact))
        {
            float age = Time.time - fact.Time;
            float distance = VelocityUtil.FlatDistance(fact.Position, point);
            // Floors are independent: news of Ruby upstairs says nothing about a thud downstairs, whatever their flat
            // distance. A fact or point on no grid isn't near anything, and was warned where it came from. The floor
            // lookups run last, after the cheap tests.
            if (age <= _enemy.AttackNearTime && distance <= _enemy.AttackNearRadius
                && PathGrid.At(fact.Position) is PathGrid factFloor && factFloor == PathGrid.At(point))
            {
                why = $"Ruby was {fact.Source} {distance:0.#} m from it, {age:0.#}s ago";
                return true;
            }
        }

        why = null;
        return false;
    }
}
