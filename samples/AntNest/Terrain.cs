namespace SmartVoxels.Samples.AntNest;

/// <summary>
/// One tree: a trunk with roots going into the ground and a crown of leaves on top. Some trees carry aphid colonies
/// on the trunk just under the crown, which drip honeydew.
/// </summary>
/// <param name="Ground">The first air voxel above the ground at the trunk.</param>
/// <param name="Crown">Radius of the crown, which is also how far seeds fall from the trunk.</param>
internal sealed record Tree(int X, int Y, int Ground, int Height, int Crown, IReadOnlyList<Int3> Aphids);

/// <summary>
/// A forest over layered ground: grass, topsoil, sand and clay over stone, gentle hills, and trees with roots, crowns
/// and aphids. Colony sites are picked first, between the trees. A pure function of size, seed and colony count, so
/// nest plans and systems can be configured with it before the world exists.
/// </summary>
internal sealed class Terrain
{
    public const int MinHeight = 40;

    // Depth below the local surface at which each layer ends; depth 1 is the grass voxel.
    public const int TopsoilBottom = 3;
    public const int SandBottom = 7;
    public const int ClayBottom = 18;

    private const int SiteMargin = 18;
    private const int SiteSpacing = 36;
    private const int TreeSpacing = 9;

    /// <summary>No trunk this close to a nest entrance, so the shaft is clear; roots may still reach the nest.</summary>
    private const int TreeClearance = 5;

    private readonly int[] _heights;

    private Terrain(Int3 size, int[] heights, IReadOnlyList<Int3> sites, IReadOnlyList<Tree> trees)
    {
        Size = size;
        _heights = heights;
        Sites = sites;
        Trees = trees;
    }

    public Int3 Size { get; }

    /// <summary>Nest entrances: the first air voxel above the ground at each colony site.</summary>
    public IReadOnlyList<Int3> Sites { get; }

    public IReadOnlyList<Tree> Trees { get; }

    /// <summary>Number of solid voxels in the column at (x, y) before trees and ants change anything.</summary>
    public int HeightAt(int x, int y) => _heights[x + Size.X * y];

