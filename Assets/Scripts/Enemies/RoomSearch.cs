using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One live room search (spec 2026-12-16-searches-without-jobs, "Clearing and sharing"): the area round a spot, what is
/// left of it to see (SearchCoverage), and who is searching it. Two enemies searching one room each on their own would
/// both walk every corner of it, so searchers whose spot lies in a live area share its coverage: what one of them sees,
/// none of the others walks to. That is all it shares.
/// It never moves anyone: each searcher's own SearchingState walks and looks, and each ends on their own clock
/// (IsDoneFor), so one who arrives late still looks about before standing down. Nor does anyone join a search through
/// it: only those who saw or heard something search, and each reaches the record by their own spot (RoomSearches.Join).
/// Those who didn't notice stay where they are, which is what leaves the player room to play round a search.
/// A plain class that reads nothing but what it's given.
/// </summary>
public class RoomSearch
{
    private readonly HashSet<EnemyController> _users = new();
    // When each user's look began: they arrived at their source, or started where they stand. No entry, no clock yet.
    private readonly Dictionary<EnemyController, float> _startedAt = new();
    // The start found for each place (TryGetSearchStart), kept so it floods once per place and not per step or per searcher.
    private readonly Dictionary<Vector3, Vector3> _starts = new();
    private float _lookedAgainAt = float.NegativeInfinity;

    public RoomSearch(SearchArea area, Object context)
    {
        Area = area;
        Coverage = new SearchCoverage(area, context);
    }

    public SearchArea Area { get; }
    public SearchCoverage Coverage { get; }
    public int UserCount => _users.Count;
    public bool Has(EnemyController who) => _users.Contains(who);

    internal void Add(EnemyController who) => _users.Add(who);

    /// <summary>They are off it: their claim is freed for the others, and their clock goes with them.</summary>
    internal void Remove(EnemyController who)
    {
        _users.Remove(who);
        _startedAt.Remove(who);
        Coverage.Release(who);
    }

    /// <summary>Their look begins now: they reached their source, or started where they stand. Search Minimum Time counts from here.</summary>
    public void StartClock(EnemyController who, float now)
    {
        if (!_users.Contains(who))
        {
            Debug.LogWarning($"{who.name} started a clock on the room search at {Area.Place} without being on it, so it wasn't started: a searcher joins (RoomSearches.Join) before their look begins.", who);
            return;
        }
        _startedAt[who] = now;
    }

    /// <summary>Their clock starts over (a gunshot in the area they search). False, changing nothing, when it isn't running yet: they are still on their way in.</summary>
    public bool RestartClock(EnemyController who, float now)
    {
        if (!_startedAt.ContainsKey(who)) return false;
        _startedAt[who] = now;
        return true;
    }

    public bool TryGetStartedAt(EnemyController who, out float at) => _startedAt.TryGetValue(who, out at);

    /// <summary>
    /// Their search is over: their clock has run for `minimum`, and nothing is left to see (or there never was ground
    /// to see). Per searcher, so the others' clocks don't end it for them.
    /// </summary>
    public bool IsDoneFor(EnemyController who, float now, float minimum) =>
        _startedAt.TryGetValue(who, out float started)
        && now - started >= minimum
        && (Coverage.AllSeen || !Coverage.HasGround);

    /// <summary>
    /// The whole area is unseen again (SearchCoverage.LookAgain), at most once per `gap`: a burst of shots is one reason
    /// to look again, and each shot resetting it would keep them from ever finishing. False within the gap.
    /// </summary>
    public bool TryLookAgain(float now, float gap)
    {
        if (now - _lookedAgainAt < gap) return false;
        Coverage.LookAgain();
        _lookedAgainAt = now;
        return true;
    }

    /// <summary>
    /// Where a searcher walks before they spread out to search (user: "walk to the source of the problem/attack THEN
    /// start searching"). One flood from the first searcher who asks about a place (they must be on its floor: the
    /// caller checks), best first:
    /// 1. The place, when they can reach it.
    /// 2. Else the area's ground nearest the place that they can reach. That ground was flooded through open ground
    ///    and stops at walls and doorways, so a source in a room starts them in that room, never in the corridor
    ///    behind its wall.
    /// 3. Else the ground they can reach nearest it as the crow flies (within the navigator's Approach Radius), but only
    ///    with a clear eye-height line from it to the place, the test CanSeeSpot makes, because that ground can lie
    ///    behind a wall.
    /// Only 1 and 2 are kept, per place, so they flood once per place and not per step or per searcher: both are
    /// joined to the place, so anyone who can reach the place can reach them. 3 is worked out from their own reachable
    /// ground, which another searcher's may not share, so it is theirs alone: `forTeam` is false and the caller keeps
    /// it for them (SearchingState), and the next searcher asks again.
    /// False, with `why` saying so, when none of those holds: nothing is kept, and the caller treats it as no way in.
    /// </summary>
    public bool TryGetSearchStart(EnemyController who, Vector3 place, out Vector3 start, out bool forTeam, out string why)
    {
        why = null;
        forTeam = true;
        if (_starts.TryGetValue(place, out start)) return true;

        GroundFound found = who.Navigator.FindGroundNear(place, Area.Ground, out start);
        if (found == GroundFound.None)
        {
            why = $"no ground they can reach lies near the place {place}, on its side or otherwise";
            return false;
        }
        if (found == GroundFound.Nearest && !who.CanSeeSpotFrom(start, place))
        {
            why = $"the source at {place} has no ground they can reach on its side: the nearest they can reach, {start}, is cut off from it (behind a wall)";
            return false;
        }

        // The nearest ground in sight was found from their own reachable region: another searcher cut off from it
        // would be sent to ground they can't reach, so it isn't kept for the others.
        if (found == GroundFound.Nearest)
        {
            forTeam = false;
            DebugLog.Info($"The search place {place} has no way in that {who.name} can reach, on its side or otherwise, so they walk to the nearest ground in sight of it they can reach, {start} ({VelocityUtil.FlatDistance(place, start):0.#} m off), and spread out from there. It is theirs alone, not kept for the others.", who);
            return true;
        }

        _starts[place] = start;
        if (found == GroundFound.Preferred)
            DebugLog.Info($"The search place {place} has no way in, so its searchers walk to the nearest of its area's ground they can reach, {start} ({VelocityUtil.FlatDistance(place, start):0.#} m off), and spread out from there.", who);
        return true;
    }
}
