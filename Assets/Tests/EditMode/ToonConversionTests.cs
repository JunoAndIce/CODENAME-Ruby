using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The converter's mapping from a URP Lit material to Ruby/Toon: what carries across, how the shade colour is derived,
/// and which materials it refuses (already toon, transparent, not Lit), so a second run changes nothing.
/// </summary>
public class ToonConversionTests
{
    private readonly List<Object> _made = new();

    private Shader Toon => Shader.Find("Ruby/Toon");

    private Material Lit(Color color)
    {
        Material m = new(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", color);
        _made.Add(m);
        return m;
    }

    // Material colours round-trip through float storage, so compare within a hair rather than exactly.
    private static void AssertClose(Color expected, Color actual)
    {
        Assert.AreEqual(expected.r, actual.r, 1e-4f);
        Assert.AreEqual(expected.g, actual.g, 1e-4f);
        Assert.AreEqual(expected.b, actual.b, 1e-4f);
        Assert.AreEqual(expected.a, actual.a, 1e-4f);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in _made) Object.DestroyImmediate(o);
        _made.Clear();
    }

    [Test]
    public void ShadeColorIsDarkerAndRicher()
    {
        Color shade = ToonConversion.ShadeColorFor(new Color(0.8f, 0.4f, 0.4f, 1f));
        Color.RGBToHSV(shade, out float h, out float s, out float v);
        Assert.AreEqual(0f, h, 1e-3f);
        Assert.AreEqual(0.6f, s, 1e-3f);    // 0.5 × 1.2
        Assert.AreEqual(0.52f, v, 1e-3f);   // 0.8 × 0.65
        Assert.AreEqual(1f, shade.a);
    }

    [Test]
    public void SaturationClampsAtOne()
    {
        Color shade = ToonConversion.ShadeColorFor(Color.red);
        Color.RGBToHSV(shade, out _, out float s, out float v);
        Assert.AreEqual(1f, s, 1e-3f);
        Assert.AreEqual(0.65f, v, 1e-3f);
    }

    [Test]
    public void ConvertCarriesBaseAndDerivesShade()
    {
        Color color = new(0.3f, 0.6f, 0.9f, 1f);
        Material m = Lit(color);
        Texture2D tex = new(2, 2);
        _made.Add(tex);
        m.SetTexture("_BaseMap", tex);
        m.SetTextureScale("_BaseMap", new Vector2(2f, 3f));

        ToonConversion.Convert(m, Toon);

        Assert.AreEqual("Ruby/Toon", m.shader.name);
        AssertClose(color, m.GetColor("_BaseColor"));
        Assert.AreSame(tex, m.GetTexture("_BaseMap"));
        Assert.AreEqual(new Vector2(2f, 3f), m.GetTextureScale("_BaseMap"));
        AssertClose(ToonConversion.ShadeColorFor(color), m.GetColor("_ShadeColor"));
        Assert.IsFalse(m.IsKeywordEnabled("_NORMALMAP"));
    }

    [Test]
    public void NormalMapIsKeptButLeftOff()
    {
        Material m = Lit(Color.white);
        Texture2D normal = new(2, 2);
        _made.Add(normal);
        m.SetTexture("_BumpMap", normal);
        m.EnableKeyword("_NORMALMAP");

        ToonConversion.Convert(m, Toon);

        Assert.AreSame(normal, m.GetTexture("_NormalMap"));
        Assert.IsFalse(m.IsKeywordEnabled("_NORMALMAP"));
        Assert.AreEqual(0f, m.GetFloat("_UseNormalMap"));
    }

    [Test]
    public void OcclusionMapCarriesAndTurnsOn()
    {
        Material m = Lit(Color.white);
        Texture2D occlusion = new(2, 2);
        _made.Add(occlusion);
        m.SetTexture("_OcclusionMap", occlusion);

        ToonConversion.Convert(m, Toon);

        Assert.AreSame(occlusion, m.GetTexture("_OcclusionMap"));
        Assert.IsTrue(m.IsKeywordEnabled("_OCCLUSIONMAP"));
    }

    [Test]
    public void EmissionCarriedWhenLitHadItOn()
    {
        Material m = Lit(Color.white);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", new Color(2f, 1f, 0f, 1f));

        ToonConversion.Convert(m, Toon);

        AssertClose(new Color(2f, 1f, 0f, 1f), m.GetColor("_EmissionColor"));
    }

    [Test]
    public void EmissionOnlyCarriedWhenLitHadItOn()
    {
        Material m = Lit(Color.white);
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.white);

        ToonConversion.Convert(m, Toon);

        Color emission = m.GetColor("_EmissionColor");
        Assert.AreEqual(0f, emission.r + emission.g + emission.b);
    }

    [Test]
    public void JudgeSkipsToonTransparentAndNonLit()
    {
        Material toon = new(Toon);
        Material glass = Lit(Color.white);
        glass.SetFloat("_Surface", 1f);
        Material unlit = new(Shader.Find("Universal Render Pipeline/Unlit"));
        _made.Add(toon);
        _made.Add(unlit);

        Assert.AreEqual(ToonConversion.Verdict.AlreadyToon, ToonConversion.Judge(toon));
        Assert.AreEqual(ToonConversion.Verdict.Transparent, ToonConversion.Judge(glass));
        Assert.AreEqual(ToonConversion.Verdict.NotLit, ToonConversion.Judge(unlit));
        Assert.AreEqual(ToonConversion.Verdict.Convert, ToonConversion.Judge(Lit(Color.white)));
    }

    [Test]
    public void ConvertingTwiceIsJudgedAlreadyToon()
    {
        Material m = Lit(new Color(0.8f, 0.4f, 0.4f, 1f));
        ToonConversion.Convert(m, Toon);
        Color shade = m.GetColor("_ShadeColor");

        Assert.AreEqual(ToonConversion.Verdict.AlreadyToon, ToonConversion.Judge(m));
        Assert.AreEqual(shade, m.GetColor("_ShadeColor"));
    }
}
