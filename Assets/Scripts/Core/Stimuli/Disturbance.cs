using System.Collections.Generic;
using UnityEngine;

/// <summary>Where a thrown body was at one moment of its flight, and how fast it was going.</summary>
public readonly struct FlightPoint
{
    public readonly Vector3 Position;
    public readonly float Speed;
    public readonly float Time;

    public FlightPoint(Vector3 position, float speed, float time)
    {
        Position = position;
        Speed = speed;
        Time = time;
    }
}

/// <summary>
/// Remembers where a body was set moving from, so whoever sees it fly can trace it back to the
/// thrower. Stamping a body puts a carrier on its root and on every Rigidbody under it, so a thrown
/// officer's limbs carry the origin once they go live. The record sits on the root; bones read it
/// from there. A carrier that hits something fast passes the origin on to the other body (with the
/// original stamp time, so a knock-on's lifetime counts from the throw) and makes an Impact sound.
/// Carriers are added at runtime on the first stamp, and delete themselves when the record expires.
/// The root also keeps the path the body has just flown: enemies look a few times a second, and a hard throw crosses a
/// whole room between two looks.
/// </summary>
public class Disturbance : MonoBehaviour
{
    // How much of its path a body keeps. Longer than any enemy's time between two looks, which is all it is read for.
    private const float FlightKept = 0.5f;

    private static readonly List<Disturbance> Roots = new();
    private static bool _warnedNoRules;
    private static readonly HashSet<Component> WarnedRootless = new();   // characters already named

    private Disturbance _root;   // the carrier that holds the record; this one, for the root itself
    private Vector3 _origin;
    private float _stamped;      // Time.time of the stamp
    private int _throwId;        // which throw of Ruby's set it moving (NewThrow): knock-ons share it
    private static int _lastThrowId;
    private float _nextImpact;   // root only: the earliest the next impact sound may be made
    private bool _dying;         // cleared this frame; Destroy lands at its end
    private Rigidbody _body;
    private readonly List<FlightPoint> _flight = new();   // root only, oldest first

    /// <summary>
    /// A new throw: one hold on the chain (the grab to the release), or anything else that sets a body moving of its
    /// own. Everything it sets moving shares the id, so an enemy counts it once toward their distraction limit however
    /// often it thuds or is seen (spec 2026-12-11-count-a-throw-once). Never 0, which stands for no throw.
    /// </summary>
    public static int NewThrow() => ++_lastThrowId;

    /// <summary>
    /// Marks a body as set moving from an origin, now, by throw `throwId` (NewThrow). The chain restamps its host every
    /// step it holds it with the one id of that hold: a new id per stamp would make every step a new throw. Allocates only
    /// the first time.
    /// </summary>
    public static void Stamp(Rigidbody body, Vector3 origin, int throwId) => Stamp(body, origin, Time.time, throwId);

    private static void Stamp(Rigidbody body, Vector3 origin, float time, int throwId)
    {
        if (body == null) return;
        if (!body.TryGetComponent(out Disturbance root))
        {
            root = body.gameObject.AddComponent<Disturbance>();
            root._root = root;
            root._body = body;
            Roots.Add(root);
            foreach (Rigidbody bone in body.GetComponentsInChildren<Rigidbody>(true))
            {
                if (bone == body) continue;
                if (!bone.TryGetComponent(out Disturbance carrier)) carrier = bone.gameObject.AddComponent<Disturbance>();
                carrier._root = root;
            }
        }
        // A carrier that is a bone of another stamped body writes through to that body's root.
        if (root._root != null) root = root._root;
        root._origin = origin;
        root._stamped = time;
        root._throwId = throwId;
    }

    /// <summary>False when the body was never stamped, or its record has outlived Origin Lifetime.</summary>
    public static bool TryGetOrigin(Rigidbody body, out Vector3 origin) => TryGetOrigin(body, out origin, out _);

