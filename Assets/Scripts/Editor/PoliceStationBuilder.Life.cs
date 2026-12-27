using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Stand-ins for what people leave about when they live somewhere they shouldn't, and for a ceiling that has come down.
/// The small ones are a little bigger than life, because a mug at its real size can't be seen from the game's camera.
/// </summary>
public static partial class PoliceStationBuilder
{
    // Colder than the lobby's own panels: these run off a generator.
    private static readonly Color CoolWhite = new(0.84f, 0.92f, 1f);
    private const float CeilingLightHeight = 3f;

    private static Material LampGlow()
    {
        Material material = ToonMaterial("Lamp Glow", Color.black, StandInFolder);
        if (material == null) return null;
        // One recoloured by hand keeps its glow, as it keeps its colour.
        if (_layout.KeepsMaterials && material.GetColor("_EmissionColor").maxColorComponent > 0f) return material;
        material.SetColor("_EmissionColor", CoolWhite * 1.8f);
        WriteOut(material);
        return material;
    }

    private static IEnumerable<Recipe> Life()
    {
        Recipe Row(string id, string name, string category, Func<Transform, GameObject> make, bool small = false) => new(id, name, category, make, folder: StandInFolder, small: small);

        yield return Row("mug", "Mug", "Lived In", bench => Shown(bench, h => Mug(h, Plastic(), 0f, 0f, 0f)), small: true);
        yield return Row("mugs", "Mugs", "Lived In", bench => Shown(bench, h =>
        {
            Mug(h, Plastic(), -0.115f, 0.095f, 0f);
            Mug(h, Fabric(), 0.115f, 0.06f, -35f);
            Mug(h, Steel(), -0.02f, -0.095f, 130f);
        }), small: true);
        yield return Row("kettle", "Kettle", "Lived In", bench => Shown(bench, h =>
        {
            Round(h, Dark(), 0f, 0f, 0f, 0.24f, 0.03f);
            Round(h, Steel(), 0f, 0.03f, 0f, 0.22f, 0.21f);
            Round(h, Dark(), 0f, 0.24f, 0f, 0.1f, 0.06f);
            Box(h, Steel(), -0.13f, 0.16f, 0f, 0.1f, 0.05f, 0.06f);
            Box(h, Dark(), 0.15f, 0.06f, 0f, 0.06f, 0.18f, 0.05f);
        }), small: true);
        yield return Row("hotplate", "Hotplate", "Lived In", bench => Shown(bench, h =>
        {
            Box(h, Plastic(), 0f, 0f, 0f, 0.55f, 0.08f, 0.32f);
            foreach (float x in new[] { -0.13f, 0.13f })
            {
                Round(h, Dark(), x, 0.08f, -0.02f, 0.21f, 0.01f);
                Round(h, Steel(), x, 0.09f, -0.02f, 0.09f, 0.01f);
            }
        }), small: true);
        yield return Row("microwave", "Microwave", "Lived In", bench => Shown(bench, h =>
        {
            Box(h, Plastic(), 0f, 0f, -0.03f, 0.55f, 0.32f, 0.34f);
            Box(h, Dark(), -0.06f, 0.03f, 0.15f, 0.4f, 0.26f, 0.04f);
            Box(h, Steel(), 0.17f, 0.06f, 0.17f, 0.04f, 0.2f, 0.06f);
        }), small: true);
        yield return Row("monitor", "Dark Monitor", "Lived In", bench => Shown(bench, h =>
        {
            Box(h, Steel(), 0f, 0f, 0f, 0.3f, 0.03f, 0.26f);
            Box(h, Steel(), 0f, 0.03f, -0.05f, 0.08f, 0.2f, 0.05f);
            Box(h, Plastic(), 0f, 0.12f, -0.03f, 0.65f, 0.38f, 0.07f);
            // Off, and matt: a lit or a shiny one would draw the eye from everything that matters.
            Box(h, Dark(), 0f, 0.15f, 0.015f, 0.59f, 0.32f, 0.03f);
        }), small: true);

        yield return Row("cables", "Cables", "Lived In", bench => Shown(bench, h =>
        {
            Run(new(-1f, 0.12f), new(-0.6f, 0.3f), new(-0.15f, 0.12f), new(0.3f, 0.22f), new(0.72f, 0.02f), new(1f, 0.1f));
            Run(new(-1f, 0.05f), new(-0.55f, -0.12f), new(-0.1f, 0.06f), new(0.35f, -0.2f), new(0.7f, -0.05f), new(1f, 0.02f));
            Run(new(-0.3f, 0.09f), new(-0.02f, 0.39f), new(0.22f, 0.36f), new(0.14f, 0.16f));
            Run(new(0.1f, -0.06f), new(0.2f, -0.39f), new(0.52f, -0.37f));

            // Curved through its points: a cable drawn straight from one to the next looks like wire.
            void Run(params Vector2[] line)
            {
                const int steps = 5;
                Vector2 last = line[0];
                for (int i = 1; i < line.Length; i++)
                {
                    Vector2 a = line[Mathf.Max(i - 2, 0)], b = line[i - 1], c = line[i], d = line[Mathf.Min(i + 1, line.Length - 1)];
                    for (int step = 1; step <= steps; step++)
                    {
                        float t = step / (float)steps;
                        Vector2 next = 0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * (t * t) + (3f * b - a - 3f * c + d) * (t * t * t));
                        Vector2 along = next - last, middle = (next + last) / 2f;
                        Box(h, Dark(), middle.x, 0.003f, middle.y, along.magnitude + 0.015f, 0.004f, 0.04f, yaw: -Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);
                        last = next;
                    }
                }
            }
        }));
        yield return Row("bedroll", "Bedroll", "Lived In", bench => Shown(bench, h =>
        {
            Box(h, Fabric(), -0.13f, 0f, 0f, 1.64f, 0.05f, 0.7f);
            Box(h, Plastic(), -0.72f, 0.05f, 0f, 0.3f, 0.09f, 0.46f, yaw: 8f);
            // What is still rolled, lying across the foot of it.
            Lying(h, Fabric(), 0.81f, 0f, 0.28f, 0.7f);
            foreach (float z in new[] { -0.2f, 0.2f }) Lying(h, Dark(), 0.81f, z, 0.284f, 0.05f);
        }));
        yield return Row("barricade", "Barricade", "Fixtures", bench => Fast(bench, new Vector3(2f, 1.1f, 0.5f), h =>
        {
            foreach (float x in new[] { -0.8f, 0.8f })
            {
                Box(h, Steel(), x, 0f, 0f, 0.1f, 0.08f, 0.5f);
                Box(h, Steel(), x, 0.08f, 0f, 0.08f, 0.9f, 0.1f);
            }
            Box(h, Dark(), -0.35f, 0.05f, 0.09f, 1.1f, 0.9f, 0.05f, yaw: 2f);
            Box(h, Laminate(), 0.05f, 0.2f, 0.16f, 1.86f, 0.2f, 0.05f, yaw: -2f);
            Box(h, Laminate(), -0.03f, 0.55f, 0.17f, 1.9f, 0.2f, 0.05f, yaw: 1.5f);
            Box(h, Steel(), 0.45f, 0.1f, -0.13f, 0.9f, 0.85f, 0.04f, yaw: 3f);
            // Laid flat along the top, which is all of it that shows from above.
            Box(h, Laminate(), 0f, 1.04f, 0.08f, 2f, 0.06f, 0.18f);
            Box(h, Laminate(), 0.04f, 0.98f, -0.1f, 1.8f, 0.06f, 0.16f, yaw: -3f);
        }));

