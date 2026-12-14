using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// A floor of its own for one test: a PathGrid and static walls, destroyed again on Dispose. The test runner runs edit-mode
/// tests in an untitled scene of its own and puts the open scene back after, so nothing here touches the level. It still
/// stands far from the origin: edit mode runs every loaded scene in one physics scene, and a level's walls must never be
/// baked into it.
/// </summary>
public sealed class TestFloor : IDisposable
{
    public static readonly Vector3 Origin = new(5000f, 0f, 5000f);
    private const float WallHeight = 3f;   // above the agents' band (Floor Clearance to Agent Height, 2 m by default)

    private readonly List<GameObject> _made = new();

    public PathGrid Grid { get; }

    /// <summary>A square floor size metres across, centred on Origin.</summary>
    public TestFloor(float size = 20f, float cellSize = 0.5f, float agentRadius = 0.3f)
    {
        var go = new GameObject("Test PathGrid");
        _made.Add(go);
        go.transform.position = Origin;
        Grid = go.AddComponent<PathGrid>();
        var settings = new SerializedObject(Grid);
        settings.FindProperty("_size").vector2Value = new Vector2(size, size);
        settings.FindProperty("_cellSize").floatValue = cellSize;
        settings.FindProperty("_agentRadius").floatValue = agentRadius;
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>A point on the floor, x and z metres from its centre.</summary>
    public Vector3 At(float x, float z) => Origin + new Vector3(x, 0f, z);

    /// <summary>A static box (no Rigidbody) standing on the floor, centred x and z metres from its centre.</summary>
    public void Wall(float x, float z, float sizeX, float sizeZ)
    {
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(wall);
        wall.transform.position = At(x, z) + Vector3.up * (WallHeight * 0.5f);
        wall.transform.localScale = new Vector3(sizeX, WallHeight, sizeZ);
    }

    /// <summary>Bakes the grid after the walls are placed, as Start does in play.</summary>
    public void Bake() => Grid.Bake();

    public bool IsWalkableAt(float x, float z) => Grid.WorldToCell(At(x, z), out Vector2Int cell) && Grid.IsWalkable(cell);

    public void Dispose()
    {
        foreach (GameObject go in _made)
            if (go != null) Object.DestroyImmediate(go);
        _made.Clear();
    }
}
