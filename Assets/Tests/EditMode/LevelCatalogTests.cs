using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>What the catalog says about a prefab, which the palette's tooltips and the footprints on the floor come from.</summary>
public class LevelCatalogTests
{
    private readonly List<Object> _made = new();

    [TearDown]
    public void TearDown()
    {
        foreach (Object made in _made) Object.DestroyImmediate(made);
        _made.Clear();
    }

    private GameObject Box()
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(box);
        return box;
    }

    [Test]
    public void Describe_BoxWithoutCollider_IsDecor()
    {
        GameObject box = Box();
        Object.DestroyImmediate(box.GetComponent<Collider>());
        Assert.That(LevelCatalog.Describe(box).heft, Is.EqualTo(ItemHeft.Decor));
    }

    [Test]
    public void Describe_BoxWithRigidbody_IsLoose()
    {
        GameObject box = Box();
        box.AddComponent<Rigidbody>();
        Assert.That(LevelCatalog.Describe(box).heft, Is.EqualTo(ItemHeft.Loose));
    }

    [Test]
    public void Describe_RealCrate_NamesItsWeightClass()
    {
        GameObject crate = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Crate_Medium.prefab");
        Assert.That(LevelCatalog.Describe(crate), Is.EqualTo((ItemHeft.Loose, "Medium")));
    }

    [Test]
    public void Describe_ImmovableCrate_IsFixed()
    {
        GameObject crate = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Crate_Imm.prefab");
        Assert.That(LevelCatalog.Describe(crate), Is.EqualTo((ItemHeft.Fixed, "Immovable")));
    }

    [Test]
    public void Describe_BoxWithColliderOnly_IsFixed()
        => Assert.That(LevelCatalog.Describe(Box()).heft, Is.EqualTo(ItemHeft.Fixed));

    [Test]
    public void Find_UnknownId_ReturnsNull()
    {
        LevelCatalog catalog = ScriptableObject.CreateInstance<LevelCatalog>();
        _made.Add(catalog);
        catalog.Entries.Add(new CatalogEntry { Id = "crate", Name = "Medium Crate" });
        Assert.That(catalog.Find("sofa"), Is.Null);
        Assert.That(catalog.Find("crate").Name, Is.EqualTo("Medium Crate"));
    }

    [Test]
    public void Footprint_IsTheBoxAroundItsPivot()
    {
        // Off the origin and scaled, with a child off to one side: where the prefab stands must not matter, its shape must.
        GameObject box = Box();
        box.transform.position = new Vector3(10f, 0f, 0f);
        box.transform.localScale = new Vector3(2f, 1f, 1f);
        GameObject child = GameObject.CreatePrimitive(PrimitiveType.Cube);
        child.transform.SetParent(box.transform, false);
        child.transform.localPosition = new Vector3(1f, 0f, 0f);

        Bounds footprint = LevelCatalog.Footprint(box);
        Assert.That(footprint.min.x, Is.EqualTo(-1f).Within(0.001f));
        Assert.That(footprint.max.x, Is.EqualTo(3f).Within(0.001f));
        Assert.That(footprint.size.z, Is.EqualTo(1f).Within(0.001f));
    }
}
