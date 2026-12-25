using UnityEngine;

/// <summary>
/// What the chain can't pass, asked by everything that aims it, catches it on the level or draws it, so the three never
/// disagree. It goes through characters and small things, over anything about waist-high on her, and has to go round the
/// rest: walls, fixed things, crates and furniture.
/// </summary>
internal static class ChainStops
{
    // Between the Weight Table's Small and Medium: a bin or a monitor lets the chain through, the lightest crate worth
    // hiding behind doesn't.
    private const float SmallKg = 25f;
    // How far above her centre of mass a thing's top may stand and the chain still be lifted over it: a counter's, not a crate's.
    private const float OverReach = 0.25f;

    /// <summary>Whether the chain has to go round `thing`, held by someone whose centre of mass is at `herHeight`.</summary>
    public static bool Stops(Collider thing, float herHeight) => !LetsThrough(thing) && !GoesOver(thing, herHeight);

    /// <summary>Characters, alive or dead, limbs and all (the chain grabs them, so they carry an IGrabbable), and anything small.</summary>
    public static bool LetsThrough(Collider thing)
    {
        Rigidbody body = thing.attachedRigidbody;
        if (body == null) return false;
        if (body.GetComponentInParent<IGrabbable>() != null) return true;
        return !body.isKinematic && Weight.MassOf(body) < SmallKg;
    }

    /// <summary>Low enough that the chain lies across its top, the floor included.</summary>
    public static bool GoesOver(Collider thing, float herHeight) => thing.bounds.max.y <= herHeight + OverReach;
}
