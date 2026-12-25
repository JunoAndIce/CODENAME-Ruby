/// <summary>
/// One enemy's reaction to something they sensed, while it waits out their own Reaction Time. Everyone who heard one
/// gunshot used to start their search, and its Notice beat, on the same frame. Meanwhile they carry on as they were. A
/// stronger thing sensed in the wait takes the weaker's place, and the reaction comes when it was due all the same: hearing
/// more never makes anyone slower to react. Stronger is serious over not, then a strictly higher priority, the order a
/// search already moves by (EnemyReactions.WhileSearching).
/// </summary>
public class PendingReaction
{
    private Incident _incident;
    private bool _serious;

    /// <summary>Something is waiting to be acted on.</summary>
    public bool IsWaiting { get; private set; }

    /// <summary>When it is acted on.</summary>
    public float DueAt { get; private set; }

    /// <summary>What is waiting. Only meaningful while IsWaiting.</summary>
    public Incident Incident => _incident;

    /// <summary>
    /// Holds the incident, due after pause, when nothing waits; else takes the waiting one's place when stronger, keeping
    /// its due time. True when the incident is now the one waiting.
    /// </summary>
    public bool Offer(Incident incident, bool serious, float now, float pause)
    {
        if (!IsWaiting)
        {
            _incident = incident;
            _serious = serious;
            DueAt = now + pause;
            IsWaiting = true;
            return true;
        }
        bool stronger = serious != _serious ? serious : incident.Priority > _incident.Priority;
        if (!stronger) return false;
        _incident = incident;
        _serious = serious;
        return true;
    }

    /// <summary>Hands over the waiting incident once its time has come, and clears it.</summary>
    public bool TryTakeDue(float now, out Incident incident)
    {
        incident = _incident;
        if (!IsWaiting || now < DueAt) return false;
        IsWaiting = false;
        return true;
    }

    /// <summary>Forgets what is waiting: something else has taken them first.</summary>
    public void Drop() => IsWaiting = false;
}
