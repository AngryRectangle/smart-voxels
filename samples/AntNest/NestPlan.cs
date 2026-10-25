namespace SmartVoxels.Samples.AntNest;

/// <summary>
/// The colony's innate architecture, after Tschinkel's casts of harvester-ant nests: a vertical shaft with flat,
/// lobed chambers stacked along it. The top chamber is the queen's and the nursery; the deeper ones and the outer
/// lobes of the top one are the vault, where workers store honey. Ants sense depth and keep track of the entrance (the Beacon sensor), so a worker can
/// tell whether a voxel next to it belongs to the nest. The plan says nothing about when or in what order: the
/// nest grows as young workers dig it, top first. Sized for a colony of about thirty.
/// <para>
/// Offsets are relative to <see cref="Entrance"/>, the first air voxel above the ground on the shaft axis; depth 1
/// is the ground surface.
/// </para>
/// </summary>
internal sealed class NestPlan
{
    public const int ChamberCount = 4;

    /// <summary>Depth of the first chamber's floor layer, the one ants walk in.</summary>
    public const int FirstChamberLevel = 3;

    public const int ChamberSpacing = 4;

    public const int Depth = FirstChamberLevel + (ChamberCount - 1) * ChamberSpacing;

    private const int HalfWidth = 8;
    private const int Width = 2 * HalfWidth + 1;

    /// <summary>A 3x3 shaft; its top flares into a funnel so traffic in and out can pass at the mouth.</summary>
    private const int ShaftRadiusSquared = 2;
    private const int MouthRadiusSquared = 5;
    private const int MouthDepth = 1;

    /// <summary>The ground around the entrance that the colony keeps clear of spoil.</summary>
    private const int ForecourtRadius = 3;

    /// <summary>Every chamber is open at least this far around the shaft, so its lobes connect.</summary>
    private const float HubRadius = 2.2f;

    /// <summary>The queen's founding chamber: the hub of the first chamber.</summary>
    private const float FoundingRadius = 3.2f;

    /// <summary>
    /// Honey is stored only this far from the shaft axis, so chamber hubs stay passable; in the top chamber only in
    /// the outer lobes, and never near the queen, so the nursery stays free.
    /// </summary>
    private const int VaultHubRadiusSquared = 5;
    private const int PantryRadiusSquared = 12;
    private const int NurseryRadiusSquared = 9;

    private readonly bool[] _cells = new bool[Width * Width * Depth];
    private readonly bool[] _founding = new bool[Width * Width * Depth];

    public NestPlan(Int3 entrance, ulong seed)
    {
        Entrance = entrance;
        var rng = Rng.For(seed, entrance.X, (ulong)entrance.Y, RngStreams.WorldGen);
        var chambers = new Chamber[ChamberCount];
        for (int k = 0; k < ChamberCount; k++)
        {
            int lobes = 2 + rng.NextInt(3);
            float start = rng.NextFloat() * MathF.Tau;
            float reach = 6.5f - 0.5f * k;
            var angles = new float[lobes];
            var reaches = new float[lobes];
            for (int j = 0; j < lobes; j++)
            {
                angles[j] = start + MathF.Tau * j / lobes + (rng.NextFloat() - 0.5f) * 0.6f;
                reaches[j] = reach * (0.75f + 0.25f * rng.NextFloat());
            }

            chambers[k] = new Chamber(angles, reaches);
        }

        var cells = new List<Int3>();
        for (int depth = 1; depth <= Depth; depth++)
        {
            for (int y = -HalfWidth; y <= HalfWidth; y++)
            {
                for (int x = -HalfWidth; x <= HalfWidth; x++)
                {
                    int r2 = x * x + y * y;
                    bool shaft = r2 <= (depth <= MouthDepth ? MouthRadiusSquared : ShaftRadiusSquared);
                    if (!shaft && !InChamber(chambers, x, y, depth, seed))
                    {
                        continue;
                    }

                    int i = Index(x, y, depth);
                    _cells[i] = true;
                    _founding[i] = depth <= FirstChamberLevel && (shaft || (depth >= FirstChamberLevel - 1 && r2 <= FoundingRadius * FoundingRadius));
                    cells.Add(entrance + new Int3(x, y, -depth));
                }
            }
        }

        Cells = cells;
        QueenOffset = Along(chambers[0].Angles[1], 2.6f, FirstChamberLevel);
        VaultCapacity = cells.Count(c => IsVault(c - entrance));
    }

    public Int3 Entrance { get; }

    /// <summary>World positions of every voxel of the finished nest.</summary>
    public IReadOnlyList<Int3> Cells { get; }

