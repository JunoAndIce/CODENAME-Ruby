using UnityEngine;

/// <summary>
/// The one object in a scene that the level editor owns: everything under it is built from the level's plan and built again
/// when the plan changes. The game reads nothing here.
/// </summary>
public sealed class LevelRoot : MonoBehaviour
{
    // Saved with the scene, so a scene that fell behind its plan (an undo, a reload) is noticed whenever it is next open.
    // Less than any plan's first revision, so a root that never held a build never passes for up to date.
    [Tooltip("The plan's revision this was built from. The level editor writes it.")]
    [SerializeField] private int _builtRevision = -1;

    public int BuiltRevision => _builtRevision;
}
