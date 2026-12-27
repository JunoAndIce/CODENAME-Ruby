using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A physics prop (crate, barrel, table) that marks the PathGrid. The grid's bake skips anything dynamic, so without this
/// routes go straight through props. A resting prop marks its core, its skin and the test points it covers (see
/// PathGrid.AddProp). Marking happens only when it settles, shifts or starts moving, so a resting prop costs nothing per
/// frame.
/// - Light (under the grid's Shove Limit) and moving, it keeps marking shove cost on its core as it goes, so a hunter
///   shoving it still weighs pushing on against going round.
/// - Heavy and moving (thrown, knocked), it marks nothing: no stale cells dragged through the air.
/// - Light but jammed (pressed and not moving, as against a wall or another crate), it counts as heavy for Jam Time, so a
///   hunter's route goes round instead of pushing on forever.
///
/// It runs in edit mode too, so disabling it there unmarks it as in play: the EditMode tests mark and disable props by
/// hand, and the level editor's overlays mark them for as long as they ask (PlayGrid). Edit mode never steps FixedUpdate,
/// so otherwise it does nothing there.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(Rigidbody))]
public class GridObstacle : MonoBehaviour
{
    [Tooltip("Below this speed the prop counts as resting. Spin counts too, as the speed its corners sweep at.")]
    [SerializeField, Min(0.01f)] private float _restSpeed = 0.2f;
    [Tooltip("How long it must stay below Rest Speed before it blocks the grid.")]
    [SerializeField, Min(0f)] private float _settleTime = 0.01f;

    [Header("Jams")]
    [Tooltip("How long (s) it must be pushed, moving less than Jam Distance, before it counts as jammed.")]
    [SerializeField, Min(0.05f)] private float _jamWindow = 0.5f;
    [Tooltip("Pushed for Jam Window and moved less than this (m, flat), it counts as jammed.")]
    [SerializeField, Min(0f)] private float _jamDistance = 0.1f;
    [Tooltip("How long (s) a jammed prop counts as heavy, so hunters route round it.")]
    [SerializeField, Min(0f)] private float _jamTime = 3f;

    private const float SettleTolerance = 0.0001f;
    private const float PressGap = 0.2f;   // a press later than this after the last starts a new one

    // Scratch shared by every prop: marking runs on the main thread, one prop at a time.
    private static readonly List<Collider> Colliders = new();
    private static readonly List<int> SkinScratch = new();
    private static readonly HashSet<int> CoreSet = new();
    private static readonly Dictionary<int, uint> SampleScratch = new();

    private readonly PropMarks _marks = new();
    private Rigidbody _body;
    private PathGrid _grid;          // the grid currently marked, so unmarking hits the same one
    private Bounds _markedBounds;
    private float _restTimer;
    private bool _warnedOffGrid;
    private bool _warnedNoCollider;

    // The press under way: when it began (or its window last restarted) and where the prop was then.
    private float _lastPressed = float.NegativeInfinity;
    private float _pressStart;
    private Vector3 _pressFrom;
    private bool _jammed;
    private float _jammedUntil;
    private bool _remark;            // a jam began or ended: its marks must change class at the next mark

    /// <summary>Whether it has marks on a grid now, resting or on the move.</summary>
    public bool IsMarked => _grid != null;

    /// <summary>
    /// Marked on a grid, under that grid's Shove Limit, and not jammed: hunters may shove it, and only a heavy or jammed
    /// prop stops their legs.
    /// </summary>
    public bool IsLight => _grid != null && !_jammed && IsLightOn(_grid);

    /// <summary>
    /// Resting and marked, and blocking routes under the rule: every one under Careful, a heavy or jammed one under
    /// Forceful. A shape check (PathGrid.HasClearShape) refuses a line through it.
    /// </summary>
    public bool BlocksRoutes(PropRule rule) => IsMarked && !_marks.Moving && (rule == PropRule.Careful || !IsLight);

