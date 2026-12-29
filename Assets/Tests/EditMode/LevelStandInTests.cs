using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The simple shapes that stand in for things nobody has modelled yet, as the catalog holds them: the size, weight and
/// height that a level is laid out by, which the finished models will have to keep.
/// </summary>
public class LevelStandInTests
{
    public enum Sort { Low, Tall, Tiny, Small, Medium, Decor }

    private static readonly (string id, float x, float y, float z, Sort kind)[] Table =
    {
        ("stanchion", 2f, 1f, 0.15f, Sort.Tiny),
        ("gatepanel", 0.2f, 1.1f, 1.4f, Sort.Low),
        ("lockers", 1.5f, 2f, 0.5f, Sort.Tall),
        ("shelving", 2f, 2f, 0.5f, Sort.Tall),
        ("rack", 2f, 2f, 0.4f, Sort.Tall),
        ("cabinet", 0.5f, 1.3f, 0.6f, Sort.Medium),
        ("officechair", 0.6f, 1f, 0.6f, Sort.Tiny),
        ("plasticchair", 0.5f, 0.8f, 0.5f, Sort.Tiny),
        ("worktable", 1.8f, 0.75f, 0.75f, Sort.Medium),
        ("bunk", 2f, 0.5f, 0.8f, Sort.Low),
        ("toilet", 0.4f, 0.5f, 0.7f, Sort.Low),
        ("sink", 0.6f, 0.9f, 0.5f, Sort.Low),
        ("kitchenette", 2f, 0.9f, 0.6f, Sort.Low),
        ("fridge", 0.6f, 0.9f, 0.6f, Sort.Small),
        ("bin", 0.4f, 0.6f, 0.4f, Sort.Tiny),
        ("evidencebox", 0.5f, 0.35f, 0.4f, Sort.Tiny),
        ("board", 2.4f, 1.2f, 0.1f, Sort.Decor),
        ("stairs", 2.5f, 2f, 3.5f, Sort.Tall),
        ("liftdoors", 2f, 2.2f, 0.15f, Sort.Decor),
        ("rubble_s", 1.5f, 0.8f, 1.2f, Sort.Low),
        ("rubble_l", 3f, 2.2f, 2f, Sort.Tall),
        ("debris", 1.5f, 0.12f, 1.5f, Sort.Decor),
        ("shards", 1.2f, 0.02f, 0.8f, Sort.Decor),
        ("crack", 2f, 0.005f, 0.6f, Sort.Decor),
        ("stain", 1.2f, 0.005f, 1.2f, Sort.Decor),
        ("mug", 0.17f, 0.16f, 0.13f, Sort.Decor),
        ("mugs", 0.4f, 0.16f, 0.32f, Sort.Decor),
        ("kettle", 0.36f, 0.3f, 0.24f, Sort.Decor),
        ("hotplate", 0.55f, 0.1f, 0.32f, Sort.Decor),
        ("microwave", 0.55f, 0.32f, 0.4f, Sort.Decor),
        ("monitor", 0.65f, 0.5f, 0.26f, Sort.Decor),
        ("cables", 2f, 0.005f, 0.86f, Sort.Decor),
        ("bedroll", 1.9f, 0.28f, 0.7f, Sort.Decor),
        ("barricade", 2f, 1.1f, 0.5f, Sort.Low),
        ("ceilingpanel", 1.2f, 0.13f, 0.6f, Sort.Decor),
        ("falllight", 1.35f, 0.13f, 0.49f, Sort.Decor),
        ("worklamp", 0.5f, 1.5f, 0.5f, Sort.Tiny),
        ("ceilinglight", 1.4f, 0.06f, 0.14f, Sort.Decor),
    };

    private static readonly string[] Ids = Table.Select(row => row.id).ToArray();
    private static readonly string[] Fixed = Table.Where(row => row.kind is Sort.Low or Sort.Tall).Select(row => row.id).ToArray();
    private static readonly string[] Loose = Table.Where(row => row.kind is Sort.Tiny or Sort.Small or Sort.Medium).Select(row => row.id).ToArray();
    // Glass is see-through everywhere in this game, which the toon shader isn't.
    private static readonly string[] HaveGlass = { "gatepanel", "shards" };
    private static readonly string[] Lights = { "worklamp", "ceilinglight" };
    private static readonly string[] GoOnFurniture = { "mug", "mugs", "kettle", "hotplate", "microwave", "monitor" };
    private const float CeilingLightHeight = 3f;

