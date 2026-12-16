using UnityEngine;

/// <summary>
/// The mapping from a URP Lit material to Ruby/Toon, kept apart from the menu that walks the project so it can be
/// tested on materials made in memory. Lit's own property names carry straight across where Toon shares them
/// (_BaseMap, _BaseColor, _EmissionColor, _EmissionMap, _OcclusionMap); Lit's normal map is _BumpMap and becomes
/// Toon's _NormalMap. Metallic, smoothness and specular are dropped: toon shading has no specular.
/// </summary>
public static class ToonConversion
{
    public const string ToonShaderName = "Ruby/Toon";
    public const string LitShaderName = "Universal Render Pipeline/Lit";

    // Shade is the base colour darker and richer, never greyer: a greyed shade is what makes cel shading read as dim
    // lighting instead of a painted tone.
    private const float ShadeValue = 0.65f;
    private const float ShadeSaturation = 1.2f;

    public enum Verdict
    {
        Convert,
        AlreadyToon,    // converted before: leaving it alone is what makes a second run change nothing
        Transparent,    // glass: transparent surfaces stay on Lit (and get no outline, since they write no depth)
        NotLit,         // anything not URP Lit (Unlit, Sprites, a stray Standard): its properties don't map, so it's reported
    }

    public static Color ShadeColorFor(Color baseColor)
    {
        Color.RGBToHSV(baseColor, out float h, out float s, out float v);
        Color shade = Color.HSVToRGB(h, Mathf.Min(1f, s * ShadeSaturation), v * ShadeValue);
        shade.a = baseColor.a;
        return shade;
    }

    public static Verdict Judge(Material material)
    {
        string shader = material.shader != null ? material.shader.name : "";
        if (shader == ToonShaderName) return Verdict.AlreadyToon;
        if (shader != LitShaderName) return Verdict.NotLit;
        if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f) return Verdict.Transparent;
        return Verdict.Convert;
    }

    /// <summary>Switches the material to `toon` in place, carrying what maps across.</summary>
    public static void Convert(Material material, Shader toon)
    {
        Texture baseMap = material.GetTexture("_BaseMap");
        Vector2 baseScale = material.GetTextureScale("_BaseMap");
        Vector2 baseOffset = material.GetTextureOffset("_BaseMap");
        Color baseColor = material.GetColor("_BaseColor");
        bool emissive = material.IsKeywordEnabled("_EMISSION");
        Color emission = material.GetColor("_EmissionColor");
        Texture emissionMap = material.GetTexture("_EmissionMap");
        Texture normalMap = material.GetTexture("_BumpMap");
        float normalScale = material.HasProperty("_BumpScale") ? material.GetFloat("_BumpScale") : 1f;
        Texture occlusionMap = material.GetTexture("_OcclusionMap");
        float occlusionStrength = material.HasProperty("_OcclusionStrength") ? material.GetFloat("_OcclusionStrength") : 1f;

        material.shader = toon;
        material.shaderKeywords = new string[0];   // Lit's keywords mean nothing to Toon, and a stale one would pick a wrong variant

        material.SetTexture("_BaseMap", baseMap);
        material.SetTextureScale("_BaseMap", baseScale);
        material.SetTextureOffset("_BaseMap", baseOffset);
        material.SetColor("_BaseColor", baseColor);
        material.SetColor("_ShadeColor", ShadeColorFor(baseColor));

        material.SetColor("_EmissionColor", emissive ? emission : Color.black);
        material.SetTexture("_EmissionMap", emissive ? emissionMap : null);

        // Kept so it can be turned on per material, but off: normal detail breaks flat bands into noise.
        material.SetTexture("_NormalMap", normalMap);
        material.SetFloat("_NormalScale", normalScale);
        material.SetFloat("_UseNormalMap", 0f);

        material.SetTexture("_OcclusionMap", occlusionMap);
        material.SetFloat("_OcclusionStrength", occlusionStrength);
        bool occluded = occlusionMap != null;
        material.SetFloat("_UseOcclusionMap", occluded ? 1f : 0f);
        if (occluded) material.EnableKeyword("_OCCLUSIONMAP");
    }

    /// <summary>Whether a scene or prefab's YAML holds a reference to the object with this local id in the asset with
    /// this guid, as Unity writes one ({fileID: id, guid: guid, type: n}). The ", guid" after the id keeps a shorter id
    /// that shares its digits from matching.</summary>
    public static bool HoldsReference(string yaml, long localId, string guid) =>
        yaml.Contains($"fileID: {localId}, guid: {guid}");
}
