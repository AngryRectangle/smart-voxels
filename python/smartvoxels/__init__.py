"""Python client for smartvoxels: build and step C# voxel worlds from Python, and control their entities.

    import numpy as np
    import smartvoxels as sv

    with sv.launch("samples/AntColony") as server:
        print(server.scenarios()["ant_colony"].settings)
        env = server.make("ant_colony", {"size": [64, 64, 24]}, worlds=4, control=["ant"])
        ant = env.spec.entity_types["ant"]          # observation layout and action space
        states = env.reset()
        actions = [{"ant": np.random.randint(ant.action_count, size=len(s.agents["ant"]))} for s in states]
        states = env.step(actions)
"""

from ._wire import PROTOCOL_VERSION, ServerError
from .env import AgentBatch, Env, WorldState
from .server import Server, connect, launch
from .spec import ActuatorSpec, Column, EntityTypeSpec, EnvSpec, Material, ScenarioInfo, SensorSpec, Setting

__all__ = [
    "PROTOCOL_VERSION",
    "ActuatorSpec",
    "AgentBatch",
    "Column",
    "EntityTypeSpec",
    "Env",
    "EnvSpec",
    "Material",
    "ScenarioInfo",
    "SensorSpec",
    "Server",
    "ServerError",
    "Setting",
    "WorldState",
    "connect",
    "launch",
]