        yield return Row("ceilingpanel", "Fallen Ceiling Panel", "Damage", bench => Shown(bench, h =>
        {
            // Lying across a lump of what it hung from, so one end is up. Its near end is broken into steps.
            foreach ((float from, float z, float deep) in new[] { (-0.38f, 0.225f, 0.15f), (-0.52f, 0.08f, 0.14f), (-0.44f, -0.06f, 0.14f), (-0.56f, -0.215f, 0.17f) })
                Tilted(Box(h, Plastic(), (from + 0.6f) / 2f, 0.045f + (from + 0.6f) * 0.045f, z, 0.6f - from, 0.03f, deep), 0f, 5f);
            Box(h, Steel(), 0.3f, 0f, 0f, 0.12f, 0.08f, 0.5f, yaw: 14f);
            Box(h, Plastic(), -0.52f, 0f, 0.2f, 0.14f, 0.03f, 0.1f, yaw: 30f);
        }));
        yield return Row("falllight", "Fallen Light", "Damage", bench => Shown(bench, h =>
        {
            // Bent in the middle where it hit, with its tube dark.
            foreach ((float x, float z, float yaw) in new[] { (-0.33f, 0.06f, 14f), (0.27f, 0.05f, -16f) })
            {
                Tilted(Box(h, Steel(), x, 0.02f, z, 0.64f, 0.07f, 0.2f), yaw, x < 0f ? 4f : -4f);
                Tilted(Box(h, Dark(), x, 0.075f, z, 0.54f, 0.03f, 0.08f), yaw, x < 0f ? 4f : -4f);
            }
            Vector2[] cable = { new(0.52f, -0.04f), new(0.66f, -0.14f), new(0.5f, -0.22f), new(0.2f, -0.16f), new(0.02f, -0.235f) };
            for (int i = 1; i < cable.Length; i++)
            {
                Vector2 along = cable[i] - cable[i - 1], middle = (cable[i] + cable[i - 1]) / 2f;
                Box(h, Dark(), middle.x, 0f, middle.y, along.magnitude + 0.02f, 0.03f, 0.03f, yaw: -Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);
            }
        }));

