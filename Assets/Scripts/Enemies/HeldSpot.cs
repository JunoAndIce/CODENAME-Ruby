using UnityEngine;

/// <summary>
/// A fighter's own side of a firing spot they claimed in their fight (FiringSpots): where it is, whether they stand on it, and
/// how near counts as there. AggroState holds one round Ruby, so a fighter arrives, is shoved off and lets go of a spot by
/// these rules; EnemyHold reads Reach for how near the check's lead must get to where she went down. The walk itself stays
/// with the caller, which knows where to face on the way.
/// </summary>
public sealed class HeldSpot
{
    /// <summary>How close to the spot counts as there.</summary>
    public const float Reach = 0.5f;
    // Shoved this far off it, they walk back: a wider gap than Reach, or they'd twitch at its edge.
    private const float Leave = 1f;

    public bool Has { get; private set; }
    public Vector3 Spot { get; private set; }
    /// <summary>Standing on it, holding.</summary>
    public bool At { get; private set; }

    /// <summary>
    /// Takes a pick. True when it is a new place rather than the one they hold (the caller says so once), and they walk to it.
    /// </summary>
    public bool Take(Vector3 spot)
    {
        bool fresh = !Has || VelocityUtil.FlatDistance(spot, Spot) > 0.01f;
        if (fresh) At = false;
        Spot = spot;
        Has = true;
        return fresh;
    }

    /// <summary>Forgets the spot without touching the claim: a pick that found nothing (the picker released it), or a fresh start.</summary>
    public void Clear()
    {
        Has = false;
        At = false;
    }

    /// <summary>Gives the spot up and its claim in their fight.</summary>
    public void Release(EnemyController who)
    {
        if (!Has) return;
        who.Fight?.Release(who);
        Clear();
    }

    /// <summary>Their walk got there.</summary>
    public void Arrived() => At = true;

    /// <summary>Whether they stand on it this step: shoved past Leave off it, they no longer do and walk back.</summary>
    public bool StillAt(Vector3 position)
    {
        if (At && VelocityUtil.FlatDistance(position, Spot) > Leave) At = false;
        return At;
    }
}
