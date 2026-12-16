// Ink lines for the toon look, drawn over the opaque scene by ToonOutlineFeature. An edge is where depth jumps (a wall
// top against the floor, a body against the ground) or where the surface turns sharply (a crate's corner). The ink is
// the scene's own colour darkened, never black, so a line on a crimson crate reads as deep crimson.
// The feature sets every property below from its own fields each frame; the material only carries the shader.
Shader "Hidden/Ruby/ToonOutline"
{
    Properties
    {
        _Thickness ("Thickness (px at 1080p)", Float) = 1.5
        _DepthThreshold ("Depth Threshold (m)", Float) = 0.1
        _NormalThreshold ("Normal Threshold (cos)", Float) = 0.866
        _InkStrength ("Ink Strength", Range(0, 1)) = 0.75
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "ToonOutline"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            float _Thickness;
            float _DepthThreshold;
            float _NormalThreshold; // cosine of the angle, so a smaller dot is a sharper turn
            float _InkStrength;

            // Eye depth in metres for either projection. The game camera is orthographic, where the depth buffer is
            // already linear between the near and far planes.
            float EyeDepth(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                if (unity_OrthoParams.w > 0.5)
                {
                    #if UNITY_REVERSED_Z
                    raw = 1.0 - raw;
                    #endif
                    return lerp(_ProjectionParams.y, _ProjectionParams.z, raw);
                }
                return LinearEyeDepth(raw, _ZBufferParams);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 scene = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv, 0);

                // Thickness is in pixels at 1080p, so a line keeps its weight on screen at any resolution.
                float2 texel = (_ScreenParams.zw - 1.0);
                float2 d = texel * max(_Thickness * _ScreenParams.y / 1080.0, 1.0) * 0.5;

                // Roberts cross: two diagonal pairs round the pixel.
                float2 uvA = uv + float2(-d.x, -d.y), uvB = uv + float2(d.x, d.y);
                float2 uvC = uv + float2(d.x, -d.y), uvD = uv + float2(-d.x, d.y);

                float depthA = EyeDepth(uvA), depthB = EyeDepth(uvB), depthC = EyeDepth(uvC), depthD = EyeDepth(uvD);
                float depthJump = sqrt(Sq(depthA - depthB) + Sq(depthC - depthD));

                float3 nA = SampleSceneNormals(uvA), nB = SampleSceneNormals(uvB);
                float3 nC = SampleSceneNormals(uvC), nD = SampleSceneNormals(uvD);
                float turn = min(dot(nA, nB), dot(nC, nD));

                // Soft thresholds rather than steps, so an edge fades in over a pixel instead of flickering on and off
                // as the camera glides across it.
                float depthEdge = smoothstep(_DepthThreshold, _DepthThreshold * 1.5, depthJump);
                float normalEdge = smoothstep(_NormalThreshold, _NormalThreshold - 0.1, turn);
                float edge = saturate(max(depthEdge, normalEdge));

                half3 ink = scene.rgb * (1.0 - _InkStrength);
                return half4(lerp(scene.rgb, ink, edge), scene.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
