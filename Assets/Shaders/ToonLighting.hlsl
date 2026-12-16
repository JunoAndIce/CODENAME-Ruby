#ifndef RUBY_TOON_LIGHTING_INCLUDED
#define RUBY_TOON_LIGHTING_INCLUDED

// Toon lighting for Ruby/Toon's forward pass. The look (after Zenless Zone Zero) is flat bands and a tinted shade colour,
// never a smooth falloff to black, so:
//   - each light's N·L, times its shadow, goes through a narrow smoothstep (the band), not used as a gradient;
//   - the main light mixes the shade colour and the lit colour by that band, then the pair is lit by the main light
//     plus ambient, so a surface turned away from the sun is a mid-toned tint of itself, not dark;
//   - additional lights add only their lit side, with distance falloff stepped into three, so a room light makes a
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

half3 ToonAdditionalLight(Light light, half3 normalWS, half3 albedo)
{
    half ndotl = saturate(dot(normalWS, light.direction)) * light.shadowAttenuation;
    return albedo * light.color * StepFalloff(light.distanceAttenuation) * ToonRamp(ndotl);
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
    half3 color = lerp(shadeAlbedo, albedo, ToonRamp(mainNdotL)) * (mainLight.color + ambient);

    #if defined(_ADDITIONAL_LIGHTS)
        uint pixelLightCount = GetAdditionalLightsCount();
        #if USE_CLUSTER_LIGHT_LOOP
            [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
            {
                CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
                color += ToonAdditionalLight(light, normalWS, albedo);
            }
        #endif
        LIGHT_LOOP_BEGIN(pixelLightCount)
            Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
            color += ToonAdditionalLight(light, normalWS, albedo);
        LIGHT_LOOP_END
    #endif

    // A thin rim round the silhouette, for reading bodies from above. Off when _RimWidth is 0.
    half rim = 1.0h - saturate(dot(normalWS, inputData.viewDirectionWS));
    half rimMask = _RimWidth > 0.0h ? ToonBand(rim, 1.0h - _RimWidth, _ShadeSoftness) : 0.0h;
    color += _RimColor.rgb * _RimColor.a * rimMask;

    return color;
}

#endif
