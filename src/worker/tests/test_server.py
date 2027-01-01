"""Tests for the JSON Lines RPC layer and process lifecycle."""

import io
import json
import os
import subprocess
import sys
import threading
import unittest
from pathlib import Path
from unittest import mock

from lancamdesk_worker.camera import CameraSession
from lancamdesk_worker.server import RpcServer

WORKER_DIR = Path(__file__).resolve().parents[1]

BASIC_INFO = {"device_info": {"basic_info": {"device_model": "C520WS", "sw_version": "1.3.2"}}}


def make_server(tapo=None):
    tapo = tapo or mock.MagicMock()
    tapo.getBasicInfo.return_value = BASIC_INFO
    session = CameraSession(tapo_factory=mock.MagicMock(return_value=tapo))
    out = io.StringIO()
    return RpcServer(session, out), out, tapo


def request(server, method, params=None, request_id=1):
    return server.handle_line(json.dumps({"id": request_id, "method": method, "params": params or {}}))


class RpcTests(unittest.TestCase):
    def test_ping(self):
        server, _, _ = make_server()
        response = request(server, "ping")
        self.assertEqual(response, {"id": 1, "ok": True, "result": {"pong": True, "connected": False}})

    def test_connect_and_move(self):
        server, _, tapo = make_server()
        response = request(server, "connect", {"host": "192.0.2.10", "cloudPassword": "pw"})
        self.assertTrue(response["ok"])
        self.assertEqual(response["result"]["model"], "C520WS")

        response = request(
            server, "move", {"direction": "right", "step": 20, "invertX": True, "invertY": False}, 2
        )
        self.assertEqual(response, {"id": 2, "ok": True, "result": {"x": -20, "y": 0}})
        tapo.moveMotor.assert_called_once_with(-20, 0)

    def test_privacy_mode_is_reported_cleanly(self):
        server, _, tapo = make_server()
        request(server, "connect", {"host": "192.0.2.10", "cloudPassword": "pw"})
        tapo.moveMotor.side_effect = Exception('Error: x, Response: {"error_code": -64302}')
        response = request(server, "move", {"direction": "up", "step": 10}, 3)
        self.assertFalse(response["ok"])
        self.assertEqual(response["error"]["code"], "privacy_mode")
        self.assertEqual(response["error"]["deviceCode"], -64302)
        self.assertNotIn("Traceback", json.dumps(response))

    def test_errors_never_echo_password(self):
        factory = mock.MagicMock(side_effect=Exception("Invalid authentication data"))
        server = RpcServer(CameraSession(tapo_factory=factory), io.StringIO())
        response = request(server, "connect", {"host": "192.0.2.10", "cloudPassword": "S3cr3t!"})
        self.assertEqual(response["error"]["code"], "auth_failed")
        self.assertNotIn("S3cr3t!", json.dumps(response))

    def test_unknown_method_and_bad_json(self):
        server, _, _ = make_server()
        self.assertEqual(request(server, "explode")["error"]["code"], "unknown_method")
        self.assertEqual(server.handle_line("{not json")["error"]["code"], "invalid_request")
        self.assertEqual(server.handle_line('{"id": 4}')["error"]["code"], "invalid_request")
        self.assertIsNone(server.handle_line("   "))

    def test_move_missing_params(self):
        server, _, _ = make_server()
        self.assertEqual(request(server, "move", {"direction": "up"})["error"]["code"], "invalid_params")

    def test_run_loop_processes_queue_and_shuts_down(self):
        server, out, tapo = make_server()
        lines = [
            json.dumps({"id": 1, "method": "connect", "params": {"host": "192.0.2.10", "cloudPassword": "pw"}}),
            json.dumps({"id": 2, "method": "move", "params": {"direction": "down", "step": 5}}),
            json.dumps({"id": 3, "method": "disconnect"}),
        ]
        stdin = io.StringIO("\n".join(lines) + "\n")
        self.assertEqual(server.run(stdin), 0)
        messages = [json.loads(line) for line in out.getvalue().splitlines()]
        self.assertEqual(messages[0]["event"], "ready")
        by_id = {m["id"]: m for m in messages if "id" in m}
        self.assertTrue(all(by_id[i]["ok"] for i in (1, 2, 3)))
        tapo.moveMotor.assert_called_once_with(0, -5)
        tapo.close.assert_called()

    def test_shutdown_method_stops_loop(self):
        server, out, _ = make_server()
        reader, writer = os.pipe()
        with os.fdopen(reader, "r", encoding="utf-8") as stdin, os.fdopen(writer, "w", encoding="utf-8") as feed:
            feed.write(json.dumps({"id": 9, "method": "shutdown"}) + "\n")
            feed.flush()
            result = {}
            thread = threading.Thread(target=lambda: result.setdefault("code", server.run(stdin)))
            thread.start()
            thread.join(timeout=5)
            self.assertFalse(thread.is_alive(), "server did not stop after shutdown")
        self.assertEqual(result["code"], 0)
        self.assertIn('"stopping":true', out.getvalue())


class ProcessLifecycleTests(unittest.TestCase):
    """Runs the real worker module as a child process (no camera needed)."""

    def _spawn(self):
        env = dict(os.environ, PYTHONIOENCODING="utf-8", PYTHONDONTWRITEBYTECODE="1")
        return subprocess.Popen(
            [sys.executable, "-u", "-m", "lancamdesk_worker"],
            cwd=WORKER_DIR,
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            env=env,
        )

    def test_ready_ping_and_exit_on_stdin_close(self):
        proc = self._spawn()
        try:
            ready = json.loads(proc.stdout.readline())
            self.assertEqual(ready["event"], "ready")
            self.assertEqual(ready["data"]["protocol"], 1)
            proc.stdin.write(json.dumps({"id": 1, "method": "ping"}) + "\n")
            proc.stdin.flush()
            self.assertTrue(json.loads(proc.stdout.readline())["ok"])
            proc.stdin.close()  # simulates the desktop app going away
            self.assertEqual(proc.wait(timeout=10), 0)
        finally:
            if proc.poll() is None:
                proc.kill()
            proc.stdout.close()
            proc.stderr.close()

    def test_shutdown_request(self):
        proc = self._spawn()
        try:
            proc.stdout.readline()
            proc.stdin.write(json.dumps({"id": 1, "method": "shutdown"}) + "\n")
            proc.stdin.flush()
            self.assertTrue(json.loads(proc.stdout.readline())["result"]["stopping"])
            self.assertEqual(proc.wait(timeout=10), 0)
        finally:
            if proc.poll() is None:
                proc.kill()
            for stream in (proc.stdin, proc.stdout, proc.stderr):
                try:
                    stream.close()
                except OSError:
                    pass


if __name__ == "__main__":
    unittest.main()
