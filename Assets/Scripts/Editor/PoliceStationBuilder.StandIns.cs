using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stand-ins for the furniture nobody has modelled yet: a few plain shapes in shared materials, told apart from straight
/// above by their outline. Each is as big, as heavy and as tall as the real thing should be, because levels are laid out by
/// that. At a yaw of 0 its front faces +Z, as an enemy's does. Nothing on them says whose they are.
/// </summary>
public static partial class PoliceStationBuilder
{
    // One of each, so a finished look is a change to a handful of materials. None is a crate's colour, nor red, blue or amber.
    private static Material Plastic() => ToonMaterial("Plastic", new Color(0.8f, 0.78f, 0.71f), StandInFolder);
    private static Material Fabric() => ToonMaterial("Fabric", new Color(0.42f, 0.5f, 0.45f), StandInFolder);
    private static Material Dark() => ToonMaterial("Dark", new Color(0.17f, 0.17f, 0.2f), StandInFolder);
    private static Material Laminate() => ToonMaterial("Laminate", new Color(0.52f, 0.4f, 0.31f), StandInFolder);
    private static Material Cardboard() => ToonMaterial("Cardboard", new Color(0.7f, 0.57f, 0.42f), StandInFolder);
    // Darker than any floor so a stain shows, but not so dark that it looks like a hole.
    private static Material Grime() => ToonMaterial("Grime", new Color(0.31f, 0.29f, 0.3f), StandInFolder);

    // A shape that got no material: the one reason a stand-in isn't saved.
    private static bool _bare;

