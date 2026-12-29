using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Broken walls for the level editor: shattered glass, caved-in stretches and blast holes. What blocks is one plain
/// collider or none at all, and the broken shapes are only drawn, so nobody snags on a chunk and the grid reads a damaged
/// wall as simply as a whole one. The shapes are seeded by the wall's own place: a rebuild never moves a stone.
/// </summary>
public static partial class PoliceStationBuilder
{
    /// <summary>Simple shapes that stand in for things nobody has modelled yet, and the materials they share.</summary>
    private const string StandInFolder = "Assets/Prefabs/StandIns";

    private const float CavedInThickness = 1f;
    // As high as rubble may stand and still be underfoot: it has no collider, and nobody should wade through a stone.
    private const float RubbleHeight = 0.14f;
    // How far a hole's broken edges reach into it. Any further and they would look like something to walk round.
    private const float RaggedReach = 0.12f;

    private static Material Concrete() => ToonMaterial("Concrete", new Color(0.55f, 0.53f, 0.5f), StandInFolder);

    // By arithmetic, because GetHashCode may answer differently in another version of the editor.
    private static System.Random Dice(bool alongX, float at, float from)
    {
        int line = Mathf.RoundToInt(at * 100f), start = Mathf.RoundToInt(from * 100f);
        return new System.Random(unchecked(line * 73856093 ^ start * 19349663 ^ (alongX ? 83492791 : 0)));
    }

    private static float Roll(System.Random dice, float low, float high) => Mathf.Lerp(low, high, (float)dice.NextDouble());

    /// <summary>A holder on the floor at a stretch of wall's middle, its X along the wall.</summary>
    private static Transform OnWall(Transform parent, string name, Edge run, float middle)
    {
        Transform holder = Group(parent, name);
        Vector2 at = run.Point(middle);
        holder.SetPositionAndRotation(new Vector3(at.x, 0f, at.y), Quaternion.Euler(0f, run.AlongX ? 0f : 90f, 0f));
        return holder;
    }

