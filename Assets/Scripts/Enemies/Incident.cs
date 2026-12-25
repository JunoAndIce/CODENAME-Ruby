using UnityEngine;

/// <summary>
/// One thing an enemy has judged worth reacting to: where it happened, what the map says to do about
/// it, how much it outranks other things, whether it calls for a Search, and whether it says nothing
/// about Ruby. These used to travel through every call as a loose tuple, and a new value added to one
/// call but missed in another would have compiled. Built once, where the stimulus is first judged
/// (EnemySenses), and passed on whole. Readonly, so a changed reason (a problem judged to be an attack)
/// is a new value.
/// </summary>
public readonly struct Incident
{
    public Incident(Vector3 point, StimulusResponse reason, int priority, bool makesSearch = false, bool saysNothingOfRuby = false, bool mobilises = false, StimulusKind? kind = null, Object source = null, int throwId = 0, bool byMate = false)
    {
        ByMate = byMate;
        ThrowId = throwId;
        Kind = kind;
        Source = source;
        Mobilises = mobilises;
        Point = point;
        Reason = reason;
        Priority = priority;
        MakesSearch = makesSearch;
        SaysNothingOfRed = saysNothingOfRuby;
    }

    /// <summary>Where it came from: a sound's origin, a thrown body's release point, or where a body lies.</summary>
    public Vector3 Point { get; }
    public StimulusResponse Reason { get; }
    public int Priority { get; }
    /// <summary>
    /// Worth a room search whatever its priority, not a short look: a body or gun lying found, anything at Alarm Speed,
    /// and an enemy seen flying or on the chain (SearchingState).
    /// </summary>
    public bool MakesSearch { get; }
    /// <summary>
    /// It isn't Ruby doing anything: a body or gun lies wherever it ended up, so it doesn't add to what
    /// provokes them into going after her (EnemyReactions.Distract). A separate question from MakesSearch: a
    /// flying enemy makes a Search, and that one is her doing.
    /// </summary>
    public bool SaysNothingOfRed { get; }

    /// <summary>
    /// A gunshot, or an enemy seen killed: whoever is searching responds whatever its priority (EnemyReactions.IsSerious).
    /// Priority can't say this: a shot could only ever distract a search at its level or above, which is how searchers
    /// about to finish heard one and walked off as if nothing had happened.
    /// </summary>
    public bool Mobilises { get; }

    /// <summary>
    /// The stimulus it was judged as (for a moving thing, the speed kind, MovingObject or FastObject), or null
    /// for one no stimulus made (a lost fight's search). A searcher reads it to tell a serious thing (a thrown object,
    /// a dead body: EnemyReactions.IsSerious) and a gunshot in their own area (SearchingState.LookAgainForGunshot).
    /// </summary>
    public StimulusKind? Kind { get; }

    /// <summary>
    /// The object that made it (the crate, the gun, the body), or null for a sound with none. Lives here and
    /// not beside the incident in a call, so a sense site that builds one can't forget it and still compile: whether
    /// it is an enemy, and a dead one, is what makes it serious (EnemyReactions.IsSerious).
    /// </summary>
    public Object Source { get; }
    /// <summary>
    /// The throw of Ruby's it came from (Disturbance.NewThrow), or 0: a thrown body's thud, the sight of it, or of a
    /// killing it did. Each enemy counts one throw once toward their distraction limit (EnemyMemory.HasCountedThrow).
    /// </summary>
    public int ThrowId { get; }

    /// <summary>
    /// They saw it fly, and it leads back to a throw: Point is where it was thrown from. A sound of the same throw leads only
    /// to where the thing landed.
    /// </summary>
    public bool SeenThrown => ThrowId != 0 && Kind is StimulusKind.MovingObject or StimulusKind.FastObject;

    /// <summary>
    /// A squadmate's gunshot whose shooter they didn't see (EnemySenses.Hear): still an attack to search, but it never
    /// counts toward being provoked. Counted, the shots of two officers holding a crate provoked a searcher in a second,
    /// who ran off blind after where Ruby was, away from the fight (play-test 2026-12-14; the user's pick).
    /// </summary>
    public bool ByMate { get; }

    public Incident WithReason(StimulusResponse reason) => new Incident(Point, reason, Priority, MakesSearch, SaysNothingOfRed, Mobilises, Kind, Source, ThrowId, ByMate);

    // The "reason at point" the logs print, so it reads the same wherever it is written.
    public override string ToString() => $"{Reason} at {Point}";
}

/// <summary>
/// An incident and how to act on it: whether they are searching because they lost a fight, and if so where they
/// guessed she went, which way they were heading, and whether they are the one sent to where she went down. Travels
/// together because only the search itself cares about the second half, and it must not be lost on the way there.
/// </summary>
public readonly struct SearchRequest
{
    public SearchRequest(Incident incident, bool afterLostFight = false, Vector3? guess = null, Vector3? onward = null, bool checksSpot = false)
    {
        Incident = incident;
        AfterLostFight = afterLostFight;
        Guess = guess;
        Onward = onward;
        ChecksSpot = checksSpot;
    }

    public Incident Incident { get; }
    /// <summary>
    /// They are searching because they lost Ruby in a fight (AggroState.Exit sets it): their room search is built round
    /// where they guess she went, they start where they stand when inside it, and no beat opens it (SearchingState).
    /// A flag and not a test for priority 6, so the priority can change without this changing meaning.
    /// </summary>
    public bool AfterLostFight { get; }
    /// <summary>
    /// After a lost fight, where they guessed Ruby was heading (EnemyAwareness.TryGetGuess), when that isn't the
    /// vanish point itself: their room search is built round it instead (SearchingState.AreaSpotAfterLostFight), since
    /// after a hunt they have run on toward it.
    /// </summary>
    public Vector3? Guess { get; }
    /// <summary>
    /// After a lost fight, the flat way on from where they stand (AggroState.OnwardHeading): down the way out they reached,
    /// or the way they were walking. A search they start where they stand makes its first claim that way. Null when
    /// nothing says which way.
    /// </summary>
    public Vector3? Onward { get; }
    /// <summary>
    /// A lost fight's request for the one holder sent to where Ruby went down when the pocket was found empty
    /// (Fight.EmptyPocketLead): they walk to the spot within Search Reach and stand there puzzled before clearing, and never
    /// start where they stand, so the player sees someone go and look. The area is built round the spot itself.
    /// </summary>
    public bool ChecksSpot { get; }
}
