namespace SmartVoxels.Samples.AntNest;

/// <summary>
/// A forest floor over layered ground (topsoil, sand, clay over stone), so the colour of the spoil on a mound shows
/// how deep the ants are digging. Trees bring wood, leaves and aphids; ants forage seeds and honeydew, raise brood with
/// them and store the rest as honey. Dug earth comes out loose and settles like sand; walked-on grass wears to trail.
/// </summary>
internal sealed class NestMaterials
{
    private readonly Dictionary<MaterialId, MaterialId> _loosened;
    private readonly bool[] _diggable;
    private readonly bool[] _loose;

    public NestMaterials(WorldSpec spec)
    {
        Stone = spec.AddMaterial("stone", color: 0x76787f);
        Clay = spec.AddMaterial("clay", color: 0x9c4f35);
        Sand = spec.AddMaterial("sand", color: 0xcfa75c);
        Topsoil = spec.AddMaterial("topsoil", color: 0x553723);
        Grass = spec.AddMaterial("grass", color: 0x4f8a34);
        Trampled = spec.AddMaterial("trampled grass", color: 0x8f9d50);
        Trail = spec.AddMaterial("trail", color: 0xb39a72);
        Wood = spec.AddMaterial("wood", color: 0x6b4a2b);
        Leaves = spec.AddMaterial("leaves", color: 0x2f6b2a);
        Aphids = spec.AddMaterial("aphids", color: 0xc6e04a);
        Seeds = spec.AddMaterial("seeds", color: 0xff5f9e);
        Honeydew = spec.AddMaterial("honeydew", color: 0x8fe3ff);
        Honey = spec.AddMaterial("honey", color: 0xf2a516);
        Egg = spec.AddMaterial("egg", color: 0xf7f3e8);
        Larva = spec.AddMaterial("hungry larva", color: 0xff9d5c);
        FedLarva = spec.AddMaterial("fed larva", color: 0xf5e6b8);
        Pupa = spec.AddMaterial("pupa", color: 0xc79a5a);
        LooseTopsoil = spec.AddMaterial("loose topsoil", color: 0x76512f);
        LooseSand = spec.AddMaterial("loose sand", color: 0xebc97c);
        LooseClay = spec.AddMaterial("loose clay", color: 0xc96a42);

        _loosened = new Dictionary<MaterialId, MaterialId>
        {
            [Grass] = LooseTopsoil,
            [Trampled] = LooseTopsoil,
            [Trail] = LooseTopsoil,
            [Topsoil] = LooseTopsoil,
            [Sand] = LooseSand,
            [Clay] = LooseClay,
            [LooseTopsoil] = LooseTopsoil,
            [LooseSand] = LooseSand,
            [LooseClay] = LooseClay,
        };

        _diggable = new bool[spec.Materials.Count];
        _loose = new bool[spec.Materials.Count];
        foreach (var (from, to) in _loosened)
        {
            _diggable[from.Value] = true;
            _loose[to.Value] = true;
        }
    }

    public MaterialId Stone { get; }

    public MaterialId Clay { get; }

    public MaterialId Sand { get; }

    public MaterialId Topsoil { get; }

    public MaterialId Grass { get; }

    public MaterialId Trampled { get; }

    public MaterialId Trail { get; }

    /// <summary>Trunks and roots. Ants climb it but cannot dig it, so roots are obstacles in a nest.</summary>
    public MaterialId Wood { get; }

    public MaterialId Leaves { get; }

    /// <summary>Bark with an aphid colony on it, which drips honeydew into the air next to it.</summary>
    public MaterialId Aphids { get; }

    /// <summary>Food that falls from trees onto the ground under their crowns.</summary>
    public MaterialId Seeds { get; }

    /// <summary>Food that aphids drip next to them, up in the trees.</summary>
    public MaterialId Honeydew { get; }

    /// <summary>What the colony makes of surplus food and stores in its deeper chambers: the players' harvest.</summary>
    public MaterialId Honey { get; }

    /// <summary>
    /// Brood lies in the nursery as voxels, so workers see it with their ordinary eyes: an egg hatches into a hungry
    /// larva, a worker feeds it, the fed larva pupates and the pupa emerges as a worker.
    /// </summary>
    public MaterialId Egg { get; }

    public MaterialId Larva { get; }

    public MaterialId FedLarva { get; }

    public MaterialId Pupa { get; }

    public MaterialId LooseTopsoil { get; }

    public MaterialId LooseSand { get; }

    public MaterialId LooseClay { get; }

    /// <summary>What each diggable material becomes once dug out.</summary>
    public IReadOnlyDictionary<MaterialId, MaterialId> Loosened => _loosened;

    /// <summary>Takes a material id as a policy sees it, so -1 (outside the world) is allowed.</summary>
    public bool IsDiggable(int material) => (uint)material < (uint)_diggable.Length && _diggable[material];

    public bool IsLoose(MaterialId material) => _loose[material.Value];

    public bool IsFood(int material) => material == Seeds.Value || material == Honeydew.Value;

    public bool IsTree(int material) => material == Wood.Value || material == Leaves.Value || material == Aphids.Value;
}
