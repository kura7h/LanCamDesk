"""Persistent ``pytapo`` camera session with directional Pan/Tilt helpers."""

from __future__ import annotations

from typing import Any, Callable, Optional

from .errors import (
    DEPENDENCY_MISSING,
    INVALID_PARAMS,
    NOT_CONNECTED,
    WorkerError,
    classify_exception,
)

#: Local HTTPS control on the Tapo C520WS requires the literal user "admin"
#: paired with the TP-Link Cloud account password.
CONTROL_USER = "admin"

DEFAULT_CONTROL_PORT = 443
MIN_STEP = 1
MAX_STEP = 180

#: Unit vectors for ``Tapo.moveMotor(x, y)``: +x pans right, +y tilts up.
DIRECTIONS = {
    "up": (0, 1),
    "down": (0, -1),
    "left": (-1, 0),
    "right": (1, 0),
}

TapoFactory = Callable[[str, str, int], Any]


def default_tapo_factory(host: str, cloud_password: str, control_port: int) -> Any:
    """Create a real ``pytapo.Tapo`` client (performs authentication)."""
    try:
        from pytapo import Tapo  # imported lazily so the worker starts without it
    except ImportError as exc:  # pragma: no cover - depends on environment
        raise WorkerError(
            DEPENDENCY_MISSING,
            "The 'pytapo' package is not installed for the worker's Python. "
            "Run: python -m pip install -r src/worker/requirements.txt",
        ) from exc

    return Tapo(
        host=host,
        user=CONTROL_USER,
        password=cloud_password,
        cloudPassword=cloud_password,
        controlPort=control_port,
        printDebugInformation=False,
        redactConfidentialInformation=True,
    )


def normalize_basic_info(raw: Any) -> dict:
    """Flatten ``getBasicInfo()`` output into a small, stable dictionary.

    pytapo returns ``{"device_info": {"basic_info": {...}}}`` for the classic
    transport and a flat dictionary for KLAP devices. Identifiers such as the
    MAC address or device ID are intentionally not forwarded.
    """
    info: Any = raw
    if isinstance(raw, dict):
        device_info = raw.get("device_info")
        if isinstance(device_info, dict) and isinstance(device_info.get("basic_info"), dict):
            info = device_info["basic_info"]
    if not isinstance(info, dict):
        info = {}

    def pick(*keys: str) -> Optional[str]:
        for key in keys:
            value = info.get(key)
            if value not in (None, ""):
                return str(value)
        return None

    return {
        "model": pick("device_model", "model"),
        "name": pick("device_alias", "alias", "device_name"),
        "firmware": pick("sw_version", "fw_ver", "firmware"),
        "hardware": pick("hw_version", "hw_ver"),
        "deviceType": pick("device_type", "type"),
    }


def compute_offset(direction: str, step: int, invert_x: bool = False, invert_y: bool = False) -> tuple:
    """Return the ``(x, y)`` relative offset for a directional move."""
    if not isinstance(direction, str) or direction.lower() not in DIRECTIONS:
        raise WorkerError(
            INVALID_PARAMS,
            f"Unknown direction '{direction}'. Expected one of: up, down, left, right.",
        )
    if isinstance(step, bool) or not isinstance(step, int):
        raise WorkerError(INVALID_PARAMS, "Step must be an integer.")
    if not MIN_STEP <= step <= MAX_STEP:
        raise WorkerError(INVALID_PARAMS, f"Step must be between {MIN_STEP} and {MAX_STEP}.")

    unit_x, unit_y = DIRECTIONS[direction.lower()]
    x = unit_x * step * (-1 if invert_x else 1)
    y = unit_y * step * (-1 if invert_y else 1)
    return x, y


def _validate_target(host: Any, cloud_password: Any, control_port: Any) -> tuple:
    if not isinstance(host, str) or not host.strip():
        raise WorkerError(INVALID_PARAMS, "Camera host/IP address is required.")
    if any(ch.isspace() for ch in host.strip()) or "/" in host or "@" in host:
        raise WorkerError(INVALID_PARAMS, "Camera host must be a plain IP address or host name.")
    if not isinstance(cloud_password, str) or not cloud_password:
        raise WorkerError(INVALID_PARAMS, "The TP-Link Cloud password is required.")
    if control_port is None:
        control_port = DEFAULT_CONTROL_PORT
    if isinstance(control_port, bool) or not isinstance(control_port, int) or not 1 <= control_port <= 65535:
        raise WorkerError(INVALID_PARAMS, "Control port must be between 1 and 65535.")
    return host.strip(), cloud_password, control_port


class CameraSession:
    """Owns one authenticated ``Tapo`` client and reuses it across commands."""

    def __init__(self, tapo_factory: Optional[TapoFactory] = None):
        self._factory: TapoFactory = tapo_factory or default_tapo_factory
        self._tapo: Any = None
        self._host: Optional[str] = None

    @property
    def is_connected(self) -> bool:
        return self._tapo is not None

    def _create(self, host: Any, cloud_password: Any, control_port: Any) -> Any:
        host, cloud_password, control_port = _validate_target(host, cloud_password, control_port)
        try:
            return self._factory(host, cloud_password, control_port)
        except Exception as exc:
            raise classify_exception(exc) from exc

    def connect(self, host: Any, cloud_password: Any, control_port: Any = DEFAULT_CONTROL_PORT) -> dict:
        """Authenticate, verify with ``getBasicInfo()`` and keep the session."""
        self.disconnect()
        tapo = self._create(host, cloud_password, control_port)
        try:
            info = normalize_basic_info(tapo.getBasicInfo())
        except Exception as exc:
            _safe_close(tapo)
            raise classify_exception(exc) from exc
        self._tapo = tapo
        self._host = str(host).strip()
        return info

    def test_connection(self, host: Any, cloud_password: Any, control_port: Any = DEFAULT_CONTROL_PORT) -> dict:
        """Verify credentials with a throwaway client; the live session is untouched."""
        tapo = self._create(host, cloud_password, control_port)
        try:
            return normalize_basic_info(tapo.getBasicInfo())
        except Exception as exc:
            raise classify_exception(exc) from exc
        finally:
            _safe_close(tapo)

    def get_basic_info(self) -> dict:
        tapo = self._require()
        try:
            return normalize_basic_info(tapo.getBasicInfo())
        except Exception as exc:
            raise classify_exception(exc) from exc

    def move(self, direction: Any, step: Any, invert_x: Any = False, invert_y: Any = False) -> dict:
        """Pan/tilt by ``step`` units in ``direction`` using ``moveMotor(x, y)``."""
        x, y = compute_offset(direction, step, bool(invert_x), bool(invert_y))
        tapo = self._require()
        try:
            # pytapo 3.x converts the offsets with str() itself; pass ints.
            tapo.moveMotor(x, y)
        except Exception as exc:
            raise classify_exception(exc) from exc
        return {"x": x, "y": y}

    def disconnect(self) -> None:
        tapo, self._tapo, self._host = self._tapo, None, None
        if tapo is not None:
            _safe_close(tapo)

    def _require(self) -> Any:
        if self._tapo is None:
            raise WorkerError(NOT_CONNECTED, "Not connected to a camera. Connect first.")
        return self._tapo


def _safe_close(tapo: Any) -> None:
    close = getattr(tapo, "close", None)
    if callable(close):
        try:
            close()
        except Exception:
            pass
