using System.Collections.Generic;
using UnityEngine;

/// <summary>How an enemy came to know a fact. Numbered and saved, so values never shift.</summary>
public enum Knowledge { Seen = 0, Heard = 1, Told = 2, Pool = 3 }

/// <summary>
/// Where Ruby was, when, how it is known, and which way she was going. Immutable: a fact that is passed
/// around never changes. Velocity is her flat walking velocity as the witness saw it (zero when nobody
/// saw her move: a sound, or a first glimpse with one sample). It is her path, not a live position: once
/// she is out of sight, the hunt goes where she was heading (EnemyAwareness.TryGetGuess).
/// </summary>
public readonly struct RubyFact
{
    public readonly Vector3 Position;
    public readonly float Time;
    public readonly Knowledge Source;
    public readonly Vector3 Velocity;
    // What she went out of sight behind, as whoever lost her saw it. Null while she is seen, and when nothing solid hid
    // her or nobody saw what did.
    public readonly Collider Behind;

    public RubyFact(Vector3 position, float time, Knowledge source, Vector3 velocity = default, Collider behind = null)
    {
        Position = position;
        Time = time;
        Source = source;
        Velocity = velocity;
        Behind = behind;
    }

    // The heading and what hid her travel with the fact: a call-out or the pool passes on where she was going and what
    // she went behind, not only where she was.
    public RubyFact WithSource(Knowledge source) => new(Position, Time, source, Velocity, Behind);
    public RubyFact WithBehind(Collider behind) => new(Position, Time, Source, Velocity, behind);

    /// <summary>
    /// One sighting, however it reached them: the same time and place (a sighting and a mate's call-out can share a
    /// frame, so time alone isn't enough), whatever its source.
    /// </summary>
    public bool IsSameSighting(RubyFact other) =>
        Time == other.Time && VelocityUtil.FlatDistance(Position, other.Position) <= 0.01f;

    /// <summary>
    /// Whether this is the same sighting as the other, with what hid her added. That is known only on the frame after she
    /// was last seen, so it comes later than the sighting itself, with the same time: dropped as no newer, a mate told of
    /// her on her last seen frame never learned what she went behind. An object replaces a wall: two of them can lose her on one
    /// frame behind different things, and she always hid behind an object, whichever of them is asked first.
    /// </summary>
    public bool AddsBehindTo(RubyFact other) => Behind != null && IsSameSighting(other)
        && (other.Behind == null || (HidingPocket.IsObject(Behind) && !HidingPocket.IsObject(other.Behind)));
}

/// <summary>
/// What the squad's shared pool held of Ruby at its last publish. A new object every publish, never edited
/// afterwards, so a snapshot an enemy holds can't change under them mid-decision. It is stale on
/// purpose: it republishes once a second, which is how Ruby gets away from a fight.
/// </summary>
public class IntelSnapshot
{
    public static readonly IntelSnapshot Empty = new(false, default);

    public IntelSnapshot(bool rubyReported, RubyFact ruby)
    {
        RedReported = rubyReported;
        Red = ruby;
    }

    /// <summary>Anyone has reported Ruby since the level began.</summary>
    public bool RedReported { get; }
    /// <summary>The newest report of her. Meaningless unless RedReported.</summary>
    public RubyFact Red { get; }
}

/// <summary>
/// What one enemy knows about Ruby. Their own knowledge (what they saw, heard or were told) is acted on
/// at once, with no delay; the shared pool is what the squad published, up to a second old, and is
/// only consulted beside it. Whichever is newer wins.
/// </summary>
public class EnemyMemory
{
    private RubyFact _ruby;
    private bool _hasRuby;
    private readonly HashSet<EnemyController> _bodies = new();
    private readonly HashSet<Gun> _guns = new();

    /// <summary>They have seen her with their own eyes at least once. Never cleared: it is what makes them wary for good.</summary>
    public bool HasSeenRed { get; private set; }

    /// <summary>
    /// They have been after her (a search for an attack, a lost fight): from then on they patrol aggressively. Never cleared, like HasSeenRed, because the
    /// level doesn't relax once an enemy has gone looking for her.
    /// </summary>
    public bool Wary { get; private set; }

    /// <summary>What turned them wary, for the log. The first reason stays: a later one didn't change anything.</summary>
    public string WaryWhy { get; private set; }

    // EnemyReactions.BecomeWary is the only caller: one place to change or log it, so an enemy can't
    // latch wary by a route nobody can find.
    public void BecomeWary(string why)
    {
        if (Wary) return;
        Wary = true;
        WaryWhy = why;
    }

    private readonly List<float> _distractions = new();
    private float _lastDisturbance = float.NegativeInfinity;
    private float _lastCounted = float.NegativeInfinity;

