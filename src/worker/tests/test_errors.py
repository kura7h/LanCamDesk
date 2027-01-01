"""Tests for exception classification."""

import unittest

from lancamdesk_worker.errors import classify_exception, extract_device_code


class ClassifyTests(unittest.TestCase):
    def test_extract_device_code(self):
        self.assertEqual(extract_device_code('Error: x, Response: {"error_code": -64302}'), -64302)
        self.assertIsNone(extract_device_code("nothing here"))

    def test_privacy(self):
        err = classify_exception(Exception('Error: Preset ID not found, Response: {"error_code": -64302}'))
        self.assertEqual(err.code, "privacy_mode")

    def test_lockout(self):
        err = classify_exception(Exception("Temporary Suspension: Try again in 1800 seconds"))
        self.assertEqual(err.code, "account_locked")
        self.assertIn("1800", err.message)

    def test_timeout(self):
        self.assertEqual(classify_exception(TimeoutError("timed out")).code, "network")

    def test_other_device_error_hides_raw_response(self):
        err = classify_exception(Exception('Error: Something, Response: {"error_code": -40210, "secret": 1}'))
        self.assertEqual(err.code, "device_error")
        self.assertEqual(err.device_code, -40210)
        self.assertNotIn("secret", err.message)

    def test_internal(self):
        self.assertEqual(classify_exception(KeyError("result")).code, "internal")


if __name__ == "__main__":
    unittest.main()
