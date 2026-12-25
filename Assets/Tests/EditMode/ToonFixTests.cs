using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Fixes after the toon branch: the shader honours the renderer's SSAO feature, the converter can tell when a scene
/// holds a model's embedded material directly, so it can refuse to extract rather than break it, and no character carries a rim.
/// </summary>
public class ToonFixTests
{
    // PC_Renderer runs Screen Space Ambient Occlusion. Without this variant every toon surface ignored it while the
    // pass still ran every frame.
    [Test]
    public void ToonShaderHasTheScreenSpaceOcclusionVariant()
    {
        Shader toon = Shader.Find(ToonConversion.ToonShaderName);
        Assert.IsNotNull(toon);
        Assert.IsTrue(toon.keywordSpace.FindKeyword("_SCREEN_SPACE_OCCLUSION").isValid);
    }

    // The station's ceiling panels are spot lights shaped by a cookie. Without this variant the shape is dropped with no
    // error, and every panel throws a round pool.
    [Test]
    public void ToonShaderHasTheLightCookieVariant()
    {
        Shader toon = Shader.Find(ToonConversion.ToonShaderName);
        Assert.IsNotNull(toon);
        Assert.IsTrue(toon.keywordSpace.FindKeyword("_LIGHT_COOKIES").isValid);
    }

    private const string Guid = "5624964347eb4f0419b6ad77a463b35b";

    // The way a scene's YAML stores a reference to a model's embedded material.
    private const string SceneLine = "  - {fileID: -7791486788655378091, guid: " + Guid + ", type: 3}";

    [Test]
    public void FindsAnEmbeddedMaterialReferenceInSceneText()
    {
        Assert.IsTrue(ToonConversion.HoldsReference(SceneLine, -7791486788655378091, Guid));
    }

    [Test]
    public void DoesNotMatchAnotherIdThatSharesItsDigits()
    {
        Assert.IsFalse(ToonConversion.HoldsReference(SceneLine, -779148678865537809, Guid));
        Assert.IsFalse(ToonConversion.HoldsReference(SceneLine, -7791486788655378091, "0000000000000000000000000000000a"));
    }

    // Seen from above, the bodies' hair, folds and pleats turn away from the camera almost everywhere, so a rim painted
    // white streaks across them that read as gloss and as white outlines. The ink lines already part them from the floor.
    [Test]
    public void CharactersCarryNoRim()
    {
        List<string> paths = new() { "Assets/Materials/Enemy.mat", "Assets/Materials/Player.mat" };
        paths.AddRange(UnityEditor.AssetDatabase.FindAssets("t:Material", new[] { "Assets/Models/School Girl" })
            .Select(UnityEditor.AssetDatabase.GUIDToAssetPath));
        int checkedMaterials = 0;
        foreach (string path in paths)
        {
            Material material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.IsNotNull(material, path);
            if (material.shader.name != ToonConversion.ToonShaderName) continue;
            Assert.AreEqual(0f, material.GetFloat("_RimWidth"), path);
            checkedMaterials++;
        }
        Assert.GreaterOrEqual(checkedMaterials, 5, "expected Enemy, Player and Ruby's three toon materials");
    }
}
