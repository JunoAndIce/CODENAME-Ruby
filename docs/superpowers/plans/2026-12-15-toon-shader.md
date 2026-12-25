# Toon Shader and Outlines Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Render the precinct, Ruby and the officers with a hand-written URP toon shader (flat bands, tinted shade) and screen-space ink outlines, converting the existing materials without hand-editing YAML.

**Architecture:** A new reusable `Ruby.Rendering` assembly holds the outline renderer feature (Render Graph); shaders live in `Assets/Shaders/`. An editor assembly `Ruby.Rendering.Editor` holds the material converter, whose property mapping is pure and tested. The level builder makes toon materials, and TestPrecinct is rebuilt and previewed.

**Tech Stack:** Unity 6000.5.10f1, URP 17.5 (Forward+, Render Graph), HLSL, C# 9, NUnit EditMode tests, Unity CLI against the live editor.

**Spec:** [docs/superpowers/specs/2026-12-15-toon-shader-design.md](../specs/2026-12-15-toon-shader-design.md)

## Global Constraints

- Unity 6000.5.10f1, URP 17.5, Forward+ (`PC_Renderer`), HDR on, MSAA off; renderer features use the **Render Graph API** only.
- Assemblies point one way: `Ruby.Rendering` and `Ruby.Rendering.Editor` reference nothing from the game.
- No namespaces. Private serialized fields `[SerializeField] private float _name`; comments say why.
- **No silent fallbacks:** a missing shader, material or failed conversion logs a warning or error that says which and why. Replace the builder's `Shader.Find("Standard")` fallbacks it touches with an error.
- Lit albedo stays under 1 (floor about 0.85, bloom threshold 1); only emission blooms.
- Glass stays on its transparent URP Lit material. Nothing under `Assets/Kevin Iglesias/` is modified.
- Never hand-edit `.unity`/`.prefab`/renderer YAML: use editor scripts or `unity command` with `--project-path "E:/Unity/Projects/CODENAME-Ruby"`, and check the editor is not in Play mode before any recompile or scene change.
- C# compile check: `python tools/compile_check.py` (exit 0). Shaders compile only in the editor: check the console for shader errors and that no object renders pink.

## Review Focus

1. **Skinned meshes and ragdolls**: Ruby's and officers' skinned meshes, and ragdolled bones, must shade and outline like static props. Checked in Task 5's play test.
2. **Camera motion**: outlines must not crawl or shimmer while `CameraFocus` follows, leads and peeks. Checked in Task 5.
3. **Bullets over any floor**: a bullet must read in both the lit and shade bands and over the dark outside ground. Checked in Task 5 (preview with a bullet placed).
4. **Re-running the converter**: running it twice must not double-derive shade colours or re-extract materials; already-toon materials are skipped and reported. Test in Task 2.
5. **Materials without `_BaseColor`/`_BaseMap`** (e.g. a stray Standard or unlit material): reported as skipped with the reason, not converted to white. Test in Task 2.

---

### Task 1: The `Ruby/Toon` shader

**Files:**
- Create: `Assets/Shaders/ToonLighting.hlsl`, `Assets/Shaders/Toon.shader`

**Interfaces:**
- Produces: shader `Ruby/Toon` with properties `_BaseMap`, `_BaseColor`, `_ShadeColor`, `_ShadeThreshold`, `_ShadeSoftness`, `_MidBand` (toggle, keyword `_MIDBAND_ON`), `_MidThreshold`, `_RimColor`, `_RimWidth`, `_EmissionColor` (HDR), `_EmissionMap`, `_NormalMap` (keyword `_NORMALMAP`), `_OcclusionMap` (keyword `_OCCLUSIONMAP`). Passes `UniversalForward`, `ShadowCaster`, `DepthOnly`, `DepthNormals`.

- [ ] **Step 1: Write `ToonLighting.hlsl`**

`half ToonBand(half ndotl, half threshold, half softness)` = `smoothstep(threshold - softness, threshold + softness, ndotl)`. Per light: `band = ToonBand(NdotL * shadowAtten, ...)`, colour = `lerp(_ShadeColor, _BaseColor, band) * light.color`. Additional lights: distance attenuation stepped as `ceil(atten * 3) / 3` before the band. Ambient: `SampleSH`/flat ambient times `_ShadeColor`, as a floor under the result (`max`), so shade never drops below ambient. Rim: `pow(1 - saturate(dot(N, V)), 1 / max(_RimWidth, 1e-3))` stepped through `ToonBand(.., 0.5, _ShadeSoftness)`, added as `_RimColor.rgb * _RimColor.a`, zero when `_RimWidth` is 0. Occlusion multiplies only the shade side.

