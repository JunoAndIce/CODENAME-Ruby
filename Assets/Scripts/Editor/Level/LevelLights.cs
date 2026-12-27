using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Which of a scene's lights the game can have on screen together, and whether their shadows fit. They share one texture,
/// and when it is full Unity halves every shadow on it, so one lamp too many coarsens the whole screen at once.
/// </summary>
internal static class LevelLights
{
    // The most floor the game's camera can show (m): its size with Ruby peeking, on a screen of 16 by 9.
    private static readonly Vector2 Screen = new Vector2(16f / 9f, 1f) * (2f * 8.5f * 1.27f);

    internal readonly struct Shadowed
    {
        public readonly Light Light;
        /// <summary>What it takes of the shadow texture, in texels.</summary>
        public readonly long Texels;
        /// <summary>The floor it can reach, walls or not: Unity counts a light as seen by that alone.</summary>
        public readonly Rect Reach;

        public Shadowed(Light light, UniversalRenderPipelineAsset settings)
        {
            Light = light;
            long side = Resolution(light, settings);
            // A point light is drawn once for every side of a cube.
            Texels = side * side * (light.type == LightType.Point ? 6 : 1);
            Vector3 at = light.transform.position;
            Reach = Rect.MinMaxRect(at.x - Towards(light, Vector3.left), at.z - Towards(light, Vector3.back), at.x + Towards(light, Vector3.right), at.z + Towards(light, Vector3.forward));
        }
    }

    /// <summary>Every light of the scene that is on and casts shadows, the main sun apart: that one has a texture of its own.</summary>
    public static List<Shadowed> In(UnityEngine.SceneManagement.Scene scene, UniversalRenderPipelineAsset settings) =>
        scene.GetRootGameObjects().SelectMany(top => top.GetComponentsInChildren<Light>())
            .Where(light => light.isActiveAndEnabled && light.type is LightType.Spot or LightType.Point && light.shadows != LightShadows.None && light.shadowStrength > 0f)
            .Select(light => new Shadowed(light, settings)).ToList();

    /// <summary>The lights on the one screen that asks the most of the shadow texture.</summary>
    public static List<Shadowed> Worst(List<Shadowed> lights)
    {
        (long most, Vector2 low) = (0, Vector2.zero);
        // A screen can always be moved up and right until it is about to lose a light, so only those places need looking at.
        foreach (float x in lights.Select(light => light.Reach.xMax).Distinct())
            foreach (float z in lights.Select(light => light.Reach.yMax).Distinct())
            {
                long texels = 0;
                foreach (Shadowed light in lights) if (IsOn(light, new Vector2(x, z))) texels += light.Texels;
                if (texels > most) (most, low) = (texels, new Vector2(x, z));
            }
        return lights.FindAll(light => IsOn(light, low));
    }

    private static bool IsOn(in Shadowed light, Vector2 low) =>
        light.Reach.xMax >= low.x && light.Reach.yMax >= low.y && light.Reach.xMin <= low.x + Screen.x && light.Reach.yMin <= low.y + Screen.y;

    // How far a light gets in a direction: all its range where its cone holds that direction, and less the further off it points.
    private static float Towards(Light light, Vector3 way)
    {
        float off = light.type == LightType.Point ? 0f : Mathf.Max(0f, Vector3.Angle(light.transform.forward, way) - light.spotAngle * 0.5f);
        return light.range * Mathf.Max(0f, Mathf.Cos(off * Mathf.Deg2Rad));
    }

    // As Unity chooses it, down to a light that was never given a tier having the highest.
    private static int Resolution(Light light, UniversalRenderPipelineAsset settings)
    {
        int tier = light.TryGetComponent(out UniversalAdditionalLightData data) ? data.additionalLightsShadowResolutionTier
            : UniversalAdditionalLightData.AdditionalLightsShadowDefaultResolutionTier;
        if (tier == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierCustom) return (int)light.shadowResolution;
        return tier == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow ? settings.additionalLightsShadowResolutionTierLow
            : tier == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierMedium ? settings.additionalLightsShadowResolutionTierMedium
            : settings.additionalLightsShadowResolutionTierHigh;
    }
}
