"""What the C# side tells Python about scenarios and environments: settings, observation layout, actions."""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Any

import numpy as np


@dataclass(frozen=True)
class Setting:
    """One scenario setting. ``type`` is int, float, bool, str or list[...]; ``choices`` lists allowed strings."""

    name: str
    type: str
    default: Any
    description: str
    choices: tuple[str, ...] | None = None


@dataclass(frozen=True)
class ScenarioInfo:
    name: str
    description: str
    settings: dict[str, Setting]

    def defaults(self) -> dict[str, Any]:
        return {name: s.default for name, s in self.settings.items()}

    @staticmethod
    def from_json(data: dict) -> ScenarioInfo:
        settings = {
            s["name"]: Setting(s["name"], s["type"], s["default"], s["description"], tuple(s["choices"]) if s.get("choices") else None)
            for s in data["settings"]
        }
        return ScenarioInfo(data["name"], data["description"], settings)


@dataclass(frozen=True)
class Material:
    id: int
    name: str
    solid: bool
    color: str


@dataclass(frozen=True)
class Column:
    name: str
    dtype: str


@dataclass(frozen=True)
class SensorSpec:
    """Where one sensor's values sit in an entity type's flat observation vector, and how to read them."""

    name: str
    kind: str
    shape: tuple[int, ...]
    offset: int
    size: int
    properties: dict[str, Any]

    def view(self, obs: np.ndarray) -> np.ndarray:
        """This sensor's part of observations shaped [..., observation_size], reshaped to [..., *shape]."""
        return obs[..., self.offset : self.offset + self.size].reshape(obs.shape[:-1] + self.shape)


@dataclass(frozen=True)
class ActuatorSpec:
    """One thing an entity can do. The engine addresses it by ``code`` (0 means "no action") plus an argument."""

    name: str
    kind: str
    code: int
    arguments: int
    argument_names: tuple[str, ...] | None
    properties: dict[str, Any]

    def argument(self, argument: str | int) -> int:
        if isinstance(argument, str):
            if self.argument_names is None or argument not in self.argument_names:
                raise KeyError(f"Actuator '{self.name}' has no argument '{argument}'; arguments: {self.argument_names}")
            return self.argument_names.index(argument)
        if not 0 <= argument < self.arguments:
            raise ValueError(f"Actuator '{self.name}' takes arguments 0..{self.arguments - 1}, not {argument}")
        return argument


@dataclass(frozen=True)
class EntityTypeSpec:
    """Everything a policy for one entity type needs: its observation layout and its action space.

    Observations are float32 vectors of ``observation_size`` values: every sensor's output, concatenated in order.
    Actions can be given either as (actuator code, argument) pairs or as one flat index per entity: 0 is "do
    nothing", followed by every (actuator, argument) combination in actuator order (``action_names`` lists them).
    """

    id: int
    name: str
    solid: bool
    locomotion: str
    color: str
    controlled: bool
    reported: bool
    columns: tuple[Column, ...]
    reward_column: str | None
    observation_size: int
    sensors: dict[str, SensorSpec]
    actuators: dict[str, ActuatorSpec]
    action_names: tuple[str, ...] = field(init=False)
    _action_table: np.ndarray = field(init=False, repr=False, compare=False)

    def __post_init__(self) -> None:
        names = ["none"]
        table = [(0, 0)]
        for actuator in self.actuators.values():
            for argument in range(actuator.arguments):
                label = actuator.argument_names[argument] if actuator.argument_names else str(argument)
                names.append(f"{actuator.name}.{label}")
                table.append((actuator.code, argument))
        object.__setattr__(self, "action_names", tuple(names))
        object.__setattr__(self, "_action_table", np.array(table, dtype=np.uint8))

    @property
    def action_count(self) -> int:
        """Size of the flat discrete action space."""
        return len(self.action_names)

    def action(self, actuator: str, argument: str | int = 0) -> int:
        """Flat index of one action, e.g. ``ant.action("move", "pos_x")``."""
        chosen = self.actuators[actuator]
        before = sum(a.arguments for a in self.actuators.values() if a.code < chosen.code)
        return 1 + before + chosen.argument(argument)

    def to_requests(self, flat: np.ndarray) -> np.ndarray:
        """Flat action indices [n] to (actuator code, argument) pairs [n, 2] as the engine takes them."""
        flat = np.asarray(flat)
        if flat.size and (flat.min() < 0 or flat.max() >= self.action_count):
            raise ValueError(f"Flat actions for '{self.name}' must be in 0..{self.action_count - 1}")
        return self._action_table[flat]

    def from_requests(self, requests: np.ndarray) -> np.ndarray:
        """(actuator code, argument) pairs [n, 2] back to flat indices [n], e.g. to imitate observed entities."""
        requests = np.asarray(requests, dtype=np.int64).reshape(-1, 2)
        offsets = np.zeros(256, dtype=np.int64)
        start = 1
        for actuator in self.actuators.values():
            offsets[actuator.code] = start
            start += actuator.arguments
        return np.where(requests[:, 0] == 0, 0, offsets[requests[:, 0]] + requests[:, 1])

    def column(self, name: str) -> int:
        """Index of a column, e.g. to read the "self" sensor whose properties list column names."""
        return [c.name for c in self.columns].index(name)