        yield return Row("worklamp", "Work Lamp", "Lights", bench =>
        {
            GameObject lamp = Light(bench, new Vector3(0.5f, 1.5f, 0.5f), Heft.Tiny, h =>
            {
                Box(h, Dark(), 0f, 0f, 0f, 0.5f, 0.04f, 0.06f, yaw: 0f);
                Box(h, Dark(), 0f, 0f, 0f, 0.06f, 0.04f, 0.5f);
                Round(h, Steel(), 0f, 0.04f, -0.05f, 0.05f, 1.2f);
                Box(h, Steel(), 0f, 1.2f, 0f, 0.44f, 0.3f, 0.16f);
                Box(h, LampGlow(), 0f, 1.23f, 0.09f, 0.38f, 0.24f, 0.03f);
            });
            return SpotLight(lamp, new Vector3(0f, 1.35f, 0.14f), Quaternion.Euler(38f, 0f, 0f), range: 6f, angle: 88f, intensity: 1.5f, cookie: null);
        });
        yield return Row("ceilinglight", "Ceiling Light", "Lights", bench =>
        {
            GameObject strip = Shown(bench, h =>
            {
                Box(h, Steel(), 0f, CeilingLightHeight + 0.03f, 0f, 1.4f, 0.03f, 0.14f);
                Box(h, LampGlow(), 0f, CeilingLightHeight, 0f, 1.3f, 0.035f, 0.09f);
            });
            if (strip == null) return null;
            // It hangs in the way of its own light.
            foreach (Renderer drawn in strip.GetComponentsInChildren<Renderer>()) drawn.shadowCastingMode = ShadowCastingMode.Off;
            const string path = StationMaterialFolder + "/Textures/PanelShort.png";
            Texture cookie = AssetDatabase.LoadAssetAtPath<Texture>(path);
            if (cookie == null)
            {
                Debug.LogError($"{_layout.Title}: {path} is missing, so the Ceiling Light wasn't made.");
                return null;
            }
            // Turned a little from the strip: a straight rectangle of light on a floor looks like a rug.
            return SpotLight(strip, new Vector3(0f, CeilingLightHeight - 0.02f, 0f), Quaternion.Euler(78f, 24f, 0f), range: 9f, angle: 100f, intensity: 1.5f, cookie);
        });
    }

    private static void Mug(Transform holder, Material material, float x, float z, float yaw)
    {
        Vector2 handle = LevelGeometry.Turned(Vector2.right * 0.065f, yaw);
        Vector2 middle = new Vector2(x, z) - handle * 0.3f;
        Round(holder, material, middle.x, 0f, middle.y, 0.13f, 0.155f);
        Round(holder, Dark(), middle.x, 0.15f, middle.y, 0.09f, 0.01f);
        Box(holder, material, x + handle.x * 0.8f, 0.03f, z + handle.y * 0.8f, 0.07f, 0.09f, 0.03f, yaw);
    }

    /// <summary>A cylinder on its side, its length along z.</summary>
    private static void Lying(Transform holder, Material material, float x, float z, float thick, float length)
    {
        GameObject part = Part(holder, PrimitiveType.Cylinder, material, new Vector3(x, thick / 2f, z), new Vector3(thick, length / 2f, thick), 0f);
        part.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
    }

    /// <summary>Turns a part round, and lifts its right end by `rise` degrees.</summary>
    private static void Tilted(GameObject part, float yaw, float rise) => part.transform.localRotation = Quaternion.Euler(0f, yaw, rise);

    /// <summary>
    /// Gives a stand-in its light. Always with shadows, or it would shine through walls, and at the lowest tier: the shadow
    /// maps share one texture with the rooms' own lights, and when it is full Unity halves them all.
    /// </summary>
    private static GameObject SpotLight(GameObject made, Vector3 at, Quaternion facing, float range, float angle, float intensity, Texture cookie)
    {
        if (made == null) return null;
        Transform holder = Group(made.transform, "Light");
        holder.SetLocalPositionAndRotation(at, facing);
        Light light = holder.gameObject.AddComponent<Light>();
        light.type = LightType.Spot;
        light.color = CoolWhite;
        light.intensity = intensity;
        light.range = range;
        light.spotAngle = angle;
        light.innerSpotAngle = angle * 0.98f;
        light.shadows = LightShadows.Soft;
        light.cookie = cookie;

        // URP only lets this be set from code in Play mode.
        var data = new SerializedObject(holder.gameObject.AddComponent<UniversalAdditionalLightData>());
        data.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
        data.ApplyModifiedPropertiesWithoutUndo();
        return made;
    }
}
