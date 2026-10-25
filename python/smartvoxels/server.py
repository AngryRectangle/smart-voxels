"""Starting or connecting to a C# scenario server."""

from __future__ import annotations

import collections
import queue
import socket
import subprocess
import threading
from pathlib import Path
from typing import Any, Sequence

from ._wire import PROTOCOL_VERSION, Connection
from .env import Env
from .spec import EnvSpec, ScenarioInfo

READY_MARKER = "SMARTVOXELS_READY"


class Server:
    """A connection to a scenario server, and the server process if this client started it.

    The server serves one client and exits when the connection closes, so closing this object (or letting the
    Python process end) also stops the server.
    """

    def __init__(self, connection: Connection, process: subprocess.Popen | None = None, log: collections.deque | None = None):
        self._connection = connection
        self._process = process
        self._log = log if log is not None else collections.deque(maxlen=200)
        self._closed = False
        hello, _ = self._request({"op": "hello", "protocol": PROTOCOL_VERSION})
        self.scenario_names: list[str] = hello["scenarios"]

    def scenarios(self) -> dict[str, ScenarioInfo]:
        """Every scenario the server offers, with its description and settings (types, defaults, descriptions)."""
        response, _ = self._request({"op": "scenarios"})
        return {s["name"]: ScenarioInfo.from_json(s) for s in response["scenarios"]}

    def make(
        self,
        scenario: str,
        settings: dict[str, Any] | None = None,
        *,
        worlds: int = 1,
        seed: int = 0,
        control: Sequence[str] = (),
        observe: Sequence[str] = (),
        max_ticks: int = 0,
        threads: int | None = None,
        record: str | Path | None = None,
    ) -> Env:
        """Builds an environment: ``worlds`` copies of a scenario, stepped together.

        settings: scenario settings by name; missing ones keep their defaults (see ``scenarios()``).
        control: entity types whose actions Python sends; their scripted policies are switched off.
        observe: further entity types whose observations and actions Python receives while their own C# policy
            keeps acting, e.g. to collect demonstrations.
        max_ticks: episodes are truncated at this tick (0 = never).
        threads: worlds stepped in parallel (default: one per core, at most one per world).
        record: path of a replay file (.svrec) for world 0, for the viewer; "{episode}" in it is replaced by the
            episode number, otherwise each episode overwrites the last. Relative to the server's directory.
        """
        request: dict[str, Any] = {
            "op": "make",
            "scenario": scenario,
            "settings": settings or {},
            "worlds": worlds,
            "seed": seed,
            "control": list(control),
            "observe": list(observe),
            "max_ticks": max_ticks,
        }
        if threads is not None:
            request["threads"] = threads
        if record is not None:
            request["record"] = str(Path(record).resolve())
        response, _ = self._request(request)
        return Env(self, EnvSpec.from_json(response["spec"]))

    @property
    def log(self) -> list[str]:
        """Recent output of the server process (build messages, errors)."""
        return list(self._log)

    def close(self) -> None:
        if self._closed:
            return
        self._closed = True
        try:
            self._request({"op": "shutdown"})
        except (OSError, ConnectionError):
            pass
        self._connection.close()
        if self._process is not None:
            try:
                self._process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                self._process.kill()

    def __enter__(self) -> Server:
        return self

    def __exit__(self, *exc) -> None:
        self.close()

    def _request(self, header: dict, body: bytes | bytearray = b"") -> tuple[dict, bytearray]:
        return self._connection.request(header, body)


def connect(port: int, host: str = "127.0.0.1") -> Server:
    """Connects to a server started by hand, e.g. ``dotnet run --project samples/AntColony -- serve --port 5555``."""
    return Server(Connection(socket.create_connection((host, port))))


def launch(
    project: str | Path | None = None,
    *,
    command: Sequence[str] | None = None,
    configuration: str = "Release",
    timeout: float = 300,
    echo: bool = False,
) -> Server:
    """Starts a scenario server and connects to it.

    project: a C# project whose program serves scenarios when run with ``serve`` (e.g. ``samples/AntColony``);
        it is built and started with ``dotnet run``.
    command: instead of a project, the full command that starts a server, e.g. a published executable:
        ``["path/to/AntColony.exe", "serve"]``. "--port 0" is appended.
    timeout: seconds to wait for the server to build and start.
    echo: print the server's output as it arrives.
    """
    if (project is None) == (command is None):
        raise ValueError("Pass either project or command.")
    if command is None:
        command = ["dotnet", "run", "--project", str(project), "-c", configuration, "--", "serve"]
    command = [*command, "--port", "0"]

    process = subprocess.Popen(
        command, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        text=True, encoding="utf-8", errors="replace", bufsize=1)
    log: collections.deque = collections.deque(maxlen=200)
    lines: queue.Queue = queue.Queue()

    def pump() -> None:
        assert process.stdout is not None
        for line in process.stdout:
            line = line.rstrip()
            log.append(line)
            lines.put(line)
            if echo:
                print(f"[server] {line}")
        lines.put(None)

    threading.Thread(target=pump, daemon=True, name="smartvoxels-server-output").start()

    port = None
    while port is None:
        try:
            line = lines.get(timeout=timeout)
        except queue.Empty:
            process.kill()
            raise TimeoutError(f"The server did not start within {timeout} s. Output:\n" + "\n".join(log)) from None
        if line is None:
            raise RuntimeError(f"The server exited with code {process.wait()} before it was ready. Output:\n" + "\n".join(log))
        if line.startswith(READY_MARKER):
            port = int(line.split()[1])

    return Server(Connection(socket.create_connection(("127.0.0.1", port))), process, log)