    private static IEnumerable<Recipe> StandIns()
    {
        Recipe Row(string id, string name, string category, Func<Transform, GameObject> make) => new(id, name, category, make, folder: StandInFolder);

        yield return Row("stanchion", "Stanchion", "Loose", bench => Light(bench, new Vector3(2f, 1f, 0.15f), Heft.Tiny, h =>
        {
            foreach (float x in new[] { -0.925f, 0.925f })
            {
                Round(h, Dark(), x, 0f, 0f, 0.15f, 0.04f);
                Round(h, Steel(), x, 0.04f, 0f, 0.07f, 0.96f);
            }
            Box(h, Fabric(), 0f, 0.86f, 0f, 1.85f, 0.07f, 0.03f);
        }));
        yield return Row("gatepanel", "Security Gate Panel", "Fixtures", bench =>
        {
            GameObject gate = Fast(bench, new Vector3(0.2f, 1.1f, 1.4f), h =>
            {
                Box(h, Steel(), 0f, 0f, -0.6f, 0.2f, 1.1f, 0.2f);
                Box(h, Steel(), 0f, 0f, 0.6f, 0.2f, 1.1f, 0.2f);
                Box(h, GlassMaterial(), 0f, 0.15f, 0f, 0.07f, 0.85f, 1f);
            });
            // Low enough to see over from most places, and glass from the rest.
            if (gate != null) gate.AddComponent<SeeThrough>();
            return gate;
        });
        yield return Row("lockers", "Locker Bank", "Fixtures", bench => Fast(bench, new Vector3(1.5f, 2f, 0.5f), h =>
        {
            Box(h, Dark(), 0f, 0f, 0f, 1.5f, 1.9f, 0.44f);
            for (int i = -1; i <= 1; i++)
            {
                Box(h, Steel(), i * 0.505f, 0.05f, -0.02f, 0.47f, 1.95f, 0.46f);
                Box(h, Dark(), i * 0.505f + 0.15f, 1f, 0.23f, 0.05f, 0.2f, 0.04f);
            }
        }));
        yield return Row("shelving", "Shelving", "Fixtures", bench => Fast(bench, new Vector3(2f, 2f, 0.5f), h =>
        {
            foreach (float x in new[] { -0.97f, 0.97f })
                foreach (float z in new[] { -0.22f, 0.22f })
                    Box(h, Steel(), x, 0f, z, 0.06f, 2f, 0.06f);
            foreach (float y in new[] { 0.1f, 0.7f, 1.3f }) Box(h, Steel(), 0f, y, 0f, 1.96f, 0.04f, 0.48f);
            // What is on the top shelf is all that shows of it from above.
            Box(h, Cardboard(), -0.62f, 1.34f, 0.02f, 0.5f, 0.35f, 0.36f);
            Box(h, Plastic(), -0.12f, 1.34f, -0.04f, 0.34f, 0.26f, 0.3f);
            Box(h, Cardboard(), 0.58f, 1.34f, 0f, 0.56f, 0.42f, 0.38f, yaw: 6f);
        }));
        yield return Row("rack", "Weapon Rack", "Fixtures", bench => Fast(bench, new Vector3(2f, 2f, 0.4f), h =>
        {
            Box(h, Dark(), 0f, 0f, -0.15f, 2f, 2f, 0.1f);
            Box(h, Steel(), 0f, 0f, 0.05f, 2f, 0.12f, 0.3f);
            // Empty hooks, longer than a real rack's so the comb of them reads from above.
            for (int i = 0; i < 8; i++) Box(h, Steel(), -0.875f + i * 0.25f, 1.3f, 0.02f, 0.05f, 0.08f, 0.24f);
        }));
        yield return Row("cabinet", "Filing Cabinet", "Loose", bench => Light(bench, new Vector3(0.5f, 1.3f, 0.6f), Heft.Medium, h =>
        {
            Box(h, Steel(), 0f, 0f, -0.03f, 0.5f, 1.3f, 0.54f);
            for (int i = 0; i < 4; i++) Box(h, Dark(), 0f, 0.2f + i * 0.31f, 0.27f, 0.3f, 0.06f, 0.06f);
        }));
        yield return Row("officechair", "Office Chair", "Loose", bench => Light(bench, new Vector3(0.6f, 1f, 0.6f), Heft.Tiny, h =>
        {
            Box(h, Dark(), 0f, 0f, 0f, 0.6f, 0.08f, 0.07f);
            Box(h, Dark(), 0f, 0f, 0f, 0.07f, 0.08f, 0.6f);
            Round(h, Steel(), 0f, 0.08f, 0f, 0.08f, 0.35f);
            Round(h, Fabric(), 0f, 0.42f, 0.02f, 0.48f, 0.1f);
            Box(h, Fabric(), 0f, 0.52f, -0.24f, 0.42f, 0.48f, 0.1f);
        }));
        yield return Row("plasticchair", "Plastic Chair", "Loose", bench => Light(bench, new Vector3(0.5f, 0.8f, 0.5f), Heft.Tiny, h =>
        {
            foreach (float x in new[] { -0.2f, 0.2f })
                foreach (float z in new[] { -0.2f, 0.2f })
                    Box(h, Steel(), x, 0f, z, 0.04f, 0.42f, 0.04f);
            Box(h, Plastic(), 0f, 0.42f, 0.02f, 0.5f, 0.05f, 0.46f);
            Box(h, Plastic(), 0f, 0.47f, -0.22f, 0.46f, 0.33f, 0.06f);
        }));
        yield return Row("worktable", "Folding Table", "Loose", bench => Light(bench, new Vector3(1.8f, 0.75f, 0.75f), Heft.Medium, h =>
        {
            foreach (float x in new[] { -0.75f, 0.75f }) Box(h, Steel(), x, 0f, 0f, 0.05f, 0.7f, 0.6f);
            foreach (float x in new[] { -0.46f, 0.46f }) Box(h, Plastic(), x, 0.7f, 0f, 0.88f, 0.05f, 0.75f);
            Box(h, Dark(), 0f, 0.68f, 0f, 0.04f, 0.05f, 0.75f);
        }));
        yield return Row("bunk", "Cell Bunk", "Fixtures", bench => Fast(bench, new Vector3(2f, 0.5f, 0.8f), h =>
        {
            Box(h, Steel(), 0f, 0f, 0f, 2f, 0.36f, 0.8f);
            Box(h, Fabric(), 0.02f, 0.36f, 0f, 1.88f, 0.1f, 0.68f);
            Box(h, Plastic(), -0.72f, 0.42f, 0f, 0.32f, 0.08f, 0.5f);
        }));
        yield return Row("toilet", "Toilet", "Fixtures", bench => Fast(bench, new Vector3(0.4f, 0.5f, 0.7f), h =>
        {
            Box(h, Steel(), 0f, 0f, -0.25f, 0.4f, 0.5f, 0.2f);
            Round(h, Steel(), 0f, 0f, 0.1f, 0.38f, 0.4f, deep: 0.5f);
            Round(h, Dark(), 0f, 0.4f, 0.12f, 0.24f, 0.01f, deep: 0.34f);
        }));
        yield return Row("sink", "Sink", "Fixtures", bench => Fast(bench, new Vector3(0.6f, 0.9f, 0.5f), h =>
        {
            Box(h, Steel(), 0f, 0f, -0.05f, 0.24f, 0.7f, 0.3f);
            Box(h, Plastic(), 0f, 0.7f, 0f, 0.6f, 0.14f, 0.5f);
            Round(h, Dark(), 0f, 0.84f, 0.05f, 0.42f, 0.01f, deep: 0.28f);
            Box(h, Steel(), 0f, 0.84f, -0.17f, 0.05f, 0.06f, 0.16f);
        }));
        yield return Row("kitchenette", "Kitchenette", "Fixtures", bench => Fast(bench, new Vector3(2f, 0.9f, 0.6f), h =>
        {
            Box(h, Plastic(), 0f, 0f, -0.02f, 2f, 0.84f, 0.56f);
            Box(h, Laminate(), 0f, 0.84f, 0f, 2f, 0.04f, 0.6f);
            Box(h, Steel(), -0.55f, 0.88f, 0f, 0.6f, 0.01f, 0.44f);
            Box(h, Dark(), -0.55f, 0.885f, 0.03f, 0.4f, 0.01f, 0.28f);
            foreach (float x in new[] { 0.45f, 0.77f }) Round(h, Dark(), x, 0.88f, 0f, 0.26f, 0.02f);
        }));
        yield return Row("fridge", "Mini Fridge", "Loose", bench => Light(bench, new Vector3(0.6f, 0.9f, 0.6f), Heft.Small, h =>
        {
            Box(h, Plastic(), 0f, 0f, -0.06f, 0.6f, 0.9f, 0.48f);
            Box(h, Dark(), 0f, 0.02f, 0.19f, 0.58f, 0.86f, 0.02f);
            Box(h, Plastic(), 0f, 0.02f, 0.23f, 0.6f, 0.88f, 0.06f);
            Box(h, Steel(), 0.22f, 0.4f, 0.28f, 0.04f, 0.36f, 0.04f);
        }));
        yield return Row("bin", "Bin", "Loose", bench => Light(bench, new Vector3(0.4f, 0.6f, 0.4f), Heft.Tiny, h =>
        {
            Round(h, Steel(), 0f, 0f, 0f, 0.4f, 0.59f);
            Round(h, Dark(), 0f, 0.58f, 0f, 0.31f, 0.02f);
        }));
        yield return Row("evidencebox", "Evidence Box", "Loose", bench => Light(bench, new Vector3(0.5f, 0.35f, 0.4f), Heft.Tiny, h =>
        {
            Box(h, Cardboard(), 0f, 0f, 0f, 0.46f, 0.26f, 0.36f);
            Box(h, Cardboard(), 0f, 0.26f, 0f, 0.5f, 0.08f, 0.4f);
            Box(h, Plastic(), 0f, 0.335f, 0f, 0.2f, 0.015f, 0.4f);
        }));
        yield return Row("board", "Blank Board", "Decor", bench => Shown(bench, h =>
        {
            Box(h, Steel(), 0f, 1f, -0.02f, 2.4f, 1.2f, 0.06f);
            Box(h, Plastic(), 0f, 1.06f, 0.03f, 2.28f, 1.08f, 0.04f);
        }));
        yield return Row("stairs", "Stair Flight", "Fixtures", bench => Fast(bench, new Vector3(2.5f, 2f, 3.5f), h =>
        {
            const int steps = 8;
            for (int i = 0; i < steps; i++)
            {
                float deep = 3.5f / steps, high = 2f / steps * (i + 1), z = 1.75f - deep * (i + 0.5f);
                Box(h, Concrete(), 0f, 0f, z, 2.3f, high, deep);
                // A dark nosing on each, or a flight seen from straight above is one flat slab.
                Box(h, Dark(), 0f, high - 0.04f, z + deep / 2f - 0.03f, 2.3f, 0.045f, 0.06f);
            }
            foreach (float x in new[] { -1.2f, 1.2f }) Box(h, Steel(), x, 0f, 0f, 0.1f, 2f, 3.5f);
        }));
        yield return Row("liftdoors", "Lift Doors", "Decor", bench => Shown(bench, h =>
        {
            Box(h, Dark(), 0f, 0f, -0.05f, 2f, 2.2f, 0.05f);
            foreach (float x in new[] { -0.44f, 0.44f }) Box(h, Steel(), x, 0f, 0f, 0.84f, 2.1f, 0.06f);
            foreach (float x in new[] { -0.94f, 0.94f }) Box(h, Steel(), x, 0f, 0.02f, 0.12f, 2.2f, 0.11f);
        }));
        yield return Row("rubble_s", "Rubble, Low", "Damage", bench => Fast(bench, new Vector3(1.5f, 0.8f, 1.2f), h => Heap(h, new Vector3(1.5f, 0.8f, 1.2f), 26)));
        yield return Row("rubble_l", "Rubble Heap", "Damage", bench => Fast(bench, new Vector3(3f, 2.2f, 2f), h => Heap(h, new Vector3(3f, 2.2f, 2f), 70)));
        yield return Row("debris", "Debris", "Damage", bench => Shown(bench, h =>
        {
            System.Random dice = new(3);
            Scatter(h, dice, new Vector2(1.5f, 1.5f), 26, i =>
            {
                float high = i == 0 ? 0.12f : Roll(dice, 0.03f, 0.11f);
                bool plank = i % 6 == 5;
                return (plank ? Laminate() : i % 5 == 1 ? Plastic() : Concrete(),
                    plank ? new Vector3(Roll(dice, 0.4f, 0.6f), 0.03f, 0.08f) : new Vector3(Roll(dice, 0.08f, 0.26f), high, Roll(dice, 0.08f, 0.2f)));
            });
        }));
        yield return Row("shards", "Glass Shards", "Damage", bench => Shown(bench, h =>
        {
            System.Random dice = new(5);
            Scatter(h, dice, new Vector2(1.2f, 0.8f), 18, i => (GlassMaterial(), new Vector3(Roll(dice, 0.12f, 0.36f), 0f, Roll(dice, 0.08f, 0.22f))), sliver: true);
        }));
        yield return Row("crack", "Floor Crack", "Damage", bench => Shown(bench, h =>
        {
            Vector2[] line = { new(-1f, -0.1f), new(-0.62f, 0.12f), new(-0.3f, -0.05f), new(0.05f, 0.2f), new(0.4f, 0.02f), new(0.7f, 0.17f), new(1f, 0.06f) };
            for (int i = 1; i < line.Length; i++) Split(line[i - 1], line[i], i is 1 or 6 ? 0.025f : 0.05f);
            Split(line[2], new Vector2(-0.12f, -0.29f), 0.03f);
            Split(line[4], new Vector2(0.58f, -0.28f), 0.025f);
            Split(line[3], new Vector2(0.2f, 0.3f), 0.02f);

            void Split(Vector2 from, Vector2 to, float wide)
            {
                Vector2 along = to - from, middle = (from + to) / 2f;
                Box(h, Dark(), middle.x, 0.004f, middle.y, along.magnitude, 0.004f, wide, yaw: -Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);
            }
        }));
        yield return Row("stain", "Floor Stain", "Damage", bench => Shown(bench, h =>
        {
            foreach ((float x, float z, float wide) in new[] { (-0.1f, 0.05f, 0.85f), (0.25f, -0.2f, 0.7f), (-0.33f, -0.33f, 0.54f), (0.2f, 0.33f, 0.54f), (-0.5f, 0.35f, 0.2f), (0.52f, 0.2f, 0.12f) })
                Round(h, Grime(), x, 0.004f, z, wide, 0.004f);
        }));
    }

