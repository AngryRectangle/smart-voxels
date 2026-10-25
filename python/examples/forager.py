"""A foraging policy written in numpy, set up only from what the environment spec reports.

It reads the sensors through ``batch.sensor(name)``, finds the channels and columns it needs by name, and
builds its actions with ``ant.action(actuator, argument)``, so it does not depend on observation offsets. It
then races random ants and the C# scripted ants in the same worlds.

    python python/examples/forager.py
"""

import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "python"))  # run without installing the package

import smartvoxels as sv  # noqa: E402

TICKS = 1000
WORLDS = 4
SETTINGS = {"size": [96, 96, 32], "ants": 40}

# Scenario knowledge the spec does not carry: the nest chamber spans 7 x 7 x 3 voxels around the "home" beacon,
# and its shaft leaves the ground about 6 voxels above it.
CHAMBER_HALF = np.array([3, 3, 1])
NEST_DEPTH = 6


class Forager:
    def __init__(self, spec: sv.EnvSpec, seed: int = 0):
        ant = spec.entity_types["ant"]
        eyes = ant.sensors["eyes"]
        self.rng = np.random.default_rng(seed)
        self.r = r = eyes.properties["radius"]
        channels = eyes.properties["channels"]
        self.material, self.solid, self.occupied = (channels.index(c) for c in ("material", "solid", "occupied"))
        columns = ant.sensors["self"].properties["columns"]
        self.energy, self.carrying = columns.index("energy"), columns.index("carrying")
        self.food = spec.material("food").id
        self.diggable = np.array(ant.actuators["dig"].properties["materials"])
        self.hungry_below = spec.settings["hungry_below"]

        self.steps = spec.direction_offsets  # [6, 3] as (dx, dy, dz)
        self.offsets = self.steps.astype(np.float32)
        self.opposite = [next(j for j in range(6) if (self.steps[j] == -self.steps[d]).all()) for d in range(6)]
        self.wrap_order = [spec.directions.index(d) for d in ant.actuators["move"].properties["wrap_preference"]]
        # Eye cell of each direction's neighbour; the grid is indexed [z, y, x] around the ant at (r, r, r).
        self.nz, self.ny, self.nx = (r + spec.direction_offsets[:, axis] for axis in (2, 1, 0))
        self.move = np.array([ant.action("move", d) for d in spec.directions])
        self.dig = np.array([ant.action("dig", d) for d in spec.directions])
        self.pick_up = np.array([ant.action("pick_up", d) for d in spec.directions])
        self.drop = np.array([ant.action("drop", d) for d in spec.directions])

        z, y, x = np.meshgrid(*[np.arange(-r, r + 1)] * 3, indexing="ij")
        self.cells = np.stack([x, y, z], axis=-1).reshape(-1, 3).astype(np.float32)  # relative position per eye cell
        self.distance = np.abs(self.cells).sum(axis=1)

    def __call__(self, batch: sv.AgentBatch) -> np.ndarray:
        n = len(batch)
        rows = np.arange(n)
        grid = batch.sensor("eyes")
        material = grid[:, self.material]
        near_material = material[:, self.nz, self.ny, self.nx]  # [n, 6]
        near_free = (grid[:, self.solid][:, self.nz, self.ny, self.nx] == 0) & (grid[:, self.occupied][:, self.nz, self.ny, self.nx] == 0)
        can_step = self.predict_moves(grid)
        own = batch.sensor("self")
        carrying = own[:, self.carrying] != 0
        hungry = own[:, self.energy] < self.hungry_below
        home = batch.sensor("home")  # offset from the ant to the nest center
        facing = batch.sensor("facing").argmax(axis=1)
        in_chamber = np.all(np.abs(home) <= CHAMBER_HALF, axis=1)
        in_nest = np.all(np.abs(home[:, :2]) <= CHAMBER_HALF[:2] + 2, axis=1) & (-home[:, 2] < NEST_DEPTH)
        food_seen = material.reshape(n, -1) == self.food

        # Decide in priority order; the first rule that applies to an ant wins.
        actions = np.zeros(n, dtype=np.int64)
        decided = np.zeros(n, dtype=bool)

        def take(mask: np.ndarray, chosen: np.ndarray) -> None:
            mask = mask & ~decided
            actions[mask] = chosen[mask]
            decided[mask] = True

        empty_next = near_free & (near_material == 0)
        take(carrying & in_chamber & empty_next.any(axis=1), self.drop[empty_next.argmax(axis=1)])
        decided |= hungry & ~carrying & in_chamber  # wait there to be fed
        food_next = near_material == self.food
        take(~carrying & food_next.any(axis=1), self.pick_up[food_next.argmax(axis=1)])

        # Head somewhere: home with food or when hungry, to visible food, or up and out of the nest.
        goal = np.zeros((n, 3), dtype=np.float32)
        homing = carrying | hungry
        seeking = ~homing & food_seen.any(axis=1)
        leaving = ~homing & ~seeking & in_nest
        goal[homing] = home[homing]
        goal[seeking] = self.cells[np.where(food_seen, self.distance, np.inf).argmin(axis=1)][seeking]
        goal[leaving] = (0, 0, 1)
        heading = (homing | seeking | leaving) & ~decided & np.any(goal != 0, axis=1)
        self.go_toward(goal, heading, homing | leaving, can_step, near_material, facing, take)

        # Wander: usually keep going the way the ant faces, otherwise any possible direction.
        keep = can_step[rows, facing] & (self.rng.random(n) < 0.75)
        take(keep, self.move[facing])
        pick = np.where(can_step, self.rng.random((n, 6)), -1.0)
        take(can_step.any(axis=1), self.move[pick.argmax(axis=1)])
        return actions

    def predict_moves(self, grid: np.ndarray) -> np.ndarray:
        """[n, 6]: whether each move would succeed, by the engine's rule for clinging bodies (see Move.cs).

        A move needs an open target cell inside the world. If nothing solid touches the target, the ant swings
        around a solid face it holds now (first in wrap_preference, not along the move) and lands next to it.
        The world's edge shows as solid in the sensor but cannot be held. Other ants block the landing cell.
        """
        r = self.r
        inside = grid[:, self.material] >= 0
        solid = (grid[:, self.solid] != 0) & inside
        occupied = grid[:, self.occupied] != 0

        def at(cells: np.ndarray, offset: np.ndarray) -> np.ndarray:
            return cells[:, r + offset[2], r + offset[1], r + offset[0]]

        result = np.zeros((len(grid), 6), dtype=bool)
        for d, step in enumerate(self.steps):
            open_ = at(inside, step) & ~at(solid, step)
            touching = np.any([at(solid, step + face) for face in self.steps], axis=0)
            result[:, d] = open_ & touching & ~at(occupied, step)
            swinging = open_ & ~touching
            for held in self.wrap_order:
                if held in (d, self.opposite[d]):
                    continue
                grip = swinging & at(solid, self.steps[held])
                result[:, d] |= grip & ~at(occupied, step + self.steps[held])
                swinging &= ~grip
        return result

    def go_toward(self, goal, active, may_dig, can_step, near_material, facing, take) -> None:
        """Greedy steps: try directions from best to worst while they make progress; dig through soil sometimes."""
        n = len(goal)
        rows = np.arange(n)
        progress = (goal / np.maximum(np.linalg.norm(goal, axis=1, keepdims=True), 1e-6)) @ self.offsets.T
        score = progress + 0.3 * self.rng.random((n, 6))
        score[rows, facing] += 0.15
        open_ = active.copy()
        for d in np.argsort(-score, axis=1).T:  # best direction of every ant first, then second best...
            p = progress[rows, d]
            open_ &= p >= 0
            take(open_ & can_step[rows, d], self.move[d])
            diggable = np.isin(near_material[rows, d], self.diggable)
            take(open_ & may_dig & (p > 0) & diggable & (self.rng.random(n) < 0.35), self.dig[d])