    private static LevelCatalog Catalog => AssetDatabase.LoadAssetAtPath<LevelCatalog>("Assets/Prefabs/Level/LevelCatalog.asset");

    private static GameObject Prefab(string id)
    {
        CatalogEntry entry = Catalog.Find(id);
        Assert.IsNotNull(entry, $"the catalog has no {id}");
        Assert.IsTrue(entry.Prefab != null, $"{id} has no prefab");
        return entry.Prefab;
    }

    private static (string id, float x, float y, float z, Sort kind) Row(string id) => Table.Single(row => row.id == id);

    [TestCaseSource(nameof(Ids))]
    public void StandIn_HasOneColliderOnItsRoot_OrNoneIfDecor(string id)
    {
        GameObject prefab = Prefab(id);
        Collider[] colliders = prefab.GetComponentsInChildren<Collider>(true);
        Assert.That(colliders.Length, Is.EqualTo(Row(id).kind == Sort.Decor ? 0 : 1));
        if (colliders.Length > 0) Assert.That(colliders[0].gameObject, Is.SameAs(prefab));
    }

    [TestCaseSource(nameof(Ids))]
    public void StandIn_IsTheSizeTheCatalogSays(string id)
    {
        (_, float x, float y, float z, Sort kind) = Row(id);
        GameObject prefab = Prefab(id);
        Bounds drawn = LevelCatalog.Footprint(prefab);
        Assert.That(drawn.size.x, Is.EqualTo(x).Within(0.05f), "wide");
        Assert.That(drawn.size.y, Is.EqualTo(y).Within(0.05f), "high");
        Assert.That(drawn.size.z, Is.EqualTo(z).Within(0.05f), "deep");
        Assert.That(new Vector2(drawn.center.x, drawn.center.z).magnitude, Is.LessThan(0.03f), "stands on its pivot");
        Assert.That(drawn.min.y, Is.EqualTo(id switch { "board" => 1f, "ceilinglight" => CeilingLightHeight, _ => 0f }).Within(0.02f), "its lowest point");
        if (kind == Sort.Decor) return;
        // A body stops where it looks as if it should.
        BoxCollider box = prefab.GetComponent<BoxCollider>();
        Assert.That(Vector3.Distance(box.size, new Vector3(x, y, z)), Is.LessThan(0.01f));
    }

    // Squashed to no height at all, a surface has no direction to face: its pixels come out broken, and bloom spreads one of
    // them into a white flash across the screen.
    [TestCaseSource(nameof(Ids))]
    public void StandIn_HasNothingSquashedFlat(string id) =>
        Assert.That(Prefab(id).GetComponentsInChildren<Renderer>(true).Where(r => LevelDamageTests.IsSquashed(r)).Select(r => r.name), Is.Empty);

    [TestCaseSource(nameof(Fixed))]
    public void StandIn_TallOnesHideRuby_LowOnesDoNot(string id)
    {
        using var floor = new AiFloor();
        (_, _, _, float depth, Sort kind) = Row(id);
        GameObject thing = Object.Instantiate(Prefab(id), floor.Floor.At(0f, 0f), Quaternion.identity);
        try
        {
            EnemyController officer = floor.Officer(0f, depth / 2f + 6f, 180f);
            Transform ruby = floor.Ruby(0f, -depth / 2f - 1f);
            Physics.SyncTransforms();
            Collider hides = new EnemyVision(officer).WhatHides(ruby.position, ruby);
            if (kind == Sort.Tall) Assert.That(hides != null && hides.gameObject == thing, "it should hide her");
            else Assert.That(hides, Is.Null);
            Assert.IsNotNull(thing.GetComponent<Fixture>(), "enemies tell it from a wall by this");
        }
        finally { Object.DestroyImmediate(thing); }
    }

    [TestCaseSource(nameof(Loose))]
    public void StandIn_LooseOnesCanBeGrabbed(string id)
    {
        GameObject prefab = Prefab(id);
        Assert.That(LevelCatalog.Describe(prefab), Is.EqualTo((ItemHeft.Loose, Row(id).kind.ToString())));
        Assert.IsNotNull(prefab.GetComponent<GrappleNode>());
        Assert.IsNotNull(prefab.GetComponent<GridObstacle>());
    }

