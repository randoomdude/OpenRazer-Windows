import io
import json
from pathlib import Path
from struct import pack
import subprocess
import sys
import unittest

import decode_naga_usbpcap as decoder


WORK = Path(__file__).resolve().parents[2]
EPOCH = 1_700_000_000


def packet(irp, stage, data=b"", *, address=4, bus=1, status=0, inbound=False):
    info = int(inbound or stage in (2, 3))
    endpoint = 0x80 if inbound else 0
    return decoder.USB_HEADER.pack(28, irp, status, 0, info, bus, address,
                                   endpoint, 2, len(data)) + bytes([stage]) + data


def report(cmd_class, command, arguments, *, txn=31, status=0):
    result = bytearray(90)
    result[:8] = bytes([status, txn, 0, 0, 0, len(arguments), cmd_class, command])
    result[8:8 + len(arguments)] = arguments
    for value in result[2:88]:
        result[88] ^= value
    return bytes(result)


def submit(irp, kind, payload=b"", *, interface=3, **device):
    request_type, request = (0x21, 9) if kind == "SET" else (0xA1, 1)
    setup = decoder.SETUP.pack(request_type, request, 0x300, interface, 90)
    return packet(irp, 0, setup + payload, **device)


def exchange(irp, cmd_class, command, request, response, **device):
    address = device.get("address", 4)
    return [
        submit(irp, "SET", report(cmd_class, command, request), **device),
        packet(irp, 3, address=address),
        submit(irp, "GET", **device),
        packet(irp, 3, report(cmd_class, command, response, status=2), inbound=True, address=address),
    ]


def descriptor(address, product):
    setup = decoder.SETUP.pack(0x80, 6, 0x100, 0, 18)
    data = pack("<BBHBBBBHHHBBBB", 18, 1, 0x200, 0, 0, 0, 64, 0x1532,
                product, 0x100, 0, 0, 0, 1)
    return [packet(0, 0, setup, address=address), packet(0, 3, data, address=address, inbound=True)]


def pcap(packets):
    header = pack("<IHHIIII", 0xA1B2C3D4, 2, 4, 0, 0, 65535, decoder.LINKTYPE_USBPCAP)
    return header + b"".join(pack("<IIII", EPOCH, i * 1000, len(data), len(data)) + data
                             for i, data in enumerate(packets))


def pcapng(packets):
    def block(kind, body):
        body += b"\0" * (-len(body) % 4)
        length = len(body) + 12
        return pack(">II", kind, length) + body + pack(">I", length)

    def enhanced(index, timestamp, data):
        return block(6, pack(">IIIII", index, timestamp >> 32, timestamp & 0xFFFFFFFF,
                             len(data), len(data)) + data)

    section = block(0x0A0D0D0A, pack(">IHHq", 0x1A2B3C4D, 1, 0, -1))
    ethernet = block(1, pack(">HHI", 1, 0, 65535))
    clock = pack(">HHB3xHHq", 9, 1, 9, 14, 8, EPOCH)
    usb = block(1, pack(">HHI", decoder.LINKTYPE_USBPCAP, 0, 65535) + clock)
    return section + ethernet + usb + enhanced(0, 0, b"ignored") + b"".join(
        enhanced(1, i * 1_000_000 + 123, data) for i, data in enumerate(packets)
    )


def audit(data, **options):
    return decoder.audit(decoder.capture_records(io.BytesIO(data)), **options)


