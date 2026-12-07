from contextlib import redirect_stdout
from io import StringIO
import unittest
from unittest.mock import patch

import naga_scroll_probe as naga


class ProfileStateTests(unittest.TestCase):
    def test_redundant_driver_mode_request_does_not_write(self):
        with patch.object(naga, "profile_state", return_value=(3, 2)), patch.object(
            naga, "send_report"
        ) as send, redirect_stdout(StringIO()):
            naga.change_state(None, mode=3)

        send.assert_not_called()

    def test_entering_driver_mode_restores_the_original_slot(self):
        with patch.object(
            naga, "profile_state", side_effect=[(0, 2), (3, 1), (3, 2)]
        ), patch.object(naga, "onboard_slots", return_value=(1, 2)), patch.object(
            naga, "send_report"
        ) as send, patch.object(naga.time, "sleep"), redirect_stdout(StringIO()):
            naga.change_state(None, mode=3)

        reports = [call.args[1] for call in send.call_args_list]
        self.assertEqual(
            [(report[7], report[8], bytes(report[9 : 9 + report[6]])) for report in reports],
            [(0x00, 0x04, b"\x03\x00"), (0x05, 0x04, b"\x02")],
        )

    def test_unconfirmed_slot_restore_is_reported(self):
        with patch.object(
            naga, "profile_state", side_effect=[(0, 2), (3, 1), (3, 1)]
        ), patch.object(naga, "onboard_slots", return_value=(1, 2)), patch.object(
            naga, "send_report"
        ), patch.object(naga.time, "sleep"), redirect_stdout(StringIO()):
            with self.assertRaisesRegex(RuntimeError, "did not read back"):
                naga.change_state(None, mode=3)


if __name__ == "__main__":
    unittest.main()
