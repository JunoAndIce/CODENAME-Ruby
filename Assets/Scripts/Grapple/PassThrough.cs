using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Switches collisions off between two sets of colliders, until cleared or for a set time. The tether uses it while a
/// host is parked, so a tumbling spun body can't be carried into her between two steps of the rod.
///
/// It gives back only the pairs it switched off: a pair someone else already ignores stays ignored. It reads times it
/// is given, so it holds no clock.
/// </summary>
public sealed class PassThrough
{
    private readonly List<(Collider a, Collider b)> _pairs = new();
    private float _endsAt = float.PositiveInfinity;

    /// <summary>Ignores collisions between every collider in `a` and every one in `b`, from `now` for `seconds`, or
    /// until Clear when `seconds` is 0. Any earlier window is cleared first.</summary>
    public void Ignore(IEnumerable<Collider> a, IEnumerable<Collider> b, float seconds, float now)
    {
        Clear();
        _endsAt = seconds > 0f ? now + seconds : float.PositiveInfinity;
        foreach (Collider first in a)
            foreach (Collider second in b)
            {
                if (first == null || second == null || Physics.GetIgnoreCollision(first, second)) continue;
                Physics.IgnoreCollision(first, second, true);
                _pairs.Add((first, second));
            }
    }

    /// <summary>Gives the pairs back once the window has passed.</summary>
    public void Tick(float now)
    {
        if (now >= _endsAt) Clear();
    }

    /// <summary>Gives back every pair this switched off.</summary>
    public void Clear()
    {
        // A destroyed host's colliders are already gone.
        foreach ((Collider a, Collider b) in _pairs)
            if (a != null && b != null) Physics.IgnoreCollision(a, b, false);
        _pairs.Clear();
        _endsAt = float.PositiveInfinity;
    }
}