    // ---------------------------------------------------------------- how one is put together

    /// <summary>Stays put, under one collider the size of the whole thing.</summary>
    private static GameObject Fast(Transform bench, Vector3 size, Action<Transform> draw)
    {
        GameObject made = Shown(bench, draw);
        if (made == null) return null;
        BoxCollider box = made.AddComponent<BoxCollider>();
        box.center = Vector3.up * size.y / 2f;
        box.size = size;
        return made;
    }

    /// <summary>Can be shoved, grabbed and thrown, as a crate of that class can.</summary>
    private static GameObject Light(Transform bench, Vector3 size, Heft heft, Action<Transform> draw)
    {
        GameObject made = Fast(bench, size, draw);
        if (made == null) return null;
        MakeGrabbable(made, heft);
        return Loose(made);
    }

    /// <summary>Only drawn: nothing stops at it. Null, when a material it needs is missing and has been named.</summary>
    private static GameObject Shown(Transform bench, Action<Transform> draw)
    {
        Transform holder = Group(bench, "Stand-in");
        _bare = false;
        draw(holder);
        return _bare ? null : holder.gameObject;
    }

    /// <summary>A box standing on `y`, centred on x and z.</summary>
    private static GameObject Box(Transform holder, Material material, float x, float y, float z, float wide, float high, float deep, float yaw = 0f)
        => Part(holder, PrimitiveType.Cube, material, new Vector3(x, y + high / 2f, z), new Vector3(wide, high, deep), yaw);