    public int Volume => Cells.Count;

    /// <summary>How many voxels of honey the finished nest holds.</summary>
    public int VaultCapacity { get; }

    /// <summary>Where the queen sits, in the founding chamber. Workers know it, so they can bring her food.</summary>
    public Int3 QueenOffset { get; }

    public bool Contains(Int3 offset) => TryIndex(offset, out int i) && _cells[i];

    /// <summary>The part dug before the simulation starts: the top of the shaft and the founding chamber.</summary>
    public bool IsFounding(Int3 offset) => TryIndex(offset, out int i) && _founding[i];

    /// <summary>Where honey is stored: the deeper chambers away from the shaft, and the outer lobes of the top one.</summary>
    public bool IsVault(Int3 offset)
    {
        int chamber = ChamberAt(-offset.Z), r2 = offset.X * offset.X + offset.Y * offset.Y;
        if (!Contains(offset) || chamber < 0)
        {
            return false;
        }

        var fromQueen = offset - QueenOffset;
        return chamber == 0 ? r2 >= PantryRadiusSquared && Int3.Dot(fromQueen, fromQueen) > NurseryRadiusSquared : r2 >= VaultHubRadiusSquared;
    }

    /// <summary>Everything above the ground within a few voxels of the axis, which the colony keeps clear of spoil.</summary>
    public bool IsForecourt(Int3 offset) => offset.Z >= 0 && offset.X * offset.X + offset.Y * offset.Y <= ForecourtRadius * ForecourtRadius;

    /// <summary>Depth of chamber k's floor layer.</summary>
    public static int ChamberLevel(int k) => FirstChamberLevel + k * ChamberSpacing;

    /// <summary>The chamber whose two layers include this depth, or -1.</summary>
    public static int ChamberAt(int depth)
    {
        int k = (depth + 1 - FirstChamberLevel) / ChamberSpacing;
        int level = ChamberLevel(k);
        return k >= 0 && k < ChamberCount && (depth == level || depth == level - 1) ? k : -1;
    }

    /// <summary>The column of the shaft, which chambers open onto; ants keep it free for traffic.</summary>
    public static bool IsShaftColumn(Int3 offset) => offset.X * offset.X + offset.Y * offset.Y <= ShaftRadiusSquared;

    private static Int3 Along(float angle, float distance, int depth)
    {
        var offset = new Int3((int)MathF.Round(MathF.Cos(angle) * distance), (int)MathF.Round(MathF.Sin(angle) * distance), -depth);
        return IsShaftColumn(offset) ? new Int3(2, 1, -depth) : offset;
    }

    /// <summary>
    /// Chambers are two voxels high; the upper layer is a little narrower, like a domed ceiling. Their outline is a
    /// hub around the shaft with petal-shaped lobes, roughened by per-voxel noise.
    /// </summary>
    private static bool InChamber(Chamber[] chambers, int x, int y, int depth, ulong seed)
    {
        int chamber = ChamberAt(depth);
        if (chamber < 0)
        {
            return false;
        }

        var c = chambers[chamber];
        float r = MathF.Sqrt(x * x + y * y);
        float theta = MathF.Atan2(y, x);
        float outline = HubRadius;
        int lobes = c.Angles.Length;
        for (int j = 0; j < lobes; j++)
        {
            float delta = theta - c.Angles[j];
            delta -= MathF.Tau * MathF.Round(delta / MathF.Tau);
            float t = MathF.Abs(delta) * lobes / 2.2f;
            if (t < MathF.PI / 2)
            {
                outline = MathF.Max(outline, c.Reaches[j] * MathF.Cos(t));
            }
        }

        float noise = (Rng.Hash(seed, (ulong)(x + 1000), (ulong)(y + 1000), (ulong)chamber) >> 40) * (1f / (1 << 24)) - 0.5f;
        float ceiling = depth == ChamberLevel(chamber) ? 0f : 1f;
        return r <= outline - ceiling + noise;
    }

    private static int Index(int x, int y, int depth) => (x + HalfWidth) + Width * ((y + HalfWidth) + Width * (depth - 1));

    private static bool TryIndex(Int3 offset, out int index)
    {
        int depth = -offset.Z;
        if (Math.Abs(offset.X) > HalfWidth || Math.Abs(offset.Y) > HalfWidth || depth < 1 || depth > Depth)
        {
            index = -1;
            return false;
        }

        index = Index(offset.X, offset.Y, depth);
        return true;
    }

    private sealed record Chamber(float[] Angles, float[] Reaches);
}
