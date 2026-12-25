using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The walkability grid for one floor, baked at Start from static geometry. Place it at floor height; it is axis-aligned
/// round its position. A cell is blocked when an agent-sized capsule overlaps something static wherever it stands in the
/// cell, which keeps routes off walls. Its centre is tested first; a cell whose centre is blocked but whose other test
/// points (PropLayer.SampleSide squared of them) leave room is tight, and routes steer through it at the point that fits.
///
/// Dynamic bodies are skipped by the bake. Kinematic ones count as walls. Props that should block carry a GridObstacle,
/// which marks the grid while they rest (AddProp).
///
/// Every walkability and cost query names a PropRule, because props block differently for a calm walk and a hunt.
///
/// The layout (where it stands, Size, Height, Cell Size, the agent's shape, Corner Margin) is read once, at bake: every
/// index, footprint and query keeps it until the next bake, so props marked under it are unmarked under it too.
/// </summary>
// Early, so the bake at Start comes before the default-order Starts: a game that reads its floors at Start finds them
// baked.
[DefaultExecutionOrder(-40)]
public class PathGrid : MonoBehaviour
{
    [Tooltip("Metres covered along X and Z.")]
    [SerializeField] private Vector2 _size = new(100f, 100f);
    [Tooltip("Height of this floor's band above the grid. A point inside the band belongs to this grid, so stacked floors must not overlap.")]
    [SerializeField, Min(0.5f)] private float _height = 3f;
    [SerializeField, Min(0.1f)] private float _cellSize = 0.25f;
    [Tooltip("The enemies' capsule radius. Cells closer than this to anything static are blocked, which keeps routes off walls.")]
    [SerializeField, Min(0.05f)] private float _agentRadius = 0.35f;
    [SerializeField, Min(0.1f)] private float _agentHeight = 2f;
    [Tooltip("Gap between the floor and the bottom of the test capsule, so the floor itself never blocks a cell.")]
    [SerializeField, Min(0.01f)] private float _floorClearance = 0.1f;
    [Tooltip("Routes keep this far off walls and corners wherever there is room, so enemies don't graze them. A narrow gap keeps only the clearance it allows. 0 turns the margin off.")]
    [SerializeField, Min(0f)] private float _cornerMargin = 0.5f;
    [Tooltip("Route cost, in tenths of a cell step, for each cell of margin a step gives up against the best room nearby. Higher swings routes wider of walls; it never closes a route.")]
    [SerializeField, Min(0)] private int _wallCost = 20;
    [Tooltip("How far (m, by path, wall costs not counted) a chase reaches. A target farther than this by path can't be followed.")]
    [SerializeField, Min(1f)] private float _maxFlowDistance = 90f;

    [Header("Props")]
    [Tooltip("A prop lighter than this (Rigidbody mass, kg) is light: hunting routes may go through it and shove it aside. At or above it they never try. One limit per floor, because every hunter on a floor shares its routes.")]
    [SerializeField, Min(0f)] private float _shoveLimitKg = 20f;
    [Tooltip("Extra gap (m) kept round props, beyond the agent radius, so a passing body doesn't graze and nudge them. Walls don't get it. The skin never closes a lane: it is a cost, not a wall.")]
    [SerializeField, Min(0f)] private float _propSkin = 0.15f;
    [Tooltip("Route cost, in tenths of a cell step, for stepping onto a prop's skin. Routes keep their gap where there's another way; a lane only skin leaves open stays open.")]
    [SerializeField, Min(0)] private int _propSkinCost = 60;
    [Tooltip("Route cost, in tenths of a cell step, for stepping onto a light prop a hunter would shove. Higher sends hunters round crates more often.")]
    [SerializeField, Min(0)] private int _shoveCost = 30;

    [Header("Debug")]
    [Tooltip("Draw this grid's cells in the Scene and Game views (Gizmos on) whether or not it's selected.")]
    [SerializeField] private bool _alwaysShowGrid = true;
    [Tooltip("With Always Show Grid, also tint the open cells, so the whole floor reads as a map and not just its walls.")]
    [SerializeField] private bool _showOpenCells = true;
    // Read only by the editor's gizmo code, so a player build would warn that it's never used.
#pragma warning disable CS0414
    [Tooltip("Which rule's layer the cells draw: Careful (calm walks) or Forceful (hunts).")]
    [SerializeField] private PropRule _gizmoRule = PropRule.Careful;
#pragma warning restore CS0414

    private static readonly Collider[] OverlapHits = new Collider[32];
    private static readonly RaycastHit[] ShapeHits = new RaycastHit[32];
    internal const int StraightCost = 10;
    internal const int DiagonalCost = 14;   // √2 × 10: integer costs keep the heap cheap
    public const int SnapRadius = 2;        // anything hugging a wall stands in a blocked cell a ring or two from open floor
    private const float SolidProbe = 0.01f;
    private const float BelowFloorTolerance = 0.5f;
    // The bake tests this many cells square with one query before testing them one by one: most of a floor is open, and
    // one empty box settles 64 cells.
    private const int CullBlock = 8;