    /// <summary>An upright cylinder standing on `y`, or an oval one when `deep` is given.</summary>
    private static GameObject Round(Transform holder, Material material, float x, float y, float z, float wide, float high, float deep = 0f)
        // Unity's own is two metres tall.
        => Part(holder, PrimitiveType.Cylinder, material, new Vector3(x, y + high / 2f, z), new Vector3(wide, high / 2f, deep > 0f ? deep : wide), 0f);

    private static GameObject Part(Transform holder, PrimitiveType shape, Material material, Vector3 at, Vector3 size, float yaw)
    {
        if (material == null) _bare = true;
        GameObject part = Visual(holder, "Part", shape, material, at, size);
        part.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        return part;
    }

    /// <summary>A bank of broken stone that fills a box, highest in the middle, with a stone against each side and one at the top.</summary>
    private static void Heap(Transform holder, Vector3 size, int stones)
    {
        System.Random dice = new(Mathf.RoundToInt(size.x * 100f));
        Vector2 room = new(size.x / 2f, size.z / 2f);
        if (Concrete() == null) _bare = true;
        for (int i = 0; i < stones; i++)
            Boulder(holder, dice, room, size.z * 0.4f, Side(i), at =>
            {
                if (i == 4) return size.y;
                float outward = Mathf.Max(Mathf.Abs(at.x) / room.x, Mathf.Abs(at.y) / room.y);
                return size.y * Mathf.Lerp(0.95f, 0.25f, outward) * Roll(dice, 0.7f, 1f);
            });
    }

