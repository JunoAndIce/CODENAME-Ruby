using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The one object in a scene that the level editor owns: the groups under it are built from the level's plan and built
/// again when the plan changes. The game reads nothing here.
/// </summary>
public sealed class LevelRoot : MonoBehaviour
{
    // Saved with the scene, so a scene that fell behind its plan (an undo, a reload) is noticed whenever it is next open.
    // Less than any plan's first revision, so a root that never held a build never passes for up to date.
    [Tooltip("The plan's revision this was built from. The level editor writes it.")]
    [SerializeField] private int _builtRevision = -1;

    [SerializeField, HideInInspector] private Rect _builtArea;
    // Saved too: after a reload nothing else tells a built crate from one that somebody dropped in beside it.
    [SerializeField, HideInInspector] private List<Transform> _built = new();

    public int BuiltRevision => _builtRevision;
    /// <summary>The plan's bounds (m) the floor was last built to.</summary>
    public Rect BuiltArea => _builtArea;
    /// <summary>What the level editor made here. A prefab instance is in it as its root alone.</summary>
    public IReadOnlyList<Transform> Built => _built;

    /// <summary>Records a build. For the level editor.</summary>
    public void SetBuilt(int revision, Rect area, List<Transform> built)
    {
        _builtRevision = revision;
        _builtArea = area;
        _built = built;
    }
}
