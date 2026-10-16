# smartvoxels

Headless 3D voxel simulation engine for persistent multi-agent worlds. The C# core is authoritative;
viewers (and later the Python adapter) are external and never take part in the simulation.

## Layout

| Path | What |
| --- | --- |
| `src/SmartVoxels.Core` | Engine: world store, entities, tick pipeline, built-in sensors / actuators / systems, replay recorder |
| `tests/SmartVoxels.Core.Tests` | Semantics tests: movement chains and cycles, conflicts, deferred spawns, determinism, file format |
| `samples/AntColony` | Ant colony built only from the public API; writes a replay |
| `viewer/index.html` | three.js replay viewer for `.svrec` files |

## Run

```bash
dotnet test
```

```bash
dotnet run --project samples/AntColony -c Release
```

The sample writes `out/ants.svrec`. Options: `--ticks 2000 --seed 7 --size 64x64x32 --out out/ants.svrec --no-record`.

To watch it, serve the repo root and open the viewer:

```bash
python -m http.server 8765
```

Then go to <http://localhost:8765/viewer/?rec=/out/ants.svrec>. You can also open `viewer/index.html` directly and drop a
`.svrec` file onto it. Use the cut sliders to look inside the terrain.

## One tick, S(t) → S(t + 1)

1. **Observe**: sensors read S(t) through a read-only `WorldView` into a fixed-size float vector per entity.
2. **Decide**: each entity type's `IPolicy` turns observations into one `ActionRequest` (actuator code + argument) per entity.
   Policies never see the world store.
3. **Collect intents**: actuators check preconditions against S(t) and propose `Self`, `Claim` (one voxel) or `Move`.
4. **Resolve conflicts**: each claimed voxel goes to one entity (`IConflictResolver`, default: seeded random winner).
   A move into an occupied voxel succeeds only if the occupant's own move succeeds, so chains and rotations work.
   Swaps are off unless `WorldSpec.AllowSwaps` is set.
5. **Apply**: committed intents write the world. Every entity gets an `ActionResult`, including why it failed.
6. **Systems**: run in order, each every k ticks, with full world access.
7. **Commands**: deferred spawns, despawns and voxel writes apply last, so they appear in S(t + 1).

Coordinates are integer voxels with Z up. Randomness is counter-based (`Rng.For(seed, tick, subject, stream)`) and
contests are decided in entity-id order, so a run depends only on the seed, never on processing order.
`World.ComputeHash()` checks this.

Not yet implemented: fields (diffusion and decay), the IPC server, and the Python Gymnasium/PettingZoo adapter.