    /// <summary>The 8 moves between neighbouring cells: straights first, then diagonals.</summary>
    public static readonly Vector2Int[] Steps =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
        new(1, 1), new(1, -1), new(-1, 1), new(-1, -1),
    };

    /// <summary>All enabled grids. Pathing looks these up instead of searching the scene.</summary>
    public static readonly List<PathGrid> All = new();

    private bool[] _walkable;       // static geometry, from the bake: x + z * _width
    private PropLayer _careful;     // every resting prop blocks, with its skin
    private PropLayer _forceful;    // heavy props block with their skin; light props cost a shove
    private int _versionCounter;    // the source of both layers' Version, so every bump is a new number
    private int _marginCells;       // Corner Margin in cells, fixed at bake with the clearance cap it sizes
    private int[] _clearanceQueue;  // the clearance fill's scratch, allocated once with the grid
    private int _width;             // cells along X
    private int _depth;             // cells along Z (Vector2Int.y throughout)
    private Vector3 _origin;        // the min corner of cell (0,0), at floor height
    // The layout settings as baked. Everything reads these, never the live fields, which only OnValidate compares.
    private (Vector2 Size, float Height, float CellSize, float AgentRadius, float AgentHeight, float FloorClearance, float CornerMargin) _layout;
    // The band an agent's body fills, from Floor Clearance up. Never under two radii tall, as a capsule can't be, so a
    // low Agent Height still blocks on a shelf just over it. Every static test spans this one band.
    private float _bandBottom;
    private float _bandTop;
    // Each cell's test points blocked by static geometry, measured once per cell when first needed: at bake for cells
    // whose centre walls block (and as none for every cell in an empty block), later when a prop first covers a cell.
    private uint[] _staticMask;
    private bool[] _staticMaskKnown;
    // Cells whose centre is inside a wall (baked) or a resting prop (counted, as props overlap): the snap never enters them,
    // so a point pressed against a wall snaps to its own side.
    private bool[] _solid;
    private int[] _propSolid;
    private int[] _stepOffsets;     // the index offset of each of Steps
    // The snap's breadth-first scratch, stamped per search instead of cleared.
    private int[] _snapMark;
    private int _snapGeneration;
    private FlowField _scratchField;   // FloodFrom's: one per grid, so a query allocates nothing after the first
    private readonly List<int> _snapCells = new();
    // GroundRound's scratch, stamped with the snap's generation (neither runs inside the other): each cell's way-down
    // length, its cells since the body's edge, whether it is settled, and whether it lies in the body.
    private int[] _groundLength;
    private byte[] _groundOutside;
    private int[] _groundSettled;
    private int[] _insideKnown;
    private bool[] _inside;
    private readonly CellHeap _groundHeap = new();
    private readonly List<Collider> _carriers = new();
    private bool _warnedShapeHits;
    // The chase fields, one per target and rule, shared by every walker that follows it.
    private readonly Dictionary<(Transform, PropRule), FlowField> _targetFields = new();

    public bool IsBaked => _walkable != null;
    /// <summary>The floor's footprint on X and Z (m), centred on the grid's transform, as set: readable before the bake.</summary>
    public Vector2 Size => _size;
    public float CellSize => _layout.CellSize;
    public int CellCount => _width * _depth;
    /// <summary>How far (m, by plain path length) a chase reaches.</summary>
    public float MaxFlowDistance => _maxFlowDistance;
    /// <summary>Cells of clearance routes try to keep, from Corner Margin, fixed at bake. Rounded up, so the margin is never less than asked.</summary>
    public int MarginCells => _marginCells;
    /// <summary>A prop lighter than this (kg) is light: Forceful routes may shove through it.</summary>
    public float ShoveLimitKg => _shoveLimitKg;
    /// <summary>Extra gap (m) kept round props beyond the agent radius.</summary>
    public float PropSkin => _propSkin;

    /// <summary>
    /// Bumped whenever this rule's walkability or costs change, so its routes know to re-plan. Per rule because a light
    /// prop on the move changes only Forceful's costs: a shared counter would make every calm walker re-plan while a
    /// crate slid.
    /// </summary>
    public int VersionFor(PropRule rule) => Layer(rule).Version;

    private void OnEnable() => All.Add(this);

    private void OnDisable()
    {
        All.Remove(this);
#if UNITY_EDITOR
        _overlay?.Dispose();   // its texture, meshes and materials are native objects a domain reload would leak
        _overlay = null;
#endif
    }

    // Start, not Awake: every collider is placed by then, and all Starts run before the first physics step, so nothing
    // sees an unbaked grid.
    private void Start() => Bake();

    /// <summary>A grid's name for a message, or "no PathGrid".</summary>
    public static string NameOf(PathGrid grid) => grid != null ? grid.name : "no PathGrid";

    /// <summary>The baked grid whose floor holds the point, or null when none does.</summary>
    public static PathGrid At(Vector3 point)
    {
        foreach (PathGrid grid in All)
            if (grid.IsBaked && grid.Covers(point)) return grid;
        return null;
    }

    /// <summary>Whether the point lies over this grid's cells and inside its floor band. Only after the bake.</summary>
    public bool Covers(Vector3 point)
    {
        RequireBaked();
        Vector3 local = point - _origin;
        return local.x >= 0f && local.x <= _width * _layout.CellSize && local.z >= 0f && local.z <= _depth * _layout.CellSize
            && local.y >= -BelowFloorTolerance && local.y <= _layout.Height;
    }

    // An unbaked grid has no layout: asking it would answer from zeros.
    private void RequireBaked()
    {
        if (!IsBaked) throw new InvalidOperationException($"{name}: PathGrid queried before its bake (it bakes at Start).");
    }

    // Rounded up, so the margin is never less than asked; capped so Clearance + 1 fits a byte.
    private static int MarginCellsFor(float margin, float cellSize) => Mathf.Clamp(Mathf.CeilToInt(margin / cellSize - 0.001f), 0, 250);

    // The layout is fixed at bake. A live edit would otherwise change nothing and say nothing, so name what changed.
    private void OnValidate()
    {
        if (!Application.isPlaying || !IsBaked) return;
        var changed = new List<string>();
        if (_size != _layout.Size) changed.Add("Size");
        if (_height != _layout.Height) changed.Add("Height");
        if (_cellSize != _layout.CellSize) changed.Add("Cell Size");
        if (_agentRadius != _layout.AgentRadius) changed.Add("Agent Radius");
        if (_agentHeight != _layout.AgentHeight) changed.Add("Agent Height");
        if (_floorClearance != _layout.FloorClearance) changed.Add("Floor Clearance");
        if (_cornerMargin != _layout.CornerMargin) changed.Add("Corner Margin");
        if (changed.Count > 0)
            Debug.LogWarning($"{name}: {string.Join(", ", changed)} changed since this grid baked, which takes effect at the next bake (next Play).", this);
    }

    // Internal for the EditMode tests, which bake a floor by hand: Start doesn't run in edit mode.
    internal void Bake()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        _layout = (_size, _height, _cellSize, _agentRadius, _agentHeight, _floorClearance, _cornerMargin);
        float cell = _layout.CellSize;
        _width = Mathf.Max(1, Mathf.CeilToInt(_size.x / cell));
        _depth = Mathf.Max(1, Mathf.CeilToInt(_size.y / cell));
        _origin = transform.position - new Vector3(_width * cell, 0f, _depth * cell) * 0.5f;
        _bandBottom = _origin.y + _floorClearance;
        _bandTop = Mathf.Max(_origin.y + _agentHeight, _bandBottom + 2f * _agentRadius);
        int count = _width * _depth;
        _walkable = new bool[count];
        _staticMask = new uint[count];
        _staticMaskKnown = new bool[count];
        _solid = new bool[count];
        _propSolid = new int[count];
        _stepOffsets = new int[Steps.Length];
        for (int k = 0; k < Steps.Length; k++) _stepOffsets[k] = Steps[k].x + Steps[k].y * _width;
        _careful = new PropLayer(_walkable, _width, _depth);
        _forceful = new PropLayer(_walkable, _width, _depth);
        _marginCells = MarginCellsFor(_cornerMargin, cell);
        _clearanceQueue = new int[count];
        _careful.Version = _forceful.Version = ++_versionCounter;
        // Fields are sized to the cells they flood, so none survives a new layout.
        _targetFields.Clear();

        // Transforms moved since the last physics step aren't in the physics scene yet.
        Physics.SyncTransforms();

        int blocked = 0, tight = 0, emptyBlocks = 0;
        for (int blockZ = 0; blockZ < _depth; blockZ += CullBlock)
        {
            for (int blockX = 0; blockX < _width; blockX += CullBlock)
            {
                int maxX = Mathf.Min(_width, blockX + CullBlock) - 1;
                int maxZ = Mathf.Min(_depth, blockZ + CullBlock) - 1;
                if (!BlockNearStatic(blockX, blockZ, maxX, maxZ))
                {
                    // Nothing static within reach of any test point: every centre is open and no point is blocked.
                    emptyBlocks++;
                    for (int z = blockZ; z <= maxZ; z++)
                    {
                        for (int x = blockX; x <= maxX; x++)
                        {
                            _walkable[x + z * _width] = true;
                            _staticMaskKnown[x + z * _width] = true;
                        }
                    }
                    continue;
                }

                for (int z = blockZ; z <= maxZ; z++)
                {
                    for (int x = blockX; x <= maxX; x++)
                    {
                        int index = x + z * _width;
                        bool open = IsOpenSpot(CellToWorld(x, z));
                        _walkable[index] = open;
                        if (open) continue;
                        blocked++;
                        _solid[index] = CentreInsideStatic(CellToWorld(x, z));

                        // A blocked centre may still leave room elsewhere in the cell: a lane along a wall that misses
                        // every cell centre. No prop has marked yet, so both layers fit the same.
                        byte fit = ChooseFit(StaticMask(index));
                        _careful.Fit[index] = _forceful.Fit[index] = fit;
                        if (fit != PropLayer.NoFit) tight++;
                    }
                }
            }
        }

        _careful.BakeClearance(MarginCells + 1, _clearanceQueue);
        _forceful.BakeClearance(MarginCells + 1, _clearanceQueue);
        RefreshSteps(_careful, 0, 0, _width - 1, _depth - 1);
        RefreshSteps(_forceful, 0, 0, _width - 1, _depth - 1);

        // Playtest logging, behind its define: Pathing references nothing, so it gates the line itself.
        DebugLog.Info($"{name}: baked {_width}x{_depth} cells ({cell} m) in {watch.Elapsed.TotalMilliseconds:0.#} ms: {emptyBlocks} of {(_width + CullBlock - 1) / CullBlock * ((_depth + CullBlock - 1) / CullBlock)} blocks empty, {blocked} cells with a blocked centre, {tight} of them tight.", this);
    }

    /// <summary>
    /// The bake's test for one spot: true when an agent-sized capsule standing there overlaps nothing static. Only X and Z
    /// of the position matter; the capsule stands on this grid's floor. Only after the bake, whose layout it uses.
    /// </summary>
    public bool IsOpenSpot(Vector3 position)
    {
        RequireBaked();
        return !BodyOverlapsStatic(position, _layout.AgentRadius);
    }

    // Anything static within reach of a test point of a cell in the block: one box holding every capsule the cells' test
    // points would stand. Conservative, so an empty box proves every one of them empty.
    private bool BlockNearStatic(int minX, int minZ, int maxX, int maxZ)
    {
        Vector3 low = CellToWorld(minX, minZ), high = CellToWorld(maxX, maxZ);
        float grow = _layout.AgentRadius + SampleReach;
        return StaticInBand(low.x - grow, low.z - grow, high.x + grow, high.z + grow);
    }

    // Anything static in a box over the agents' band. A full buffer may have dropped a static collider behind dynamic
    // ones, so it counts as not empty.
    private bool StaticInBand(float minX, float minZ, float maxX, float maxZ)
    {
        var centre = new Vector3((minX + maxX) * 0.5f, (_bandBottom + _bandTop) * 0.5f, (minZ + maxZ) * 0.5f);
        var halfExtents = new Vector3((maxX - minX) * 0.5f, (_bandTop - _bandBottom) * 0.5f, (maxZ - minZ) * 0.5f);
        int count = Physics.OverlapBoxNonAlloc(centre, halfExtents, OverlapHits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        return count == OverlapHits.Length || AnyStatic(count);
    }

    // A capsule of this radius, its end centres an agent's (see BodyBottomY), overlaps anything static. At Agent Radius it
    // spans the agents' band.
    private bool BodyOverlapsStatic(Vector3 position, float radius)
    {
        int count = Physics.OverlapCapsuleNonAlloc(
            new Vector3(position.x, BodyBottomY, position.z), new Vector3(position.x, BodyTopY, position.z),
            radius, OverlapHits, ~0, QueryTriggerInteraction.Ignore);
        return AnyStatic(count);
    }

    // A thin probe up the agents' band at the point: is the point itself inside static geometry?
    private bool CentreInsideStatic(Vector3 point)
    {
        int count = Physics.OverlapCapsuleNonAlloc(
            new Vector3(point.x, _bandBottom + SolidProbe, point.z), new Vector3(point.x, _bandTop - SolidProbe, point.z),
            SolidProbe, OverlapHits, ~0, QueryTriggerInteraction.Ignore);
        return AnyStatic(count);
    }

    private static bool AnyStatic(int count)
    {
        for (int i = 0; i < count; i++)
            if (IsStatic(OverlapHits[i])) return true;
        return false;
    }

    // No body, or a kinematic one, means it doesn't move.
    private static bool IsStatic(Collider collider)
    {
        Rigidbody body = collider.attachedRigidbody;
        return body == null || body.isKinematic;
    }

    // The end centres of the capsule an agent's body fills standing at a spot: radius Agent Radius, spanning the band.
    private float BodyBottomY => _bandBottom + _layout.AgentRadius;
    private float BodyTopY => _bandTop - _layout.AgentRadius;

    private float SampleStep => _layout.CellSize / PropLayer.SampleSide;

    // How far a cell's test points reach from its centre: the corner points' distance.
    private float SampleReach => (PropLayer.SampleSide - 1) * 0.5f * SampleStep * 1.41421356f;

    // A test point's offset from its cell's centre, on a lattice SampleStep apart that runs on evenly into the next cell,
    // so any lane at least SampleStep wide holds a row of test points.
    private Vector3 SampleOffset(int sample)
    {
        int half = PropLayer.SampleSide / 2;
        return new Vector3((sample % PropLayer.SampleSide - half) * SampleStep, 0f, (sample / PropLayer.SampleSide - half) * SampleStep);
    }

    // The cell's test points at which an agent's body would overlap static geometry, measured once.
    private uint StaticMask(int index)
    {
        if (_staticMaskKnown[index]) return _staticMask[index];
        _staticMask[index] = MeasureStaticMask(index);
        _staticMaskKnown[index] = true;
        return _staticMask[index];
    }

    // Two cheap tests settle most cells with one query: nothing static in a box that holds every test point's capsule
    // means no point is blocked; static within Agent Radius − reach of the centre is within Agent Radius of every point.
    // Only the cells between pay a query per point. The centre point is tested exactly as IsOpenSpot, so the two agree.
    private uint MeasureStaticMask(int index)
    {
        Vector3 centre = CellToWorld(CellOf(index));
        float radius = _layout.AgentRadius, reach = SampleReach, grow = radius + reach;
        if (!StaticInBand(centre.x - grow, centre.z - grow, centre.x + grow, centre.z + grow)) return 0u;
        if (radius > reach && BodyOverlapsStatic(centre, radius - reach)) return PropLayer.AllSamples;

        uint mask = 0u;
        for (int sample = 0; sample < PropLayer.SampleCount; sample++)
            if (BodyOverlapsStatic(centre + SampleOffset(sample), radius)) mask |= 1u << sample;
        return mask;
    }

    // The fit point among the open test points: the one with the most open neighbours inside the cell, so a body stands
    // in a lane's middle rather than on its edge; among those, the one nearest the centre. NoFit when every point is
    // blocked.
    private static byte ChooseFit(uint blocked)
    {
        if ((blocked & PropLayer.AllSamples) == PropLayer.AllSamples) return PropLayer.NoFit;
        if ((blocked & (1u << PropLayer.CentreSample)) == 0) return PropLayer.CentreSample;

        int side = PropLayer.SampleSide, half = side / 2;
        int best = PropLayer.NoFit, bestOpen = -1, bestSqr = int.MaxValue;
        for (int sample = 0; sample < PropLayer.SampleCount; sample++)
        {
            if ((blocked & (1u << sample)) != 0) continue;
            int sx = sample % side, sz = sample / side;
            int open = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = sx + dx, nz = sz + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= side || nz >= side) continue;
                    if ((blocked & (1u << (nx + nz * side))) == 0) open++;
                }
            }
            int sqr = (sx - half) * (sx - half) + (sz - half) * (sz - half);
            if (open < bestOpen || (open == bestOpen && sqr >= bestSqr)) continue;
            best = sample;
            bestOpen = open;
            bestSqr = sqr;
        }
        return (byte)best;
    }

    /// <summary>The cell under a world point. False when the point is off the grid.</summary>
    public bool WorldToCell(Vector3 world, out Vector2Int cell)
    {
        cell = new Vector2Int(
            Mathf.FloorToInt((world.x - _origin.x) / _layout.CellSize),
            Mathf.FloorToInt((world.z - _origin.z) / _layout.CellSize));
        return InBounds(cell);
    }

    /// <summary>A cell's centre in the world, at floor height.</summary>
    public Vector3 CellToWorld(Vector2Int cell) => CellToWorld(cell.x, cell.y);

    private Vector3 CellToWorld(int x, int z)
        => new(_origin.x + (x + 0.5f) * _layout.CellSize, _origin.y, _origin.z + (z + 0.5f) * _layout.CellSize);

    public bool InBounds(Vector2Int cell) => cell.x >= 0 && cell.y >= 0 && cell.x < _width && cell.y < _depth;

    public int Index(Vector2Int cell) => cell.x + cell.y * _width;

    public Vector2Int CellOf(int index) => new(index % _width, index / _width);

    // Internal for the tests, which read a layer's prop counts.
    internal PropLayer Layer(PropRule rule) => rule == PropRule.Forceful ? _forceful : _careful;

    /// <summary>The index offset of each of Steps, for code that walks the cached moves.</summary>
    internal int[] StepOffsets => _stepOffsets;

    // Every per-cell query below reads off the grid as blocked: no room, no stand point but the centre.

    /// <summary>
    /// Whether a body can stand in the cell under the rule: somewhere in it (its centre, or a tight cell's fit point) it
    /// touches no wall and no prop that blocks under the rule.
    /// </summary>
    public bool IsWalkable(Vector2Int cell, PropRule rule) => InBounds(cell) && !Layer(rule).Blocked(Index(cell));

    /// <summary>Whether the cell is tight under the rule: its centre is blocked, but a body fits elsewhere in it.</summary>
    public bool IsTight(Vector2Int cell, PropRule rule) => InBounds(cell) && Layer(rule).Tight(Index(cell));

    /// <summary>
    /// Where a body stands in the cell under the rule: its centre, or for a tight cell the test point it fits at. Routes
    /// steer at this, so a lane narrower than a cell is walked down its open strip instead of into the wall beside it.
    /// </summary>
    public Vector3 StandPoint(Vector2Int cell, PropRule rule)
    {
        Vector3 centre = CellToWorld(cell);
        if (!InBounds(cell)) return centre;
        byte fit = Layer(rule).Fit[Index(cell)];
        return fit == PropLayer.NoFit ? centre : centre + SampleOffset(fit);
    }

    /// <summary>
    /// Extra route cost for stepping onto a cell with less clearance than the best near it: (Best − clearance) × Wall Cost,
    /// over the rule's raw clearance. In open room Best is the cap, so cells by a wall pay and routes keep off walls and
    /// corners. In a corridor the middle line has the best clearance there is, so it pays nothing and the cells against
    /// the walls still pay. It only raises costs, so A* stays admissible, and it never closes a gap.
    /// </summary>
    public int WallPenalty(Vector2Int cell, PropRule rule)
    {
        if (!InBounds(cell)) return 0;
        PropLayer layer = Layer(rule);
        int index = Index(cell);
        return Mathf.Max(0, layer.Best[index] - layer.Clearance[index]) * _wallCost;
    }

    /// <summary>
    /// 0 for a cell blocked under the rule, otherwise its distance in cells (diagonals count 1) to the nearest cell whose
    /// centre is blocked, or the grid's edge, capped at MarginCells + 1; a tight cell reads 1. A cell in a prop's skin, or on
    /// a light prop a hunter would shove, reads at most 1, so a line asking for room never cuts through either: the route's
    /// costs decide that, and a shortcut doesn't skip the comparison.
    /// </summary>
    public int Clearance(Vector2Int cell, PropRule rule)
    {
        if (!InBounds(cell)) return 0;
        PropLayer layer = Layer(rule);
        int index = Index(cell);
        int raw = layer.Clearance[index];
        return layer.Skin[index] > 0 || layer.Shove[index] > 0 ? Mathf.Min(raw, 1) : raw;
    }

    /// <summary>The room a route at this cell could have had under the rule: the highest raw clearance within MarginCells. 0 off the grid.</summary>
    public int Best(Vector2Int cell, PropRule rule) => InBounds(cell) ? Layer(rule).Best[Index(cell)] : 0;

    /// <summary>
    /// Everything a route pays, beyond plain length, to step onto a cell under the rule: the wall penalty, Prop Skin Cost on
    /// a prop's skin, Shove Cost on a light prop a hunter would push. All only raise costs. Cached (PropLayer.StepCosts).
    /// </summary>
    public int StepCost(Vector2Int cell, PropRule rule) => InBounds(cell) ? Layer(rule).StepCosts[Index(cell)] : 0;

    /// <summary>
    /// Whether a body can move from a cell by one of Steps under the rule. A diagonal needs both side cells walkable too, or
    /// it would squeeze between the corners of two blocked cells.
    /// </summary>
    public bool CanStep(Vector2Int from, Vector2Int step, PropRule rule)
    {
        if (!IsWalkable(from + step, rule)) return false;
        return step.x == 0 || step.y == 0
            || (IsWalkable(new Vector2Int(from.x + step.x, from.y), rule) && IsWalkable(new Vector2Int(from.x, from.y + step.y), rule));
    }

    /// <summary>
    /// Whether two cells are in the same connected area under the rule: false at once between areas, where a search would
    /// otherwise explore everything one side can reach. Both must be walkable. Areas are rebuilt at the first ask after
    /// walkability changed, so a burst of props settling costs one rebuild.
    /// </summary>
    internal bool SameArea(int a, int b, PropRule rule)
    {
        PropLayer layer = Layer(rule);
        if (layer.AreaVersion != layer.WalkVersion) layer.BuildAreas(_clearanceQueue, _stepOffsets);
        return layer.Area[a] != 0 && layer.Area[a] == layer.Area[b];
    }

    /// <summary>
    /// The walkable cell under the rule nearest `cell`, within maxRadius rings, reached without crossing anything solid (a
    /// wall or resting prop holding a cell's centre), and never squeezing diagonally between two solid cells. Anything
    /// hugging a wall stands in a cell the margin blocks, so starts and goals snap; taking the nearest cell whatever lay
    /// between would snap a point by a wall onto the next room's floor. Among the walkable cells reached on the smallest
    /// ring, the least squared distance wins. `cell` itself may be solid: the search still starts there. False when nothing
    /// walkable is reached.
    /// </summary>
    public bool NearestWalkable(Vector2Int cell, int maxRadius, PropRule rule, out Vector2Int found)
    {
        found = cell;
        if (!InBounds(cell)) return false;
        if (IsWalkable(cell, rule)) return true;

        if (_snapMark == null || _snapMark.Length != CellCount) _snapMark = new int[CellCount];
        _snapGeneration++;
        _snapCells.Clear();
        _snapMark[Index(cell)] = _snapGeneration;
        _snapCells.Add(Index(cell));
        int bestRing = int.MaxValue, bestSqr = int.MaxValue;
        for (int head = 0; head < _snapCells.Count; head++)
        {
            Vector2Int current = CellOf(_snapCells[head]);
            int dx = current.x - cell.x, dz = current.y - cell.y;
            int ring = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
            int sqr = dx * dx + dz * dz;
            if (head > 0 && IsWalkable(current, rule) && (ring < bestRing || (ring == bestRing && sqr < bestSqr)))
            {
                bestRing = ring;
                bestSqr = sqr;
                found = current;
            }
            foreach (Vector2Int step in Steps)
            {
                Vector2Int next = current + step;
                if (!InBounds(next) || Mathf.Max(Mathf.Abs(next.x - cell.x), Mathf.Abs(next.y - cell.y)) > maxRadius) continue;
                int index = Index(next);
                if (_snapMark[index] == _snapGeneration || IsSolid(index)) continue;
                if (step.x != 0 && step.y != 0
                    && (IsSolid(Index(new Vector2Int(next.x, current.y))) || IsSolid(Index(new Vector2Int(current.x, next.y))))) continue;
                _snapMark[index] = _snapGeneration;
                _snapCells.Add(index);
            }
        }
        return bestRing != int.MaxValue;
    }

    /// <summary>
    /// For a sound that sits on or in a body (a crate it landed on, a cabinet it struck, an Immovable crate the bake reads
    /// as a wall), where no open floor is a snap away: the walkable cells it reaches by getting down off that body, each
    /// with the plain path length (in StraightCost units) of the way down, into `seeds`, which it clears first. The way
    /// down crosses only the body's own cells and, past its edge, as many open but unwalkable cells as a snap would; never
    /// another solid cell, nor diagonally between two, so a crate against a wall doesn't carry a sound through the wall.
    /// A walkable cell ends the way down there. False when the point is on no body, or nothing walkable is reached within
    /// maxLength. `carrier` is the body found, for the caller's log.
    /// </summary>
    internal bool GroundRound(Vector3 point, int maxLength, PropRule rule, List<(int Cell, int Length)> seeds, out Collider carrier)
    {
        seeds.Clear();
        carrier = null;
        if (!WorldToCell(point, out Vector2Int start) || !FindCarriers(point)) return false;
        carrier = _carriers[0];

        int count = CellCount;
        if (_snapMark == null || _snapMark.Length != count) _snapMark = new int[count];
        if (_groundLength == null || _groundLength.Length != count)
        {
            _groundLength = new int[count];
            _groundOutside = new byte[count];
            _groundSettled = new int[count];
            _insideKnown = new int[count];
            _inside = new bool[count];
        }
        _snapGeneration++;
        _groundHeap.Clear();
        int first = Index(start);
        _snapMark[first] = _snapGeneration;
        _groundLength[first] = 0;
        _groundOutside[first] = 0;
        _groundHeap.Push(first, 0);
        while (_groundHeap.TryPop(out int current, out int length))
        {
            if (_groundSettled[current] == _snapGeneration || length > _groundLength[current]) continue;
            _groundSettled[current] = _snapGeneration;
            Vector2Int at = CellOf(current);
            if (current != first && IsWalkable(at, rule))
            {
                seeds.Add((current, length));
                continue;
            }
            for (int k = 0; k < Steps.Length; k++)
            {
                Vector2Int next = at + Steps[k];
                if (!InBounds(next)) continue;
                int index = Index(next);
                int nextLength = length + (k < 4 ? StraightCost : DiagonalCost);   // Steps: straights first
                if (nextLength > maxLength || (_snapMark[index] == _snapGeneration && _groundLength[index] <= nextLength)) continue;
                bool inside = InCarrier(index);
                if (!inside && IsSolid(index)) continue;
                int outside = inside ? 0 : _groundOutside[current] + 1;
                if (outside > SnapRadius) continue;
                if (k >= 4 && (Blocks(Index(new Vector2Int(next.x, at.y))) || Blocks(Index(new Vector2Int(at.x, next.y))))) continue;
                _snapMark[index] = _snapGeneration;
                _groundLength[index] = nextLength;
                _groundOutside[index] = (byte)outside;
                _groundHeap.Push(index, nextLength);
            }
        }
        return seeds.Count > 0;
    }

    // The bodies a point is on or in: anything on a Rigidbody, moving or kinematic, within half a cell of it, and every
    // one straight below it down to the floor, so a sound on a crate stacked on another gets down off both. A collider
    // with no body is the building, which nothing gets down off.
    private bool FindCarriers(Vector3 point)
    {
        _carriers.Clear();
        float probe = _layout.CellSize * 0.5f;
        int count = Physics.OverlapSphereNonAlloc(point, probe, OverlapHits, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++) AddCarrier(OverlapHits[i]);
        float down = Mathf.Max(0f, point.y - _origin.y) + probe;
        count = Physics.RaycastNonAlloc(point + Vector3.up * probe, Vector3.down, ShapeHits, down + probe, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++) AddCarrier(ShapeHits[i].collider);
        return _carriers.Count > 0;
    }

    // A concave mesh can't say what's inside it (ClosestPoint), so it carries nothing down: its sound warns as before.
    private void AddCarrier(Collider collider)
    {
        if (collider.attachedRigidbody == null || (collider is MeshCollider mesh && !mesh.convex) || _carriers.Contains(collider)) return;
        _carriers.Add(collider);
    }

    // Whether the cell's centre, at a carrier's mid-height, is inside it: the cells a resting prop marks solid are these.
    private bool InCarrier(int index)
    {
        if (_insideKnown[index] == _snapGeneration) return _inside[index];
        Vector3 centre = CellToWorld(CellOf(index));
        bool inside = false;
        foreach (Collider body in _carriers)
        {
            var probe = new Vector3(centre.x, body.bounds.center.y, centre.z);
            if ((body.ClosestPoint(probe) - probe).sqrMagnitude < 1e-8f) { inside = true; break; }
        }
        _insideKnown[index] = _snapGeneration;
        _inside[index] = inside;
        return inside;
    }

    private bool Blocks(int index) => IsSolid(index) && !InCarrier(index);

    /// <summary>
    /// A random stand point inside the area, at least minDistance (flat) from `from`, for a walker wandering it. Only
    /// ground joined to the area's centre without leaving the area counts, so an area drawn across a wall is wandered on
    /// its centre's side and a walk to the spot never detours through the next room. False when nothing qualifies.
    /// </summary>
    public bool RandomSpotInArea(GridArea area, Vector3 from, float minDistance, PropRule rule, out Vector3 spot)
    {
        spot = area.Centre;
        if (!WorldToCell(area.Centre, out Vector2Int raw) || !NearestWalkable(raw, SnapRadius, rule, out Vector2Int start)) return false;

        // NearestWalkable has finished with the scratch flood: this one reuses it.
        FloodWithin(start, area.Contains, rule);
        float minSqr = minDistance * minDistance;
        // One pass: each far-enough cell replaces the pick with chance 1/n of those seen so far, which leaves every one
        // equally likely.
        int candidates = 0;
        foreach (int index in _snapCells)
        {
            Vector3 world = StandPoint(CellOf(index), rule);
            float dx = world.x - from.x, dz = world.z - from.z;
            if (dx * dx + dz * dz >= minSqr && UnityEngine.Random.Range(0, ++candidates) == 0) spot = world;
        }
        return candidates > 0;
    }

    /// <summary>
    /// Points about `spacing` metres apart on walkable ground joined to `from` without leaving where `inside` holds, into
    /// a list it clears first. The flood never crosses a blocked cell, so nothing comes from through a wall. Points sit on
    /// a lattice of whole cells (every StrideFor-th along X and Z), so two collections at one spacing share their points
    /// exactly. `from` must stand on a walkable cell, kept whatever `inside` says of it: false when it doesn't, or is off
    /// the grid. The test is the caller's, so the grid knows nothing of what it means.
    /// </summary>
    public bool CollectGround(Vector3 from, float spacing, Func<Vector3, bool> inside, PropRule rule, List<Vector3> into)
    {
        into.Clear();
        if (!WorldToCell(from, out Vector2Int start) || !IsWalkable(start, rule)) return false;

        FloodWithin(start, inside, rule);
        int stride = StrideFor(spacing);
        foreach (int index in _snapCells)
        {
            Vector2Int cell = CellOf(index);
            if (cell.x % stride == 0 && cell.y % stride == 0) into.Add(StandPoint(cell, rule));
        }
        return true;
    }

    /// <summary>The stride CollectGround keeps points at for a spacing: every n-th cell along X and Z.</summary>
    public int StrideFor(float spacing) => Mathf.Max(1, Mathf.RoundToInt(spacing / _cellSize));

    // Every cell a walker can step to from `start` without leaving where `inside` holds, into the scratch flood's list.
    private void FloodWithin(Vector2Int start, Func<Vector3, bool> inside, PropRule rule)
    {
        if (_snapMark == null || _snapMark.Length != CellCount) _snapMark = new int[CellCount];
        _snapGeneration++;
        _snapCells.Clear();
        _snapMark[Index(start)] = _snapGeneration;
        _snapCells.Add(Index(start));
        for (int head = 0; head < _snapCells.Count; head++)
        {
            Vector2Int cell = CellOf(_snapCells[head]);
            foreach (Vector2Int step in Steps)
            {
                Vector2Int next = cell + step;
                if (!CanStep(cell, step, rule)) continue;
                int index = Index(next);
                if (_snapMark[index] == _snapGeneration || !inside(CellToWorld(next))) continue;
                _snapMark[index] = _snapGeneration;
                _snapCells.Add(index);
            }
        }
    }

    /// <summary>
    /// Where a walker coming from `approachFrom` should stand to have reached an area. A walkable centre is the answer
    /// itself (a tight one at its fit point). An occupied centre (a table, an anchor) gives the walkable cell nearest it
    /// inside the area, and among near ties the one nearest the walker, so a table's centre resolves to the walker's side
    /// rather than the far one. False when nothing in the area is walkable.
    /// </summary>
    public bool ResolveArea(GridArea area, Vector3 approachFrom, PropRule rule, out Vector2Int goalCell, out Vector3 goalPoint)
    {
        Vector3 centre = area.Centre;
        goalPoint = centre;
        if (WorldToCell(centre, out goalCell) && IsWalkable(goalCell, rule))
        {
            if (IsTight(goalCell, rule)) goalPoint = StandPoint(goalCell, rule);
            return true;
        }

        // The cells under the area's bounding box; Contains trims a circle's corners.
        int minX = Mathf.Clamp(Mathf.FloorToInt((centre.x - area.HalfSize.x - _origin.x) / _cellSize), 0, _width - 1);
        int maxX = Mathf.Clamp(Mathf.FloorToInt((centre.x + area.HalfSize.x - _origin.x) / _cellSize), 0, _width - 1);
        int minZ = Mathf.Clamp(Mathf.FloorToInt((centre.z - area.HalfSize.y - _origin.z) / _cellSize), 0, _depth - 1);
        int maxZ = Mathf.Clamp(Mathf.FloorToInt((centre.z + area.HalfSize.y - _origin.z) / _cellSize), 0, _depth - 1);

        // Pass 1: how close to the centre a walker can get. Pass 2: of the cells about that close, the walker's side.
        float nearest = float.MaxValue;
        for (int pass = 0; pass < 2; pass++)
        {
            float tieBand = nearest + _cellSize * 0.5f;
            float bestApproach = float.MaxValue;
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    var cell = new Vector2Int(x, z);
                    if (!IsWalkable(cell, rule)) continue;
                    Vector3 world = StandPoint(cell, rule);
                    if (!area.Contains(world)) continue;
                    float distance = VelocityUtil.FlatDistance(world, centre);
                    if (pass == 0)
                    {
                        nearest = Mathf.Min(nearest, distance);
                        continue;
                    }
                    float approach = VelocityUtil.FlatDistance(world, approachFrom);
                    if (distance > tieBand || approach >= bestApproach) continue;
                    bestApproach = approach;
                    goalCell = cell;
                    goalPoint = world;
                }
            }
            if (nearest == float.MaxValue) return false;
        }
        return true;
    }

    /// <summary>
    /// A scratch field flooded from `source` out to maxDistance metres of plain path, under the Careful rule and keeping
    /// off no walls, for one-off questions (who can hear this shout?). A source on or in a body with no floor a snap away
    /// carries from the floor round the body (`FlowField.Carrier` names it). The next FloodFrom on this grid overwrites
    /// it, so read it at once; never hold it or follow it as a route.
    /// </summary>
    public FlowField FloodFrom(Vector3 source, float maxDistance)
    {
        // Careful: sound doesn't shove crates.
        _scratchField ??= new FlowField(this, PropRule.Careful, null);
        _scratchField.Flood(source, maxDistance, avoidWalls: false);
        return _scratchField;
    }

    /// <summary>
    /// The walkable cell nearest `point`, within maxDistance of it, that a walker at `from` can reach: for a goal with no
    /// way in (tight behind a crate), the ground to walk to instead. False when there is none, or either end is off this
    /// grid.
    /// </summary>
    public bool NearestReachable(Vector3 from, Vector3 point, float maxDistance, PropRule rule, out Vector3 spot)
    {
        spot = point;
        if (!WorldToCell(from, out Vector2Int fromRaw) || !NearestWalkable(fromRaw, SnapRadius, rule, out Vector2Int fromCell)) return false;
        if (!WorldToCell(point, out Vector2Int centre)) return false;

        int reach = Mathf.CeilToInt(maxDistance / CellSize);
        int fromIndex = Index(fromCell);
        float bestSqr = maxDistance * maxDistance;
        bool found = false;
        for (int z = centre.y - reach; z <= centre.y + reach; z++)
        for (int x = centre.x - reach; x <= centre.x + reach; x++)
        {
            var cell = new Vector2Int(x, z);
            if (!IsWalkable(cell, rule)) continue;
            Vector3 world = StandPoint(cell, rule);
            float dx = world.x - point.x, dz = world.z - point.z, sqr = dx * dx + dz * dz;
            if (sqr > bestSqr || !SameArea(Index(cell), fromIndex, rule)) continue;
            bestSqr = sqr;
            spot = world;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// True when a walker at `from` can walk to `point` under the rule: both snap to walkable ground as a walker's start
    /// does, and lie in one connected area.
    /// </summary>
    public bool Reaches(Vector3 from, Vector3 point, PropRule rule)
    {
        return WorldToCell(from, out Vector2Int fromRaw) && NearestWalkable(fromRaw, SnapRadius, rule, out Vector2Int fromCell)
            && WorldToCell(point, out Vector2Int pointRaw) && NearestWalkable(pointRaw, SnapRadius, rule, out Vector2Int pointCell)
            && SameArea(Index(fromCell), Index(pointCell), rule);
    }

    /// <summary>
    /// The field toward a moving target on this floor under a rule, shared by every walker that follows it under that
    /// rule, so a chase costs one flood however many follow it. It re-floods itself as the target moves.
    /// </summary>
    public FlowField FieldToward(Transform target, PropRule rule)
    {
        RequireBaked();
        if (!_targetFields.TryGetValue((target, rule), out FlowField field))
        {
            field = new FlowField(this, rule, target);
            _targetFields.Add((target, rule), field);
        }
        return field;
    }

    private bool IsSolid(int index) => _solid[index] || _propSolid[index] > 0;

    /// <summary>
    /// True when every cell the straight line from→to crosses, after the first, is walkable under the rule with at least
    /// minClearance (never below 1, so a blocked cell is never crossed). The first is wherever the walker already stands,
    /// often a cell the margin blocks because it brushes a wall; a line back into the wall still fails on the next cell.
    /// Exact cell traversal, not sampling, and through a corner both side cells must pass, so a line can't slip between
    /// two blocked cells.
    /// </summary>
    public bool HasLineOfSight(Vector3 from, Vector3 to, int minClearance, PropRule rule)
        => Walk(from, to, minClearance, false, default, 0, rule);

    /// <summary>
    /// A straight line that keeps the route margin under the rule. Each cell after the first needs its Best, the room the
    /// wall penalty doesn't charge for: the cap in the open, and only what a corridor allows inside one, so a line down a
    /// corridor's middle is taken whole. Near the goal it relaxes as a ramp, needing at most the goal cell's clearance plus
    /// the cell's Chebyshev distance from the goal cell, so a goal by a wall can still be walked straight to while the rest
    /// of the line keeps its margin. A goal in a blocked cell gets no straight line: the field steps there.
    /// </summary>
    public bool HasClearLine(Vector3 from, Vector3 to, PropRule rule)
    {
        WorldToCell(to, out Vector2Int goal);
        return Walk(from, to, 0, true, goal, Clearance(goal, rule), rule);
    }

    // The line walk. A clear line asks each cell for max(1, min(its Best, goalClearance + its Chebyshev distance from
    // goalCell)); otherwise each asks max(1, minClearance).
    private bool Walk(Vector3 from, Vector3 to, int minClearance, bool clearLine, Vector2Int goalCell, int goalClearance, PropRule rule)
    {
        float cell = _layout.CellSize;
        float fx = (from.x - _origin.x) / cell, fz = (from.z - _origin.z) / cell;
        float tx = (to.x - _origin.x) / cell, tz = (to.z - _origin.z) / cell;
        var at = new Vector2Int(Mathf.FloorToInt(fx), Mathf.FloorToInt(fz));
        var end = new Vector2Int(Mathf.FloorToInt(tx), Mathf.FloorToInt(tz));
        float dx = tx - fx, dz = tz - fz;
        int stepX = dx > 0f ? 1 : -1, stepZ = dz > 0f ? 1 : -1;
        float deltaX = dx != 0f ? Mathf.Abs(1f / dx) : float.PositiveInfinity;
        float deltaZ = dz != 0f ? Mathf.Abs(1f / dz) : float.PositiveInfinity;
        float nextX = dx != 0f ? (dx > 0f ? at.x + 1 - fx : fx - at.x) * deltaX : float.PositiveInfinity;
        float nextZ = dz != 0f ? (dz > 0f ? at.y + 1 - fz : fz - at.y) * deltaZ : float.PositiveInfinity;
        int maxSteps = Mathf.Abs(end.x - at.x) + Mathf.Abs(end.y - at.y) + 1;
        for (int i = 0; i <= maxSteps; i++)
        {
            if (i > 0 && !Passable(at, minClearance, clearLine, goalCell, goalClearance, rule)) return false;
            if (at == end) return true;
            if (Mathf.Approximately(nextX, nextZ))
            {
                if (!Passable(new Vector2Int(at.x + stepX, at.y), minClearance, clearLine, goalCell, goalClearance, rule)
                    || !Passable(new Vector2Int(at.x, at.y + stepZ), minClearance, clearLine, goalCell, goalClearance, rule)) return false;
                at.x += stepX; at.y += stepZ;
                nextX += deltaX; nextZ += deltaZ;
            }
            else if (nextX < nextZ) { at.x += stepX; nextX += deltaX; }
            else { at.y += stepZ; nextZ += deltaZ; }
        }
        return false;
    }

    private bool Passable(Vector2Int cell, int minClearance, bool clearLine, Vector2Int goalCell, int goalClearance, PropRule rule)
    {
        if (!IsWalkable(cell, rule)) return false;
        int needed = minClearance;
        if (clearLine)
        {
            int distance = Mathf.Max(Mathf.Abs(cell.x - goalCell.x), Mathf.Abs(cell.y - goalCell.y));
            needed = Mathf.Min(Best(cell, rule), goalClearance + distance);
        }
        return Clearance(cell, rule) >= Mathf.Max(1, needed);
    }

    /// <summary>
    /// Whether a body's real shape can travel the straight line from→to: one capsule swept across the agents' band at Agent
    /// Radius + Prop Skin. Cells only approximate shapes, so a line the grid accepts can still clip a wall's real corner or
    /// brush a table and nudge it each pass. A hit refuses the line when it is:
    /// - a prop that blocks routes under the rule, at the skinned radius, unless the capsule starts inside it, as a line's
    ///   first cell is exempt;
    /// - static, and a second cast at plain Agent Radius hits static geometry too: walls get no skin, so a doorway the grid
    ///   opens isn't refused for being narrower than a body and its skin.
    /// Characters, moving bodies and props a hunter would shove are ignored.
    /// </summary>
    public bool HasClearShape(Vector3 from, Vector3 to, PropRule rule)
    {
        Vector3 flat = new(to.x - from.x, 0f, to.z - from.z);
        float distance = flat.magnitude;
        if (distance < 0.001f) return true;
        Vector3 direction = flat / distance;

        int count = CastBand(from, direction, distance, _layout.AgentRadius + _propSkin);
        bool hitStatic = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = ShapeHits[i];
            GridObstacle prop = hit.collider.GetComponentInParent<GridObstacle>();
            if (prop != null)
            {
                if (hit.distance > 0f && prop.BlocksRoutes(rule)) return false;
                continue;
            }
            if (IsStatic(hit.collider)) hitStatic = true;
        }
        if (!hitStatic) return true;

        count = CastBand(from, direction, distance, _layout.AgentRadius);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = ShapeHits[i];
            if (hit.distance > 0f && IsStatic(hit.collider) && hit.collider.GetComponentInParent<GridObstacle>() == null) return false;
        }
        return true;
    }

    // A capsule of this radius standing across the agents' band at `from`, swept along `direction`.
    private int CastBand(Vector3 from, Vector3 direction, float distance, float radius)
    {
        float bottom = _bandBottom + radius;
        float top = Mathf.Max(bottom, _bandTop - radius);
        int count = Physics.CapsuleCastNonAlloc(
            new Vector3(from.x, bottom, from.z), new Vector3(from.x, top, from.z), radius,
            direction, ShapeHits, distance, ~0, QueryTriggerInteraction.Ignore);
        if (count == ShapeHits.Length && !_warnedShapeHits)
        {
            Debug.LogWarning($"{name}: a shape check crossed {ShapeHits.Length} or more colliders, so a prop or wall beyond them may be missed.", this);
            _warnedShapeHits = true;
        }
        return count;
    }

    /// <summary>Adds the cells whose centre is inside a collider's footprint: what a resting prop makes solid.</summary>
    public void CollectInside(Collider collider, List<int> cells) => CollectFootprint(collider, -_layout.AgentRadius, cells);

    /// <summary>
    /// Adds the cells a collider blocks for an agent with its radius grown by extraRadius (0 for a prop's core, Prop Skin
    /// for its skin): those where an agent-sized capsule would touch it, the clearance the bake gives walls. A collider
    /// wholly above the agents' band or below the floor blocks nothing. Floor Clearance isn't used here: it keeps the
    /// floor from blocking the bake, and a table flipped onto its 6 cm top is lower than that, so it would count as floor
    /// and be walked into.
    /// </summary>
    public void CollectFootprint(Collider collider, float extraRadius, List<int> cells)
    {
        Bounds bounds = collider.bounds;
        if (!InBand(bounds)) return;

        float radius = Mathf.Max(0f, _layout.AgentRadius + extraRadius);
        CellBox(bounds, radius, out int minX, out int minZ, out int maxX, out int maxZ);
        float probeY = ProbeY(bounds);
        float radiusSqr = radius * radius;
        for (int z = minZ; z <= maxZ; z++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                Vector3 centre = CellToWorld(x, z);
                centre.y = probeY;
                if (FlatSqrToCollider(collider, centre) <= radiusSqr) cells.Add(x + z * _width);
            }
        }
    }

    /// <summary>
    /// ORs into masks, per cell, the bits of the test points within the agent radius of a collider: what a resting prop
    /// takes from tight cells. Measured as CollectFootprint measures the centre (the same probe height and flat distance),
    /// so a cell's centre point is covered exactly when the cell is in the prop's core. Cells with no point covered are
    /// left out.
    /// </summary>
    public void CollectSamples(Collider collider, Dictionary<int, uint> masks)
    {
        Bounds bounds = collider.bounds;
        if (!InBand(bounds)) return;

        float reach = SampleReach;
        float radius = _layout.AgentRadius;
        float outer = radius + reach, inner = radius - reach;
        float outerSqr = outer * outer, innerSqr = inner > 0f ? inner * inner : -1f, radiusSqr = radius * radius;
        CellBox(bounds, outer, out int minX, out int minZ, out int maxX, out int maxZ);
        float probeY = ProbeY(bounds);
        for (int z = minZ; z <= maxZ; z++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                Vector3 centre = CellToWorld(x, z);
                centre.y = probeY;
                float sqr = FlatSqrToCollider(collider, centre);
                if (sqr > outerSqr) continue;

                uint mask;
                if (sqr <= innerSqr) mask = PropLayer.AllSamples;
                else
                {
                    mask = sqr <= radiusSqr ? 1u << PropLayer.CentreSample : 0u;
                    for (int sample = 0; sample < PropLayer.SampleCount; sample++)
                        if (sample != PropLayer.CentreSample && FlatSqrToCollider(collider, centre + SampleOffset(sample)) <= radiusSqr)
                            mask |= 1u << sample;
                }
                if (mask == 0u) continue;

                int index = x + z * _width;
                masks[index] = masks.TryGetValue(index, out uint had) ? had | mask : mask;
            }
        }
    }

    private bool InBand(Bounds bounds) => bounds.max.y >= _origin.y && bounds.min.y <= _bandTop;

    // Where a collider's flat distance is measured from: its middle, held inside the agents' band.
    private float ProbeY(Bounds bounds) => Mathf.Clamp(bounds.center.y, _bandBottom, _bandTop);

    // The cells within radius of the bounds, clamped to the grid.
    private void CellBox(Bounds bounds, float radius, out int minX, out int minZ, out int maxX, out int maxZ)
    {
        float cell = _layout.CellSize;
        minX = Mathf.Clamp(Mathf.FloorToInt((bounds.min.x - radius - _origin.x) / cell), 0, _width - 1);
        maxX = Mathf.Clamp(Mathf.FloorToInt((bounds.max.x + radius - _origin.x) / cell), 0, _width - 1);
        minZ = Mathf.Clamp(Mathf.FloorToInt((bounds.min.z - radius - _origin.z) / cell), 0, _depth - 1);
        maxZ = Mathf.Clamp(Mathf.FloorToInt((bounds.max.z + radius - _origin.z) / cell), 0, _depth - 1);
    }

    private static float FlatSqrToCollider(Collider collider, Vector3 point)
    {
        Vector3 closest = collider.ClosestPoint(point);
        float dx = closest.x - point.x, dz = closest.z - point.z;
        return dx * dx + dz * dz;
    }

    /// <summary>
    /// Marks one prop into both rules' layers:
    /// - Careful: its core blocks and its skin ring is marked, whatever it weighs.
    /// - Forceful: a heavy prop's the same; a light one's core costs a shove and blocks nothing.
    /// - A Moving (shoved, light) prop marks only Forceful shove cost: calm routes don't push, and a moving prop must never
    ///   seal a hunter's route behind it.
    /// Hand the same instance, unchanged, to RemoveProp.
    /// </summary>
    public void AddProp(PropMarks marks) => ApplyProp(marks, 1);

    /// <summary>Undoes AddProp for the same marks.</summary>
    public void RemoveProp(PropMarks marks) => ApplyProp(marks, -1);

    private void ApplyProp(PropMarks marks, int sign)
    {
        // A prop in the air (every collider above the band) marks nothing: no version bump for nothing.
        if (marks.Core.Count == 0 && marks.Skin.Count == 0 && marks.SampleCells.Count == 0) return;

        if (marks.Moving)
        {
            Add(_forceful.Shove, marks.Core, sign);
            // Shove is a cost on the cell itself, so only those cells' step costs change.
            foreach (int index in marks.Core) _forceful.StepCosts[index] = MeasureStepCost(index, _forceful);
        }
        else
        {
            Add(_propSolid, marks.Solid, sign);
            Add(_careful.Blocks, marks.Core, sign);
            Add(_careful.Skin, marks.Skin, sign);
            AddSamples(_careful, marks, sign);
            if (marks.Heavy)
            {
                Add(_forceful.Blocks, marks.Core, sign);
                Add(_forceful.Skin, marks.Skin, sign);
                AddSamples(_forceful, marks, sign);
            }
            else Add(_forceful.Shove, marks.Core, sign);

            // Fits before clearance: a tight cell reads clearance 1, and only the layers whose blocks changed can have a
            // fit change. The sample cells reach past the core, so they are the cells to re-fit.
            RefreshFits(_careful, marks.SampleCells);
            if (marks.Heavy) RefreshFits(_forceful, marks.SampleCells);
            // Shove cost doesn't feed clearance, so only a resting prop changes it.
            RefreshAround(marks);
            _careful.WalkVersion++;
            if (marks.Heavy) _forceful.WalkVersion++;
        }

        if (marks.Moving) _forceful.Version = ++_versionCounter;
        else _careful.Version = _forceful.Version = ++_versionCounter;
    }

    private static void Add(int[] counts, List<int> cells, int sign)
    {
        foreach (int index in cells) counts[index] += sign;
    }

    private static void AddSamples(PropLayer layer, PropMarks marks, int sign)
    {
        for (int i = 0; i < marks.SampleCells.Count; i++)
        {
            int first = marks.SampleCells[i] * PropLayer.SampleCount;
            uint mask = marks.SampleMasks[i];
            for (int sample = 0; sample < PropLayer.SampleCount; sample++)
                if ((mask & (1u << sample)) != 0) layer.Samples[first + sample] = (byte)(layer.Samples[first + sample] + sign);
        }
    }

    private void RefreshFits(PropLayer layer, List<int> cells)
    {
        foreach (int index in cells) RefreshFit(layer, index);
    }

    // A cell's fit under a layer, from its static points and the layer's prop counts. Only a cell whose centre is blocked
    // has one: an open centre is where a body stands.
    private void RefreshFit(PropLayer layer, int index)
    {
        if (!layer.CentreBlocked(index))
        {
            layer.Fit[index] = PropLayer.NoFit;
            return;
        }
        uint blocked = StaticMask(index);
        int first = index * PropLayer.SampleCount;
        for (int sample = 0; sample < PropLayer.SampleCount; sample++)
            if (layer.Samples[first + sample] > 0) blocked |= 1u << sample;
        layer.Fit[index] = ChooseFit(blocked);
    }

    // A prop landing or leaving changes clearance only within the cap of the cells it touched, so both layers redo that
    // box instead of the grid.
    private void RefreshAround(PropMarks marks)
    {
        int cap = MarginCells + 1;
        int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
        Encapsulate(marks.Core, ref minX, ref minZ, ref maxX, ref maxZ);
        Encapsulate(marks.SampleCells, ref minX, ref minZ, ref maxX, ref maxZ);
        Encapsulate(marks.Skin, ref minX, ref minZ, ref maxX, ref maxZ);

        minX = Mathf.Max(0, minX - cap); maxX = Mathf.Min(_width - 1, maxX + cap);
        minZ = Mathf.Max(0, minZ - cap); maxZ = Mathf.Min(_depth - 1, maxZ + cap);
        _careful.RefreshClearance(minX, minZ, maxX, maxZ, cap);
        _forceful.RefreshClearance(minX, minZ, maxX, maxZ, cap);

        // Best reaches MarginCells past the clearance box, and step costs read Best; moves read the neighbours' walkability,
        // one cell further. Anything new that changes walkability or a step cost must refresh them here, or floods read
        // stale moves while CanStep answers the new ones.
        int grow = MarginCells + 1;
        minX = Mathf.Max(0, minX - grow); maxX = Mathf.Min(_width - 1, maxX + grow);
        minZ = Mathf.Max(0, minZ - grow); maxZ = Mathf.Min(_depth - 1, maxZ + grow);
        RefreshSteps(_careful, minX, minZ, maxX, maxZ);
        RefreshSteps(_forceful, minX, minZ, maxX, maxZ);
    }

    private void RefreshSteps(PropLayer layer, int minX, int minZ, int maxX, int maxZ)
    {
        PropRule rule = layer == _forceful ? PropRule.Forceful : PropRule.Careful;
        for (int z = minZ; z <= maxZ; z++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                int index = x + z * _width;
                var cell = new Vector2Int(x, z);
                int moves = 0;
                for (int k = 0; k < Steps.Length; k++)
                    if (CanStep(cell, Steps[k], rule)) moves |= 1 << k;
                layer.Moves[index] = (byte)moves;
                layer.StepCosts[index] = MeasureStepCost(index, layer);
            }
        }
    }

    // What StepCost caches.
    private int MeasureStepCost(int index, PropLayer layer)
    {
        int cost = Mathf.Max(0, layer.Best[index] - layer.Clearance[index]) * _wallCost;
        if (layer.Skin[index] > 0) cost += _propSkinCost;
        if (layer.Shove[index] > 0) cost += _shoveCost;
        return cost;
    }

    private void Encapsulate(List<int> cells, ref int minX, ref int minZ, ref int maxX, ref int maxZ)
    {
        foreach (int index in cells)
        {
            int x = index % _width, z = index / _width;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 1f, 1f, 0.3f);
        Gizmos.DrawWireCube(transform.position + Vector3.up * (_height * 0.5f), new Vector3(_size.x, _height, _size.y));
        if (_alwaysShowGrid) DrawCells(_showOpenCells);
    }

    private void OnDrawGizmosSelected()
    {
        // OnDrawGizmos already drew the cells when the grid is always shown.
        if (!_alwaysShowGrid) DrawCells(false);
    }

    private void DrawCells(bool showOpen)
    {
#if UNITY_EDITOR
        // Disabled, it has already freed its overlay (OnDisable) and won't again: drawing now would make one that leaks.
        if (!IsBaked || !isActiveAndEnabled) return;

        // One texture and one marker mesh, refilled only when the layer or the settings change (see GridOverlay): a cube
        // per cell lagged the Editor badly whenever the grid was selected.
        _overlay ??= new GridOverlay();
        PropLayer layer = Layer(_gizmoRule);
        // A domain reload in edit mode (a script saved with the scene open) keeps the grid but not its prop layers, so
        // this threw every repaint until the next bake. Nothing to draw until then.
        if (layer == null) return;
        long key = ((long)layer.Version << 8) | ((long)_gizmoRule << 1) | (showOpen ? 1L : 0L);
        if (_overlay.NeedsRebuild(key, _width, _depth)) FillOverlay(layer, showOpen);
        _overlay.Draw(_origin, new Vector2(_width * _layout.CellSize, _depth * _layout.CellSize));
#endif
    }