    /// <summary>As TryGetOrigin, with the throw that set it moving (0 when there is no live record).</summary>
    public static bool TryGetOrigin(Rigidbody body, out Vector3 origin, out int throwId)
    {
        origin = default;
        throwId = 0;
        if (body == null || !body.TryGetComponent(out Disturbance carrier)) return false;
        Disturbance root = carrier._root;
        if (root == null || root._dying || !HasRules()) return false;
        if (root.Expired(Stimuli.Rules)) return false;
        origin = root._origin;
        throwId = root._throwId;
        return true;
    }

    /// <summary>
    /// Forgets a character's record and removes its carriers, for when it is stood up. A character
    /// on its feet is sensed by sight, not as a moving object, and a stale record would make it
    /// thud at every wall it bumps while walking.
    /// </summary>
    public static void Clear(Transform root)
    {
        foreach (Disturbance carrier in root.GetComponentsInChildren<Disturbance>(true))
        {
            // Destroy waits for the end of the frame; until then the carrier must already be inert.
            carrier._dying = true;
            Destroy(carrier);
        }
    }

    // Who a knock-on stamps, or null for nobody.
    private static Rigidbody KnockOnTarget(Rigidbody other)
    {
        if (other == null || other.isKinematic) return null;
        IRagdollBody character = other.GetComponentInParent<IRagdollBody>();
        if (character == null) return other;   // a prop or a gun: stamped where it was hit

        // A character on its feet is never stamped: it is sensed by sight, and its authored
        // movement bumps walls at speeds that would sound like a thrown body (Ruby's walk is 15).
        if (!character.IsRagdolling) return null;
        // A ragdolling one is stamped as a whole, from its root, so every bone shares one record,
        // one impact cooldown and one expiry; stamped from a bone, that limb alone would be the root.
        // Without a root body there is nothing to stamp it from, and stamping the limb alone would
        // split the body's record, so nothing is stamped and the character is named once.
        if (character is Component component && component.TryGetComponent(out Rigidbody root)) return root;

        Component owner = character as Component;
        if (owner == null || WarnedRootless.Add(owner))
            Debug.LogWarning($"{(owner != null ? owner.name : "A character")}: its IRagdollBody has no Rigidbody on its own GameObject, so its knock-ons can't carry an origin.", owner);
        return null;
    }

    /// <summary>
    /// The path a thrown body has just flown, oldest first: where its centre of mass was at each physics step it went at
    /// Notice Speed or faster. Empty for one nobody threw.
    /// </summary>
    public static IReadOnlyList<FlightPoint> FlightOf(Rigidbody body) =>
        body != null && body.TryGetComponent(out Disturbance carrier) && carrier._root != null && !carrier._root._dying
            ? carrier._root._flight : (IReadOnlyList<FlightPoint>)System.Array.Empty<FlightPoint>();

    /// <summary>Fills `bodies` with every body that has just flown, wherever it is by now.</summary>
    public static void CollectFlown(List<Rigidbody> bodies)
    {
        bodies.Clear();
        foreach (Disturbance root in Roots)
            if (root != null && !root._dying && root._flight.Count > 0 && root._body != null) bodies.Add(root._body);
    }

    /// <summary>One physics step of a body's path. Only for the tests outside this class, which have no FixedUpdate.</summary>
    internal static void Track(Rigidbody body, float now)
    {
        if (body.TryGetComponent(out Disturbance carrier) && carrier._root != null) carrier._root.TrackFlight(now);
    }

    private void TrackFlight(float now)
    {
        int old = 0;
        while (old < _flight.Count && now - _flight[old].Time > FlightKept) old++;
        if (old > 0) _flight.RemoveRange(0, old);

        if (_body == null || Stimuli.Rules == null) return;
        float speed = _body.linearVelocity.magnitude;
        if (speed >= Stimuli.Rules.NoticeSpeed) _flight.Add(new FlightPoint(_body.worldCenterOfMass, speed, now));
    }

    private bool Expired(StimulusRules rules) => Time.time - _stamped > rules.OriginLifetime;

