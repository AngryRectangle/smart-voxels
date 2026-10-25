# smartvoxels

Headless 3D voxel simulation engine for persistent multi-agent worlds. The C# core is authoritative;
viewers and the Python client are external and never take part in the simulation.

## Layout

| Path | What |
| --- | --- |
| `src/SmartVoxels.Core` | Engine: world store, entities, tick pipeline, built-in sensors / actuators / systems, replay recorder |
| `src/SmartVoxels.Server` | Scenarios with typed settings, and the server that builds and steps batches of worlds for Python |
| `tests/SmartVoxels.Core.Tests` | Semantics tests: movement chains and cycles, conflicts, deferred spawns, determinism, file format |
| `tests/SmartVoxels.Server.Tests` | Server tests over a real socket: settings, spec, reset/step layout, errors |
| `python/` | Python client (`smartvoxels` package, numpy only), examples and end-to-end tests |
| `samples/AntColony` | Ant colony built only from the public API; writes a replay, or serves the `ant_colony` scenario |
| `samples/AntNest` | Ant colonies in a forest: decentralized workers dig nests, raise brood and store honey |
| `viewer/index.html` | three.js replay viewer for `.svrec` files |

## Run

```bash
dotnet test
```

```bash
dotnet run --project samples/AntColony -c Release
```

The sample writes `out/ants.svrec`. Options: `--ticks 2000 --seed 7 --size 128x128x32 --out out/ants.svrec --no-record`.

To watch it, serve the repo root and open the viewer:

```bash
python -m http.server 8765
```

Then go to <http://localhost:8765/viewer/?rec=/out/ants.svrec>. You can also open `viewer/index.html` directly and drop a
`.svrec` file onto it. Use the cut sliders to look inside the terrain, or "Cast of the excavations" to hide the ground
and see everything dug out of it as a see-through cast. Double-click a voxel to orbit around it.

## Python

