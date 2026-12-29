using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// A TestFloor with officers, a stand-in for Ruby and an Intel on it, for tests that ask the game's sight, sound and
/// speech in edit mode, where no Awake or Start has run. The officers are the real prefab, so its eye height, cone and
/// capsule are the ones play uses.
/// </summary>
public sealed class AiFloor : IDisposable
{
    private readonly List<GameObject> _made = new();

    public TestFloor Floor { get; }

    public AiFloor(float size = 40f) => Floor = new TestFloor(size);

    /// <summary>An officer standing on the floor. Yaw 0 faces +z.</summary>
    public EnemyController Officer(float x, float z, float yaw)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/officer.prefab");
        Assert.IsNotNull(prefab, "the officer prefab has moved");
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        _made.Add(go);
        go.name = $"Officer ({x}, {z})";
        Stand(go.transform, x, z, Quaternion.Euler(0f, yaw, 0f));
        return go.GetComponentInChildren<EnemyController>();
    }

    /// <summary>Ruby's body as sight meets it: a capsule on a Rigidbody, her root a metre up.</summary>
    public Transform Ruby(float x, float z)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        _made.Add(go);
        go.name = "Ruby";
        go.AddComponent<Rigidbody>();
        Stand(go.transform, x, z, Quaternion.identity);
        return go.transform;
    }

    public Intel Intel(float speechRange)
    {
        var go = new GameObject("Test Intel");
        _made.Add(go);
        Intel intel = go.AddComponent<Intel>();
        var settings = new SerializedObject(intel);
        settings.FindProperty("_speechRange").floatValue = speechRange;
        settings.FindProperty("_stimulusRules").objectReferenceValue = AssetDatabase.LoadAssetAtPath<StimulusRules>("Assets/StimulusRules.asset");
        settings.ApplyModifiedPropertiesWithoutUndo();
        return intel;
    }

    // On its feet a centimetre up, as the level builder stands everyone.
    private void Stand(Transform body, float x, float z, Quaternion turn)
    {
        body.SetPositionAndRotation(Floor.At(x, z), turn);
        Physics.SyncTransforms();
        body.position += Vector3.up * (0.01f - body.GetComponentInChildren<CapsuleCollider>().bounds.min.y);
        Physics.SyncTransforms();
    }

    public void Dispose()
    {
        foreach (GameObject made in _made) if (made != null) Object.DestroyImmediate(made);
        Floor.Dispose();
    }
}
