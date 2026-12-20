using System;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Ruby and one host on a rope, far from the origin, stepped by hand: FixedUpdate doesn't run in edit mode. Gravity is
/// off on both, so the tests are flat; friction and tipping are play-checked. Physics is stepped by the script for the
/// rig's life and handed back on Dispose.
/// </summary>
public sealed class TetherRig : IDisposable
{
    public const float Dt = 0.02f;
    public const float RubyKg = 60f;
    private static readonly Vector3 Origin = new(8000f, 1f, 8000f);
    /// <summary>The spin's tuning off the old Red prefab.</summary>
    public static readonly SpinTuning Spin = new(32f, 40f, 40f, 0.7f, 0.25f, 2500f, 0.7f, 6.5f, 0.4f);

    private readonly SimulationMode _simulationMode;
    private readonly GameObject _rubyObject;
    private readonly GameObject _hostObject;

    public Rigidbody Ruby { get; }
    /// <summary>Null for a static node.</summary>
    public Rigidbody Host { get; }
    public GrappleNode Node { get; }
    public Tether Tether { get; }
    /// <summary>The velocity she walks at, cut each step by the tether's walk limit.</summary>
    public Vector3 RubyWalk { get; set; }

    /// <summary>
    /// Ruby at the origin and a 1 m box of `hostKg` `distance` metres along +x, hooked on its top with a rope of
    /// `length` (its distance when not given). With `staticNode` the node stands alone at that point, on no body.
    /// `prepareHost` adds to the host before its node binds, so a component it adds (an IGrabbable) is found.
    /// </summary>
    public TetherRig(float hostKg, float distance, float? length = null, bool staticNode = false,
                     float minChainLength = 1f, float maxChainLength = 9f, Action<GameObject> prepareHost = null)
    {
        _simulationMode = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        // A setup that throws never reaches Dispose: left in Script mode, physics stops stepping in Play.
        try
        {
            _rubyObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            _rubyObject.name = "Rig Ruby";
            _rubyObject.transform.position = Origin;
            _rubyObject.transform.localScale = new Vector3(0.7f, 1f, 0.7f);
            Ruby = _rubyObject.AddComponent<Rigidbody>();
            Ruby.mass = RubyKg;
            Ruby.useGravity = false;
            Ruby.constraints = RigidbodyConstraints.FreezeRotation;

            Vector3 at = Origin + Vector3.right * distance;
            if (staticNode)
            {
                _hostObject = new GameObject("Rig static node");
                _hostObject.transform.position = at;
            }
            else
            {
                _hostObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _hostObject.name = "Rig host";
                _hostObject.transform.position = at;
                Host = _hostObject.AddComponent<Rigidbody>();
                Host.mass = hostKg;
                Host.useGravity = false;
            }
            prepareHost?.Invoke(_hostObject);
            Node = _hostObject.AddComponent<GrappleNode>();
            Node.Bind();
            Physics.SyncTransforms();

            Tether = new Tether(Ruby, Node, length ?? distance, minChainLength, maxChainLength, Spin);
        }
        catch
        {
            Release();
            throw;
        }
    }

    /// <summary>Moves Ruby by `offset` at once, as a teleport or a shove would.</summary>
    public void MoveRuby(Vector3 offset)
    {
        Ruby.position += offset;
        _rubyObject.transform.position = Ruby.position;
        Physics.SyncTransforms();
    }

    /// <summary>Flat distance from her centre of mass to the anchor.</summary>
    public float Distance
    {
        get
        {
            Vector3 d = Node.AnchorPoint - Ruby.worldCenterOfMass;
            d.y = 0f;
            return d.magnitude;
        }
    }

    /// <summary>`steps` physics steps: solve, walk her as the limit allows, simulate.</summary>
    public void Step(int steps = 1)
    {
        for (int i = 0; i < steps; i++)
        {
            WalkLimit limit = Tether.Solve(Dt);
            Ruby.linearVelocity = limit.Apply(RubyWalk);
            Physics.Simulate(Dt);
        }
    }

    public void Dispose()
    {
        Tether.Dispose();
        Release();
    }

    private void Release()
    {
        if (_hostObject != null) Object.DestroyImmediate(_hostObject);
        if (_rubyObject != null) Object.DestroyImmediate(_rubyObject);
        Physics.simulationMode = _simulationMode;
    }
}
