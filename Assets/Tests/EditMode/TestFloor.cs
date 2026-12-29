using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// A floor of its own for one test: a PathGrid, static walls and props, destroyed again on Dispose. The grid joins
/// PathGrid.All as its OnEnable does in play (edit mode doesn't call it), so props can find it, and leaves on Dispose. The test runner runs edit-mode
/// tests in an untitled scene of its own and puts the open scene back after, so nothing here touches a level. It still
/// stands far from the origin: edit mode runs every loaded scene in one physics scene, and a level's walls must never be
/// baked into it.
/// </summary>
public sealed class TestFloor : IDisposable
{
    public static readonly Vector3 Origin = new(5000f, 0f, 5000f);
    private const float WallHeight = 3f;   // above the agents' band (Floor Clearance to Agent Height, 2 m by default)

    private readonly List<GameObject> _made = new();

    public PathGrid Grid { get; }

    /// <summary>A square floor `size` metres across, centred on Origin.</summary>
    public TestFloor(float size = 20f, float cellSize = 0.25f, float agentRadius = 0.35f)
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
        PathGrid.All.Add(Grid);
    }

    /// <summary>Makes the floor `size` metres across round the same centre. It answers so from the next Bake.</summary>
    public void Resize(float size)
    {
        var settings = new SerializedObject(Grid);
        settings.FindProperty("_size").vector2Value = new Vector2(size, size);
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>A point on the floor, x and z metres from its centre.</summary>
    public Vector3 At(float x, float z) => Origin + new Vector3(x, 0f, z);

    /// <summary>The cell under the point x and z metres from the floor's centre. Fails the test when it's off the grid.</summary>
    public Vector2Int CellAt(float x, float z)
    {
        Assert.IsTrue(Grid.WorldToCell(At(x, z), out Vector2Int cell), $"({x}, {z}) is off the test floor");
        return cell;
    }

    /// <summary>A static box (no Rigidbody) standing on the floor, centred x and z metres from its centre.</summary>
    public void Wall(float x, float z, float sizeX, float sizeZ) => Block(x, z, sizeX, sizeZ, 0f, WallHeight);

    /// <summary>A static box from `bottom` to `top` metres above the floor: a wall from 0, or a shelf in the air.</summary>
    public void Block(float x, float z, float sizeX, float sizeZ, float bottom, float top)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(block);
        block.transform.position = At(x, z) + Vector3.up * ((bottom + top) * 0.5f);
        block.transform.localScale = new Vector3(sizeX, top - bottom, sizeZ);
    }

    /// <summary>A cube of side `size` on a Rigidbody, standing on the floor: kinematic bakes as a wall, dynamic doesn't.</summary>
    public void Crate(float x, float z, float size, bool kinematic)
    {
        GameObject crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(crate);
        crate.transform.position = At(x, z) + Vector3.up * (size * 0.5f);
        crate.transform.localScale = Vector3.one * size;
        crate.AddComponent<Rigidbody>().isKinematic = kinematic;
    }

    /// <summary>
    /// A dynamic box of the given footprint, height and mass standing on the floor, carrying a GridObstacle. Physics is
    /// synced so the obstacle's colliders read where it stands at once.
    /// </summary>
    public GridObstacle Prop(float x, float z, float sizeX, float sizeZ, float massKg, float height = 1f)
    {
        GameObject prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(prop);
        prop.name = $"Test prop ({x}, {z})";
        prop.transform.position = At(x, z) + Vector3.up * (height * 0.5f);
        prop.transform.localScale = new Vector3(sizeX, height, sizeZ);
        prop.AddComponent<Rigidbody>().mass = massKg;
        var obstacle = prop.AddComponent<GridObstacle>();
        Physics.SyncTransforms();
        return obstacle;
    }

    /// <summary>Bakes the grid after the walls are placed, as Start does in play.</summary>
    public void Bake() => Grid.Bake();

    /// <summary>A room of one rectangle, centred x and z metres from the floor's centre. No walls.</summary>
    public Room AddRoom(float x, float z, float sizeX, float sizeZ)
    {
        var go = new GameObject("Test Room");
        _made.Add(go);
        go.transform.position = At(x, z);
        Room room = go.AddComponent<Room>();
        var settings = new SerializedObject(room);
        SerializedProperty rects = settings.FindProperty("_rects");
        rects.arraySize = 1;
        SerializedProperty rect = rects.GetArrayElementAtIndex(0);
        rect.FindPropertyRelative("Offset").vector3Value = Vector3.zero;
        rect.FindPropertyRelative("Size").vector2Value = new Vector2(sizeX, sizeZ);
        settings.ApplyModifiedPropertiesWithoutUndo();
        return room;
    }

    /// <summary>
    /// A 6 by 6 m room centred on the floor's centre, walled on all four edges, with a 1.5 m doorway in the middle of its
    /// south wall. The open floor south of the doorway is the corridor. Baked; the room is destroyed on Dispose.
    /// </summary>
    public Room RoomWithCorridor()
    {
        Room room = AddRoom(0f, 0f, 6f, 6f);

        const float thick = 0.3f, span = 6f + thick, door = 1.5f;
        float side = (span - door) * 0.5f;             // each south wall piece, either side of the doorway
        Wall(0f, 3f, span, thick);
        Wall(3f, 0f, thick, span);
        Wall(-3f, 0f, thick, span);
        Wall(-(door + side) * 0.5f, -3f, side, thick);
        Wall((door + side) * 0.5f, -3f, side, thick);
        Bake();
        return room;
    }

    /// <summary>Whether the cell at x, z metres from the floor's centre is walkable under the Careful rule.</summary>
    public bool IsWalkableAt(float x, float z) => Grid.WorldToCell(At(x, z), out Vector2Int cell) && Grid.IsWalkable(cell, PropRule.Careful);

    public void Dispose()
    {
        PathGrid.All.Remove(Grid);
        // Newest first, so props unmark (OnDisable) while their grid still stands.
        for (int i = _made.Count - 1; i >= 0; i--)
            if (_made[i] != null) Object.DestroyImmediate(_made[i]);
        _made.Clear();
    }
}