    [TestCaseSource(nameof(Ids))]
    public void StandIn_WearsOnlyToonMaterials(string id)
    {
        foreach (Renderer drawn in Prefab(id).GetComponentsInChildren<Renderer>(true))
        {
            Assert.IsTrue(drawn.sharedMaterial != null, $"{drawn.name} has no material");
            Assert.IsTrue(AssetDatabase.Contains(drawn.sharedMaterial), $"{drawn.name}'s material was never saved");
            if (drawn.sharedMaterial.name == "WindowGlass" && HaveGlass.Contains(id)) continue;
            Assert.That(drawn.sharedMaterial.shader.name, Is.EqualTo("Ruby/Toon"), drawn.name);
        }
    }

    [TestCase("crack")]
    [TestCase("stain")]
    [TestCase("cables")]
    public void StandIn_FlatDecorIsUnderACentimetre(string id) =>
        Assert.That(LevelCatalog.Footprint(Prefab(id)).max.y, Is.LessThan(0.01f));

    // Red is Ruby's and the danger's, and nothing lying about may look like either.
    [TestCaseSource(nameof(Ids))]
    public void StandIn_IsNotRed(string id)
    {
        IEnumerable<Color> colours = Prefab(id).GetComponentsInChildren<Renderer>(true).SelectMany(drawn => new[] { drawn.sharedMaterial.GetColor("_BaseColor"), drawn.sharedMaterial.HasColor("_EmissionColor") ? drawn.sharedMaterial.GetColor("_EmissionColor") : Color.black })
            .Concat(Prefab(id).GetComponentsInChildren<Light>(true).Select(light => light.color));
        foreach (Color colour in colours) Assert.That(colour.r, Is.LessThanOrEqualTo(1.6f * Mathf.Max(colour.g, colour.b) + 0.01f), colour.ToString());
    }

    // The shadow atlas is shared by every light on screen, and past what it holds they all go blurred at once.
    [TestCaseSource(nameof(Lights))]
    public void Light_CastsShadowsAtTheLowTier(string id)
    {
        Light light = Prefab(id).GetComponentsInChildren<Light>(true).Single();
        Assert.AreEqual(LightType.Spot, light.type);
        Assert.AreNotEqual(LightShadows.None, light.shadows);
        Assert.AreEqual(UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow, light.GetComponent<UniversalAdditionalLightData>().additionalLightsShadowResolutionTier);
        Assert.That(light.color.b, Is.GreaterThanOrEqualTo(light.color.r), "a cool white");
    }

    [Test]
    public void Light_WorkLampReachesSixMetres_AndTheCeilingLightHasACookie()
    {
        Assert.AreEqual(6f, Prefab("worklamp").GetComponentInChildren<Light>(true).range);
        Texture cookie = Prefab("ceilinglight").GetComponentInChildren<Light>(true).cookie;
        Assert.That(cookie != null && cookie.name == "PanelShort", "it lights the floor in the shape of a panel");
    }

    [TestCaseSource(nameof(GoOnFurniture))]
    public void Small_StandsOnThings(string id) => Assert.IsTrue(Catalog.Find(id) is { StandsOnThings: true });

    // Someone may have changed a made prefab by hand, and only Remake All may write over that.
    [Test]
    public void MakeMissing_LeavesMadePrefabsAlone()
    {
        LevelCatalog catalog = Object.Instantiate(Catalog);
        try
        {
            string bin = AssetDatabase.GetAssetPath(Prefab("bin")), arch = AssetDatabase.GetAssetPath(Prefab("scanner"));
            byte[] binWas = File.ReadAllBytes(bin), archWas = File.ReadAllBytes(arch);
            int entries = catalog.Entries.Count;
            catalog.Entries.RemoveAll(entry => entry.Id == "bin");

            Assert.AreEqual(1, PoliceStationBuilder.FillCatalog(catalog, remake: false), "only the row that was gone");
            Assert.AreEqual(entries, catalog.Entries.Count);
            Assert.That(AssetDatabase.GetAssetPath(catalog.Find("bin").Prefab), Is.EqualTo(bin));
            Assert.That(File.ReadAllBytes(bin), Is.EqualTo(binWas));
            Assert.That(File.ReadAllBytes(arch), Is.EqualTo(archWas));
            Assert.AreEqual(0, PoliceStationBuilder.FillCatalog(catalog, remake: false), "nothing is missing now");
        }
        finally { Object.DestroyImmediate(catalog); }
    }
}
