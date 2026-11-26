using UnityEngine;

/// <summary>
/// When a fighter picks their spot again, and the spot they just failed to reach. One for every picker that walks a fighter
/// somewhere and re-judges it: AggroState's firing spot round Ruby, and EnemyCover's cover or firing spot round a pocket.
/// AggroState and EnemyCover each kept a copy, tuning and all, so retuning one made a fighter re-pick differently round her
/// than round a pocket.
/// A plain class, one per picker; the caller decides what else makes a pick due (Ruby leaving their band, a new role).
/// </summary>
public sealed class PickCadence
{
    private const float Interval = 1f;     // seconds between the picks of a spot they hold, staggered 80 to 120% per fighter
    private const float RepickGap = 0.25f; // no pick sooner than this after the last, whatever asked: a changing band can't make them pick every step
    private const float AvoidTime = 3f;    // a spot they couldn't reach is left alone this long, or the pick would choose it again

    private bool _asked;
    private float _next;
    private float _last = float.NegativeInfinity;
    private Vector3 _avoid;
    private float _avoidUntil;

    /// <summary>Something asked for a pick at once: a walk that failed, a new role.</summary>
    public bool Asked => _asked;

    /// <summary>The staggered interval since the last pick has run out.</summary>
    public bool Scheduled => Time.time >= _next;

    /// <summary>Far enough past the last pick that another may run, whatever asks for it.</summary>
    public bool Ready => Time.time >= _last + RepickGap;

    public void Ask() => _asked = true;

    /// <summary>A pick runs now: the next is scheduled, the ask is spent. Returns the spot to leave alone, if any.</summary>
    public Vector3? Begin()
    {
        _last = Time.time;
        _next = Time.time + Interval * Random.Range(0.8f, 1.2f);
        _asked = false;
        return Time.time < _avoidUntil ? _avoid : (Vector3?)null;
    }

    /// <summary>They couldn't reach spot: it is left alone for a while, and they pick another at once.</summary>
    public void Failed(Vector3 spot)
    {
        _avoid = spot;
        _avoidUntil = Time.time + AvoidTime;
        _asked = true;
    }

    /// <summary>
    /// A fresh start (a new fight or hold): nothing avoided, and the schedule is due. ask sets Asked, which matters to a caller
    /// that gates on it alone (AggroState in the glimpse grace picks only when asked).
    /// </summary>
    public void Reset(bool ask)
    {
        _asked = ask;
        _next = 0f;
        _last = float.NegativeInfinity;
        _avoidUntil = 0f;
    }
}
