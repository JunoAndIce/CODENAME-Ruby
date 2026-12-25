#ifndef RUBY_TOON_INPUT_INCLUDED
#define RUBY_TOON_INPUT_INCLUDED

// The toon material's properties, shared by every pass. One CBUFFER, identical in each pass, is what keeps Ruby/Toon
// SRP-Batcher compatible: a pass that declares a different per-material layout breaks batching for the whole shader.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
TEXTURE2D(_EmissionMap);    SAMPLER(sampler_EmissionMap);
TEXTURE2D(_NormalMap);      SAMPLER(sampler_NormalMap);
TEXTURE2D(_OcclusionMap);   SAMPLER(sampler_OcclusionMap);

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half4 _ShadeColor;
    half _ShadeThreshold;
    half _ShadeSoftness;
    half _MidThreshold;
    half4 _RimColor;
    half _RimWidth;
    half4 _EmissionColor;
    half _NormalScale;
    half _OcclusionStrength;
    half _Cutoff;   // unused (no alpha test); URP's shared shadow and depth passes name it under _ALPHATEST_ON
CBUFFER_END

#endif
