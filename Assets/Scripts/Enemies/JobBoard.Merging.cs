using System.Collections.Generic;
using UnityEngine;

// Part of JobBoard (the fields and shared primitives are in JobBoard.cs). Merging: two open jobs about one place become one, and the members who don't fit start teams elsewhere.
public partial class JobBoard
{
    // Reused by a merge: the younger job's members and the ones who didn't fit, so a firing allocates nothing.
    private readonly List<EnemyController> _moving = new();
    private readonly List<EnemyController> _extras = new();
    // An extra's new spot is tried this many times before they are dismissed (TryFindExtraSpot).
    private const int ExtraSpotTries = 3;
    // Elsewhere Distance, how far an extra's new spot lies from the merged job's place: between Job Match Radius plus
    // the gap and the factor times Job Match Radius (ExtraSpotNear, ExtraSpotFar), read by the search and by its
    // dismissal line, so the two can't disagree.
    private const float ExtraSpotGap = 2f;
    private const float ExtraSpotFactor = 2.5f;

    // A job still being worked: someone leads it and it hasn't reached its gesture or its end. A team a
    // moment from finishing shouldn't swallow a job that is only starting, so StandDown is left out. So is
    // a team signalling: a merge would start the job over and lose the shot they are about to go to.
    private static bool Working(GroupJob job) =>
        job.Lead != null && job.Step != JobStep.StandDown && job.Step != JobStep.Done && job.Step != JobStep.Signal;

    // Two open jobs about one place are one job: the younger's place is covered by the older (within Job
    // Match Radius, or in a room the older marks when it is a Search), or both are Searches whose areas
    // mark a room in common, since otherwise two teams could search one office apart (spec, piece 7). A
    // Check's marked rooms never count: it searches no room (Covers). Only the first pair found (the
    // list is oldest first) merges in a firing and the next waits for the next interval: that keeps this
    // walk simple while jobs close under it, and a squad has few jobs. The room test is two short lists
    // compared in place (SearchArea.SharedRoom), with nothing allocated.
    private void MergeOne()
    {
        for (int i = 0; i < _jobs.Count; i++)
        {
            GroupJob older = _jobs[i];
            if (!Working(older)) continue;
            for (int j = i + 1; j < _jobs.Count; j++)
            {
                GroupJob younger = _jobs[j];
                if (!Working(younger)) continue;
                Room shared = null;
                if (!Covers(older, younger.Point) && (shared = SharedRoom(older, younger)) == null) continue;
                Merge(older, younger, shared);
                return;
            }
        }
    }

    // A room both jobs' search areas mark, or null. Only between two Searches: a Check searches no room,
    // so the rooms its area marks are not its business (Covers), and a Check matches by distance only.
    private static Room SharedRoom(GroupJob a, GroupJob b) =>
        a.Kind == JobKind.Search && b.Kind == JobKind.Search && a.Area != null ? a.Area.SharedRoom(b.Area) : null;

