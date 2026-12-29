using UnityEngine;

/// <summary>
/// A saved part of a level, to stamp into any plan. Its name is the asset's. A stamp is a copy: changing the piece changes
/// nothing already stamped.
/// </summary>
public sealed class LevelPiece : ScriptableObject
{
    [Tooltip("The heading it is listed under in the Level panel.")]
    public string Category;
    public LevelClipboard Content = new();
}