Defaults: `_ShadeThreshold 0.5`, `_ShadeSoftness 0.02`, `_MidThreshold 0.75`, `_RimWidth 0`, `_RimColor (1,1,1,0.5)`.

- [ ] **Step 2: Write `Toon.shader`**

Copy the `multi_compile`/`shader_feature` lines and pass structure of URP's `Lit.shader` in `Library/PackageCache/com.unity.render-pipelines.universal@*/Shaders/` for the four passes (main/additional light shadows, soft shadows, the Forward+/cluster light loop keyword this URP version uses, `DepthNormals` normal encoding), so keywords match this URP version rather than being guessed. Every property sits in `CBUFFER_START(UnityPerMaterial)` (SRP Batcher). Each property gets a tooltip via a `[Tooltip]`-style comment attribute where Unity supports it, otherwise a `Header`.

- [ ] **Step 3: Verify it compiles and renders**

With the editor open and not playing, use `unity command` to create a throwaway material on `Ruby/Toon` on a sphere in an untitled scene, read `ShaderUtil.ShaderHasError` and `shader.isSupported`, and capture a screenshot of it lit from above.
Expected: no shader errors, `isSupported` true, a sphere with a crisp lit/shade edge. Delete the throwaway scene and material.

- [ ] **Step 4: Commit**

```bash
git add Assets/Shaders
git commit   # "Add the Ruby/Toon shader", body in prose per CLAUDE.md
```

### Task 2: The material converter

**Files:**
- Create: `Assets/Scripts/Rendering/Editor/Ruby.Rendering.Editor.asmdef` (Editor only, no references), `Assets/Scripts/Rendering/Editor/ToonConversion.cs`, `Assets/Scripts/Rendering/Editor/ToonConverterMenu.cs`
- Modify: `Assets/Tests/EditMode/Ruby.Tests.EditMode.asmdef` (add `Ruby.Rendering.Editor`)
- Test: `Assets/Tests/EditMode/ToonConversionTests.cs`

**Interfaces:**
- Consumes: shader `Ruby/Toon` and its property names (Task 1).
- Produces: `public static class ToonConversion` with
  - `public static Color ShadeColorFor(Color baseColor)`: HSV, V × 0.65, S × 1.2 clamped to 1, hue and alpha kept.
  - `public enum Verdict { Convert, AlreadyToon, Transparent, NotLit }`
  - `public static Verdict Judge(Material m)`: `AlreadyToon` if shader is `Ruby/Toon`; `Transparent` if `_Surface` is 1; `NotLit` if the shader isn't `Universal Render Pipeline/Lit`; otherwise `Convert`.
  - `public static void Convert(Material m, Shader toon)`: copies `_BaseMap` (texture, scale, offset), `_BaseColor`, `_EmissionColor` + `_EmissionMap` (only when the Lit material had `_EMISSION` on), `_OcclusionMap` (keyword on if set); sets `_ShadeColor = ShadeColorFor(_BaseColor)`; leaves `_NormalMap` assigned but the keyword **off**.
- Menu: `Tools/Ruby/Convert Materials To Toon`.

- [ ] **Step 1: Write the failing tests** in `ToonConversionTests.cs`

```csharp
[Test] public void ShadeColorIsDarkerAndRicher()
{
    Color shade = ToonConversion.ShadeColorFor(new Color(0.8f, 0.4f, 0.4f, 1f));
    Color.RGBToHSV(shade, out float h, out float s, out float v);
    Assert.AreEqual(0f, h, 1e-3f);
    Assert.AreEqual(0.6f, s, 1e-3f);      // 0.5 × 1.2
    Assert.AreEqual(0.52f, v, 1e-3f);     // 0.8 × 0.65
    Assert.AreEqual(1f, shade.a);
}
[Test] public void SaturationClampsAtOne() { /* base (1,0,0): S stays 1 */ }
[Test] public void ConvertCarriesBaseAndDerivesShade() { /* Lit material, _BaseColor + a texture; after Convert: shader Ruby/Toon, same colour and texture, _ShadeColor == ShadeColorFor(base), _NORMALMAP disabled */ }
[Test] public void EmissionOnlyCarriedWhenLitHadItOn() { /* _EMISSION off → _EmissionColor black after Convert */ }
[Test] public void JudgeSkipsToonTransparentAndNonLit() { /* three materials → AlreadyToon, Transparent, NotLit */ }
[Test] public void ConvertingTwiceIsJudgedAlreadyToon() { /* Review Focus 4 */ }
```