#if UNITY_EDITOR
    private GridOverlay _overlay;

    // Gizmo Rule's layer. Red: static geometry. Orange: a prop that blocks under the rule. Teal: a tight cell, a small
    // square at its fit point over its cell. Pale orange: a prop's skin. Blue: a light prop a hunter would shove (Forceful
    // only). Yellow: open cells that pay the wall penalty. Green: the other open cells, with Show Open Cells. Clear:
    // those, without it.
    private void FillOverlay(PropLayer layer, bool showOpen)
    {
        var staticColour = (Color32)new Color(1f, 0.15f, 0.1f, 0.5f);
        var propColour = (Color32)new Color(1f, 0.6f, 0.1f, 0.5f);
        var skinColour = (Color32)new Color(1f, 0.8f, 0.5f, 0.35f);
        var shoveColour = (Color32)new Color(0.3f, 0.6f, 1f, 0.45f);
        var marginColour = (Color32)new Color(1f, 0.9f, 0.2f, 0.25f);
        var openColour = (Color32)new Color(0.3f, 1f, 0.5f, 0.07f);
        var tightColour = (Color32)new Color(0.1f, 0.9f, 0.8f, 0.8f);
        var clear = new Color32(0, 0, 0, 0);
        Color32[] pixels = _overlay.Pixels;
        _overlay.ClearMarkers();
        for (int index = 0; index < pixels.Length; index++)
        {
            Color32 colour;
            if (layer.Tight(index))
            {
                // The cell keeps its blocked colour underneath, so a lane reads as a lane through the wall.
                _overlay.AddMarker(StandPoint(CellOf(index), _gizmoRule), _layout.CellSize * 0.4f, tightColour);
                colour = !_walkable[index] ? staticColour : propColour;
            }
            else if (!_walkable[index]) colour = staticColour;
            else if (layer.Blocks[index] > 0) colour = propColour;
            else if (layer.Skin[index] > 0) colour = skinColour;
            else if (layer.Shove[index] > 0) colour = shoveColour;
            else if (layer.Best[index] > layer.Clearance[index]) colour = marginColour;
            else colour = showOpen ? openColour : clear;
            pixels[index] = colour;
        }
        _overlay.Upload();
    }
#endif
}