    /// <summary>
    /// Something is pushing into it this physics step (the walker reports what its push rule hits, which the grid can't
    /// see). Pressed for Jam Window while moving less than Jam Distance, it jams. A press that does move restarts the
    /// window from where the prop now is, so a crate shoved a metre and then stopped against a wall still jams.
    /// </summary>
    public void NotePressed(float now)
    {
        Vector3 at = _body.position;
        if (now - _lastPressed > PressGap)
        {
            _pressStart = now;
            _pressFrom = at;
        }
        else if (!_jammed && now - _pressStart >= _jamWindow - SettleTolerance)
        {
            float dx = at.x - _pressFrom.x, dz = at.z - _pressFrom.z;
            if (dx * dx + dz * dz < _jamDistance * _jamDistance)
            {
                _jammed = true;
                _jammedUntil = now + _jamTime;
                _remark = true;
                DebugLog.Info($"{name} jammed: counts as heavy for {_jamTime} s", this);
            }
            _pressStart = now;
            _pressFrom = at;
        }
        _lastPressed = now;
    }

    // Not Awake: a script reload in edit mode enables it again without waking it, and what Awake found is gone.
    private void OnEnable() => _body = GetComponent<Rigidbody>();

    private void OnDisable() => Unmark();

    private void FixedUpdate() => MarkNow(Time.fixedTime);

    /// <summary>One physics step's marking at time `now`: settle, re-mark a shifted footprint, follow a shove, or change
    /// class as a jam begins or ends. Internal for the tests.</summary>
    internal void MarkNow(float now)
    {
        if (_jammed && now >= _jammedUntil)
        {
            _jammed = false;
            _remark = true;
            DebugLog.Info($"{name} is free again: light", this);
        }
        // Resting, marked as it rests: nothing to do until physics wakes it. A jam keeps it going here, or a crate that
        // fell asleep jammed would stay marked heavy for good.
        if (IsMarked && !_marks.Moving && !_jammed && !_remark && _body.IsSleeping()) return;

        List<Collider> colliders = SolidColliders();
        if (colliders.Count == 0)
        {
            // Every collider a trigger or switched off: there is no shape to mark. Asked every physics step, so it says
            // so once until a solid collider is back.
            Unmark();
            if (!_warnedNoCollider)
                Debug.LogWarning($"{name} has a GridObstacle but no solid collider (every one is a trigger or disabled), so it doesn't block routes: enemies plan straight through it.", this);
            _warnedNoCollider = true;
            return;
        }
        _warnedNoCollider = false;

        Bounds bounds = BoundsOf(colliders);
        if (IsMoving(bounds))
        {
            _restTimer = 0f;
            PathGrid grid = PathGrid.At(transform.position);
            if (grid == null || _jammed || !IsLightOn(grid))
                Unmark();   // heavy, jammed or off every grid: a moving prop marks nothing
            else if (_remark || !IsMarked || !_marks.Moving || grid != _grid || Shifted(bounds, grid.CellSize * 0.5f))
            {
                _remark = false;
                Unmark();
                MarkMoving(grid, bounds);
            }
            return;
        }

        if (IsMarked && !_marks.Moving)
        {
            // A slow shove or turn can creep under Rest Speed: re-mark once the footprint has shifted. Bounds follow
            // rotation as well as sliding, which position alone misses.
            if (_remark || Shifted(bounds, _grid.CellSize * 0.5f))
            {
                _remark = false;
                Unmark();
                Mark(bounds);
            }
            return;
        }

        // A shoved prop has slowed under Rest Speed: its moving marks go, and it settles as any prop does.
        Unmark();
        _restTimer += Time.fixedDeltaTime;
        // With a tolerance: a 100 Hz step is 0.009999993 s in float, so a 0.01 s settle would take two steps, not one.
        if (_restTimer >= _settleTime - SettleTolerance)
        {
            _remark = false;
            Mark(bounds);
        }
    }

    /// <summary>
    /// Marks it where it stands, as once it has settled: for asking the grid in edit mode, where no physics step runs to
    /// settle it. Whoever marks it so must Unmark it again.
    /// </summary>
    internal void MarkAtRest()
    {
        Unmark();
        List<Collider> colliders = SolidColliders();
        if (colliders.Count > 0) Mark(BoundsOf(colliders));
    }