    private static bool HasRules()
    {
        if (Stimuli.Rules != null) return true;
        if (_warnedNoRules) return false;
        _warnedNoRules = true;
        Debug.LogWarning("Disturbance has no StimulusRules (the scene has no active Intel): thrown bodies don't pass their origin on and make no impact sounds.");
        return false;
    }

    private void FixedUpdate()
    {
        // A record whose root is gone has nothing to lead back to. With the rules cleared there is
        // no lifetime to judge by, so the carrier waits.
        if (_root == null) { Destroy(this); return; }
        StimulusRules rules = Stimuli.Rules;
        if (rules != null && _root.Expired(rules)) Destroy(this);
        else if (_root == this) TrackFlight(Time.time);
    }

    private void OnDestroy() => Roots.Remove(this);

    private void OnCollisionEnter(Collision collision)
    {
        if (_dying || _root == null || _root._dying || !HasRules()) return;
        StimulusRules rules = Stimuli.Rules;
        if (_root.Expired(rules)) return;

        float speed = VelocityUtil.ClosingSpeed(collision);
        if (speed < rules.NoticeSpeed) return;

        // A limb striking its own body is a tumble, not something that happened to the world.
        Rigidbody other = collision.rigidbody;
        if (other != null && other.transform.IsChildOf(_root.transform)) return;

        // Hand the origin on, with the throw's own time, to anything free to move. A body already
        // carrying a newer record keeps it.
        Rigidbody target = KnockOnTarget(other);
        if (target != null
            && !(target.TryGetComponent(out Disturbance carried) && carried._root != null && carried._root._stamped >= _root._stamped))
            Stamp(target, _root._origin, _root._stamped, _root._throwId);

        if (Time.time < _root._nextImpact) return;
        _root._nextImpact = Time.time + rules.ImpactCooldown;
        Vector3 at = collision.contactCount > 0 ? OffTheSurface(collision.GetContact(0)) : transform.position;
        Stimuli.Emit(new Stimulus(StimulusKind.Impact, at, _root._origin, rules.ImpactLoudness(speed), _root.transform, _root._throwId));
    }

    // How far an impact's point is moved off the surface it hit, toward the carrier's side. Half a metre clears
    // the wall's clearance-blocked cells for an Agent Radius up to about 0.5 m on 0.5 m cells; a much larger
    // radius would leave the point still on blocked cells, and this would need raising with it.
    private const float ImpactSurfaceOffset = 0.5f;
    // A contact normal counts as a wall's when its horizontal part is at least this share of its length. A floor
    // normal flattened to numerical noise would otherwise count, and push the point along whatever the noise said.
    private const float WallNormalShare = 0.5f;

    // A contact point lies on the surface hit, a wall's face, which belongs to neither side of it: on the
    // grid it is a blocked cell, and everything that needs open ground there (the sound's flood, a check's
    // walk, a search's area) took the open cell nearest the one asking. A crate striking an armory's outside
    // wall was checked from inside the armory by an enemy in it. Moved off the face toward the carrier, the
    // sound sits where the hit happened. The normal is turned to face the carrier whichever way Unity reports
    // it, and kept flat, so the point can't leave the floor's height band.
    private Vector3 OffTheSurface(ContactPoint contact)
    {
        Vector3 point = contact.point;
        Vector3 toCarrier = transform.position - point;
        toCarrier.y = 0f;
        Vector3 normal = contact.normal;
        float length = normal.magnitude;
        normal.y = 0f;

        float side = Vector3.Dot(normal, toCarrier);
        if (length > 0f && normal.magnitude >= WallNormalShare * length && Mathf.Abs(side) > 1e-6f)
            return point + normal.normalized * (Mathf.Sign(side) * ImpactSurfaceOffset);

        // A floor contact, or a carrier level with the face: back toward the carrier, but no farther than they are,
        // or the point overshot them and could land in a blocked cell beside a thin wall on their other side.
        float toCarrierLength = toCarrier.magnitude;
        if (toCarrierLength > 1e-6f)
            return point + toCarrier / toCarrierLength * Mathf.Min(ImpactSurfaceOffset, toCarrierLength);
        return point;   // nothing says which side: the point as it is
    }
}
