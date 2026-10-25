"""Record what the C# scripted ants observe and do, e.g. as data for imitation learning.

The ants keep their own policy (``observe`` instead of ``control``); each step reports the action every ant took,
which is paired with the observation it had before the step by entity id.

    python python/examples/collect_demos.py
"""

import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "python"))  # run without installing the package

import smartvoxels as sv  # noqa: E402


def rows_of(previous_ids: np.ndarray, ids: np.ndarray) -> np.ndarray:
    """Row of each id in previous_ids, or -1 for entities that did not exist then."""
    if len(previous_ids) == 0:
        return np.full(len(ids), -1)
    order = np.argsort(previous_ids)
    rows = order[np.minimum(np.searchsorted(previous_ids, ids, sorter=order), len(order) - 1)]
    return np.where(previous_ids[rows] == ids, rows, -1)


with sv.launch(ROOT / "samples" / "AntColony") as server:
    env = server.make("ant_colony", {"size": [64, 64, 24]}, worlds=4, seed=3, observe=["ant"], max_ticks=500)
    ant = env.spec.entity_types["ant"]
    observations, actions = [], []
    states = env.reset()
    while not states[0].done:
        previous = [s.agents["ant"] for s in states]
        states = env.step()
        for before, state in zip(previous, states):
            now = state.agents["ant"]
            rows = rows_of(before.ids, now.ids)
            known = rows >= 0
            observations.append(before.obs[rows[known]])
            actions.append(ant.from_requests(now.actions[known]))

    obs = np.concatenate(observations)
    act = np.concatenate(actions)
    out = ROOT / "out" / "ant_demos.npz"
    out.parent.mkdir(exist_ok=True)
    np.savez_compressed(out, obs=obs, actions=act, action_names=np.array(ant.action_names))
    print(f"{len(act)} (observation, action) pairs of {obs.shape[1]} floats -> {out.relative_to(ROOT)}")
    counts = np.bincount(act, minlength=ant.action_count)
    for index in np.argsort(-counts)[:6]:
        print(f"  {ant.action_names[index]:14} {counts[index] / len(act):6.1%}")
