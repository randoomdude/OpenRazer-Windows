import io
import json
import random
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import naga_buttons as b
import naga_gui_backend as gui


class Codec(unittest.TestCase):
    def test_catalog(self):
        self.assertEqual(len(b.BUTTON_CATALOG), 33)
        for bid, row in b.BUTTON_CATALOG.items():
            block = bytes.fromhex(row["DefaultRaw"])
            decoded = b.decode_block(block)
            self.assertNotEqual(decoded["Kind"], "raw")
            self.assertEqual(b.encode_block(decoded), block)
            self.assertTrue(b.is_default_block(bid, 0, block))
            self.assertTrue(b.is_default_block(bid, 1, bytes(7)))
        for bid, raw in [(64, "0202001e000000"), (52, "0e036800140000"),
                         (128, "00000000000000"), (57, "0c010100000000")]:
            self.assertTrue(b.is_default_block(bid, 0, bytes.fromhex(raw)))

    def test_classes(self):
        for raw, kind in [
            ("00010000000000", "disabled"), ("01010400000000", "mouse"),
            ("02020346000000", "keyboard"), ("03031234050000", "macro"),
            ("04021234000000", "macro"), ("05021234000000", "macro"),
            ("0f021234000000", "macro"), ("06020304000000", "dpi"),
            ("06050501900320", "dpi"), ("07020304000000", "profile"),
            ("0a020221000000", "media"), ("0a02ffff000000", "media"),
            ("0b010100000000", "double_click"), ("0c013900000000", "hypershift"),
            ("0d04041e012c00", "turbo_keyboard"), ("0e030100140000", "turbo_mouse"),
            ("12010100000000", "scroll_mode"), ("12010200000000", "raw"),
            ("0101ff00000000", "raw"), ("0202004f000001", "raw"),
            ("06010400000000", "raw"), ("fe010100000000", "raw")]:
            with self.subTest(raw=raw):
                item = b.decode_block(bytes.fromhex(raw))
                self.assertEqual(item["Kind"], kind)
                if kind != "raw":
                    item.pop("Raw")
                self.assertEqual(b.encode_block(item).hex(), raw)
        self.assertEqual(b.decode_block(b.encode_block(dict(Kind="keyboard", Usage=79)))["Label"], "Right Arrow")
        self.assertEqual(b.decode_block(bytes.fromhex("02020346000000"))["Label"], "LCtrl+LShift+Prnt Scrn")
        self.assertEqual(b.decode_block(bytes.fromhex("06050501900320"))["Params"]["Y"], 800)

    def test_random_and_invalid(self):
        rng = random.Random(42)
        for _ in range(10000):
            data = rng.getrandbits(56).to_bytes(7, "big")
            self.assertEqual(b.encode_block(b.decode_block(data)), data)
        for invalid in ("ab", "zz"*7, {}, {"Kind": "mouse", "Button": 255}):
            with self.assertRaises(ValueError):
                b.encode_block(invalid)


def row(bid, block, layer=0):
    return dict(ButtonId=bid, Layer=layer, Raw=block.hex())