    // The older job stays and takes the combined incident: the higher reason and priority, the place of
    // the higher priority (a tie stays where the older was, so a merge doesn't move a team for nothing),
    // and a Search if either is. Its own members keep their order, then the younger's follow up to the
    // cap, joined at once with no call: they are already at this place on this business. The younger
    // closes when its last member leaves. The ones who don't fit are extras (MergeExtras). When the
    // younger has the higher priority the merged job moves to its place, more than GroupJob's SamePlace off
    // (GroupJob.Upgrade): an older Search moves its source there and keeps its whole area and what it has
    // seen, unless that place is inside a room it marks, where it stays and only rises, since it clears that
    // room whole; an older Check moves and starts over there with its area built round it. `shared` is the
    // room they have in common when that, and not the place, is why they merge, for the log.
    // **A merge keeps both areas** (the rooms plan's final review): whatever either job was searching is
    // still searched, so the second place and its rooms aren't dropped. The older's own area is never lost (a
    // Search's move keeps it), and the younger's, when it was a Search, is absorbed into the merged one after
    // the upgrade, copied from its floods with nothing more flooded. (An older Search moved to the younger's
    // place has grown a patch there first, which floods that circle once more; absorbing the younger's area
    // before the upgrade would save it, but would also count the younger's rooms in the stay-put test and
    // keep the team off the higher priority's place.) A Check's area isn't kept: a Check searches no room, so
    // its area was never anyone's to clear.
    private void Merge(GroupJob older, GroupJob younger, Room shared)
    {
        // Built inside the call, so it compiles away with the rest of the line when logging is off.
        DebugLog.Info($"{younger} is about the same place as {older} ({(shared != null ? $"both search {shared.name}" : $"{VelocityUtil.FlatDistance(older.Point, younger.Point):0.#} m apart")}): they merge into {older}.", _intel);

        // Taken before anything changes: Leave empties the younger as it goes.
        _moving.Clear();
        _moving.AddRange(younger.Members);

        SearchArea youngerArea = younger.Kind == JobKind.Search ? younger.Area : null;

        Vector3 place = younger.Priority > older.Priority ? younger.Point : older.Point;
        StimulusResponse reason = BehaviourMap.Severity(younger.Reason) > BehaviourMap.Severity(older.Reason) ? younger.Reason : older.Reason;
        int priority = Mathf.Max(older.Priority, younger.Priority);
        JobKind kind = older.Kind == JobKind.Search || younger.Kind == JobKind.Search ? JobKind.Search : JobKind.Check;
        bool restarted = Upgrade(older, new Incident(place, reason, priority), kind);

        if (youngerArea != null) older.KeepArea(youngerArea, $"{younger}'s, merged into it");

        _extras.Clear();
        for (int i = 0; i < _moving.Count; i++)
        {
            EnemyController who = _moving[i];
            // Read before Leave, which clears it.
            bool fighter = younger.CameFromFight(who);
            Leave(who);
            // A fighter takes the place of an older member who came over a noise (MakeRoomForFighter); the one
            // dropped is an extra like any other, so on an attack job they search somewhere near instead.
            if (fighter && older.IsFull)
            {
                EnemyController bumped = older.Bumpable();
                if (bumped != null)
                {
                    DebugLog.Info($"{older} is full, but {who.name} has just lost Ruby and {bumped.name} only came over a noise: {bumped.name} makes room.", who);
                    Leave(bumped);
                    _extras.Add(bumped);
                }
            }
            if (!older.IsFull && JoinMember(older, who))
            {
                if (fighter) older.MarkFromFight(who);
                DebugLog.Info($"{who.name} joins {older} in the merge.", who);
            }
            else _extras.Add(who);
        }
        _moving.Clear();

        // After everyone has joined, so the choice sees the whole team.
        if (restarted) ChooseAfterRestart(older, true);
        else ReconsiderOnJoin(older);

        MergeExtras(older);
    }

    // The members of a merge who had no room, already off their job. A problem job sends them back to
    // patrol. An attack job sends each to search somewhere else, as a team of their own that recruits as
    // any lead does, so the squad spreads over the area instead of piling on one spot. Dismissed
    // enemies may be filled into another job later: they are free.
    private void MergeExtras(GroupJob older)
    {
        for (int i = 0; i < _extras.Count; i++)
        {
            EnemyController who = _extras[i];
            if (older.Reason != StimulusResponse.SearchForAttack)
            {
                who.Searching.Dismiss($"{older} has no room for them and it is only a problem");
                continue;
            }

            if (!TryFindExtraSpot(older, out Vector3 spot, out SearchArea searchArea))
            {
                who.Searching.Dismiss($"{older} has no room for them and no open spot {ExtraSpotNear:0.#} to {ExtraSpotFar:0.#} m from {older.Point} was found in {ExtraSpotTries} tries that no other job covers or shares a room with (or the place is on no grid), so they go back to patrol");
                continue;
            }
            DebugLog.Info($"{who.name} has no room on {older}: they search {spot} ({VelocityUtil.FlatDistance(older.Point, spot):0.#} m from it) instead.", who);
            StartJob(who, new Incident(spot, older.Reason, older.Priority), JobKind.Search, searchArea);
        }
        _extras.Clear();
    }

    private float ExtraSpotNear => _intel.JobMatchRadius + ExtraSpotGap;
    private float ExtraSpotFar => ExtraSpotFactor * _intel.JobMatchRadius;

    // An open spot at Elsewhere Distance from the merged job's place, not covered by any open job (its place or a
    // room it marks), and whose own search area shares no room with any open job's, so what an extra starts can't merge straight back on the next
    // interval (never churn): a spot in a corridor whose circle reached through a door into the merged
    // job's office would. Testing that floods the spot's area, so the area is handed back for the new job
    // to keep, and the job floods once, as every job does. RandomSpotInArea measures its distance from
    // `from`, which is the merged place here; a failed try counts, and no spot after the tries is the
    // caller's to report.
    private bool TryFindExtraSpot(GroupJob older, out Vector3 spot, out SearchArea searchArea)
    {
        spot = older.Point;
        searchArea = null;
        PathGrid grid = PathGrid.At(older.Point);
        if (grid == null) return false;

        var area = GridArea.Circle(older.Point, ExtraSpotFar);
        for (int attempt = 0; attempt < ExtraSpotTries; attempt++)
        {
            if (!grid.RandomSpotInArea(area, older.Point, ExtraSpotNear, PropRule.Careful, out spot)) continue;
            if (FindMatch(spot) != null) continue;
            var candidate = new SearchArea(spot, _intel.SearchAreaRadius, _intel);
            if (AnyJobSharesRoom(candidate)) continue;
            searchArea = candidate;
            return true;
        }
        return false;
    }

    // Any Search still open (one emptied mid-walk or Done is only waiting to be removed) whose area marks a
    // room the given area marks. Only Searches, as in MergeOne: a Check's rooms never merge, so they can't
    // pull an extra's new Search straight back.
    private bool AnyJobSharesRoom(SearchArea area)
    {
        foreach (GroupJob job in _jobs)
            if (job.Kind == JobKind.Search && job.IsOpen && job.Area != null && job.Area.SharedRoom(area) != null) return true;
        return false;
    }
}
