using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hurts its body when something hits it fast enough, by the shared ImpactRules. Each body in a hit
/// carries its own, so both sides of a hit are hurt; walls and props, which have none, only deal.
/// Once per contact (OnCollisionEnter): a body pinned against a wall isn't hurt every step, but
/// each fresh bounce is a new hit. The Health may sit on a parent, so each bone of a ragdoll hurts
/// the character it belongs to. Two bodies set harmless to each other (SetHarmless: Ruby and what's
/// on her chain) don't hurt each other at all.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class ImpactDamage : MonoBehaviour
{
    [SerializeField] private ImpactRules _rules;

    // Pairs whose hits on each other don't count, by root: anything under one meeting anything
    // under the other. Few at a time (one per chain), so a list.
    private static readonly List<(Transform, Transform)> Harmless = new();

    private Rigidbody _body;
    private Health _health;
    private IKnockdown _knockdown;

    /// <summary>
    /// While set, hits between anything under `a` and anything under `b` do nothing, either way: no
    /// damage, no knockdown. The chain sets it between Ruby and what it holds, so nothing on her own
    /// chain ever hurts her (a host reeled in fast, or one slipping out of her spin into her). The
    /// bodies still collide.
    /// </summary>
    public static void SetHarmless(Transform a, Transform b, bool harmless)
    {
        Harmless.RemoveAll(pair => pair.Item1 == null || pair.Item2 == null
                                   || pair.Item1 == a && pair.Item2 == b || pair.Item1 == b && pair.Item2 == a);
        if (harmless && a != null && b != null) Harmless.Add((a, b));
    }

    private bool HarmlessTo(Transform other)
    {
        foreach ((Transform a, Transform b) in Harmless)
        {
            if (a == null || b == null) continue;
            if (transform.IsChildOf(a) && other.IsChildOf(b) || transform.IsChildOf(b) && other.IsChildOf(a)) return true;
        }
        return false;
    }

    private void Awake()
    {
        _body = GetComponent<Rigidbody>();
        _health = GetComponentInParent<Health>();
        _knockdown = GetComponentInParent<IKnockdown>();

        if (_rules == null)
        {
            Debug.LogError($"{name}: ImpactDamage has no Impact Rules — it takes no impact damage.", this);
            enabled = false;
        }
        if (_health == null)
        {
            Debug.LogError($"{name}: ImpactDamage needs a Health on this object or a parent — it takes no impact damage.", this);
            enabled = false;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!enabled || _health.IsDead) return;

        float speed = VelocityUtil.ClosingSpeed(collision);
        if (speed < _rules.KnockdownSpeed) return;

        // One part of a body striking another, an arm against the chest as it falls, isn't a hit.
        Rigidbody other = collision.rigidbody;
        if (other != null && other.GetComponentInParent<Health>() == _health) return;
        if (HarmlessTo(collision.collider.transform)) return;

        // Hitting something fixed, you hit it with your own weight.
        float hitterMass = other != null && !other.isKinematic ? other.mass : _body.mass;
        float damage = _rules.Damage(speed, hitterMass);

        DebugLog.Info($"{name} hit by {collision.collider.name} at {speed:0.0} m/s: {damage:0.0} damage.", this);
        _health.ApplyDamage(damage);
        // Whoever watches them die goes to where the killing thing came from, and only the thing knows that:
        // a character on their feet isn't stamped by a hit (Disturbance), and they aren't limp until a frame later.
        // The killing is part of the throw that did it, so it carries that throw's id: one throw, counted once.
        if (_health.IsDead && other != null && Disturbance.TryGetOrigin(other, out Vector3 origin, out int throwId))
            Disturbance.Stamp(_health.GetComponent<Rigidbody>(), origin, throwId);
        _knockdown?.KnockDown();
    }
}
