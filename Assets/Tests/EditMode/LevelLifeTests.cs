using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>The things that make a room look used, as a level builds them.</summary>
public class LevelLifeTests : LevelFixture
{
    [Test]
    public void CeilingLight_HangsWhereItsPrefabDoes()
    {
        CatalogEntry shipped = AssetDatabase.LoadAssetAtPath<LevelCatalog>("Assets/Prefabs/Level/LevelCatalog.asset").Find("ceilinglight");
        Assert.IsNotNull(shipped, "the catalog has no ceiling light");
        Catalog.Entries.Add(shipped);
        Room(0, 0, 24, 24, "Office");
        LevelEdits.AddItem(Plan, "ceilinglight", At(3f, 3f), 0f);
        Rebuild();
        Transform built = Built("Ceiling Light 1");
        Assert.That(built.GetComponentsInChildren<Renderer>().Min(drawn => drawn.bounds.min.y), Is.EqualTo(3f).Within(0.05f));
        Light light = built.GetComponentInChildren<Light>();
        Assert.That(light.transform.position.y, Is.InRange(2.8f, 3.2f));
        Assert.That(light.transform.forward.y, Is.LessThan(-0.8f), "it lights the floor");
    }
}
