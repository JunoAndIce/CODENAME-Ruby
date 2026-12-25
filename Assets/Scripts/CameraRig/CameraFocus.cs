using UnityEngine;

/// <summary>
/// The top-down camera rig. A point follows the target, leaning toward where it aims, and the camera hangs above
/// that point. This one script places both itself and the camera in LateUpdate: split over two scripts, which moves
/// first would be undefined.
///
/// Peeking leans further toward the aim and zooms out. Both leans scale with the aim's distance, so a cursor held
/// near the target keeps the view on it. How far the view may lean is derived from the camera every frame and never
/// serialized, so no zoom or aspect can push the target off screen.
///
/// The camera must be orthographic and looking straight down: there, height changes nothing on screen, so zoom is
/// the orthographic Size and the camera's height only has to clear the level.
/// </summary>
public class CameraFocus : MonoBehaviour
{
    [Tooltip("What the camera follows: any component implementing ICameraTarget. Empty = the first one in the scene.")]
    [SerializeField] private MonoBehaviour _target;
    [SerializeField] private Camera _camera;

    [Header("Lead")]
    [Tooltip("How far the view leans toward the aim in normal play, as a fraction of the aim's distance.")]
    [SerializeField, Range(0f, 1f)] private float _leadFraction = 0.15f;
    [Tooltip("How far the view leans toward the aim while peeking, as a fraction of the aim's distance. A cursor near the target barely moves the view; one at the screen's edge reaches the frame's edge.")]
    [SerializeField, Range(0f, 1f)] private float _peekFraction = 0.5f;
    [Tooltip("Follow smoothing in normal play, roughly the seconds the view takes to catch up.")]
    [SerializeField, Min(0f)] private float _damping = 0.15f;
    [Tooltip("Follow smoothing while peeking. Lower than Damping, so a peek throws the view out fast.")]
    [SerializeField, Min(0f)] private float _peekDamping = 0.08f;

    [Header("Zoom")]
    [Tooltip("How far the view zooms out while peeking: the camera's authored orthographic Size is multiplied by this.")]
    [SerializeField, Min(1f)] private float _peekZoom = 1.27f;
    [Tooltip("Smoothing of the zoom in and out.")]
    [SerializeField, Min(0f)] private float _zoomDamping = 0.1f;

    [Header("Framing")]
    [Tooltip("How far in from the screen's edge the target is always kept, as a fraction of half the screen.")]
    [SerializeField, Range(0f, 0.5f)] private float _playerMargin = 0.151f;

    // A target that moves further than this in one frame was teleported: the view snaps there rather than gliding
    // across everything in between. Far beyond anything a character covers in a frame.
    private const float TeleportDistance = 5f;
    // How far above the follow point the camera hangs. Orthographic, so it only has to clear the tallest wall and
    // stay inside the far clip plane.
    private const float CameraHeight = 15f;

    private ICameraTarget _follow;
    private Vector3 _followVelocity;
    private Vector3 _lastTargetPosition;
    private float _zoom;
    private float _zoomVelocity;
    // The orthographic Size authored on the camera: what normal play shows. Zoom multiplies it.
    private float _baseOrthoSize;

    private void Awake()
    {
        ICameraTarget target = _target as ICameraTarget ?? FindTarget();
        Camera view = _camera != null ? _camera : Camera.main;
        string missing = target == null ? "an ICameraTarget in the scene"
            : view == null ? "a camera (set Camera, or tag one MainCamera)"
            : !view.orthographic ? $"an orthographic camera ({view.name} is perspective)"
            : null;
        if (missing != null)
        {
            Debug.LogError($"{name}: CameraFocus needs {missing}, so the camera rig is disabled.", this);
            enabled = false;
            return;
        }
        Bind(target, view);
    }

    /// <summary>Starts following `target` with `view`, placed on it at once. What Awake does with what it found.</summary>
    internal void Bind(ICameraTarget target, Camera view)
    {
        _follow = target;
        _camera = view;
        _baseOrthoSize = view.orthographicSize;
        _zoom = 1f;
        _followVelocity = Vector3.zero;
        _zoomVelocity = 0f;
        transform.position = target.Position;
        _lastTargetPosition = target.Position;
        PlaceCamera(_baseOrthoSize);
    }

    private void OnValidate()
    {
        if (_target != null && _target is not ICameraTarget)
        {
            Debug.LogWarning($"{_target.name}'s {_target.GetType().Name} isn't an ICameraTarget, so it was cleared from {name}'s Target.", this);
            _target = null;
        }
        if (_peekFraction < _leadFraction)
            Debug.LogWarning($"{name}: Peek Fraction ({_peekFraction}) is below Lead Fraction ({_leadFraction}), so peeking pulls the view in instead of out.", this);
    }

