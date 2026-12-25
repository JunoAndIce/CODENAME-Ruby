using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The live room searches (RoomSearch), one per area being searched, owned by Intel. A searcher whose spot lies in a
/// live area shares that record, the first one found whose area holds it; otherwise their spot starts a new one. A
/// record lasts as long as someone is on it and is dropped with its last user, so nothing is left behind to steer the
/// next search. Short looks never come here.
/// A plain class that reads nothing but what it's given.
/// </summary>
public class RoomSearches
{
    private readonly Func<Vector3, Room> _leafRoomAt;
    private readonly Object _context;
    private readonly List<RoomSearch> _live = new();
    private readonly Dictionary<EnemyController, RoomSearch> _searchOf = new();

    /// <summary>`leafRoomAt` finds the room holding no rooms at a point on its floor (Intel.LeafRoomAt); `context` is what warnings name.</summary>
    public RoomSearches(Func<Vector3, Room> leafRoomAt, Object context)
    {
        _leafRoomAt = leafRoomAt;
        _context = context;
    }

    public IReadOnlyList<RoomSearch> Live => _live;

    /// <summary>
    /// They search from `spot`: off whatever record they were on first, then onto the first live record whose area holds
    /// the spot, or else a new one covering the area round it (SearchArea's one-spot form, `radius` for a spot outside
    /// every room).
    /// </summary>
    public RoomSearch Join(EnemyController who, Vector3 spot, float radius)
    {
        Leave(who);

        RoomSearch search = null;
        for (int i = 0; i < _live.Count && search == null; i++)
            if (_live[i].Area.Contains(spot)) search = _live[i];

        if (search != null)
            DebugLog.Info($"{who.name} searches from {spot}, inside the live room search at {search.Area.Place} ({search.UserCount} on it already): they share what is left of it to see.", who);
        else
        {
            search = new RoomSearch(new SearchArea(spot, radius, _leafRoomAt), _context);
            _live.Add(search);
            DebugLog.Info($"{who.name} starts a room search at {spot}, covering {Describe(search.Area)}.", who);
        }

        search.Add(who);
        _searchOf[who] = search;
        return search;
    }

    /// <summary>They are off their record, if they were on one. The record goes when they were its last user.</summary>
    public void Leave(EnemyController who)
    {
        if (!_searchOf.TryGetValue(who, out RoomSearch search)) return;
        _searchOf.Remove(who);
        search.Remove(who);
        if (search.UserCount > 0) return;

        _live.Remove(search);
        DebugLog.Info($"The room search at {search.Area.Place} is dropped: {who.name} was the last on it.", who);
    }

    public bool TryGetSearchOf(EnemyController who, out RoomSearch search) => _searchOf.TryGetValue(who, out search);

    private static string Describe(SearchArea area)
    {
        if (!area.HasGround) return "no ground (on no PathGrid, or nothing open there)";
        string main = area.SpotRoom != null ? $"{area.SpotRoom.Name} whole" : $"the ground within {area.Radius:0.#} m, up to room doorways";
        var sides = new List<string>();
        foreach (Room room in area.Rooms) if (room != area.SpotRoom) sides.Add(room.Name);
        return sides.Count == 0 ? main : $"{main}, and {string.Join(", ", sides)} whole (a doorway within {area.Radius:0.#} m)";
    }
}