    public static Terrain Generate(Int3 size, ulong seed, int colonies)
    {
        if (size.Z < MinHeight || size.X < 64 || size.Y < 64)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, $"The forest needs at least 64x64x{MinHeight} voxels.");
        }

        var rng = Rng.For(seed, 0, 0, RngStreams.WorldGen);
        var sites2D = new List<(int X, int Y)>();
        for (int attempt = 0; sites2D.Count < colonies && attempt < 10_000; attempt++)
        {
            int x = rng.NextInt(SiteMargin, size.X - SiteMargin), y = rng.NextInt(SiteMargin, size.Y - SiteMargin);
            if (sites2D.All(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y) >= SiteSpacing * SiteSpacing))
            {
                sites2D.Add((x, y));
            }
        }

        if (sites2D.Count < colonies)
        {
            throw new ArgumentException($"{colonies} colonies do not fit into a {size.X}x{size.Y} forest.", nameof(colonies));
        }

        float baseHeight = size.Z * 0.55f;
        var heights = new int[size.X * size.Y];
        for (int y = 0; y < size.Y; y++)
        {
            for (int x = 0; x < size.X; x++)
            {
                float h = baseHeight
                    + size.Z * 0.06f * (ValueNoise(x, y, 24, seed, 1) * 2 - 1)
                    + size.Z * 0.02f * (ValueNoise(x, y, 8, seed, 2) * 2 - 1);

                // Level the ground right around each entrance, so the shaft mouth sits flat.
                foreach (var (sx, sy) in sites2D)
                {
                    float distance = MathF.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
                    float blend = Math.Clamp((distance - 3f) / 6f, 0f, 1f);
                    float flat = baseHeight + size.Z * 0.06f * (ValueNoise(sx, sy, 24, seed, 1) * 2 - 1);
                    h = flat + (h - flat) * blend * blend * (3 - 2 * blend);
                }

                heights[x + size.X * y] = Math.Clamp((int)MathF.Round(h), ClayBottom + 3, size.Z - 14);
            }
        }

        var sites = sites2D.Select(s => new Int3(s.X, s.Y, heights[s.X + size.X * s.Y])).ToArray();

        var trees = new List<Tree>();
        for (int gy = 0; gy * TreeSpacing < size.Y; gy++)
        {
            for (int gx = 0; gx * TreeSpacing < size.X; gx++)
            {
                if (!rng.Chance(0.8f))
                {
                    continue;
                }

                int x = gx * TreeSpacing + rng.NextInt(TreeSpacing - 2), y = gy * TreeSpacing + rng.NextInt(TreeSpacing - 2);
                int crown = 2 + rng.NextInt(2);
                bool nearSite = sites2D.Any(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y) < TreeClearance * TreeClearance);
                if (nearSite || x < crown + 1 || y < crown + 1 || x >= size.X - crown - 1 || y >= size.Y - crown - 1)
                {
                    continue;
                }

                int ground = heights[x + size.X * y];
                int height = 6 + rng.NextInt(4);

                // Aphids sit on the trunk just under the crown, where an ant climbing the trunk runs into them.
                var aphids = new List<Int3>();
                if (rng.Chance(0.6f))
                {
                    int count = 1 + rng.NextInt(2);
                    for (int i = 0; i < count; i++)
                    {
                        aphids.Add(new Int3(x, y, ground + height - 3 - i));
                    }
                }

                trees.Add(new Tree(x, y, ground, height, crown, aphids));
            }
        }

        return new Terrain(size, heights, sites, trees);
    }

    public void Build(World world, NestMaterials materials)
    {
        var voxels = world.Voxels;
        for (int y = 0; y < Size.Y; y++)
        {
            for (int x = 0; x < Size.X; x++)
            {
                int h = HeightAt(x, y);
                for (int z = 0; z < h; z++)
                {
                    int depth = h - z;
                    voxels[x, y, z] = depth switch
                    {
                        1 => materials.Grass,
                        <= TopsoilBottom => materials.Topsoil,
                        <= SandBottom => materials.Sand,
                        <= ClayBottom => materials.Clay,
                        _ => materials.Stone,
                    };
                }
            }
        }

        foreach (var tree in Trees)
        {
            BuildTree(world, materials, tree);
        }
    }

    private static void BuildTree(World world, NestMaterials materials, Tree tree)
    {
        var voxels = world.Voxels;
        var rng = Rng.For(world.Seed, 0, (ulong)(tree.X + 1000 * tree.Y), RngStreams.WorldGen);

        // Crown: an ellipsoid of leaves around the top of the trunk.
        var top = new Int3(tree.X, tree.Y, tree.Ground + tree.Height);
        for (int dz = -2; dz <= 2; dz++)
        {
            for (int dy = -tree.Crown; dy <= tree.Crown; dy++)
            {
                for (int dx = -tree.Crown; dx <= tree.Crown; dx++)
                {
                    float r = (dx * dx + dy * dy) / (float)(tree.Crown * tree.Crown) + dz * dz / 4f;
                    var p = top + new Int3(dx, dy, dz);
                    if (r <= 1.05f && voxels.InBounds(p) && voxels[p].IsAir && rng.Chance(r < 0.6f ? 1f : 0.85f))
                    {
                        voxels[p] = materials.Leaves;
                    }
                }
            }
        }

        // Trunk, from three voxels below the ground up into the crown.
        for (int z = tree.Ground - 3; z < top.Z; z++)
        {
            voxels[tree.X, tree.Y, z] = materials.Wood;
        }

        foreach (var aphid in tree.Aphids)
        {
            voxels[aphid] = materials.Aphids;
        }

        // Roots: a few straight runs sideways at shallow depths.
        int roots = 2 + rng.NextInt(3);
        for (int i = 0; i < roots; i++)
        {
            var direction = ((Direction)rng.NextInt(4)).ToOffset();
            int depth = 1 + rng.NextInt(3), length = 2 + rng.NextInt(3);
            for (int k = 1; k <= length; k++)
            {
                var p = new Int3(tree.X, tree.Y, tree.Ground - depth) + direction * k;
                if (voxels.InBounds(p) && !voxels[p].IsAir)
                {
                    voxels[p] = materials.Wood;
                }
            }
        }
    }

    private static float ValueNoise(int x, int y, int cell, ulong seed, ulong octave)
    {
        int gx = x / cell, gy = y / cell;
        float fx = Smooth((x % cell) / (float)cell);
        float fy = Smooth((y % cell) / (float)cell);
        float top = Lerp(Lattice(gx, gy), Lattice(gx + 1, gy), fx);
        float bottom = Lerp(Lattice(gx, gy + 1), Lattice(gx + 1, gy + 1), fx);
        return Lerp(top, bottom, fy);

        float Lattice(int i, int j) => (Rng.Hash(seed, octave, (ulong)i, (ulong)j) >> 40) * (1f / (1 << 24));
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