@dataclass(frozen=True)
class EnvSpec:
    """An environment as built by the server: scenario and resolved settings, world layout, entity types."""

    env: int
    scenario: str
    settings: dict[str, Any]
    worlds: int
    seed: int
    max_ticks: int
    size: tuple[int, int, int]
    materials: tuple[Material, ...]
    globals: tuple[str, ...]
    directions: tuple[str, ...]
    direction_offsets: np.ndarray
    results: tuple[str, ...]
    entity_types: dict[str, EntityTypeSpec]

    @property
    def controlled(self) -> list[str]:
        """Entity types whose actions Python sends."""
        return [t.name for t in self.entity_types.values() if t.controlled]

    @property
    def reported(self) -> list[str]:
        """Entity types whose observations Python receives (controlled plus observed)."""
        return [t.name for t in self.entity_types.values() if t.reported]

    def material(self, name: str) -> Material:
        for material in self.materials:
            if material.name == name:
                return material
        raise KeyError(f"No material '{name}'; materials: {[m.name for m in self.materials]}")

    def result(self, name: str) -> int:
        """Code of an action result, e.g. ``spec.result("no_support")``."""
        return self.results.index(name)

    @staticmethod
    def from_json(data: dict) -> EnvSpec:
        types = {}
        for t in data["entity_types"]:
            sensors = {
                s["name"]: SensorSpec(s["name"], s["kind"], tuple(s["shape"]), s["offset"], s["size"], s["properties"])
                for s in t["sensors"]
            }
            actuators = {
                a["name"]: ActuatorSpec(
                    a["name"], a["kind"], a["code"], a["arguments"],
                    tuple(a["argument_names"]) if a["argument_names"] is not None else None, a["properties"])
                for a in t["actuators"]
            }
            types[t["name"]] = EntityTypeSpec(
                id=t["id"], name=t["name"], solid=t["solid"], locomotion=t["locomotion"], color=t["color"],
                controlled=t["controlled"], reported=t["reported"],
                columns=tuple(Column(c["name"], c["dtype"]) for c in t["columns"]),
                reward_column=t["reward_column"], observation_size=t["observation_size"],
                sensors=sensors, actuators=actuators)
        return EnvSpec(
            env=data["env"], scenario=data["scenario"], settings=data["settings"], worlds=data["worlds"],
            seed=data["seed"], max_ticks=data["max_ticks"], size=tuple(data["size"]),
            materials=tuple(Material(m["id"], m["name"], m["solid"], m["color"]) for m in data["materials"]),
            globals=tuple(data["globals"]), directions=tuple(data["directions"]),
            direction_offsets=np.array(data["direction_offsets"], dtype=np.int64),
            results=tuple(data["results"]), entity_types=types)
