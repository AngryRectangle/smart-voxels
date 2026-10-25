"""End-to-end tests against the AntColony sample's scenario server. Run from the repository root:

    python -m unittest discover -s python/tests
"""

import sys
import unittest
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "python"))

import smartvoxels as sv  # noqa: E402

SMALL = {"size": [40, 40, 24], "ants": 10, "eye_radius": 2}


class AntColonyTests(unittest.TestCase):
    server: sv.Server

    @classmethod
    def setUpClass(cls):
        cls.server = sv.launch(ROOT / "samples" / "AntColony")

    @classmethod
    def tearDownClass(cls):
        cls.server.close()

    def make(self, **kwargs) -> sv.Env:
        options = {"worlds": 2, "seed": 3, "control": ["ant"], **kwargs}
        env = self.server.make("ant_colony", options.pop("settings", SMALL), **options)
        self.addCleanup(env.close)
        return env

    def test_scenarios_describe_their_settings(self):
        info = self.server.scenarios()["ant_colony"]
        self.assertEqual(info.settings["size"].default, [128, 128, 32])
        self.assertEqual(info.settings["eye_radius"].type, "int")
        self.assertTrue(info.settings["delivery_reward"].description)
        self.assertEqual(info.defaults()["ants"], 40)

    def test_spec_describes_observations_and_actions(self):
        spec = self.make().spec
        ant = spec.entity_types["ant"]

        self.assertEqual(spec.settings["eye_radius"], 2)
        self.assertEqual(spec.settings["birth_cost"], 4)
        self.assertEqual(spec.controlled, ["ant"])
        self.assertEqual(list(ant.sensors), ["eyes", "self", "home", "facing"])
        self.assertEqual(ant.sensors["eyes"].shape, (3, 5, 5, 5))
        self.assertEqual(ant.sensors["eyes"].properties["channels"], ["material", "solid", "occupied"])
        self.assertEqual(ant.sensors["self"].properties["columns"], ["energy", "carrying"])
        self.assertEqual(ant.observation_size, 3 * 125 + 2 + 3 + 6)
        self.assertEqual(ant.reward_column, "reward")
        self.assertEqual(ant.action_count, 1 + 4 * 6)
        self.assertEqual(ant.action_names[ant.action("pick_up", "down")], "pick_up.down")
        self.assertEqual(ant.to_requests([0, ant.action("drop", "up")]).tolist(), [[0, 0], [4, 4]])
        self.assertEqual(ant.from_requests([[0, 0], [4, 4]]).tolist(), [0, ant.action("drop", "up")])
        self.assertEqual(spec.material("food").id, 4)
        self.assertEqual(spec.direction_offsets[spec.directions.index("down")].tolist(), [0, 0, -1])

    def test_bad_settings_are_rejected_with_a_reason(self):
        with self.assertRaisesRegex(sv.ServerError, "no setting 'speed'"):
            self.server.make("ant_colony", {"speed": 3})
        with self.assertRaisesRegex(sv.ServerError, "scripted ants need eye_radius >= 2"):
            self.server.make("ant_colony", {**SMALL, "eye_radius": 1})
        with self.assertRaisesRegex(sv.ServerError, "must be int"):
            self.server.make("ant_colony", {"ants": "many"})
        env = self.make(settings={**SMALL, "eye_radius": 1})
        self.assertEqual(env.spec.entity_types["ant"].sensors["eyes"].shape, (3, 3, 3, 3))

    def test_reset_and_step(self):
        env = self.make(max_ticks=5)
        ant = env.spec.entity_types["ant"]
        states = env.reset()

        self.assertEqual([s.seed for s in states], [3, 4])
        batch = states[0].agents["ant"]
        self.assertEqual(batch.obs.shape, (10, ant.observation_size))
        self.assertEqual(batch.obs.dtype, np.float32)
        self.assertTrue(np.all(batch.sensor("self")[:, 0] == 100))
        np.testing.assert_array_equal(batch.sensor("facing").sum(axis=1), np.ones(10))

        rng = np.random.default_rng(1)
        for tick in range(1, 6):
            moves = [{"ant": rng.integers(1, 7, size=len(s.agents["ant"]))} for s in states]
            states = env.step(moves)
            self.assertTrue(all(s.tick == tick for s in states))

        self.assertTrue(all(s.truncated and not s.terminated for s in states))
        batch = states[0].agents["ant"]
        self.assertEqual(len(batch.ids), len(batch.obs))
        self.assertTrue(np.all(batch.actions[:, 0] <= 1))
        self.assertGreater(np.count_nonzero(batch.results == env.spec.result("success")), 0)

    def test_same_seed_and_actions_reproduce_the_run(self):
        def run():
            env = self.make()
            ant = env.spec.entity_types["ant"]
            rng = np.random.default_rng(5)
            states = env.reset()
            for _ in range(30):
                states = env.step([{"ant": rng.integers(ant.action_count, size=len(s.agents["ant"]))} for s in states])
            return [s.agents["ant"].obs.copy() for s in states]

        for a, b in zip(run(), run()):
            np.testing.assert_array_equal(a, b)

    def test_scripted_ants_can_be_observed(self):
        env = self.make(control=[], observe=["ant"])
        self.assertEqual(env.spec.controlled, [])
        env.reset()
        states = env.step()
        batch = states[0].agents["ant"]
        self.assertGreater(np.count_nonzero(batch.actions[:, 0]), 5)

    def test_wrong_action_count_is_rejected(self):
        env = self.make(worlds=1)
        env.reset()
        with self.assertRaisesRegex(sv.ServerError, "got 3 actions for 10 'ant' entities"):
            env.step({"ant": np.zeros(3, dtype=np.int64)})
        self.assertEqual(env.step({"ant": None})[0].tick, 1)


if __name__ == "__main__":
    unittest.main()