    private static ICameraTarget FindTarget()
    {
        foreach (MonoBehaviour behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
            if (behaviour is ICameraTarget target) return target;
        return null;
    }

    private void LateUpdate() => Follow(Time.deltaTime);

    /// <summary>One frame of following: zoom, lean and placement. LateUpdate's whole work, callable from tests.</summary>
    internal void Follow(float deltaTime)
    {
        bool peeking = _follow.WantsPeek;
        _zoom = Mathf.SmoothDamp(_zoom, peeking ? _peekZoom : 1f, ref _zoomVelocity, _zoomDamping, Mathf.Infinity, deltaTime);
        float size = _baseOrthoSize * _zoom;

        Vector3 toAim = _follow.AimPoint - _follow.Position;
        toAim.y = 0f;
        ScreenAxes(out Vector3 right, out Vector3 up);
        Vector3 lead = ClampToFrame(toAim * (peeking ? _peekFraction : _leadFraction), right, up, LeadLimits(size, _camera.aspect, _playerMargin));
        Vector3 goal = _follow.Position + lead;

        if ((_follow.Position - _lastTargetPosition).sqrMagnitude > TeleportDistance * TeleportDistance)
        {
            transform.position = goal;
            _followVelocity = Vector3.zero;
        }
        else
        {
            transform.position = Vector3.SmoothDamp(transform.position, goal, ref _followVelocity, peeking ? _peekDamping : _damping, Mathf.Infinity, deltaTime);
        }
        _lastTargetPosition = _follow.Position;

        PlaceCamera(size);
    }

    private void PlaceCamera(float size)
    {
        _camera.transform.position = transform.position + Vector3.up * CameraHeight;
        _camera.orthographicSize = size;
    }

    /// <summary>
    /// How far the view may lean along screen right (x) and up (y): half the visible floor each way (`halfHeight` is
    /// the orthographic Size), less the margin.
    /// A rectangle, not a radius: one radius would have to be the smaller half and cut the sideways reach short.
    /// </summary>
    internal static Vector2 LeadLimits(float halfHeight, float aspect, float playerMargin)
    {
        float keep = 1f - playerMargin;
        return new Vector2(halfHeight * aspect * keep, halfHeight * keep);
    }

    /// <summary>A lead kept inside the frame, clamped along screen right and up separately.</summary>
    internal static Vector3 ClampToFrame(Vector3 lead, Vector3 right, Vector3 up, Vector2 limits)
    {
        float x = Mathf.Clamp(Vector3.Dot(lead, right), -limits.x, limits.x);
        float y = Mathf.Clamp(Vector3.Dot(lead, up), -limits.y, limits.y);
        return right * x + up * y;
    }

    // The screen's right and up laid flat on the floor, read from the camera rather than assumed to be world X and Z,
    // so a camera turned about its view axis still frames correctly.
    private void ScreenAxes(out Vector3 right, out Vector3 up)
    {
        right = Vector3.ProjectOnPlane(_camera.transform.right, Vector3.up).normalized;
        up = Vector3.ProjectOnPlane(_camera.transform.up, Vector3.up).normalized;
    }

    private void OnDrawGizmosSelected()
    {
        // Before Awake (edit mode) the target is only the serialized reference.
        ICameraTarget target = _follow ?? _target as ICameraTarget;
        Camera view = _camera != null ? _camera : Camera.main;
        if (target == null || view == null) return;

        Gizmos.color = Color.green;
        Gizmos.DrawLine(target.Position, transform.position);
        Gizmos.DrawWireSphere(transform.position, 0.3f);

        // The furthest the view can lean: a rectangle round the target.
        Vector3 right = Vector3.ProjectOnPlane(view.transform.right, Vector3.up).normalized;
        Vector3 up = Vector3.ProjectOnPlane(view.transform.up, Vector3.up).normalized;
        Vector2 limits = LeadLimits(view.orthographicSize, view.aspect, _playerMargin);
        Vector3 c = target.Position;
        Vector3 a = c + right * limits.x + up * limits.y, b = c - right * limits.x + up * limits.y;
        Vector3 d = c - right * limits.x - up * limits.y, e = c + right * limits.x - up * limits.y;
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(a, b);
        Gizmos.DrawLine(b, d);
        Gizmos.DrawLine(d, e);
        Gizmos.DrawLine(e, a);
    }
}
