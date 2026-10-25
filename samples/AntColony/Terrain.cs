namespace SmartVoxels.Samples.AntColony;

internal readonly record struct FoodPatch(int X, int Y, int Radius)
{
    public bool Contains(int x, int y) => (x - X) * (x - X) + (y - Y) * (y - Y) <= Radius * Radius;
}

/// <summary>
/// Layout of the ant world: rolling hills of grass over soil over stone, a nest chamber carved into the stone
/// with a shaft to the surface, and patches of food. A pure function of size and seed, so systems and policies
/// can be configured with it before the world exists.
/// </summary>
internal sealed class Terrain
{
    public const int MinHeight = 24;

    private const int SoilDepth = 3;
    private const int ChamberDepth = 6;

    private readonly int[] _heights;

    private Terrain(Int3 size, int[] heights, Int3 nestCenter, IReadOnlyList<FoodPatch> foodPatches)
    {
        Size = size;
        _heights = heights;
        NestCenter = nestCenter;
        FoodPatches = foodPatches;
    }

    public Int3 Size { get; }

    /// <summary>Middle of the nest chamber.</summary>
    public Int3 NestCenter { get; }

    public Int3 ChamberHalfExtent { get; } = new(3, 3, 1);

    public Int3 ChamberMin => NestCenter - ChamberHalfExtent;

    public Int3 ChamberMax => NestCenter + ChamberHalfExtent;

    /// <summary>Height of the first air voxel above the nest, relative to the nest center.</summary>
    public int SurfaceAboveNest => ChamberDepth;

    public IReadOnlyList<FoodPatch> FoodPatches { get; }

    /// <summary>Number of solid voxels in the column at (x, y); the surface walkers stand on is at this z.</summary>
    public int HeightAt(int x, int y) => _heights[x + Size.X * y];

    public bool InChamber(Int3 p)
    {
        var d = p - NestCenter;
        return Math.Abs(d.X) <= ChamberHalfExtent.X && Math.Abs(d.Y) <= ChamberHalfExtent.Y && Math.Abs(d.Z) <= ChamberHalfExtent.Z;
    }

    public static Terrain Generate(Int3 size, ulong seed)
    {
        if (size.Z < MinHeight || size.X < 32 || size.Y < 32)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, $"The ant world needs at least 32x32x{MinHeight} voxels.");
        }

        float baseHeight = size.Z * 0.42f;
        int cx = size.X / 2, cy = size.Y / 2;
        var heights = new int[size.X * size.Y];
        for (int y = 0; y < size.Y; y++)
        {
            for (int x = 0; x < size.X; x++)
            {
                float h = baseHeight
                    + size.Z * 0.08f * (ValueNoise(x, y, 16, seed, 1) * 2 - 1)
                    + size.Z * 0.03f * (ValueNoise(x, y, 6, seed, 2) * 2 - 1);

                // Flatten the ground over the nest so the chamber sits at a predictable depth.
                float distance = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                float blend = Math.Clamp((distance - 5f) / 5f, 0f, 1f);
                h = baseHeight + (h - baseHeight) * blend * blend * (3 - 2 * blend);

                heights[x + size.X * y] = Math.Clamp((int)MathF.Round(h), 4, size.Z - 6);
            }
        }

        int surface = heights[cx + size.X * cy];
        var nest = new Int3(cx, cy, surface - ChamberDepth);

        var rng = Rng.For(seed, 0, 0, RngStreams.WorldGen);
        var patches = new List<FoodPatch>();
        const int patchCount = 5;

        // Patches keep the same relative spread: 11–20 voxels out in a 64-wide world, 22–40 in a 128-wide one.
        float spread = Math.Min(size.X, size.Y) / 64f;
        for (int i = 0; i < patchCount; i++)
        {
            float angle = MathF.Tau * i / patchCount + rng.NextFloat() * 0.8f;
            float distance = (11 + rng.NextFloat() * 9) * spread;
            int px = Math.Clamp(cx + (int)(MathF.Cos(angle) * distance), 4, size.X - 5);
            int py = Math.Clamp(cy + (int)(MathF.Sin(angle) * distance), 4, size.Y - 5);
            patches.Add(new FoodPatch(px, py, 2 + rng.NextInt(2)));
        }

        return new Terrain(size, heights, nest, patches);
    }

    public void Build(World world, MaterialId stone, MaterialId soil, MaterialId grass, MaterialId food)
    {
        var voxels = world.Voxels;
        for (int y = 0; y < Size.Y; y++)
        {
            for (int x = 0; x < Size.X; x++)
            {
                int h = HeightAt(x, y);
                for (int z = 0; z < h; z++)
                {
                    voxels[x, y, z] = z == h - 1 ? grass : z >= h - 1 - SoilDepth ? soil : stone;
                }
            }
        }

        voxels.Fill(ChamberMin, ChamberMax + new Int3(1, 1, 1), MaterialId.Air);
        for (int z = ChamberMax.Z + 1; z < NestCenter.Z + SurfaceAboveNest; z++)
        {
            voxels[NestCenter.X, NestCenter.Y, z] = MaterialId.Air;
        }

        var rng = Rng.For(world.Seed, 0, 1, RngStreams.WorldGen);
        foreach (var patch in FoodPatches)
        {
            for (int y = patch.Y - patch.Radius; y <= patch.Y + patch.Radius; y++)
            {
                for (int x = patch.X - patch.Radius; x <= patch.X + patch.Radius; x++)
                {
                    if (patch.Contains(x, y) && rng.Chance(0.75f))
                    {
                        voxels[x, y, HeightAt(x, y)] = food;
                    }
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
