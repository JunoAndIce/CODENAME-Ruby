using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The part of picking a place to stand that firing spots and cover share: candidates on rings round a centre across the gun's
/// band, the rules that reject one outright, and the score terms both use. What makes a place good for its purpose stays with
/// its picker: FiringSpots wants a clear shot at Ruby, CoverSpots wants a spot shielded from the pocket that still sees it.
/// One "is this ground taken" query and one set of score terms, so the two pickers can't drift apart.
/// A static class with reused buffers, as the pickers are: one pick runs at a time, on the main thread, and Begin collects
/// the mates with the frame, so a pick never scores against the last pick's mates.
/// </summary>
public static class SpotFrame
{
    public const int Angles = 16;
    public const int Rings = 3;

    // Score terms, each 0 to 1, times its weight. Spreading round the centre counts most: it is what stops a clump.
    private const float NearWeight = 1f;          // near where they stand: no running round her for a spot
    private const float BandWeight = 0.8f;        // in the middle of their band
    private const float SpreadWeight = 1.5f;      // a different angle from their fight mates'
    private const float LineWeight = 1f;          // subtracted: not on a fight mate's line to the centre
    private const float SpreadFullAngle = 60f;    // degrees from the nearest fight mate that count as fully spread
    private const float LineWidth = 1.5f;         // metres either side of a fight mate's line that count as on it

    /// <summary>One pick's question: who, round what, on which ground, across which band.</summary>
    public struct Frame
    {
        public EnemyController Who;
        public Fight Fight;
        public PathGrid Grid;
        /// <summary>"Ground they can reach": a candidate off it is rejected. The caller picks it for what it knows (see FiringSpots, CoverSpots).</summary>
        public FlowField Reach;
        /// <summary>What the rings are round: Ruby in sight, or the pocket she hid in.</summary>
        public Vector3 Centre;
        public Vector3 Here;
        public float Near;
        public float Far;
        public float Spacing;
        /// <summary>A spot they just failed to reach: left alone, or the pick would choose it again.</summary>
        public Vector3? Avoid;
        /// <summary>
        /// A side they must stand on, in degrees round Centre (BearingOf): a stand more than SideWidth from it is rejected, not
        /// scored down, so a Flanker can't settle on the far side of the pocket because nothing better scored on theirs. Null: any side.
        /// </summary>
        public float? Side;
        public float SideWidth;
    }

    private static readonly List<Vector3> MatePlaces = new();   // where each fight mate stands, or the place they claimed
    private static readonly List<float> MateAngles = new();

    /// <summary>
    /// Degrees round centre on the floor, Atan2(dz, dx): the one convention for a side of something, so a role's asked side
    /// (CoverAsk.Bearing), the dealt sides (CoverRoles) and the spread between mates can't disagree.
    /// </summary>
    public static float BearingOf(Vector3 point, Vector3 centre) => Mathf.Atan2(point.z - centre.z, point.x - centre.x) * Mathf.Rad2Deg;

    /// <summary>A band narrower than half a spacing is one ring: three would be the same spots evaluated three times.</summary>
    public static int RingCount(in Frame f) => f.Far - f.Near < f.Spacing * 0.5f ? 1 : Rings;

    /// <summary>The candidate on a ring (0 to rings - 1) at an angle step (0 to Angles - 1), at the height they stand.</summary>
    public static Vector3 RingPoint(in Frame f, int ring, int rings, int angle)
    {
        float radius = Mathf.Lerp(f.Near, f.Far, (ring + 0.5f) / rings);
        float a = angle * (360f / Angles) * Mathf.Deg2Rad;
        return new Vector3(f.Centre.x + Mathf.Cos(a) * radius, f.Here.y, f.Centre.z + Mathf.Sin(a) * radius);
    }

    /// <summary>A pick's frame, with its fight mates' places collected for the spread and line terms: the one way to start a pick.</summary>
    public static Frame Begin(EnemyController who, Fight fight, PathGrid grid, FlowField reach, Vector3 centre, float near, float far, Vector3? avoid, SpotSide? side = null)
    {
        var frame = new Frame
        {
            Who = who, Fight = fight, Grid = grid, Reach = reach, Centre = centre, Here = who.transform.position,
            Near = near, Far = far, Spacing = who.SpotSpacing, Avoid = avoid,
            Side = side?.Bearing, SideWidth = side?.Width ?? 0f,
        };
        CollectMates(frame);
        return frame;
    }

