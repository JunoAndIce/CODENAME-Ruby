using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Ink lines for the toon look: after the opaque scene is drawn, a full-screen pass finds edges in the depth and normals
/// textures and darkens the scene's own colour along them. Transparents (the window glass) and anything drawn later are
/// left without ink. Added to both URP renderers; the values live here, and the material only carries the shader.
/// </summary>
public class ToonOutlineFeature : ScriptableRendererFeature
{
    [Tooltip("A material using Hidden/Ruby/ToonOutline.")]
    [SerializeField] private Material _material;

    [Tooltip("Line width in pixels at 1080p; scaled with the screen height so lines keep their weight at any resolution.")]
    [SerializeField, Min(0.5f)] private float _thickness = 1.5f;

    [Tooltip("A depth jump bigger than this, in metres, is an edge: a wall top over the floor, a body over the ground.")]
    [SerializeField, Min(0.01f)] private float _depthThreshold = 0.1f;

    [Tooltip("A surface that turns by more than this many degrees is an edge: a crate's corner, a wall's top rim.")]
    [SerializeField, Range(5f, 85f)] private float _normalThreshold = 30f;

    [Tooltip("How dark the ink is: the scene colour times (1 - strength). 1 is black; lower keeps the colour showing.")]
    [SerializeField, Range(0f, 1f)] private float _inkStrength = 0.75f;

    private static readonly int Thickness = Shader.PropertyToID("_Thickness");
    private static readonly int DepthThreshold = Shader.PropertyToID("_DepthThreshold");
    private static readonly int NormalThreshold = Shader.PropertyToID("_NormalThreshold");
    private static readonly int InkStrength = Shader.PropertyToID("_InkStrength");

    private OutlinePass _pass;
    private bool _reported;

    public override void Create()
    {
        _pass = new OutlinePass { renderPassEvent = RenderPassEvent.AfterRenderingOpaques };
        _reported = false;
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        CameraType type = renderingData.cameraData.cameraType;
        if (type == CameraType.Preview || type == CameraType.Reflection) return;

        string problem = Problem();
        if (problem != null)
        {
            // Once per load, not per frame: the scene still renders, just without ink, and the console says why.
            if (!_reported) Debug.LogError($"Toon outline \"{name}\" on {Owner()}: {problem}, so no ink lines are drawn.");
            _reported = true;
            return;
        }

        SetIfChanged(Thickness, _thickness);
        SetIfChanged(DepthThreshold, _depthThreshold);
        SetIfChanged(NormalThreshold, Mathf.Cos(_normalThreshold * Mathf.Deg2Rad));
        SetIfChanged(InkStrength, _inkStrength);

        _pass.Setup(_material, name);
        _pass.ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
        _pass.requiresIntermediateTexture = true;
        renderer.EnqueuePass(_pass);
    }

    private string Problem()
    {
        if (_material == null) return "no material is assigned";
        if (_material.shader == null || !_material.shader.isSupported) return $"{_material.name}'s shader isn't supported here";
#if UNITY_EDITOR
        if (UnityEditor.ShaderUtil.ShaderHasError(_material.shader)) return $"{_material.shader.name} has compile errors";
#endif
        return null;
    }

    // Only written when different, so the material asset isn't touched every frame.
    private void SetIfChanged(int id, float value)
    {
        if (!Mathf.Approximately(_material.GetFloat(id), value)) _material.SetFloat(id, value);
    }

    private string Owner()
    {
#if UNITY_EDITOR
        string path = UnityEditor.AssetDatabase.GetAssetPath(this);
        if (!string.IsNullOrEmpty(path)) return path;
#endif
        return "its renderer";
    }

    private sealed class OutlinePass : ScriptableRenderPass
    {
        private Material _material;
        private string _owner;
        private bool _reported;

        private sealed class PassData
        {
            public TextureHandle Source;
            public Material Material;
        }

        public OutlinePass() => profilingSampler = new ProfilingSampler("Toon Outline");

        public void Setup(Material material, string owner)
        {
            _material = material;
            _owner = owner;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            UniversalResourceData resources = frameData.Get<UniversalResourceData>();
            if (!resources.cameraDepthTexture.IsValid() || !resources.cameraNormalsTexture.IsValid())
            {
                if (!_reported)
                    Debug.LogError($"Toon outline \"{_owner}\": the camera has no depth or normals texture this frame, so no ink lines are drawn.");
                _reported = true;
                return;
            }

            // The pass reads the scene colour and writes it back inked, so it reads from a copy.
            TextureHandle color = resources.activeColorTexture;
            TextureDesc desc = renderGraph.GetTextureDesc(color);
            desc.name = "_ToonOutlineSource";
            desc.clearBuffer = false;
            TextureHandle copy = renderGraph.CreateTexture(desc);
            renderGraph.AddBlitPass(color, copy, Vector2.one, Vector2.zero, passName: "Toon Outline Copy");

            using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("Toon Outline", out PassData data, profilingSampler);
            data.Source = copy;
            data.Material = _material;
            builder.UseTexture(copy);
            builder.UseTexture(resources.cameraDepthTexture);
            builder.UseTexture(resources.cameraNormalsTexture);
            builder.SetRenderAttachment(color, 0);
            builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                Blitter.BlitTexture(context.cmd, d.Source, new Vector4(1f, 1f, 0f, 0f), d.Material, 0));
        }
    }
}
