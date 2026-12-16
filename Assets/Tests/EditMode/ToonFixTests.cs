using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Fixes from the toon branch's final review: the shader honours the renderer's SSAO feature, and the converter can
/// tell when a scene holds a model's embedded material directly, so it can refuse to extract rather than break it.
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
}