Python starts a scenario server (a C# program run with `serve`), asks for a scenario by name with settings, and gets
back a spec of everything a policy needs. Then it resets and steps a batch of worlds, one round trip per step for all
of them. The worlds step in parallel on the C# side.

```python
import smartvoxels as sv  # pip install -e python, or put python/ on sys.path

with sv.launch("samples/AntColony") as server:  # builds and runs: dotnet run --project ... -- serve
    info = server.scenarios()["ant_colony"]  # every setting with its type, default and description
    env = server.make("ant_colony", {"size": [64, 64, 24], "eye_radius": 2},
                      worlds=8, seed=1, control=["ant"], max_ticks=1000)
    ant = env.spec.entity_types["ant"]
    ant.observation_size  # 386 floats: every sensor's output, concatenated
    ant.sensors["eyes"]  # offset, shape (3, 5, 5, 5), properties: channels, axes, radius...
    ant.action_names  # ('none', 'move.pos_x', ..., 'drop.down'): the flat discrete action space
    states = env.reset()
    while not states[0].done:
        actions = [{"ant": my_policy(s.agents["ant"].obs)} for s in states]  # flat indices or (code, arg) pairs
        states = env.step(actions)
```

Each world reports its tick, globals, `terminated` (no controlled entities left) and `truncated` (`max_ticks`).
Each reported entity type reports, row-aligned:
- `ids`;
- `obs`;
- `rewards` earned in the last step;
- `results` (why each action failed);
- `actions` taken;
- `departed_ids` and `departed_rewards` for entities removed during the step.

`make` also takes `observe=[...]`, to watch types whose own C# policy keeps acting, and `record=path`, to write a
replay of world 0 for the viewer.

Examples, run from the repository root:

- `python python/examples/random_ants.py`: the smallest loop.
- `python python/examples/forager.py`: a numpy policy set up only from the spec (sensors by name, actions by
  name, the clinging movement rule from the `move` actuator's properties). It matches the C# scripted ants: about
  100 food delivered in 1000 ticks against 95, while random ants deliver none.
- `python python/examples/collect_demos.py`: observation/action pairs from the scripted ants, for imitation.

Run the Python tests with `python -m unittest discover -s python/tests`; they start the AntColony server.

### Serving your own scenario

A scenario is a world recipe with a settings class. Its public properties become snake_case settings, and unknown
names or wrong types are rejected with a message naming the setting:

```csharp
public sealed class BotSettings
{
    [Description("Bots placed at the start.")]
    public int Bots { get; init; } = 10;
}

sealed class BotScenario : Scenario<BotSettings>
{
    public override string Name => "bots";

    public override World Create(BotSettings settings, ScenarioContext context)
    {
        var spec = new WorldSpec(new Int3(32, 32, 8), context.Seed);
        var bot = spec.AddEntityType("bot");
        var reward = bot.AddRewardColumn(); // zeroed every step; systems and actuators add to it
        bot.AddSensor(new LocalVoxels(radius: 2), "eyes");
        bot.AddActuator(new Move());
        // ... materials, systems, a scripted policy for when Python does not control the bots
        var world = context.CreateWorld(spec); // not World.Create: the host swaps in policies for controlled types
        // ... fill the world, spawn bots
        return world;
    }
}

// Program.cs
if (args is ["serve", .. var rest]) return ScenarioServer.Run(rest, new BotScenario());
```

Sensors and actuators describe themselves for the spec (`ISensor.Properties`, `IActuator.ArgumentNames`). The wire
format is TCP on localhost: every message is `u32 header length, u32 body length, JSON header, binary body`. The
body layout is documented in `src/SmartVoxels.Server/EnvSession.cs`.

## Ant colonies in a forest

```bash
dotnet run --project samples/AntNest -c Release
```

Writes `out/nest.svrec` (<http://localhost:8765/viewer/?rec=/out/nest.svrec>). Options: `--ticks 6000 --seed 7
--size 128x128x44 --colonies 2 --every 2 --out out/nest.svrec --no-record`; `--every` records one frame per that many ticks.

A forest of trees with roots, crowns and aphids over layered ground (grass, topsoil, sand, clay, stone), with ant
colonies of at most 30 (queen, workers and brood) spawned between the trees. Each colony digs a nest, raises a mound
of spoil around the entrance, raises brood, and stores surplus food as **honey**, the players' harvest: it fills the
nest's chambers, and the colony refills them as players dig it out.

The logic is decentralized, in the shape of a mob model: every ant decides from its own senses and state and acts
through actions, and nothing coordinates the colony.

- **Workers** see the voxels around them, what they carry, their age, the offset to their entrance and when the queen
  last turned them away. Young workers dig the nest plan (a shaft with lobed chambers, after Tschinkel's casts of
  harvester-ant nests), carry the spoil to the mound and rest when there is nothing to do; older ones forage seeds
  under the trees and climb trunks to the aphids for honeydew (age polyethism).
- **Food** is physical: a forager brings it home and gives it to the first hungry larva it sees, else to the queen
  while few eggs lie around her, else stores it as honey in the vault. Brood comes first only because the nursery is
  on the way down.
- **The queen** never moves. She lays one egg per meal while her own count of living offspring, kept like a spawner
  tracks its mobs, stays under the colony size. When she is full she rebuffs a worker, which remembers it for a while
  and takes its food to the vault instead.
- **Brood** lies in the nursery as voxels, so workers see it: an egg hatches into a hungry larva, a worker feeds it,
  it pupates and emerges as a worker. Workers die of old age, so the queen keeps laying replacements.

World systems only model the environment and physiology: aphids dripping honeydew, seeds falling from trees, grass
worn into trail by ants carrying food, loose spoil settling like sand, unsupported earth crumbling, brood developing
and workers ageing. Roots cannot be dug, so nests grow around them.

The sample uses the built-in `Move`, `PickUp` and `Place` actuators and four of its own: `Excavate`, `Feed`, `Store`
and the queen's `Lay`.

## One tick, S(t) → S(t + 1)

1. **Observe**: sensors read S(t) through a read-only `WorldView` into a fixed-size float vector per entity.
   A host can do this ahead with `World.Observe()` and hand the observations out; the step then reuses them.
2. **Decide**: each entity type's `IPolicy` turns observations into one `ActionRequest` (actuator code + argument) per entity.
   Policies never see the world store. `ExternalPolicy` takes the actions from outside (Python). Reward columns are
   zeroed right after, so they collect what each entity earns during this step.
3. **Collect intents**: actuators check preconditions against S(t) and propose `Self`, `Claim` (one voxel) or `Move`.
4. **Resolve conflicts**: each claimed voxel goes to one entity (`IConflictResolver`, default: seeded random winner).
   A move into an occupied voxel succeeds only if the occupant's own move succeeds, so chains and rotations work.
   Swaps are off unless `WorldSpec.AllowSwaps` is set.
5. **Apply**: committed intents write the world. Every entity gets an `ActionResult`, including why it failed.
6. **Systems**: run in order, each every k ticks, with full world access.
7. **Commands**: deferred spawns, despawns and voxel writes apply last, so they appear in S(t + 1). Despawned
   entities are listed in `StepStats.Departures` with the reward they earned in the step.

Coordinates are integer voxels with Z up. Randomness is counter-based (`Rng.For(seed, tick, subject, stream)`) and
contests are decided in entity-id order, so a run depends only on the seed, never on processing order.
`World.ComputeHash()` checks this.

Not yet implemented: fields (diffusion and decay), Gymnasium/PettingZoo wrappers over the Python client, and a
shared-memory transport for large observations.
