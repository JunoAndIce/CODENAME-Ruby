using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The saved pieces: finding them, and saving a selection as one.</summary>
public static class LevelPieces
{
    public const string Rooms = "Rooms", Patterns = "AI patterns", Damage = "Damage";
    /// <summary>The heading for what the room states are made of. They can be stamped by hand as well.</summary>
    public const string Sets = "Sets";
    /// <summary>The heading for pieces saved from a level, rather than shipped with the editor.</summary>
    public const string Yours = "Yours";
    /// <summary>The headings in the order the panel lists them.</summary>
    internal static readonly string[] Headings = { Rooms, Patterns, Damage, Sets, Yours };

    internal static string Folder = "Assets/Prefabs/Level/Pieces";

    /// <summary>Every piece in the project, by name. One moved to another folder is still found.</summary>
    public static IReadOnlyList<LevelPiece> All() => AssetDatabase.FindAssets($"t:{nameof(LevelPiece)}")
        .Select(guid => AssetDatabase.LoadAssetAtPath<LevelPiece>(AssetDatabase.GUIDToAssetPath(guid)))
        .Where(piece => piece != null).OrderBy(piece => piece.name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The piece of that name, or null. Case doesn't tell two apart, because it doesn't in their file names.</summary>
    public static LevelPiece Find(string name) =>
        All().FirstOrDefault(piece => string.Equals(piece.name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Saves a copied part as a piece, or returns null and says why not. Over a piece of the same name it needs `replace`,
    /// and then keeps that one's file and heading. A piece and a why as well means part of it was left out.
    /// </summary>
    public static LevelPiece Save(string name, string category, LevelClipboard clip, bool replace, out string why)
    {
        name = name?.Trim();
        why = clip.IsEmpty ? "Nothing that can be saved as a piece is selected."
            : string.IsNullOrEmpty(name) ? "A piece needs a name."
            : name.StartsWith(".") || name.EndsWith(".") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                ? $"\"{name}\" can't be a file's name, so it can't be a piece's. Leave out / \\ : * ? \" < > | and a dot at either end." : null;
        if (why != null) return null;

        LevelPiece piece = Find(name);
        if (piece != null && !replace)
        {
            why = $"There is a piece called \"{piece.name}\" already.";
            return null;
        }

        // Stamped on a wall that was there, a wall piece leaves only what it added selected, and that would replace the lot.
        if (piece != null && LevelStamping.IsWallPiece(piece.Content) && clip.Rooms.Count + clip.Walls.Count == 0)
        {
            why = $"\"{piece.name}\" is a change to a wall, and no wall is selected, so it would lose its own. Stamp it on open ground, change it there, and select all of it.";
            return null;
        }
        HashSet<(int x, int z, bool alongX)> walls = LevelGeometry.Segments(clip.Rooms, clip.Walls);
        LevelOpening bare = clip.Openings.Find(opening => LevelGeometry.FaultOf(opening, clip.Rooms, walls, new(), out _) == OpeningFault.NoWall);
        if (bare != null)
        {
            why = $"The {LevelProblems.Name(bare.Kind)} at {PoliceStationBuilder.Spot(PoliceStationBuilder.MiddleOf(bare))} is selected without the wall it is in. Select its room or wall as well.";
            return null;
        }

        if (piece == null)
        {
            string folder = $"{Folder}/{category}";
            PoliceStationBuilder.EnsureFolder(folder);
            piece = ScriptableObject.CreateInstance<LevelPiece>();
            piece.Category = category;
            piece.Content = LevelEdits.Clone(clip);
            AssetDatabase.CreateAsset(piece, $"{folder}/{name}.asset");
        }
        else
        {
            piece.Content = LevelEdits.Clone(clip);
            EditorUtility.SetDirty(piece);
        }
        // Only this asset: saving every asset would save the plan being worked on as well.
        AssetDatabase.SaveAssetIfDirty(piece);
        if (clip.MarkersLeftOut > 0) why = "Markers aren't part of a piece: a level has one of each.";
        return piece;
    }
}
