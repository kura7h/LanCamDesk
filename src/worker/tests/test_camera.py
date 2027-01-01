"""Unit tests for the camera session using a mocked Tapo client."""

import unittest
from unittest import mock

from lancamdesk_worker.camera import CONTROL_USER, CameraSession, compute_offset, normalize_basic_info
from lancamdesk_worker.errors import (
    AUTH_FAILED,
    INVALID_PARAMS,
    NETWORK,
    NOT_CONNECTED,
    PRIVACY_MODE,
    WorkerError,
)

BASIC_INFO = {
    "device_info": {
        "basic_info": {
            "device_model": "C520WS",
            "device_alias": "Garden",
            "sw_version": "1.3.2 Build 261029 Rel.69496n",
            "hw_version": "2.0",
            "device_type": "SMART.IPCAMERA",
            "mac": "00-00-00-00-00-00",
        }
    }
}

PRIVACY_ERROR = Exception(
    'Error: Preset ID not found, Response: {"error_code": -64302, "result": {}}'
)


def make_session():
    tapo = mock.MagicMock(name="Tapo")
    tapo.getBasicInfo.return_value = BASIC_INFO
    factory = mock.MagicMock(name="factory", return_value=tapo)
    return CameraSession(tapo_factory=factory), factory, tapo


class ConnectTests(unittest.TestCase):
    def test_connect_returns_normalized_info_and_keeps_session(self):
        session, factory, tapo = make_session()
        info = session.connect("192.0.2.10", "cloud-pass", 443)

        factory.assert_called_once_with("192.0.2.10", "cloud-pass", 443)
        tapo.getBasicInfo.assert_called_once_with()
        self.assertTrue(session.is_connected)
        self.assertEqual(info["model"], "C520WS")
        self.assertEqual(info["name"], "Garden")
        self.assertEqual(info["firmware"], "1.3.2 Build 261029 Rel.69496n")
        self.assertEqual(info["hardware"], "2.0")
        self.assertNotIn("mac", info)

    def test_session_is_reused_across_moves(self):
        session, factory, tapo = make_session()
        session.connect("192.0.2.10", "pw")
        session.move("left", 10)
        session.move("up", 10)
        self.assertEqual(factory.call_count, 1)
        self.assertEqual(tapo.moveMotor.call_count, 2)

    def test_default_factory_uses_admin_and_cloud_password(self):
        with mock.patch("pytapo.Tapo") as tapo_cls:
            from lancamdesk_worker.camera import default_tapo_factory

            default_tapo_factory("192.0.2.10", "secret", 443)
        kwargs = tapo_cls.call_args.kwargs
        self.assertEqual(kwargs["user"], CONTROL_USER)
        self.assertEqual(CONTROL_USER, "admin")
        self.assertEqual(kwargs["password"], "secret")
        self.assertEqual(kwargs["cloudPassword"], "secret")
        self.assertEqual(kwargs["host"], "192.0.2.10")

    def test_auth_failure_is_classified(self):
        factory = mock.MagicMock(side_effect=Exception("Invalid authentication data"))
        session = CameraSession(tapo_factory=factory)
        with self.assertRaises(WorkerError) as ctx:
            session.connect("192.0.2.10", "wrong")
        self.assertEqual(ctx.exception.code, AUTH_FAILED)
        self.assertFalse(session.is_connected)

    def test_network_failure_is_classified(self):
        factory = mock.MagicMock(side_effect=OSError("Max retries exceeded with url"))
        session = CameraSession(tapo_factory=factory)
        with self.assertRaises(WorkerError) as ctx:
            session.connect("192.0.2.10", "pw")
        self.assertEqual(ctx.exception.code, NETWORK)

    def test_validation(self):
        session, factory, _ = make_session()
        for host, pw in (("", "pw"), ("  ", "pw"), ("a b", "pw"), ("h/x", "pw"), ("192.0.2.1", "")):
            with self.assertRaises(WorkerError) as ctx:
                session.connect(host, pw)
            self.assertEqual(ctx.exception.code, INVALID_PARAMS)
        factory.assert_not_called()

    def test_test_connection_does_not_replace_session(self):
        session, factory, tapo = make_session()
        session.connect("192.0.2.10", "pw")
        other = mock.MagicMock()
        other.getBasicInfo.return_value = {"device_model": "C520WS"}
        factory.return_value = other
        info = session.test_connection("192.0.2.11", "pw")
        self.assertEqual(info["model"], "C520WS")
        other.close.assert_called_once_with()
        session.move("right", 5)
        tapo.moveMotor.assert_called_once_with(5, 0)

    def test_disconnect_closes_client(self):
        session, _, tapo = make_session()
        session.connect("192.0.2.10", "pw")
        session.disconnect()
        tapo.close.assert_called_once_with()
        self.assertFalse(session.is_connected)


class MoveTests(unittest.TestCase):
    def test_directions_with_step(self):
        session, _, tapo = make_session()
        session.connect("192.0.2.10", "pw")
        expected = {"up": (0, 15), "down": (0, -15), "left": (-15, 0), "right": (15, 0)}
        for direction, (x, y) in expected.items():
            tapo.moveMotor.reset_mock()
            result = session.move(direction, 15)
            tapo.moveMotor.assert_called_once_with(x, y)
            self.assertEqual(result, {"x": x, "y": y})

    def test_inversion(self):
        self.assertEqual(compute_offset("right", 10, invert_x=True), (-10, 0))
        self.assertEqual(compute_offset("left", 10, invert_x=True), (10, 0))
        self.assertEqual(compute_offset("up", 10, invert_y=True), (0, -10))
        self.assertEqual(compute_offset("down", 10, invert_y=True), (0, 10))
        # Inverting one axis never affects the other.
        self.assertEqual(compute_offset("up", 10, invert_x=True), (0, 10))
        self.assertEqual(compute_offset("left", 10, invert_y=True), (-10, 0))

    def test_case_insensitive_direction(self):
        self.assertEqual(compute_offset("Up", 3), (0, 3))

    def test_invalid_move_params(self):
        for direction, step in (("diagonal", 10), ("up", 0), ("up", 181), ("up", "10"), ("up", True), ("up", 2.5)):
            with self.assertRaises(WorkerError) as ctx:
                compute_offset(direction, step)
            self.assertEqual(ctx.exception.code, INVALID_PARAMS)

    def test_move_requires_connection(self):
        session, _, _ = make_session()
        with self.assertRaises(WorkerError) as ctx:
            session.move("up", 10)
        self.assertEqual(ctx.exception.code, NOT_CONNECTED)

    def test_privacy_mode_error(self):
        session, _, tapo = make_session()
        session.connect("192.0.2.10", "pw")
        tapo.moveMotor.side_effect = PRIVACY_ERROR
        with self.assertRaises(WorkerError) as ctx:
            session.move("up", 10)
        self.assertEqual(ctx.exception.code, PRIVACY_MODE)
        self.assertEqual(ctx.exception.device_code, -64302)
        self.assertIn("Privacy Mode", ctx.exception.message)
        self.assertNotIn("Response", ctx.exception.message)
        # The session survives so the user can retry after disabling privacy mode.
        self.assertTrue(session.is_connected)


class NormalizeTests(unittest.TestCase):
    def test_flat_klap_shape(self):
        info = normalize_basic_info({"model": "C520WS", "alias": "Cam", "fw_ver": "1.0"})
        self.assertEqual((info["model"], info["name"], info["firmware"]), ("C520WS", "Cam", "1.0"))

    def test_garbage(self):
        self.assertEqual(normalize_basic_info(None)["model"], None)


if __name__ == "__main__":
    unittest.main()