    /// <summary>Things strewn over a patch of floor, one of them against each of its sides, so the patch is as big as it says.</summary>
    private static void Scatter(Transform holder, System.Random dice, Vector2 patch, int count, Func<int, (Material, Vector3)> pick, bool sliver = false)
    {
        for (int i = 0; i < count; i++)
        {
            (Material material, Vector3 size) = pick(i);
            if (material == null) _bare = true;
            Quaternion turn = Quaternion.Euler(0f, Roll(dice, 0f, 360f), 0f);
            Vector3 reach = Reach(turn, size);
            Vector2 at = Within(dice, patch / 2f - new Vector2(reach.x, reach.z), Side(i));
            GameObject made = sliver ? Shard(holder, material, new Vector3(at.x, Roll(dice, 0.004f, 0.018f), at.y), size)
                : Visual(holder, "Part", PrimitiveType.Cube, material, new Vector3(at.x, size.y / 2f, at.y), size);
            made.transform.localRotation = turn;
        }
    }

    // The first four go one to a side.
    private static Vector2 Side(int i) => i switch { 0 => Vector2.left, 1 => Vector2.right, 2 => Vector2.up, 3 => Vector2.down, _ => Vector2.zero };

    /// <summary>A place within `room` either way of the middle, hard against a side when one is given.</summary>
    private static Vector2 Within(System.Random dice, Vector2 room, Vector2 side) => new(
        side.x != 0f ? side.x * room.x : Roll(dice, -room.x, room.x),
        side.y != 0f ? side.y * room.y : Roll(dice, -room.y, room.y));
}
