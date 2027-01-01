"""Error model and mapping of raw ``pytapo`` exceptions to stable error codes.

The desktop UI only ever sees a stable ``code`` plus a friendly English
``message``. Raw tracebacks and raw camera responses are never forwarded,
because they can be noisy and may contain device details.
"""

from __future__ import annotations

import re
from typing import Optional

# Stable error codes shared with the desktop client (see docs/IPC.md).
INVALID_REQUEST = "invalid_request"
INVALID_PARAMS = "invalid_params"
UNKNOWN_METHOD = "unknown_method"
NOT_CONNECTED = "not_connected"
DEPENDENCY_MISSING = "dependency_missing"
AUTH_FAILED = "auth_failed"
ACCOUNT_LOCKED = "account_locked"
PRIVACY_MODE = "privacy_mode"
NETWORK = "network"
DEVICE_ERROR = "device_error"
INTERNAL = "internal"

#: Tapo device error code returned for motor moves while Privacy Mode is ON.
PRIVACY_MODE_DEVICE_CODE = -64302

_DEVICE_CODE_RE = re.compile(r'"error_code"\s*:\s*(-?\d+)')
_NETWORK_HINTS = (
    "max retries exceeded",
    "timed out",
    "timeout",
    "connection refused",
    "connection aborted",
    "connection reset",
    "failed to establish a new connection",
    "name or service not known",
    "getaddrinfo failed",
    "no route to host",
    "network is unreachable",
)


class WorkerError(Exception):
    """An error with a stable code and a user-facing English message."""

    def __init__(self, code: str, message: str, device_code: Optional[int] = None):
        super().__init__(message)
        self.code = code
        self.message = message
        self.device_code = device_code

    def to_dict(self) -> dict:
        data = {"code": self.code, "message": self.message}
        if self.device_code is not None:
            data["deviceCode"] = self.device_code
        return data


def extract_device_code(text: str) -> Optional[int]:
    """Return the Tapo ``error_code`` embedded in a pytapo exception message."""
    match = _DEVICE_CODE_RE.search(text or "")
    return int(match.group(1)) if match else None


def _short(text: str, limit: int = 200) -> str:
    # pytapo formats errors as "Error: <msg>, Response: <raw json>". Keep only
    # the human-readable part so raw device payloads never reach the UI.
    head = (text or "").split(", Response:", 1)[0].strip()
    return head if len(head) <= limit else head[: limit - 3] + "..."


def classify_exception(exc: BaseException) -> WorkerError:
    """Map any exception raised while talking to the camera to a WorkerError."""
    if isinstance(exc, WorkerError):
        return exc

    text = str(exc)
    lowered = text.lower()
    device_code = extract_device_code(text)

    if device_code == PRIVACY_MODE_DEVICE_CODE:
        return WorkerError(
            PRIVACY_MODE,
            "Privacy Mode is ON, so the camera cannot move. "
            "Turn Privacy Mode off in the Tapo app and try again.",
            device_code,
        )

    if "invalid authentication data" in lowered:
        return WorkerError(
            AUTH_FAILED,
            "Authentication failed. Check the TP-Link Cloud password "
            "(the control username is always 'admin' for this camera).",
            device_code,
        )

    if "temporary suspension" in lowered:
        return WorkerError(
            ACCOUNT_LOCKED,
            "The camera temporarily blocked logins after failed attempts. "
            + _short(text),
            device_code,
        )

    if isinstance(exc, (TimeoutError, ConnectionError)) or any(
        hint in lowered for hint in _NETWORK_HINTS
    ):
        return WorkerError(
            NETWORK,
            "Cannot reach the camera. Check the host/IP address, that this PC "
            "is on the same LAN or private VPN, and that the camera is online.",
            device_code,
        )

    if isinstance(exc, OSError):
        # requests.RequestException derives from OSError (IOError).
        return WorkerError(
            NETWORK,
            "Network error while talking to the camera: " + _short(text),
            device_code,
        )

    if device_code is not None:
        return WorkerError(
            DEVICE_ERROR,
            f"The camera rejected the request (error {device_code}): {_short(text)}",
            device_code,
        )

    if isinstance(exc, (KeyError, TypeError, AttributeError, IndexError)):
        return WorkerError(
            INTERNAL,
            f"Unexpected response from the camera ({type(exc).__name__}).",
        )

    return WorkerError(DEVICE_ERROR, _short(text) or type(exc).__name__)
