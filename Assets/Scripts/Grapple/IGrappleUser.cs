using UnityEngine;

/// <summary>What the grapple needs from whoever holds it.</summary>
public interface IGrappleUser
{
    /// <summary>Where the holder aims, on the plane at their height: nodes are marked and throws sent by it.</summary>
    Vector3 AimPoint { get; }

    /// <summary>The rope's limit on the holder's walk for the coming physics step. Set fresh every step it applies:
    /// the holder applies it once and forgets it.</summary>
    void LimitMove(WalkLimit limit);
}

/// <summary>
/// How fast the holder may walk away from the rope's far end (or its first corner) this step. The tether never moves
/// the holder: where the host can't follow, this is what stops the walk.
/// </summary>
public readonly struct WalkLimit
{
    /// <summary>Flat unit direction away from the rope's far end.</summary>
    public readonly Vector3 Outward;
    /// <summary>Outward speed the slack allows, (limit − path) / dt. Negative when the rope is stretched.</summary>
    public readonly float SlackSpeed;
    /// <summary>The share of her outward walk the host lets through by being dragged: the walking push rule.</summary>
    public readonly float DragFraction;

    public WalkLimit(Vector3 outward, float slackSpeed, float dragFraction)
    {
        Outward = outward;
        SlackSpeed = slackSpeed;
        DragFraction = dragFraction;
    }

    /// <summary>`move` with its outward part cut to max(0, SlackSpeed + DragFraction × outward). A stretched rope's
    /// negative slack eats the drag, so she stops within centimetres of a host that can't follow, with no separate
    /// "stuck" test. The sideways part is untouched: she circles at full speed.</summary>
    public Vector3 Apply(Vector3 move)
    {
        float outward = Vector3.Dot(move, Outward);
        float allowed = Mathf.Max(0f, SlackSpeed + DragFraction * outward);
        return outward > allowed ? move - Outward * (outward - allowed) : move;
    }
}
