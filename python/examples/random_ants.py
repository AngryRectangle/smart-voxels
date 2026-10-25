"""The smallest loop: ants controlled from Python, acting at random.

    python python/examples/random_ants.py
"""

import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "python"))  # run without installing the package

import smartvoxels as sv  # noqa: E402

with sv.launch(ROOT / "samples" / "AntColony") as server:
    env = server.make(
        "ant_colony",
        {"size": [64, 64, 24], "ants": 20},
        worlds=4,
        seed=1,
        control=["ant"],
        max_ticks=300,
        record=ROOT / "out" / "python_random.svrec",
    )
    ant = env.spec.entity_types["ant"]
    print(f"{ant.name}: observation {ant.observation_size} floats, {ant.action_count} actions")

    rng = np.random.default_rng(0)
    states = env.reset()
    total = 0.0
    while not states[0].done:
        actions = [{"ant": rng.integers(ant.action_count, size=len(s.agents["ant"]))} for s in states]
        states = env.step(actions)
        total += sum(float(s.agents["ant"].rewards.sum() + s.agents["ant"].departed_rewards.sum()) for s in states)

    for s in states:
        print(f"world {s.index}: tick {s.tick}, {len(s.agents['ant'])} ants, globals {s.globals}")
    print(f"total reward {total:.1f}; replay of world 0 in out/python_random.svrec")
