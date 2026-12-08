using UnityEngine;

/// <summary>The turning maths walkers share: a heading turned at a capped rate, and the speed that still reaches a point.</summary>
public static class Steering
{
    // Within this of dead ahead a point is reached by a gentle correction, never a turn that could circle it.
    private const float StraightAheadDegrees = 30f;

    // The slowest SpeedToFit returns, as a share of the speed asked for. Zero would freeze a body whose point is right
    // behind it at close range, where it must keep moving to turn round; much more lets it orbit a corner for good.
    private const float SlowestShare = 0.1f;

    /// <summary>
    /// A flat heading turned toward a flat direction by at most maxDegrees about Y, as a unit vector. A zero desired
    /// direction means no turn, so a body standing on its point keeps the way it faced. A zero heading takes the desired
    /// direction outright. A signed angle about Y rather than RotateTowards, which for opposite vectors picks an arbitrary
    /// axis and can leave the floor plane.
    /// </summary>
    public static Vector3 TurnToward(Vector3 heading, Vector3 desired, float maxDegrees)
    {
        heading.y = 0f;
        desired.y = 0f;
        if (desired.sqrMagnitude < 0.0001f) return heading;
        desired.Normalize();
        if (heading.sqrMagnitude < 0.0001f) return desired;
        heading.Normalize();

        float angle = Vector3.SignedAngle(heading, desired, Vector3.up);
        if (Mathf.Abs(angle) <= maxDegrees) return desired;
        return Quaternion.AngleAxis(Mathf.Sign(angle) * maxDegrees, Vector3.up) * heading;
    }

    /// <summary>
    /// The speed at which a full-rate turn still reaches a point, so a body never orbits it. A turn at speed v and rate w
    /// sweeps a circle of radius v / w; the circle tangent to the heading through a point theta off it at distance d has
    /// radius d / (2 sin theta), so v is capped at w·d / (2 sin theta). A point behind costs the same as one abeam. Within
    /// 30 degrees of ahead the speed is left alone, and the result never drops below a tenth of it.
    /// </summary>
    public static float SpeedToFit(float speed, float turnDegreesPerSecond, float distance, float angleOffHeading)
    {
        if (angleOffHeading <= StraightAheadDegrees) return speed;
        float turnRate = turnDegreesPerSecond * Mathf.Deg2Rad;
        float sine = Mathf.Sin(Mathf.Min(angleOffHeading, 90f) * Mathf.Deg2Rad);
        float fitted = turnRate * Mathf.Max(distance, 0f) / (2f * sine);
        return Mathf.Clamp(fitted, speed * SlowestShare, speed);
    }
}
