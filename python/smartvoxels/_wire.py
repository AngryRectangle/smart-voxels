"""Message framing shared with the C# server (src/SmartVoxels.Server/Wire.cs).

Every message, in both directions, is ``u32 header length, u32 body length, header, body``: the header is a
UTF-8 JSON object and the body holds raw little-endian arrays whose layout the header and the spec determine.
"""

from __future__ import annotations

import json
import socket
import struct

PROTOCOL_VERSION = 1

_PREFIX = struct.Struct("<II")


class ServerError(RuntimeError):
    """The server rejected a request. The connection stays usable."""

    def __init__(self, message: str, kind: str | None = None):
        super().__init__(message)
        self.kind = kind


class Connection:
    """One request, one response, over a TCP socket."""

    def __init__(self, sock: socket.socket):
        sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 1 << 22)
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, 1 << 22)
        self._sock = sock

    def request(self, header: dict, body: bytes | bytearray | memoryview = b"") -> tuple[dict, bytearray]:
        """Sends a request and returns the response header and body. Raises ServerError if it failed."""
        data = json.dumps(header, separators=(",", ":")).encode()
        self._sock.sendall(_PREFIX.pack(len(data), len(body)) + data)
        if len(body):
            self._sock.sendall(body)

        header_length, body_length = _PREFIX.unpack(self._receive(_PREFIX.size))
        response = json.loads(self._receive(header_length))
        payload = self._receive(body_length)
        if not response.get("ok"):
            raise ServerError(response.get("error", "unknown error"), response.get("kind"))
        return response, payload

    def close(self) -> None:
        self._sock.close()

    def _receive(self, count: int) -> bytearray:
        buffer = bytearray(count)
        view = memoryview(buffer)
        received = 0
        while received < count:
            n = self._sock.recv_into(view[received:], count - received)
            if n == 0:
                raise ConnectionError("The smartvoxels server closed the connection.")
            received += n
        return buffer
