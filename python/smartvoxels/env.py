"""Batched environments: many worlds of one scenario, reset and stepped with one round trip each."""

from __future__ import annotations

import struct
from dataclasses import dataclass
from typing import TYPE_CHECKING, Any, Mapping, Sequence

import numpy as np

from .spec import EntityTypeSpec, EnvSpec

if TYPE_CHECKING:
    from .server import Server

ActionInput = Mapping[str, Any]
"""Actions for one world: entity type name -> flat indices [n] or (actuator code, argument) pairs [n, 2]."""


@dataclass
class AgentBatch:
    """The entities of one type in one world after a reset or step. Row i of every array is the same entity."""

    type: EntityTypeSpec
    ids: np.ndarray
    """uint32 [n]: stable entity ids (never reused within a world)."""
    obs: np.ndarray
    """float32 [n, observation_size]: what each entity observes now."""
    rewards: np.ndarray
    """float32 [n]: reward earned during the last step."""
    results: np.ndarray
    """uint8 [n]: outcome of each entity's last action (names in ``spec.results``)."""
    actions: np.ndarray
    """uint8 [n, 2]: the (actuator code, argument) each entity took in the last step."""
    departed_ids: np.ndarray
    """uint32 [k]: entities removed during the last step (died, left the world). They are terminated."""
    departed_rewards: np.ndarray
    """float32 [k]: what the departed entities earned in their last step."""

    def __len__(self) -> int:
        return len(self.ids)

    def sensor(self, name: str) -> np.ndarray:
        """One sensor's observations, shaped [n, *sensor.shape]."""
        return self.type.sensors[name].view(self.obs)


@dataclass
class WorldState:
    """One world after a reset or step."""

    index: int
    tick: int
    episode: int
    seed: int
    terminated: bool
    """The episode ended: every controlled entity is gone, or the scenario says it is over."""
    truncated: bool
    """The episode reached max_ticks."""
    globals: dict[str, float]
    agents: dict[str, AgentBatch]

    @property
    def done(self) -> bool:
        return self.terminated or self.truncated


class Env:
    """A batch of worlds of one scenario, held by the server and stepped together.

    ``reset`` and ``step`` return one ``WorldState`` per world. Pass actions for every controlled entity type in
    every world; entities are matched by row order of the last returned state, and a missing or ``None`` entry
    means "no action" for that type.
    """

    def __init__(self, server: Server, spec: EnvSpec):
        self._server = server
        self.spec = spec
        self._controlled = [t for t in spec.entity_types.values() if t.controlled]
        self._reported = [t for t in spec.entity_types.values() if t.reported]
        self._closed = False

    @property
    def num_worlds(self) -> int:
        return self.spec.worlds

    def reset(self, worlds: Sequence[int] | None = None, seeds: Sequence[int] | None = None) -> list[WorldState]:
        """Starts new episodes in the given worlds (all by default) and returns their states, in that order.

        Without seeds, world i starts at ``seed + i`` the first time and at a seed derived from it later. A world
        that has not been stepped since it was built is kept, so ``make`` followed by ``reset`` builds nothing new.
        """
        request: dict[str, Any] = {"op": "reset", "env": self.spec.env}
        if worlds is not None:
            request["worlds"] = [int(w) for w in worlds]
        if seeds is not None:
            request["seeds"] = [int(s) for s in seeds]
        header, body = self._server._request(request)
        return self._decode(header, body)

    def step(self, actions: Sequence[ActionInput | None] | ActionInput | None = None) -> list[WorldState]:
        """Applies actions, advances every world by one tick, and returns the new states.

        ``actions`` holds one mapping per world (type name -> actions); with a single world the mapping itself
        may be passed. Actions are flat indices [n] (see ``EntityTypeSpec.action_names``) or pairs [n, 2].
        """
        if actions is None:
            actions = [None] * self.num_worlds
        elif isinstance(actions, Mapping):
            if self.num_worlds != 1:
                raise ValueError(f"This environment has {self.num_worlds} worlds; pass a list with one mapping per world.")
            actions = [actions]
        if len(actions) != self.num_worlds:
            raise ValueError(f"Got actions for {len(actions)} worlds; the environment has {self.num_worlds}.")

        body = bytearray()
        for world in actions:
            for t in self._controlled:
                given = None if world is None else world.get(t.name)
                requests = _requests(t, given)
                body += struct.pack("<I", len(requests))
                body += requests.tobytes()
                body += bytes(-len(body) % 4)
        header, payload = self._server._request({"op": "step", "env": self.spec.env}, body)
        return self._decode(header, payload)

    def close(self) -> None:
        if not self._closed:
            self._closed = True
            self._server._request({"op": "close", "env": self.spec.env})

    def __enter__(self) -> Env:
        return self

    def __exit__(self, *exc) -> None:
        self.close()

    def _decode(self, header: dict, body: bytearray) -> list[WorldState]:
        reader = _Reader(body)
        states = []
        for world in header["worlds"]:
            reader.align(8)
            globals_ = reader.take(np.float64, len(self.spec.globals))
            agents = {}
            for t, (n, k) in zip(self._reported, world["agents"]):
                ids = reader.take(np.uint32, n)
                obs = reader.take(np.float32, n * t.observation_size).reshape(n, t.observation_size)
                rewards = reader.take(np.float32, n)
                results = reader.take(np.uint8, n)
                taken = reader.take(np.uint8, 2 * n).reshape(n, 2)
                reader.align(4)
                departed_ids = reader.take(np.uint32, k)
                departed_rewards = reader.take(np.float32, k)
                agents[t.name] = AgentBatch(t, ids, obs, rewards, results, taken, departed_ids, departed_rewards)
            states.append(WorldState(
                index=world["index"], tick=world["tick"], episode=world["episode"], seed=world["seed"],
                terminated=world["terminated"], truncated=world["truncated"],
                globals=dict(zip(self.spec.globals, globals_.tolist())), agents=agents))
        if reader.offset != len(body):
            raise RuntimeError("The server sent more data than the spec describes; client and server disagree on the layout.")
        return states


def _requests(t: EntityTypeSpec, given: Any) -> np.ndarray:
    if given is None:
        return np.zeros((0, 2), dtype=np.uint8)
    array = np.asarray(given)
    if array.ndim == 1:
        return t.to_requests(array.astype(np.int64))
    if array.ndim == 2 and array.shape[1] == 2:
        return np.ascontiguousarray(array, dtype=np.uint8)
    raise ValueError(f"Actions for '{t.name}' must be flat indices [n] or (code, argument) pairs [n, 2], got shape {array.shape}.")


class _Reader:
    def __init__(self, body: bytearray):
        self._body = body
        self.offset = 0

    def take(self, dtype: type, count: int) -> np.ndarray:
        dtype = np.dtype(dtype)
        if count == 0:
            return np.empty(0, dtype=dtype)
        array = np.frombuffer(self._body, dtype=dtype, count=count, offset=self.offset)
        self.offset += count * dtype.itemsize
        return array

    def align(self, alignment: int) -> None:
        self.offset += -self.offset % alignment