class Profiles(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def test_store(self):
        data = dict(Name="One", Id="one", Buttons=[row(1, b.LEFT)], Dpi={"Active": 2}, Wheel=[1])
        saved = b.save_local_profile(data, self.root)
        self.assertEqual(saved, b.read_local_profile("one", self.root))
        (self.root / "bad.json").write_text("{")
        self.assertEqual(b.list_local_profiles(self.root), [saved])
        with patch.object(b.os, "replace", side_effect=OSError):
            with self.assertRaises(OSError):
                b.save_local_profile(dict(data, Name="New"), self.root)
        self.assertEqual(b.read_local_profile("one", self.root), saved)
        self.assertFalse(list(self.root.glob("tmp*")))
        b.delete_local_profile("one", self.root)
        self.assertEqual(b.list_local_profiles(self.root), [])

    def test_ids(self):
        for pid in ("../foo", "a/b", "a\\b", "a:b", "NUL", "com1", "LPT9", "con", "aux", ".", "", "abc. "):
            with self.assertRaises(ValueError):
                b.save_local_profile(dict(Id=pid, Buttons=[]), self.root)

    def cli(self, *args):
        out = io.StringIO()
        with patch("sys.argv", ["backend", *args, "--profiles-dir", str(self.root)]), redirect_stdout(out):
            gui.main()
        return json.loads(out.getvalue())

    def test_offline(self):
        with patch.object(gui, "usb_inventory", side_effect=AssertionError):
            saved = self.cli("local-profile-save", "--profile-id", "x", "--payload-json",
                             json.dumps({"Buttons": [row(1, b.LEFT)]}))
            self.assertEqual(saved["LocalProfile"]["Id"], "x")
            self.assertEqual(self.cli("local-profiles")["LocalProfiles"], saved["LocalProfiles"])
            self.assertEqual(self.cli("local-profile-read", "--profile-id", "x"), saved)
            self.assertEqual(self.cli("local-profile-delete", "--profile-id", "x")["LocalProfiles"], [])


class Device(unittest.TestCase):
    cli = Profiles.cli

    def setUp(self):
        Profiles.setUp(self)
        self.ids = [1, 2, 64, 201]
        self.state = (0, 2)
        self.data = {(bank, bid, layer): b.LEFT if bid == 1 and not layer else bytes(7)
                     for bank in range(3) for bid in self.ids for layer in (0, 1)}
        self.reads = []
        self.writes = []
        self.reject = None
        self.stale = False
        self.mirror = False
        self.drift = False
        for mock in (patch.object(b.naga, "query", side_effect=self.query),
                     patch.object(b.naga, "profile_state", side_effect=lambda h: self.state),
                     patch.object(b.naga, "onboard_slots", return_value=(1, 2)),
                     patch.object(b.naga, "send_report", side_effect=AssertionError("No real I/O"))):
            mock.start()
            self.addCleanup(mock.stop)

    def query(self, handle, cls, cmd, size, first_argument=0, extra_arguments=(), echo_bytes=0):
        self.assertEqual(cls, 2)
        if cmd == 132:
            return 2, bytes([len(self.ids), *self.ids])
        self.assertEqual((size, echo_bytes), (10, 2))
        bid, layer, *data = extra_arguments
        key = first_argument, bid, layer
        if cmd == 12:
            self.writes.append(key)
            if key == self.reject:
                return 3, b""
            self.data[key] = bytes(data)
            if first_argument == 2 and self.mirror:
                self.data[0, bid, layer] = bytes(data)
            if self.drift:
                self.state = (0, 1)
        else:
            self.assertEqual(cmd, 140)
            self.reads.append(key)
            if self.stale and self.writes:
                self.stale = False
                return 2, bytes([first_argument, bid, 1]) + bytes(7)
        return 2, bytes([first_argument, bid, int(bid == 64)]) + self.data[key]

    def apply(self, rows, bank=2, **opts):
        return b.apply_buttons(None, bank, rows, (0, 2), profiles_dir=self.root, **opts)

    def test_map(self):
        self.state = (3, 2)
        self.data[2, 64, 0] = bytes.fromhex("0202004f000000")
        mapping = b.read_button_map(None)
        self.assertTrue(mapping["Warnings"])
        self.assertEqual(self.reads, [(bank, bid, layer) for bank in (2, 0)
                                      for layer in (0, 1) for bid in self.ids])
        side = mapping["Buttons"][2]
        self.assertEqual(side["Standard"]["StoredFlag"], 1)
        self.assertFalse(side["Standard"]["MatchesLive"])
        self.assertEqual(side["Standard"]["Label"], "Right Arrow")
        self.assertEqual(side["Hypershift"]["Kind"], "disabled")
        self.assertEqual(mapping["Buttons"][-1]["Group"], "Other")
        self.assertIsNone(b.read_button_map(None, layers=[1])["Buttons"][0]["Standard"])

    def test_guard_and_swap(self):
        with self.assertRaises(b.ButtonOperationError):
            self.apply([row(1, bytes(7))])
        self.assertFalse(self.writes)
        report = self.apply([row(1, bytes(7)), row(2, b.LEFT)])
        self.assertEqual(self.writes, [(2, 2, 0), (0, 2, 0), (2, 1, 0), (0, 1, 0)])
        self.assertEqual(report["LiveSyncedCount"], 2)
        self.assertEqual(len(b.list_local_profiles(self.root / "_backups")), 1)

    def test_diff_and_sync(self):
        self.data[0, 64, 1] = b.LEFT
        report = self.apply([row(64, bytes(7), 1)])
        self.assertEqual(report["SkippedCount"], 1)
        self.assertEqual(self.writes, [(0, 64, 1)])
        self.apply([row(64, bytes(7), 1)])
        self.assertEqual(len(self.writes), 1)

    def test_inactive_and_reset(self):
        b.reset_buttons(None, 1, self.state, profiles_dir=self.root)
        self.assertEqual(self.data[1, 64, 0].hex(), "0201001e000000")
        self.assertTrue(all(bank == 1 for bank, _, _ in self.reads + self.writes))
        self.assertFalse(any(bid == 201 for _, bid, _ in self.writes))

    def test_retry_and_mirror(self):
        self.stale = self.mirror = True
        with patch.object(b.time, "sleep") as sleep:
            report = self.apply([row(2, b.LEFT)])
            sleep.assert_called_once_with(0.05)
        self.assertEqual(self.writes, [(2, 2, 0)])
        self.assertEqual(report["LiveSyncedCount"], 0)

    def test_overrides(self):
        self.apply([row(1, bytes(7))], force_no_left_click=True, sync_live=False)
        self.assertEqual(self.writes, [(2, 1, 0)])
        self.assertEqual(self.data[0, 1, 0], b.LEFT)
        self.reject = (1, 64, 0)
        with self.assertRaises(b.ButtonOperationError) as caught:
            self.apply([row(2, b.LEFT), row(64, b.LEFT)], bank=1, rollback=False)
        self.assertFalse(caught.exception.report["RolledBack"])
        self.assertEqual(self.data[1, 2, 0], b.LEFT)

    def test_live_guard(self):
        self.data[0, 1, 0] = bytes(7)
        self.data[0, 64, 0] = b.LEFT
        with self.assertRaises(b.ButtonOperationError):
            self.apply([row(64, bytes(7))])
        self.assertFalse(self.writes)

    def test_backup_failure(self):
        with patch.object(b, "save_local_profile", side_effect=OSError("read-only")):
            report = self.apply([row(2, b.LEFT)], bank=1)
        self.assertIn("read-only", report["Warnings"][0])
        self.assertEqual(report["AppliedCount"], 1)

    def test_invalid_targets(self):
        for bank, bid in [(9, 1), (2, 99)]:
            with self.assertRaises(b.ButtonOperationError):
                self.apply([row(bid, b.LEFT)], bank)
        self.state = (3, 2)
        with self.assertRaises(b.ButtonOperationError):
            self.apply([row(2, b.LEFT)])
        self.assertFalse(self.writes)

    def test_rollback(self):
        before = self.data.copy()
        self.reject = (0, 64, 0)
        with self.assertRaises(b.ButtonOperationError) as caught:
            self.apply([row(2, b.LEFT), row(64, b.LEFT)])
        self.assertTrue(caught.exception.report["RolledBack"])
        self.assertEqual(self.data, before)

    def test_state_drift(self):
        self.drift = True
        with self.assertRaises(b.ButtonOperationError) as caught:
            self.apply([row(2, b.LEFT), row(64, b.LEFT)], bank=1)
        self.assertTrue(caught.exception.report["RolledBack"])
        self.assertEqual(self.data[1, 2, 0], bytes(7))

    def test_cli(self):
        with patch.object(gui, "usb_inventory", return_value={}), patch.object(gui, "responding_device") as dev:
            dev.return_value.__enter__.return_value = None, "wired", self.state
            args = ["set-button", "--connection", "wired", "--expected-mode", "0",
                    "--expected-slot", "2", "--payload-json", '"00000000000000"']
            self.assertIn("Error", self.cli("set-button"))
            self.assertIn("ButtonReport", self.cli(*args, "--button", "1"))
            result = self.cli(*args, "--button", "0x40")
            self.assertIn("ButtonMap", result)
            self.assertEqual(result["ButtonReport"]["SkippedCount"], 1)
            self.assertEqual(self.cli("local-profile-save", "--from-bank", "1")["LocalProfile"]["SourceBank"], 1)
