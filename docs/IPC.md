# LanCamDesk worker IPC protocol (v1)

The desktop UI (C# / Avalonia) and the camera worker (Python / `pytapo`) talk
over the worker's **stdin/stdout** using **JSON Lines**: one UTF-8 JSON object
per line. The UI owns the worker as a child process.

## Why stdin/stdout JSON Lines

| Requirement | How it is met |
| --- | --- |
| Low PTZ latency | No network stack, no HTTP framing: a move is one line in, one line out. |
| Persistent `pytapo` session | The worker is long-running and keeps one authenticated `Tapo` client across clicks. |
| Guaranteed cleanup | The worker exits when stdin closes; the UI also puts it in a Windows Job Object with `KILL_ON_JOB_CLOSE`, so it dies even if the UI crashes. No ports are opened. |
| Secrets stay private | Credentials travel only over the private pipe — never on the command line, in environment variables or on a loopback port. |
| Phase 2 streaming/progress | Unsolicited `event` messages (e.g. download progress) are already part of the protocol. |
| Future UI migration | Any language that can spawn a process and read/write lines can drive the worker. |

## Launch

```
<python> -u -m lancamdesk_worker        (working directory: src/worker)
```

`stdout` carries protocol messages only. Everything else (library prints,
warnings, diagnostics) goes to `stderr`, which the UI writes to its redacted log.

## Messages

Request (UI → worker):

```json
{"id": 7, "method": "move", "params": {"direction": "left", "step": 15, "invertX": false, "invertY": false}}
```

Success / error response (worker → UI):

```json
{"id": 7, "ok": true, "result": {"x": -15, "y": 0}}
{"id": 7, "ok": false, "error": {"code": "privacy_mode", "message": "Privacy Mode is ON, ...", "deviceCode": -64302}}
```

Event (worker → UI, no `id`):

```json
{"event": "ready", "data": {"workerVersion": "0.1.0", "protocol": 1, "pytapoVersion": "3.4.18", "python": "3.14.6"}}
```

The worker always emits `ready` first. `pytapoVersion` is `null` if `pytapo` is not installed.

## Methods

| Method | Params | Result |
| --- | --- | --- |
| `ping` | – | `{"pong": true, "connected": bool}` (answered immediately, even while busy) |
| `connect` | `host`, `cloudPassword`, `controlPort` (default 443) | device info (below); keeps the session |
| `test_connection` | same as `connect` | device info; uses a throwaway client, the live session is untouched |
| `get_basic_info` | – | device info |
| `move` | `direction` (`up`/`down`/`left`/`right`), `step` (1–180), `invertX`, `invertY` | `{"x": int, "y": int}` passed to `moveMotor(x, y)` |
| `disconnect` | – | `{"connected": false}` |
| `shutdown` | – | `{"stopping": true}`; the worker then exits |

Device info: `{"model", "name", "firmware", "hardware", "deviceType"}` (strings or `null`).
The control username is always `admin` (Tapo C520WS local control requirement).

Direction mapping: `right` = `+x`, `left` = `-x`, `up` = `+y`, `down` = `-y`,
multiplied by `step`, then negated per inverted axis.

Camera commands are executed **one at a time** on a single worker thread. The UI
additionally blocks new PTZ clicks while a move is in flight.

## Error codes

| Code | Meaning |
| --- | --- |
| `invalid_request` / `invalid_params` / `unknown_method` | Malformed request |
| `not_connected` | `connect` has not succeeded yet |
| `dependency_missing` | `pytapo` is not installed for this Python |
| `auth_failed` | Wrong TP-Link Cloud password |
| `account_locked` | Camera temporarily blocks logins after failures |
| `privacy_mode` | Device error `-64302`: Privacy Mode blocks motor movement |
| `network` | Host unreachable / timeout |
| `device_error` | Other camera error (`deviceCode` set when known) |
| `internal` | Unexpected response shape |

Client-side codes added by the UI: `timeout`, `worker_exited`, `worker_unavailable`, `python_missing`.

`pytapo` itself transparently handles `-64303` (cruise active) and `-40401` (expired session).
