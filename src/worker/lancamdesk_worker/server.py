"""JSON Lines RPC server over stdin/stdout (protocol: docs/IPC.md).

* One JSON object per line, UTF-8.
* Requests:  ``{"id": 1, "method": "move", "params": {...}}``
* Responses: ``{"id": 1, "ok": true, "result": {...}}`` or
             ``{"id": 1, "ok": false, "error": {"code": "...", "message": "..."}}``
* Events:    ``{"event": "ready", "data": {...}}`` (no ``id``)

Camera commands run one at a time on a single background thread so the
``pytapo`` session is never used concurrently. ``ping`` and ``shutdown`` are
answered immediately by the reader thread. The worker exits when stdin is
closed, so it can never outlive the desktop app that owns its pipes.
"""

from __future__ import annotations

import json
import queue
import sys
import threading
from typing import Any, Callable, Dict, Optional, TextIO

from . import PROTOCOL_VERSION, __version__
from .camera import DEFAULT_CONTROL_PORT, CameraSession
from .errors import (
    INTERNAL,
    INVALID_PARAMS,
    INVALID_REQUEST,
    UNKNOWN_METHOD,
    WorkerError,
    classify_exception,
)

_INLINE_METHODS = {"ping", "shutdown"}


def _pytapo_version() -> Optional[str]:
    try:
        from importlib.metadata import PackageNotFoundError, version

        try:
            return version("pytapo")
        except PackageNotFoundError:
            return None
    except Exception:  # pragma: no cover
        return None


class RpcServer:
    def __init__(self, session: CameraSession, out_stream: TextIO):
        self._session = session
        self._out = out_stream
        self._write_lock = threading.Lock()
        self._queue: "queue.Queue[Optional[dict]]" = queue.Queue()
        self._shutdown = threading.Event()
        self._handlers: Dict[str, Callable[[dict], Any]] = {
            "ping": self._ping,
            "connect": self._connect,
            "test_connection": self._test_connection,
            "get_basic_info": lambda _p: self._session.get_basic_info(),
            "move": self._move,
            "disconnect": self._disconnect,
            "shutdown": self._shutdown_method,
        }

    # ------------------------------------------------------------------ output
    def send(self, message: dict) -> None:
        line = json.dumps(message, separators=(",", ":"), ensure_ascii=False)
        with self._write_lock:
            try:
                self._out.write(line + "\n")
                self._out.flush()
            except (OSError, ValueError):
                # The client closed the pipe; nothing left to talk to.
                self._shutdown.set()

    def emit_event(self, name: str, data: Optional[dict] = None) -> None:
        self.send({"event": name, "data": data or {}})

    # ------------------------------------------------------------- dispatching
    @staticmethod
    def parse(line: str) -> dict:
        try:
            message = json.loads(line.lstrip("\ufeff"))
        except (json.JSONDecodeError, ValueError) as exc:
            raise WorkerError(INVALID_REQUEST, "Request is not valid JSON.") from exc
        if not isinstance(message, dict) or not isinstance(message.get("method"), str):
            raise WorkerError(INVALID_REQUEST, "Request must be an object with a 'method'.")
        params = message.get("params")
        if params is None:
            message["params"] = {}
        elif not isinstance(params, dict):
            raise WorkerError(INVALID_REQUEST, "'params' must be an object.")
        return message

    def execute(self, message: dict) -> dict:
        """Run one parsed request and build its response (no I/O)."""
        request_id = message.get("id")
        handler = self._handlers.get(message["method"])
        try:
            if handler is None:
                raise WorkerError(UNKNOWN_METHOD, f"Unknown method '{message['method']}'.")
            result = handler(message["params"])
            return {"id": request_id, "ok": True, "result": result if result is not None else {}}
        except WorkerError as err:
            return {"id": request_id, "ok": False, "error": err.to_dict()}
        except Exception as exc:  # never let a bad request kill the worker
            err = classify_exception(exc)
            if err.code == INTERNAL:
                print(f"[worker] internal error: {type(exc).__name__}", file=sys.stderr)
            return {"id": request_id, "ok": False, "error": err.to_dict()}

    def handle_line(self, line: str) -> Optional[dict]:
        """Parse and execute synchronously. Used by tests and simple callers."""
        if not line.strip():
            return None
        try:
            message = self.parse(line)
        except WorkerError as err:
            return {"id": None, "ok": False, "error": err.to_dict()}
        return self.execute(message)

    # ---------------------------------------------------------------- handlers
    def _ping(self, _params: dict) -> dict:
        return {"pong": True, "connected": self._session.is_connected}

    @staticmethod
    def _target(params: dict) -> tuple:
        return (
            params.get("host"),
            params.get("cloudPassword"),
            params.get("controlPort", DEFAULT_CONTROL_PORT),
        )

    def _connect(self, params: dict) -> dict:
        return self._session.connect(*self._target(params))

    def _test_connection(self, params: dict) -> dict:
        return self._session.test_connection(*self._target(params))

    def _move(self, params: dict) -> dict:
        step = params.get("step")
        if isinstance(step, float) and step.is_integer():
            step = int(step)
        if "direction" not in params or step is None:
            raise WorkerError(INVALID_PARAMS, "'direction' and 'step' are required.")
        return self._session.move(
            params["direction"],
            step,
            bool(params.get("invertX", False)),
            bool(params.get("invertY", False)),
        )

    def _disconnect(self, _params: dict) -> dict:
        self._session.disconnect()
        return {"connected": False}

    def _shutdown_method(self, _params: dict) -> dict:
        self._shutdown.set()
        return {"stopping": True}

    # -------------------------------------------------------------- main loop
    def _command_loop(self) -> None:
        while True:
            message = self._queue.get()
            if message is None:
                return
            self.send(self.execute(message))

    def run(self, in_stream: TextIO) -> int:
        self.emit_event(
            "ready",
            {
                "workerVersion": __version__,
                "protocol": PROTOCOL_VERSION,
                "pytapoVersion": _pytapo_version(),
                "python": sys.version.split()[0],
            },
        )
        worker = threading.Thread(target=self._command_loop, name="camera-commands", daemon=True)
        worker.start()

        for line in in_stream:
            if not line.strip():
                continue
            try:
                message = self.parse(line)
            except WorkerError as err:
                self.send({"id": None, "ok": False, "error": err.to_dict()})
                continue
            if message["method"] in _INLINE_METHODS:
                self.send(self.execute(message))
            else:
                self._queue.put(message)
            if self._shutdown.is_set():
                break

        # stdin closed or shutdown requested: stop accepting work and clean up.
        self._shutdown.set()
        self._queue.put(None)
        worker.join(timeout=2.0)
        closer = threading.Thread(target=self._session.disconnect, daemon=True)
        closer.start()
        closer.join(timeout=2.0)
        return 0


def main() -> int:
    # Keep the real stdout exclusively for protocol messages; anything printed
    # by libraries (pytapo prints warnings) is redirected to stderr.
    protocol_out = sys.stdout
    sys.stdout = sys.stderr
    for stream in (protocol_out, sys.stdin, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", newline="\n" if stream is protocol_out else None)
        except (AttributeError, ValueError):
            pass

    server = RpcServer(CameraSession(), protocol_out)
    try:
        return server.run(sys.stdin)
    except KeyboardInterrupt:
        return 0
