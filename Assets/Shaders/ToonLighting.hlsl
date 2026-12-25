#ifndef RUBY_TOON_LIGHTING_INCLUDED
#define RUBY_TOON_LIGHTING_INCLUDED

// Toon lighting for Ruby/Toon's forward pass. The look (after Zenless Zone Zero) is flat bands and a tinted shade colour,
// never a smooth falloff to black, so:
//   - each light's N·L, times its shadow, goes through a narrow smoothstep (the band), not used as a gradient;
//   - the main light mixes the shade colour and the lit colour by that band, then the pair is lit by the main light
//     plus ambient, so a surface turned away from the sun is a mid-toned tint of itself, not dark;
//   - additional lights add only the side facing them, with falloff across their range stepped into three, so a room light makes a
//     clean-edged pool on the floor rather than a soft blotch.
// The camera and sun both look straight down, so tops sit fully lit and sides in shade; most of the look from above is
// the band edge on bodies and props, and the outline pass.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// Distance falloff steps for additional lights.
#define RUBY_TOON_FALLOFF_STEPS 3.0

half ToonBand(half ndotl, half threshold, half softness)
{
    return smoothstep(threshold - softness, threshold + softness, ndotl);
}

// Lit/shade mix for one light's N·L (already times its shadow). With the mid band on, a third level sits halfway.
half ToonRamp(half ndotl)
{
    half band = ToonBand(ndotl, _ShadeThreshold, _ShadeSoftness);
    #if defined(_MIDBAND_ON)
        band = 0.5 * band + 0.5 * ToonBand(ndotl, _MidThreshold, _ShadeSoftness);
    #endif
    return band;
}

half StepFalloff(half attenuation)
{
    return ceil(saturate(attenuation) * RUBY_TOON_FALLOFF_STEPS) / RUBY_TOON_FALLOFF_STEPS;
}

// An additional light lights whatever faces it at all; the main light's shade threshold would end a room light's pool
// on the floor wherever the light's angle got shallow, not at its range.
#define RUBY_TOON_FACING_THRESHOLD 0.05

// A room light's shadow is cut where half the light is blocked, which is the caster's own outline. Cut at the facing
// threshold instead, a soft shadow counted as lit wherever a sliver of light got round it, and thin things (legs, an
// arm, a chain) lost theirs. The softness is the width of the cut, enough that the edge doesn't alias.
#define RUBY_TOON_SHADOW_THRESHOLD 0.5
#define RUBY_TOON_SHADOW_SOFTNESS 0.12

// Falloff from 1 at the light to 0 at its range, so the three steps make rings across the whole pool. URP's own
// distanceAttenuation is inverse-square, already under a third a few metres out, which stepped to one flat disc.
// Directional additional lights have no range (attenuation.x is 0) and come out at 1.
half RangeFalloff(uint lightIndex, float3 positionWS, Light light)
{
    #if USE_CLUSTER_LIGHT_LOOP
        int index = lightIndex;
    #else
        int index = GetPerObjectLightIndex(lightIndex);
    #endif
    #if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
        float4 position = _AdditionalLightsBuffer[index].position;
        half4 attenuation = _AdditionalLightsBuffer[index].attenuation;
    #else
        float4 position = _AdditionalLightsPosition[index];
        half4 attenuation = _AdditionalLightsAttenuation[index];
    #endif
    float3 toLight = position.xyz - positionWS * position.w;
    float distanceSqr = max(dot(toLight, toLight), HALF_MIN);
    half range = saturate(1.0h - half(distanceSqr * float(attenuation.x)));
    // A spot's cone is the part of URP's attenuation the distance term doesn't explain.
    half spot = light.distanceAttenuation / max(DistanceAttenuation(distanceSqr, attenuation.xy), HALF_MIN);
    return range * saturate(spot);
}

half3 ToonAdditionalLight(uint lightIndex, float3 positionWS, Light light, half3 normalWS, half3 albedo)
{
    half facing = ToonBand(saturate(dot(normalWS, light.direction)), RUBY_TOON_FACING_THRESHOLD, _ShadeSoftness);
    half unshadowed = ToonBand(light.shadowAttenuation, RUBY_TOON_SHADOW_THRESHOLD, RUBY_TOON_SHADOW_SOFTNESS);
    return albedo * light.color * StepFalloff(RangeFalloff(lightIndex, positionWS, light)) * facing * unshadowed;
}

// albedo and shadeAlbedo already carry the base map. occlusion only darkens the shade side: the lit side stays clean.
half3 ToonShade(InputData inputData, half3 albedo, half3 shadeAlbedo, half occlusion)
{
    half3 normalWS = inputData.normalWS;
    half4 shadowMask = CalculateShadowMask(inputData);
    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, shadowMask);

    shadeAlbedo *= occlusion;
    half mainNdotL = saturate(dot(normalWS, mainLight.direction)) * mainLight.shadowAttenuation;
    half3 ambient = SampleSH(normalWS);
    // SSAO as URP's own Lit applies it: fully on the ambient, and on the main light only by the feature's Direct
    // Lighting Strength, so contact shadows ground props without flattening the bands. 1 when SSAO is off.
    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
    half3 color = lerp(shadeAlbedo, albedo, ToonRamp(mainNdotL))
        * (mainLight.color * ao.directAmbientOcclusion + ambient * ao.indirectAmbientOcclusion);

    #if defined(_ADDITIONAL_LIGHTS)
        uint pixelLightCount = GetAdditionalLightsCount();
        #if USE_CLUSTER_LIGHT_LOOP
            [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
            {
                CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
                color += ToonAdditionalLight(lightIndex, inputData.positionWS, light, normalWS, albedo);
            }
        #endif
        LIGHT_LOOP_BEGIN(pixelLightCount)
            Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
            color += ToonAdditionalLight(lightIndex, inputData.positionWS, light, normalWS, albedo);
        LIGHT_LOOP_END
    #endif

    // A thin rim round the silhouette, for reading bodies from above. Off when _RimWidth is 0.
    half rim = 1.0h - saturate(dot(normalWS, inputData.viewDirectionWS));
    half rimMask = _RimWidth > 0.0h ? ToonBand(rim, 1.0h - _RimWidth, _ShadeSoftness) : 0.0h;
    color += _RimColor.rgb * _RimColor.a * rimMask;

    return color;
}

#endif
