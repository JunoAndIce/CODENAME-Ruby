using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Every room's lighting prefab in Assets/Prefabs/Station is only a look: it must not change where anyone can walk, and
/// its lights must stop at the walls.
/// </summary>
public class StationLookTests
{
    private static GameObject[] Rooms()
    {
        GameObject[] rooms = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Station" })
            .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToArray();
        Assert.IsNotEmpty(rooms, "no lighting prefabs found");
        return rooms;
    }

    // A collider on a light strip or a floor plane is baked into the grid, and bodies, bullets and the whip catch on it.
    [Test]
    public void RoomLightingHasNoColliders()
    {
        foreach (GameObject room in Rooms())
            Assert.IsEmpty(room.GetComponentsInChildren<Collider>(true).Select(c => c.name), room.name);
    }

    // A light with no shadows shines through walls into the next room.
    [Test]
    public void RoomLightsCastShadows()
    {
        foreach (GameObject room in Rooms())
            Assert.IsEmpty(room.GetComponentsInChildren<Light>(true).Where(l => l.shadows == LightShadows.None).Select(l => l.name), room.name);
    }
}
