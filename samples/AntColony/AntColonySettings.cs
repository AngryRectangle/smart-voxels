using System.ComponentModel;
using SmartVoxels.Server;

namespace SmartVoxels.Samples.AntColony;

/// <summary>Everything about the colony that can be tuned without code. Python passes these by their snake_case names.</summary>
public sealed class AntColonySettings
{
    [Description("World size in voxels, [x, y, z]; at least [32, 32, 24].")]
    public int[] Size { get; init; } = [128, 128, 32];

    [Description("Ants placed on the chamber floor at the start.")]
    public int Ants { get; init; } = 40;

    [Description("Radius of the cube of voxels each ant sees; the observation holds 3 * (2r + 1)^3 values for it.")]
    public int EyeRadius { get; init; } = 3;

    [Description("Food in the colony store at the start.")]
    public int InitialFood { get; init; } = 10;

    [Description("Food the colony spends to hatch one ant.")]
    public int BirthCost { get; init; } = 4;

    [Description("No ants hatch while the colony has this many.")]
    public int MaxPopulation { get; init; } = 400;

    [Description("Energy of a newborn or freshly fed ant.")]
    public float MaxEnergy { get; init; } = 100;

    [Description("Energy each ant loses every 10 ticks; at 0 it starves.")]
    public float MetabolismCost { get; init; } = 1;

    [Description("Ants in the chamber with less energy than this are fed from the store.")]
    public float FedBelow { get; init; } = 70;

    [Description("Scripted ants head home to eat below this energy (ignored for controlled ants).")]
    public float HungryBelow { get; init; } = 35;

    [Description("Ticks between food regrowth attempts on each food patch.")]
    public int FoodRegrowthInterval { get; init; } = 25;

    [Description("Reward for each food voxel an ant drops while inside the nest chamber.")]
    public float DeliveryReward { get; init; } = 1;

    [Description("Reward for picking up food.")]
    public float PickUpReward { get; init; } = 0.1f;

    [Description("Reward when an ant starves.")]
    public float DeathReward { get; init; } = -1;

    internal Int3 WorldSize => new(Size[0], Size[1], Size[2]);

    internal void Validate(bool scripted)
    {
        Require(Size is { Length: 3 }, "size must have three values: [x, y, z]");
        Require(Ants >= 0, "ants must not be negative");
        Require(EyeRadius >= 0, "eye_radius must not be negative");
        Require(!scripted || EyeRadius >= 2, "scripted ants need eye_radius >= 2 (control the ants to use less)");
        Require(BirthCost >= 1, "birth_cost must be at least 1");
        Require(MaxEnergy > 0 && MetabolismCost >= 0, "max_energy must be positive and metabolism_cost not negative");
        Require(FoodRegrowthInterval >= 1, "food_regrowth_interval must be at least 1");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException($"Invalid ant colony settings: {message}.");
        }
    }
}

/// <summary>The colony as a scenario that hosts (and through them Python) can build by name.</summary>
internal sealed class AntColonyScenario : Scenario<AntColonySettings>
{
    public override string Name => "ant_colony";

    public override string Description =>
        "Ants forage on grassy hills and carry food down to their nest chamber; stored food hatches new ants and " +
        "ants that run out of energy starve. The 'ant' type can be controlled.";

    public override World Create(AntColonySettings settings, ScenarioContext context) => AntColony.Create(settings, context).World;
}