def race(server: sv.Server, name: str, control: bool, policy=None, record: str | None = None) -> None:
    env = server.make("ant_colony", SETTINGS, worlds=WORLDS, seed=11, control=["ant"] if control else [],
                      max_ticks=TICKS, record=record and ROOT / "out" / record)
    ant = env.spec.entity_types["ant"]
    choose = policy(env.spec) if policy else None
    rng = np.random.default_rng(0)
    states = env.reset()
    reward = 0.0
    while not all(s.done for s in states):
        if not control:
            actions = None
        elif choose:
            actions = [{"ant": choose(s.agents["ant"])} for s in states]
        else:
            actions = [{"ant": rng.integers(ant.action_count, size=len(s.agents["ant"]))} for s in states]
        states = env.step(actions)
        if control:
            reward += sum(float(s.agents["ant"].rewards.sum() + s.agents["ant"].departed_rewards.sum()) for s in states)

    delivered = np.mean([s.globals["food_delivered"] for s in states])
    alive = np.mean([s.globals["ants_born"] - s.globals["ants_died"] for s in states]) + SETTINGS["ants"]
    print(f"{name:22} delivered {delivered:6.1f}   ants {alive:6.1f}   " + (f"reward {reward / WORLDS:7.1f}" if control else ""))
    env.close()


with sv.launch(ROOT / "samples" / "AntColony") as server:
    print(f"{TICKS} ticks, mean over {WORLDS} worlds of {SETTINGS['size']}")
    race(server, "random (Python)", control=True)
    race(server, "forager (Python)", control=True, policy=Forager, record="python_forager.svrec")
    race(server, "scripted (C#)", control=False)
    print("replay of a Python-controlled world: out/python_forager.svrec")