    /// <summary>Half of what a turned box takes up along each axis.</summary>
    private static Vector3 Reach(Quaternion turn, Vector3 size)
    {
        Vector3 x = turn * new Vector3(size.x, 0f, 0f), y = turn * new Vector3(0f, size.y, 0f), z = turn * new Vector3(0f, 0f, size.z);
        return new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
            Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)) / 2f;
    }

    /// <summary>
    /// What is left of a glass wall: the ends of its frame, teeth along the bottom and shards on the floor. Bodies, bullets
    /// and sight all pass. The posts stand only at its ends, against what it was built between, since they stop nobody, and
    /// the rail overhead is snapped off short: seen from above, a whole one is a line you can't cross.
    /// </summary>
    private static void ShatteredWall(Transform parent, string name, Edge run)
    {
        const float post = 0.12f, rail = 0.08f, toothEvery = 0.22f, shardsPerMetre = 7f, scatter = 0.9f;
        System.Random dice = Dice(run.AlongX, run.At, run.From);
        Transform holder = OnWall(parent, name, run, run.Middle);
        float length = run.To - run.From;
        foreach (float side in new[] { -1f, 1f })
        {
            Visual(holder, "Post", PrimitiveType.Cube, Steel(), new Vector3(side * length / 2f, GlassHeight / 2f, 0f), new Vector3(post, GlassHeight, post));
            float left = Mathf.Min(Roll(dice, 0.25f, 0.6f), length / 4f);
            Visual(holder, "Rail", PrimitiveType.Cube, Steel(), new Vector3(side * (length - left) / 2f, GlassHeight - rail / 2f, 0f), new Vector3(left, rail, rail));
        }

        for (float along = -length / 2f + toothEvery; along < length / 2f - toothEvery / 2f; along += toothEvery)
        {
            if (dice.NextDouble() < 0.35) continue;
            float height = Roll(dice, 0.06f, 0.2f);
            Visual(holder, "Tooth", PrimitiveType.Cube, GlassMaterial(), new Vector3(along, height / 2f, 0f), new Vector3(Roll(dice, 0.08f, toothEvery), height, GlassThickness / 2f))
                .transform.localRotation = Quaternion.Euler(0f, 0f, Roll(dice, -12f, 12f));
        }
        Shards(holder, dice, Mathf.CeilToInt(length * shardsPerMetre), length / 2f, scatter);
    }

    /// <summary>Broken glass lying on the floor either side of a wall, thickest beside it.</summary>
    private static void Shards(Transform holder, System.Random dice, int count, float alongReach, float acrossReach)
    {
        for (int i = 0; i < count; i++)
        {
            Vector3 size = new(Roll(dice, 0.12f, 0.42f), 0f, Roll(dice, 0.08f, 0.24f));
            Shard(holder, GlassMaterial(), Strewn(dice, alongReach, acrossReach) + Vector3.up * Roll(dice, 0.012f, 0.03f), size)
                .transform.localRotation = Quaternion.Euler(0f, Roll(dice, 0f, 360f), 0f);
        }
    }

    private static GameObject Shard(Transform holder, Material glass, Vector3 at, Vector3 size)
    {
        // The mesh is flat already. Scaled to no height as well, its surface would face nowhere: the pixels come out broken,
        // and bloom spreads a single one into a white flash across the screen.
        size.y = 1f;
        GameObject shard = Visual(holder, "Shard", PrimitiveType.Quad, glass, at, size);
        shard.GetComponent<MeshFilter>().sharedMesh = Sliver();
        // Lying this close to the floor it would darken itself, and dark glass reads as something solid.
        Renderer drawn = shard.GetComponent<Renderer>();
        drawn.shadowCastingMode = ShadowCastingMode.Off;
        drawn.receiveShadows = false;
        return shard;
    }

    /// <summary>A flat triangle a metre long and wide, facing up, saved with the stand-ins' materials.</summary>
    private static Mesh Sliver()
    {
        const string path = StandInFolder + "/Sliver.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh != null) return mesh;
        EnsureFolder(StandInFolder);
        mesh = new Mesh
        {
            name = "Sliver",
            vertices = new[] { new Vector3(-0.5f, 0f, -0.35f), new Vector3(-0.2f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) },
            normals = new[] { Vector3.up, Vector3.up, Vector3.up },
            uv = new[] { Vector2.zero, Vector2.up, Vector2.right },
            triangles = new[] { 0, 1, 2 },
        };
        mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static Vector3 Strewn(System.Random dice, float alongReach, float acrossReach)
    {
        float far = (float)dice.NextDouble();
        return new Vector3(Roll(dice, -alongReach, alongReach), 0f, far * far * acrossReach * (dice.Next(2) == 0 ? -1f : 1f));
    }

    /// <summary>
    /// A stretch that has come down: stumps of the wall in a bank of its own rubble. As solid as the wall was, under one
    /// collider that holds everything drawn, so what looks like stone is stone.
    /// </summary>
    private static void CavedInWall(Transform parent, string name, Edge run, Gap[] gaps)
    {
        int index = 0;
        foreach (Vector2 piece in Pieces(run.From, run.To, WallThickness / 2f, gaps))
        {
            float length = piece.y - piece.x;
            if (length < 0.05f) continue;
            Transform holder = OnWall(parent, $"{name} {++index}", run, (piece.x + piece.y) / 2f);
            BoxCollider box = holder.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, WallHeight / 2f, 0f);
            box.size = new Vector3(length, WallHeight, CavedInThickness);
            System.Random dice = Dice(run.AlongX, run.At, piece.x);

            for (float from = -length / 2f; from < length / 2f - 0.01f;)
            {
                float width = Mathf.Min(Roll(dice, 0.35f, 0.9f), length / 2f - from);
                float height = Roll(dice, 1f, WallHeight - 0.6f);
                Visual(holder, "Stump", PrimitiveType.Cube, _blockMaterial, new Vector3(from + width / 2f, height / 2f, Roll(dice, -0.08f, 0.08f)),
                    new Vector3(width, height, WallThickness));
                from += width;
            }
            int stones = Mathf.CeilToInt(length * 9f);
            Vector2 room = new(length / 2f, CavedInThickness / 2f);
            // The bank falls away from the wall's own line.
            for (int i = 0; i < stones; i++)
                Boulder(holder, dice, room, 0.6f, Vector2.zero, at => Mathf.Lerp(1.6f, 0.3f, Mathf.Abs(at.y) / room.y) * Roll(dice, 0.5f, 1.2f));
        }
    }

    /// <summary>
    /// One tumbled stone, wholly within `room` either way of the holder's middle and with its top as high as `roof` says for
    /// where it lies, or resting on the floor when that is lower than it is tall.
    /// </summary>
    private static void Boulder(Transform holder, System.Random dice, Vector2 room, float largest, Vector2 side, System.Func<Vector2, float> roof)
    {
        Quaternion turn = Quaternion.Euler(Roll(dice, -25f, 25f), Roll(dice, 0f, 360f), Roll(dice, -25f, 25f));
        Vector3 size = new Vector3(Roll(dice, 0.42f, 1f), Roll(dice, 0.35f, 0.8f), Roll(dice, 0.35f, 0.75f)) * largest;
        Vector3 reach = Reach(turn, size);
        // A short stretch between two holes has less room than a stone may want.
        float shrink = Mathf.Min(1f, room.x / reach.x, room.y / reach.z);
        size *= shrink;
        reach *= shrink;
        Vector2 at = Within(dice, room - new Vector2(reach.x, reach.z), side);
        Visual(holder, "Boulder", PrimitiveType.Cube, Concrete(), new Vector3(at.x, Mathf.Max(reach.y, roof(at) - reach.y), at.y), size)
            .transform.localRotation = turn;
    }

    /// <summary>How thick a wall of that kind stands (m), and 0 for one that bodies walk through.</summary>
    internal static float ThicknessOf(WallKind kind) => kind switch
    {
        WallKind.Glass or WallKind.Frosted or WallKind.Bars => GlassThickness,
        WallKind.Half => HalfWallThickness,
        WallKind.CavedIn => CavedInThickness,
        _ => LevelGeometry.LetsBodiesThrough(kind) ? 0f : WallThickness,
    };

    /// <summary>
    /// What an explosion leaves of a doorway: the gap itself is cut by the wall, and this breaks its edges and strews what
    /// came out of it on both sides. Only drawn, so the way through is as wide as the opening.
    /// </summary>
    private static void BlastHole(Transform parent, Edge run, WallKind kind, float from, float to)
    {
        float thickness = ThicknessOf(kind);
        (float height, Material material) = kind switch
        {
            WallKind.Glass => (GlassHeight, GlassMaterial()),
            WallKind.Frosted => (GlassHeight, GlassMaterial(frosted: true)),
            WallKind.Bars => (GlassHeight, Steel()),
            WallKind.Half => (HalfWallHeight, _blockMaterial),
            WallKind.CavedIn => (WallHeight / 2f, Concrete()),
            _ => (WallHeight, _blockMaterial),
        };
        System.Random dice = Dice(run.AlongX, run.At, from);
        Vector2 middle = run.Point((from + to) / 2f);
        Transform holder = OnWall(parent, $"Blast Hole {Spot(middle)}", run, (from + to) / 2f);
        float half = (to - from) / 2f;

        // From above only the furthest of a stack shows, so a wall too thin for several side by side is broken up its height.
        int columns = Mathf.Max(1, Mathf.RoundToInt(thickness / 0.1f)), rows = columns > 2 ? 1 : 3;
        float wide = thickness / columns, tall = height / rows;
        foreach (float side in new[] { -1f, 1f })
            for (int column = 0; column < columns; column++)
                for (int row = 0; row < rows; row++)
                {
                    float reach = Roll(dice, 0.02f, RaggedReach);
                    // The top one is broken off short, or its flat top would run on from the wall's as if it were whole.
                    float cut = row == rows - 1 ? Roll(dice, 0.05f, 0.3f) * tall : 0f;
                    Visual(holder, "Ragged Edge", PrimitiveType.Cube, material,
                        new Vector3(side * (half - reach / 2f), tall * row + (tall - cut) / 2f, (column + 0.5f) * wide - thickness / 2f), new Vector3(reach, tall - cut, wide));
                }

        const float scatter = 1.3f;
        float strewn = half + 0.3f;
        if (kind is WallKind.Glass or WallKind.Frosted)
        {
            Shards(holder, dice, Mathf.CeilToInt(half * 24f), strewn, scatter);
            return;
        }
        int stones = Mathf.CeilToInt(half * 26f);
        for (int i = 0; i < stones; i++)
        {
            // Bars break into lengths, walls into lumps with some of their own face still on them.
            Vector3 size = kind == WallKind.Bars ? new Vector3(Roll(dice, 0.15f, 0.5f), 0.06f, 0.06f)
                : new Vector3(Roll(dice, 0.08f, 0.34f), Roll(dice, 0.05f, RubbleHeight), Roll(dice, 0.08f, 0.24f));
            Material lump = kind == WallKind.Bars ? material : i % 3 == 0 ? _blockMaterial : Concrete();
            Visual(holder, "Rubble", PrimitiveType.Cube, lump, Strewn(dice, strewn, scatter) + Vector3.up * (size.y / 2f), size)
                .transform.localRotation = Quaternion.Euler(0f, Roll(dice, 0f, 180f), 0f);
        }
    }
}