    /// <summary>
    /// Notes that something lesser happened while they were searching, and returns how many they have had
    /// within memory seconds. Two clocks. `isNew`: it is more than gap since the last disturbance of any
    /// kind, so a thrown body's ten thuds and a firefight's run of shots are each one thing to respond to,
    /// not a dozen. `counted`: it `counts` (a body or gun lying there doesn't) and is more than gap since the last one that was counted. They are apart because one clock let an uncounted thing, a body noticed, swallow the real provocation that followed within the gap: no count, no pause, no scout.
    /// </summary>
    public int NoteDistraction(float now, float memory, float gap, bool counts, out bool isNew, out bool counted)
    {
        // A loop rather than RemoveAll with a lambda: the lambda captures now and memory, so it
        // allocated on every sound an enemy hears while they search. Same order kept.
        int kept = 0;
        for (int i = 0; i < _distractions.Count; i++)
        {
            if (now - _distractions[i] > memory) continue;
            _distractions[kept++] = _distractions[i];
        }
        _distractions.RemoveRange(kept, _distractions.Count - kept);
        isNew = now - _lastDisturbance >= gap;
        counted = counts && now - _lastCounted >= gap;
        if (isNew) _lastDisturbance = now;
        if (counted)
        {
            _lastCounted = now;
            _distractions.Add(now);
        }
        return _distractions.Count;
    }

    // The throws (Disturbance's throw id) they have counted, and when: one throw of Ruby's is one provocation, however
    // many times it thuds or they see it (spec 2026-12-11-count-a-throw-once). The Distraction Gap alone merged only thuds
    // inside it, and one throw provoked Enemy (3) on its own: two thuds and the corpse it left (play-test 2026-12-11).
    private readonly List<(int id, float at)> _countedThrows = new();

    /// <summary>
    /// Whether they have already counted this throw within memory seconds. 0 is no throw (a gunshot, a body with no
    /// record) and never matches. Forgets older throws as it reads, in a loop for the reason NoteDistraction gives.
    /// </summary>
    public bool HasCountedThrow(int throwId, float now, float memory)
    {
        bool found = false;
        int kept = 0;
        for (int i = 0; i < _countedThrows.Count; i++)
        {
            if (now - _countedThrows[i].at > memory) continue;
            if (_countedThrows[i].id == throwId) found = true;
            _countedThrows[kept++] = _countedThrows[i];
        }
        _countedThrows.RemoveRange(kept, _countedThrows.Count - kept);
        return throwId != 0 && found;
    }

    /// <summary>They counted this throw now. Ignores 0. Kept through ClearDistractions: the throw that provoked them mustn't count again.</summary>
    public void NoteThrowCounted(int throwId, float now)
    {
        if (throwId != 0) _countedThrows.Add((throwId, now));
    }

    public void ClearDistractions()
    {
        _distractions.Clear();
        _lastDisturbance = float.NegativeInfinity;
        _lastCounted = float.NegativeInfinity;
    }

    // The throws whose origin they went to search, and when; and the last throw they saw each enemy fly from.
    private readonly Dictionary<int, float> _followedThrows = new();
    private readonly Dictionary<EnemyController, int> _sawThrown = new();

    /// <summary>
    /// They are off to search where this throw came from, having seen what it threw: `body` when that is an enemy, null for
    /// anything else. What follows from it (its thuds, that body lying where it landed) tells them nothing new. Ignores 0.
    /// </summary>
    public void NoteThrowFollowed(int throwId, EnemyController body, float now)
    {
        if (throwId == 0) return;
        _followedThrows[throwId] = now;
        if (body != null) _sawThrown[body] = throwId;
    }

    /// <summary>
    /// Whether they went to search where this throw came from within `within` seconds. Not for good: one hold on the chain is
    /// one throw however long it lasts, and what she throws half a minute on is news.
    /// </summary>
    public bool IsFollowingThrow(int throwId, float now, float within) =>
        throwId != 0 && _followedThrows.TryGetValue(throwId, out float at) && now - at <= within;

    /// <summary>
    /// Whether a corpse is no new find: they have found it before, or saw it thrown and searched where from, and that throw
    /// is what killed it (`killedByThrow`, EnemyBodyState.KilledByThrow). One who got up from the throw and was killed later
    /// is a new find.
    /// </summary>
    public bool KnowsBody(EnemyController body, int killedByThrow) =>
        _bodies.Contains(body) || (killedByThrow != 0 && _sawThrown.TryGetValue(body, out int saw) && saw == killedByThrow);
    public void RememberBody(EnemyController body) => _bodies.Add(body);

    public bool KnowsGun(Gun gun) => _guns.Contains(gun);
    public void RememberGun(Gun gun) => _guns.Add(gun);

    /// <summary>Takes in a fact if it is newer than what they have. An older report never overwrites a fresher one.</summary>
    public void Learn(RubyFact fact)
    {
        if (fact.Source == Knowledge.Seen) HasSeenRed = true;
        if (_hasRuby && fact.AddsBehindTo(_ruby))
        {
            // Their own source stays: someone who saw it themselves still saw it.
            _ruby = _ruby.WithBehind(fact.Behind);
            return;
        }
        if (_hasRuby && _ruby.Time >= fact.Time) return;
        _ruby = fact;
        _hasRuby = true;
    }

    /// <summary>
    /// The newer of their own fact and the pool's. On a tie their own wins: it needed no publish to
    /// reach them. False when they know nothing and the pool has nothing.
    /// </summary>
    public bool TryGetNewestRed(IntelSnapshot pool, out RubyFact fact)
    {
        bool poolHas = pool != null && pool.RedReported;
        if (_hasRuby && (!poolHas || _ruby.Time >= pool.Red.Time))
        {
            fact = _ruby;
            return true;
        }
        if (poolHas)
        {
            fact = pool.Red.WithSource(Knowledge.Pool);
            return true;
        }
        fact = default;
        return false;
    }
}
