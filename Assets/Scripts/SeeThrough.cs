using UnityEngine;

/// <summary>
/// Marks a solid collider that sight passes through, such as a window: it still stops bodies, bullets and the path
/// grid, but an officer's sight ray (EnemyVision) carries on past it. Put it on the object that carries the collider;
/// the vision test reads it from the hit collider's own GameObject. Ruby needs nothing: what she sees is what the
/// camera shows, and the glass is clear.
/// </summary>
[DisallowMultipleComponent]
public class SeeThrough : MonoBehaviour
{
}
