using UnityEngine;

/// <summary>
/// Marks something solid and fixed that stands in a room, such as a pillar, a counter or a vending machine, as an object
/// rather than a wall. Nothing else tells the two apart: both are plain static colliders. Enemies read it when Ruby goes
/// out of sight behind it (HidingPocket.IsObject): behind an object she hid, and they always hold her there, where round
/// a wall she may have run on. Loose props need no mark, their GridObstacle says it. Put it on the object that carries
/// the collider or on a parent of it. A fixture without the mark counts as a wall, and the hold's log names what hid her.
/// </summary>
[DisallowMultipleComponent]
public class Fixture : MonoBehaviour
{
}
