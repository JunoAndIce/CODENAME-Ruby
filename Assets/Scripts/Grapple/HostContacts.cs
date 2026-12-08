using UnityEngine;

/// <summary>
/// Added to a host for its tether's life: remembers the first wall-like thing it touched since the tether last asked,
/// so a spin can tell a real hit from the floor. Wall-like means a contact facing sideways; floors face up, so a
/// tumbling box catching its corners on the floor never counts. Her body is ignored: a parked host passes through her.
/// </summary>
internal sealed class HostContacts : MonoBehaviour
{
    // A contact whose normal stands further from horizontal than this (as its vertical part) is a floor or ceiling.
    private const float SideNormalLimit = 0.5f;

    private Rigidbody _player;
    private Collider _wall;

    internal void IgnoreBody(Rigidbody player) => _player = player;

    /// <summary>One contact on the host. What OnCollisionStay calls; internal for the tests.</summary>
    internal void Record(Vector3 normal, Collider other)
    {
        if (_wall != null || other == null || Mathf.Abs(normal.y) > SideNormalLimit) return;
        if (_player != null && other.attachedRigidbody == _player) return;
        _wall = other;
    }

    /// <summary>The wall-like collider touched since the last call, or null; clears it.</summary>
    internal Collider TakeWall()
    {
        Collider wall = _wall;
        _wall = null;
        return wall;
    }

    private void OnCollisionEnter(Collision collision) => RecordAll(collision);
    private void OnCollisionStay(Collision collision) => RecordAll(collision);

    private void RecordAll(Collision collision)
    {
        for (int i = 0; i < collision.contactCount && _wall == null; i++)
            Record(collision.GetContact(i).normal, collision.collider);
    }
}