class UsbPcapDecoderTests(unittest.TestCase):
    def test_classic_pcap_pairs_configuration_exchanges(self):
        commands = [
            (0, 0x84, b"\x00\x00", b"\x03\x00", {"mode": 3, "parameter": 0}),
            (0, 0x04, b"\x03\x00", b"\x03\x00", {"mode": 3, "parameter": 0}),
            (5, 0x84, b"\x00", b"\x02", {"slot": 2}),
            (5, 0x04, b"\x02", b"\x02", {"slot": 2}),
            (21, 0x87, bytes(9), b"\x01\x01\x02\x81\x82" + bytes(4),
             {"selector": 1, "position": 1, "count": 2, "profiles": [129, 130]}),
        ]
        packets = []
        for i, (cmd_class, command, request, response, _) in enumerate(commands):
            packets.extend(exchange(i + 1, cmd_class, command, request, response))
        summary = audit(pcap(packets), addresses=[(1, 4)])
        self.assertEqual(len(summary["exchanges"]), 5)
        self.assertEqual(summary["unpaired"], [])
        for i, (row, (_, _, _, _, fields)) in enumerate(zip(summary["exchanges"], commands)):
            request, reply = row["request"], row["reply"]
            self.assertEqual(request["submit"]["frame"], i * 4 + 1)
            self.assertEqual(request["complete"]["frame"], i * 4 + 2)
            self.assertEqual(request["complete"]["usb_status"], 0)
            self.assertEqual(request["submit"]["direction"], "submit")
            self.assertIsNone(request["submit"]["usb_status"])
            self.assertEqual(reply["submit"]["irp_id"], request["submit"]["irp_id"])
            self.assertEqual(reply["payload_frame"]["frame"], i * 4 + 4)
            self.assertEqual(reply["payload_frame"]["direction"], "complete")
            self.assertEqual(reply["report"]["status"], 2)
            self.assertEqual(reply["report"]["fields"], fields)
        self.assertEqual(summary["exchanges"][1]["request"]["report"]["fields"],
                         {"mode": 3, "parameter": 0})
        self.assertEqual(summary["exchanges"][0]["request"]["submit"]["time_epoch"], EPOCH)
        self.assertEqual(summary["exchanges"][0]["request"]["submit"]["time_utc"],
                         "2023-11-14T22:13:20.000000000Z")

    def test_pcapng_auto_detects_both_v3_ids_and_redacts_bindings(self):
        binding = b"\x02\x22\x01\x02\x03\x04\xDE\xAD\xBE\xEF"
        packets = descriptor(4, 0xE8) + descriptor(7, 0xE7) + descriptor(9, 0x1234)
        for address in (4, 7, 9):
            packets.extend(exchange(91, 2, 0x0C, binding, binding, address=address))
        capture = pcapng(packets)
        summary = audit(capture, auto_naga=True)
        self.assertEqual([item["product_id"] for item in summary["naga_descriptors"]], ["00E8", "00E7"])
        self.assertEqual(summary["naga_descriptors"][0]["frame"], 3)
        self.assertEqual(summary["naga_descriptors"][0]["time_utc"], "2023-11-14T22:13:20.001000123Z")
        self.assertEqual(len(summary["exchanges"]), 2)
        self.assertEqual(summary["counts_by_command"], {"02:0C": 4})
        expected = {"bank": 2, "button_id": 34, "layer": 1, "function_class": 2}
        for row in summary["exchanges"]:
            self.assertEqual(row["request"]["report"]["fields"], expected)
            self.assertEqual(row["reply"]["report"]["fields"], expected)
        shown = audit(capture, auto_naga=True, show_bindings=True)
        self.assertEqual(shown["exchanges"][0]["request"]["report"]["fields"]["binding_data"],
                         "03 04 de ad be ef")
        self.assertEqual(len(audit(capture, auto_naga=True, addresses=[(1, 9)])["exchanges"]), 3)

    def test_legacy_stages_failed_usb_and_checksum(self):
        set_body = report(0, 4, b"\x03\x00")
        get_body = report(0, 4, b"\x03\x00", status=2)
        packets = [
            submit(1, "SET"), packet(1, 1, set_body), packet(1, 2),
            submit(2, "GET"), packet(2, 1, get_body, inbound=True), packet(2, 2, status=0xC0000004),
            submit(3, "SET", set_body), packet(3, 3, status=0xC0000004),
            submit(4, "GET"), packet(4, 3, get_body, inbound=True),
            submit(5, "SET", set_body[:88] + b"\xff\x00"),
            submit(6, "GET"), packet(6, 3, status=0xC0000004),
        ]
        summary = audit(pcap(packets), addresses=[(1, 4)])
        row, = summary["exchanges"]
        self.assertEqual(row["request"]["payload_frame"]["stage"], "data")
        self.assertEqual(row["reply"]["payload_frame"]["frame"], 5)
        self.assertEqual(row["reply"]["complete"]["usb_status"], 0xC0000004)
        self.assertEqual([item["kind"] for item in summary["unpaired"]], ["SET", "GET", "SET", "GET"])
        self.assertEqual(summary["counts"]["invalid or incomplete bodies"], 2)

    def test_mailbox_pairing_uses_exact_command_device_and_fifo_order(self):
        packets = [
            submit(1, "SET", report(0, 0x04, b"\x03\x00")),
            submit(2, "SET", report(0, 0x04, b"\x00\x00")),
            submit(3, "SET", report(0, 0x84, b"\x00\x00")),
            submit(4, "GET", address=8), packet(4, 3, report(0, 0x84, b"\x00\x00"), address=8),
            submit(5, "GET"), packet(5, 3, report(0, 0x84, b"\x00\x00")),
            submit(6, "GET"), packet(6, 3, report(0, 0x04, b"\x03\x00")),
            submit(7, "GET"), packet(7, 3, report(0, 0x04, b"\x00\x00")),
        ]
        summary = audit(pcap(packets), addresses=[(1, 4), (1, 8)])
        self.assertEqual([item["request"]["submit"]["frame"] for item in summary["exchanges"]], [3, 1, 2])
        self.assertEqual([item["submit"]["address"] for item in summary["unpaired"]], [8])

    def test_cli_json_schema(self):
        fixture = WORK / "naga-usbpcap-decoder-fixture.pcap"
        if not fixture.is_file():
            self.skipTest("optional classic pcap fixture absent")
        result = subprocess.run(
            [sys.executable, "-B", decoder.__file__, str(fixture), "--device", "1:4", "--interface", "3", "--json"],
            check=True, capture_output=True, text=True,
        )
        summary = json.loads(result.stdout)
        self.assertEqual(set(summary), {"schema_version", "naga_descriptors", "exchanges",
                                        "counts_by_command", "unpaired", "counts"})
        self.assertEqual(summary["schema_version"], 1)
        self.assertEqual(summary["counts_by_command"]["00:04"], 1)
        self.assertEqual(summary["counts_by_command"]["05:84"], 1)
        self.assertEqual(summary["counts"]["invalid or incomplete bodies"], 1)
        self.assertNotIn("PRIVATE-PROFILE-NAME", result.stdout)
        self.assertNotIn(b"PRIVATE-PROFILE-NAME".hex(), result.stdout)

    def test_public_v2_replay_matches_explicit_address(self):
        fixture = WORK / "public-v2-wheel-profiles.pcapng"
        if not fixture.is_file():
            self.skipTest("optional public V2 pcapng absent")
        with fixture.open("rb") as stream:
            auto = decoder.audit(decoder.capture_records(stream), auto_naga=True)
            stream.seek(0)
            manual = decoder.audit(decoder.capture_records(stream), [(2, 6)], interface=0)
        self.assertEqual(auto, manual)
        self.assertEqual([item["product_id"] for item in auto["naga_descriptors"]], ["00A8"])
        self.assertEqual(len(auto["exchanges"]), 14)
        self.assertEqual(auto["counts_by_command"], {"07:80": 2, "07:84": 2, "15:00": 12, "15:80": 12})
        self.assertEqual(auto["unpaired"], [])


if __name__ == "__main__":
    unittest.main()