    // Weighed at each mark, not watched: a prop re-weighed while resting changes class at its next mark.
    private bool IsLightOn(PathGrid grid) => _body.mass < grid.ShoveLimitKg;

    // Spinning in place is moving too: its corners sweep at angular speed times its reach, while its linear speed stays
    // near zero.
    private bool IsMoving(Bounds bounds)
    {
        if (_body.linearVelocity.sqrMagnitude > _restSpeed * _restSpeed) return true;
        float reach = new Vector2(bounds.extents.x, bounds.extents.z).magnitude;
        return _body.angularVelocity.magnitude * reach > _restSpeed;
    }

    private bool Shifted(Bounds bounds, float tolerance)
        => Mathf.Abs(bounds.min.x - _markedBounds.min.x) > tolerance
        || Mathf.Abs(bounds.min.z - _markedBounds.min.z) > tolerance
        || Mathf.Abs(bounds.max.x - _markedBounds.max.x) > tolerance
        || Mathf.Abs(bounds.max.z - _markedBounds.max.z) > tolerance;

    // Its solid colliders, read fresh each time rather than cached, so one added or switched off later still counts.
    private List<Collider> SolidColliders()
    {
        Footprint.SolidColliders(this, Colliders);
        return Colliders;
    }

    private static Bounds BoundsOf(List<Collider> colliders)
    {
        Bounds bounds = colliders[0].bounds;
        for (int i = 1; i < colliders.Count; i++) bounds.Encapsulate(colliders[i].bounds);
        return bounds;
    }

    private void Mark(Bounds bounds)
    {
        PathGrid grid = PathGrid.At(transform.position);
        if (grid == null)
        {
            // A resting prop asks every physics step, so this says it once until it's back on a grid.
            if (!_warnedOffGrid)
                Debug.LogWarning($"{name} has a GridObstacle but rests on no PathGrid (outside every grid's area or Height band), so it doesn't block routes: enemies plan straight through it.", this);
            _warnedOffGrid = true;
            return;
        }
        _warnedOffGrid = false;

        // Samples: the test points it covers, so a lane between it and a wall that misses every cell centre still opens
        // as tight cells. Core: the cells whose centre point it covers, the agent radius round it, as the bake gives
        // walls. Skin: the cells Prop Skin further out that aren't core, so a calm route keeps a visible gap.
        _marks.Clear();
        SkinScratch.Clear();
        SampleScratch.Clear();
        foreach (Collider collider in SolidColliders())
        {
            grid.CollectSamples(collider, SampleScratch);
            grid.CollectFootprint(collider, grid.PropSkin, SkinScratch);
            grid.CollectInside(collider, _marks.Solid);
        }
        CoreSet.Clear();
        foreach (KeyValuePair<int, uint> pair in SampleScratch)
        {
            _marks.SampleCells.Add(pair.Key);
            _marks.SampleMasks.Add(pair.Value);
            if ((pair.Value & (1u << PropLayer.CentreSample)) == 0) continue;
            _marks.Core.Add(pair.Key);
            CoreSet.Add(pair.Key);
        }
        foreach (int index in SkinScratch)
            if (CoreSet.Add(index)) _marks.Skin.Add(index);   // Add also drops a second collider's repeat

        // A jammed one marks heavy until its jam ends, which re-marks it.
        _marks.Heavy = _jammed || !IsLightOn(grid);
        grid.AddProp(_marks);
        _grid = grid;
        _markedBounds = bounds;
    }

    // A light prop on the move: its core only, as Forceful shove cost. It never blocks, so the route of the hunter
    // shoving it stays open behind it, and calm routes need nothing from it: they don't push.
    private void MarkMoving(PathGrid grid, Bounds bounds)
    {
        _marks.Clear();
        foreach (Collider collider in SolidColliders()) grid.CollectFootprint(collider, 0f, _marks.Core);
        _marks.Moving = true;
        grid.AddProp(_marks);
        _grid = grid;
        _markedBounds = bounds;
    }

    internal void Unmark()
    {
        if (!IsMarked) return;
        _grid.RemoveProp(_marks);
        _grid = null;
    }
}