    // Each fight mate's place: where they will shoot from (their cover's Peek, or their firing spot), else where they stand.
    // Those still in the fight only: a destroyed member is skipped, and the board prunes the dead and downed within a frame.
    private static void CollectMates(in Frame f)
    {
        MatePlaces.Clear();
        MateAngles.Clear();
        IReadOnlyList<EnemyController> members = f.Fight.Members;
        for (int i = 0; i < members.Count; i++)
        {
            EnemyController mate = members[i];
            if (mate == null || mate == f.Who) continue;
            Vector3 place = f.Fight.TryGetPlace(mate, out Vector3 claimed) ? claimed : mate.transform.position;
            MatePlaces.Add(place);
            MateAngles.Add(BearingOf(place, f.Centre));
        }
    }

    /// <summary>
    /// Whether a stand may be considered at all: walkable, on the reach field, not the spot they just failed to reach, not
    /// within a spacing of ground a fight mate has taken (a firing spot or a cover stand alike), and on the frame's side if it has one.
    /// </summary>
    public static bool Admits(in Frame f, Vector3 stand)
    {
        if (f.Side.HasValue && !new SpotSide(f.Side.Value, f.SideWidth).Contains(BearingOf(stand, f.Centre))) return false;
        if (!IsWalkableAt(f.Grid, stand)) return false;
        if (!f.Reach.TryGetDistance(stand, out _)) return false;
        if (f.Avoid.HasValue && VelocityUtil.FlatDistance(stand, f.Avoid.Value) < f.Spacing * 0.5f) return false;
        if (f.Fight.IsTakenNear(stand, f.Spacing, f.Who)) return false;
        return true;
    }

    /// <summary>
    /// The terms both pickers score: near where they stand, the middle of the band, spread from their mates round the centre,
    /// less being on a mate's line to it. keeping scores the spot they hold: its band term is full, so a spot a hair off the
    /// ring can't lose to a fresh one, and a collapsed band can't score it zero. The frame must come from Begin.
    /// </summary>
    public static float Score(in Frame f, Vector3 stand, bool keeping)
    {
        float range = f.Who.Arms.HeldGun.Range;
        float near = 1f - Mathf.Clamp01(VelocityUtil.FlatDistance(f.Here, stand) / range);

        float mid = (f.Near + f.Far) * 0.5f;
        // Floored at half a spacing: a gun whose Min Distance nears its Range has a collapsed band, which would score every
        // spot off the ring by a centimetre as zero.
        float half = Mathf.Max(f.Spacing * 0.5f, (f.Far - f.Near) * 0.5f);
        float band = keeping ? 1f : 1f - Mathf.Clamp01(Mathf.Abs(VelocityUtil.FlatDistance(stand, f.Centre) - mid) / half);

        float angle = BearingOf(stand, f.Centre);
        float gap = 180f;
        float line = 0f;
        for (int i = 0; i < MateAngles.Count; i++)
        {
            gap = Mathf.Min(gap, Mathf.Abs(Mathf.DeltaAngle(angle, MateAngles[i])));
            float away = DistanceToSegment(stand, MatePlaces[i], f.Centre);
            line = Mathf.Max(line, 1f - Mathf.Clamp01(away / LineWidth));
        }
        float spread = Mathf.Clamp01(gap / SpreadFullAngle);

        return NearWeight * near + BandWeight * band + SpreadWeight * spread - LineWeight * line;
    }

    public static bool IsWalkableAt(PathGrid grid, Vector3 point) => grid.WorldToCell(point, out Vector2Int cell) && grid.IsWalkable(cell, PropRule.Careful);

    public static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        float abx = b.x - a.x, abz = b.z - a.z;
        float lengthSqr = abx * abx + abz * abz;
        float t = lengthSqr < 0.0001f ? 0f : Mathf.Clamp01(((point.x - a.x) * abx + (point.z - a.z) * abz) / lengthSqr);
        float dx = point.x - (a.x + abx * t), dz = point.z - (a.z + abz * t);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