Materials are created in memory (`new Material(Shader.Find(...))`) and destroyed in `TearDown`; no assets are written.

- [ ] **Step 2: Run them to verify they fail**

Run: `unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly --project-path "E:/Unity/Projects/CODENAME-Ruby"`
Expected: compile failure, `ToonConversion` not found.

- [ ] **Step 3: Implement `ToonConversion`.** Then run `python tools/compile_check.py` (exit 0) and the tests (all pass).

- [ ] **Step 4: Implement `ToonConverterMenu`**

Scope: every `.mat` under `Assets/Materials` and `Assets/Scenes/**`; every `.fbx` under `Assets/Models/**`. For each FBX, extract each embedded material with `AssetDatabase.ExtractAsset` into a `Materials/` folder beside the model (skip one already remapped in `ModelImporter.GetExternalObjectMap()`), then reimport. Judge and convert every material; `EditorUtility.SetDirty` + `AssetDatabase.SaveAssets`. If `Shader.Find("Ruby/Toon")` is null, log an error and stop before touching anything. End with one `Debug.Log` report listing converted, skipped (with the verdict as the reason) and failed (with the exception message, `Debug.LogError`). Never touches `Assets/Kevin Iglesias/`.

Ruby's and the officers' materials (`Assets/Materials/Player.mat`, `Enemy.mat`, Ruby's extracted materials) then get rim on: `_RimWidth 0.3`. `Assets/Materials/Bullet.mat` gets `_EmissionColor = _BaseColor × 2` (HDR). Both happen in the menu after conversion, by path, each reported.

- [ ] **Step 5: Run the converter** through `unity command` (editor not playing) and read the report from `Logs/Editor.log`.
Expected: Lit materials converted, glass reported Transparent, no failures. `git status` shows the converted `.mat` files, the new `Materials/` folders and the models' changed `.meta` files, and nothing under `Assets/Kevin Iglesias/`.

- [ ] **Step 6: Commit** the asmdef, scripts, test, converted materials and model metas together.

### Task 3: The builder makes toon materials; rebuild TestPrecinct

**Files:**
- Modify: `Assets/Scripts/Editor/PoliceStationBuilder.cs` (`OutsideMaterial`, `FloorMaterial`, `GlassMaterial`, around lines 245, 843 and 859)
- Modify: `Assets/Scripts/Editor/Ruby.Game.Editor.asmdef` (add `Ruby.Rendering.Editor`)

**Interfaces:**
- Consumes: shader `Ruby/Toon`, `ToonConversion.ShadeColorFor` (Task 2; add `Ruby.Rendering.Editor` to `Ruby.Game.Editor`'s asmdef).

- [ ] **Step 1: Switch both materials to `Ruby/Toon`**, setting `_BaseColor` and `_ShadeColor = ToonConversion.ShadeColorFor(color)`. Drop `_Smoothness` (toon has no specular, so the glare reason no longer applies; keep the comment's intent by saying so). If `Shader.Find("Ruby/Toon")` is null, `Debug.LogError` naming the material and return null; the callers already treat null as "keep the old material", so make that path log, not stay quiet. `GlassMaterial` is unchanged, but its `Standard` fallback becomes an error too.

- [ ] **Step 2:** `python tools/compile_check.py`. Expected: exit 0.

- [ ] **Step 3: Rebuild TestPrecinct and save previews** through `unity command` (the TestPrecinct build menu, then `Tools/Ruby/Save Level Preview`). Read `Logs/TestPrecinct-overview.png` and `Logs/TestPrecinct-ruby.png`.
Expected: no pink, no shader errors, floor brightness about the same as before (about 0.85), bodies with a crisp band edge.

- [ ] **Step 4: Commit** the builder change and the rebuilt scene's material assets. The scene itself is rebuilt by the tool, so commit it as the tool left it.

### Task 4: The outline renderer feature

**Files:**
- Create: `Assets/Scripts/Rendering/Ruby.Rendering.asmdef` (references `Unity.RenderPipelines.Universal.Runtime`, `Unity.RenderPipelines.Core.Runtime`), `Assets/Scripts/Rendering/ToonOutlineFeature.cs`, `Assets/Shaders/ToonOutline.shader`

**Interfaces:**
- Produces: `public class ToonOutlineFeature : ScriptableRendererFeature` with serialized `_material` (Material), `_thickness` (float, pixels at 1080p, default 1.5), `_depthThreshold` (metres, default 0.1), `_normalThreshold` (degrees, default 30), `_inkStrength` (0..1, default 0.75, the ink is scene colour × (1 − strength)).

- [ ] **Step 1: Write `ToonOutline.shader`**, a full-screen shader (Blitter-compatible, `Core.hlsl` + `Blit.hlsl`) that samples `_CameraDepthTexture` and `_CameraNormalsTexture` at four diagonal offsets (Roberts cross) scaled by `_Thickness * _ScreenParams.y / 1080`, linearises depth for an orthographic camera, marks an edge when the depth difference exceeds `_DepthThreshold` or the normals' angle exceeds `_NormalThreshold`, softens it over about one pixel (anti-shimmer), and outputs `lerp(scene, scene * (1 - _InkStrength), edge)`.

- [ ] **Step 2: Write `ToonOutlineFeature`**, following `FullScreenPassRendererFeature` in the URP package cache for Render Graph usage: inject at `RenderPassEvent.AfterRenderingOpaques`, call `ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal)`, copy the active colour to a temporary texture and blit back through the material. A null `_material` or a material whose shader has errors logs `Debug.LogError` once (naming the feature and renderer) and skips the pass. Skip preview and reflection cameras.

- [ ] **Step 3:** `python tools/compile_check.py`. Expected: exit 0, `Ruby.Rendering` built in both passes.

- [ ] **Step 4: Add the feature** to `Assets/Settings/PC_Renderer.asset` and `Mobile_Renderer.asset` through `unity command` C# (create the feature with `ScriptableObject.CreateInstance`, `AssetDatabase.AddObjectToAsset`, append to `rendererFeatures` and the feature map via `SerializedObject`, save), with a material `Assets/Shaders/ToonOutline.mat`. Reopen and confirm both renderers list it.

- [ ] **Step 5: Save previews** of TestPrecinct and read them.
Expected: ink lines on walls' tops, props, Ruby and officers; none inside flat floors; glass, chain and reticle not inked.

- [ ] **Step 6: Commit** the assembly, feature, shader, material and both renderer assets.

### Task 5: Verify lights, readability and play

**Files:** none changed unless a check fails (then fix in the owning task's files and note it).

- [ ] **Step 1: Shadowed room light check.** Through `unity command`, add a temporary point light (shadows on, range 6) beside an interior wall in TestPrecinct, save a preview, read it, then remove the light without saving the scene.
Expected: a clean-edged stepped pool on its side of the wall; nothing lit on the far side.

- [ ] **Step 2: Bullet readability.** Place a pooled-bullet prefab instance in a lit band, a shade band and over the outside ground; preview; remove.
Expected: each bullet clearly readable.

- [ ] **Step 3: Play test** (the user plays; ask them to): walk, fight, throw an officer, let one ragdoll and die, peek with the camera.
Expected: ragdolls and corpses shade and outline like the living; outlines stable while the camera moves; no pink.

### Task 6: Docs

**Files:**
- Create: `docs/architecture/rendering.md`
- Modify: `CLAUDE.md` (assembly table rows for `Ruby.Rendering` and `Ruby.Rendering.Editor`; topic-doc table row), `docs/architecture/project-history.md`

- [ ] **Step 1: Write `rendering.md`**: the shader's bands and properties and why, the ramp defaults, the outline feature's injection point and thresholds, the converter's scope and verdicts, the rim on characters and emission on bullets, that the mobile renderer is unverified, and pieces 2 and 3 as what comes next.
- [ ] **Step 2: Update CLAUDE.md and project-history.md.**
- [ ] **Step 3: Commit.**
