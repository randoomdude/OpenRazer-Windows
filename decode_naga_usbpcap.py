"""List Naga configuration commands in an offline USBPcap capture."""

import argparse
from bisect import bisect_right
from collections import Counter, defaultdict, deque
from datetime import datetime, timezone
import json
from pathlib import Path
from struct import Struct


LINKTYPE_USBPCAP = 249
PCAPNG_SECTION = b"\x0a\x0d\x0d\x0a"
MAX_RECORD = 16 * 1024 * 1024
USB_HEADER = Struct("<HQIHBHHBBI")
SETUP = Struct("<BBHHH")
CONTROL = 2
STAGE_SETUP, STAGE_DATA, STAGE_STATUS, STAGE_COMPLETE = range(4)
FEATURE_REQUESTS = {(0x21, 0x09): "SET", (0xA1, 0x01): "GET"}

NAGA_PRODUCTS = {0x00E7: "V3 wired", 0x00E8: "V3 receiver",
                 0x00A7: "V2 wired", 0x00A8: "V2 receiver"}
STAGE_NAMES = ("setup", "data", "status", "complete")

# Command IDs are normalized here only for decoding, never for mailbox pairing.
COMMANDS = {
    (0x00, 0x04): ("device mode", ("mode", "parameter")),
    (0x00, 0x05): ("USB polling", ("rate_code",)),
    (0x02, 0x16): ("scroll acceleration", ("bank", "enabled")),
    (0x02, 0x17): ("Smart-Reel", ("bank", "enabled")),
    (0x02, 0x22): ("acceleration level", ("bank", "level")),
    (0x02, 0x23): ("Smart-Reel level", ("bank", "level")),
    (0x02, 0x30): ("wheel preset", ("bank", "mode")),
    (0x05, 0x00): ("profile count", ("count",)),
    (0x05, 0x01): ("profile list", ()),
    (0x05, 0x04): ("profile selection", ("slot",)),
    (0x05, 0x08): ("profile metadata", ("slot", "page", "offset")),
    (0x05, 0x0A): ("maximum profiles", ("count",)),
    (0x04, 0x05): ("DPI", ()),
    (0x04, 0x06): ("DPI stages", ()),
    (0x07, 0x00): ("battery level", ("selector", "level")),
    (0x07, 0x01): ("charging state", ("selector", "charging")),
    (0x07, 0x03): ("idle timer", ()),
    (0x07, 0x04): ("charging status", ("selector", "charging")),
    (0x02, 0x04): ("button inventory", ()),
    (0x02, 0x0C): ("button binding", ("bank", "button_id", "layer", "function_class")),
    (0x15, 0x00): ("V2 scroll profile position", ("selector", "position")),
    (0x15, 0x03): ("V2 scroll curve header", ()),
    (0x15, 0x04): ("V2 scroll curve points", ()),
    (0x15, 0x07): ("V2 scroll profile list", ()),
    (0x15, 0x0B): ("wheel mode cycle", ("bank", "mask")),
}


def pcap_records(stream):
    magic = stream.read(4)
    formats = {
        b"\xd4\xc3\xb2\xa1": ("<", 10**6),
        b"\xa1\xb2\xc3\xd4": (">", 10**6),
        b"\x4d\x3c\xb2\xa1": ("<", 10**9),
        b"\xa1\xb2\x3c\x4d": (">", 10**9),
    }
    if magic not in formats:
        raise ValueError("Expected a USBPcap .pcap or .pcapng capture.")
    endian, ticks_per_second = formats[magic]
    header = stream.read(20)
    if len(header) != 20:
        raise ValueError("Truncated pcap file header.")
    major, minor, _, _, snaplen, link = Struct(endian + "HHIIII").unpack(header)
    if (major, minor) != (2, 4) or link & 0xFFFF != LINKTYPE_USBPCAP:
        raise ValueError("Expected a version 2.4 USBPcap capture.")

    record = Struct(endian + "IIII")
    frame = 0
    while packet_header := stream.read(record.size):
        frame += 1
        if len(packet_header) != record.size:
            raise ValueError("Truncated pcap packet header.")
        seconds, fraction, length, original_length = record.unpack(packet_header)
        if length > min(snaplen, original_length, MAX_RECORD):
            raise ValueError("Invalid captured packet length.")
        data = stream.read(length)
        if len(data) != length:
            raise ValueError("Truncated pcap packet.")
        timestamp = seconds * ticks_per_second + fraction
        yield frame, timestamp * (10**9 // ticks_per_second), data


def pcapng_blocks(stream):
    endian = None
    while header := stream.read(8):
        if len(header) != 8:
            raise ValueError("Truncated pcapng block header.")
        prefix = b""
        if header[:4] == PCAPNG_SECTION:
            prefix = stream.read(4)
            endian = {b"\x4d\x3c\x2b\x1a": "<", b"\x1a\x2b\x3c\x4d": ">"}.get(prefix)
        if endian is None:
            raise ValueError("Missing pcapng section byte-order mark.")
        kind, length = Struct(endian + "II").unpack(header)
        if not 12 + len(prefix) <= length <= MAX_RECORD or length % 4:
            raise ValueError("Invalid pcapng block length.")
        rest = stream.read(length - 8 - len(prefix))
        if len(rest) != length - 8 - len(prefix):
            raise ValueError("Truncated pcapng block.")
        if Struct(endian + "I").unpack(rest[-4:])[0] != length:
            raise ValueError("Mismatched pcapng block lengths.")
        yield endian, kind, prefix + rest[:-4]


def pcapng_clock(endian, options):
    resolution, offset = 10**6, 0
    option = Struct(endian + "HH")
    while options:
        if len(options) < option.size:
            raise ValueError("Truncated pcapng interface option.")
        field, length = option.unpack_from(options)
        padded_length = (length + 3) & ~3
        if len(options) < option.size + padded_length:
            raise ValueError("Truncated pcapng interface option value.")
        if field == 0:
            break
        if field == 9 and length == 1:
            code = options[option.size]
            resolution = 2 ** (code & 127) if code & 128 else 10**code
        elif field == 14 and length == 8:
            offset = Struct(endian + "q").unpack_from(options, option.size)[0]
        options = options[option.size + padded_length:]
    return resolution, offset


def pcapng_records(stream):
    interfaces = []
    found_usb = False
    frame = 0
    for endian, block, data in pcapng_blocks(stream):
        if block == 0x0A0D0D0A:
            interfaces.clear()
        elif block == 1:
            if len(data) < 8:
                raise ValueError("Truncated pcapng interface description.")
            link, _, snaplen = Struct(endian + "HHI").unpack_from(data)
            interfaces.append((link, snaplen, *pcapng_clock(endian, data[8:])))
            found_usb |= link == LINKTYPE_USBPCAP
        elif block == 3:
            frame += 1  # Simple Packet Blocks have no timestamp.
        elif block in (2, 6):
            frame += 1
            if len(data) < 20:
                raise ValueError("Truncated pcapng enhanced packet header.")
            packet_header = "HHIIII" if block == 2 else "IIIII"
            values = Struct(endian + packet_header).unpack_from(data)
            interface, high, low, length, original_length = (values[0], *values[-4:])
            if interface >= len(interfaces):
                raise ValueError("Unknown pcapng interface for packet.")
            link, snaplen, resolution, offset = interfaces[interface]
            if link != LINKTYPE_USBPCAP:
                continue
            if length > min(len(data) - 20, original_length, snaplen or MAX_RECORD):
                raise ValueError("Invalid pcapng captured packet length.")
            timestamp = (((high << 32) + low) * 10**9 // resolution) + offset * 10**9
            yield frame, timestamp, data[20:20 + length]
    if not found_usb:
        raise ValueError("No USBPcap interface found in the pcapng capture.")


def capture_records(stream):
    magic = stream.read(4)
    stream.seek(0)
    yield from (pcapng_records(stream) if magic == PCAPNG_SECTION else pcap_records(stream))


def frame_metadata(number, timestamp, bus, address, irp, stage, info, endpoint, status):
    seconds, nanos = divmod(timestamp, 10**9)
    clock = datetime.fromtimestamp(seconds, timezone.utc)
    return {
        "frame": number, "time_epoch": timestamp / 10**9,
        "time_utc": f"{clock:%Y-%m-%dT%H:%M:%S}.{nanos:09d}Z",
        "bus": bus, "address": address, "irp_id": f"0x{irp:016X}",
        "stage": STAGE_NAMES[stage],
        "direction": "complete" if info & 1 or stage in (STAGE_STATUS, STAGE_COMPLETE) else "submit",
        "endpoint_direction": "in" if endpoint & 0x80 else "out",
        "usb_status": status if info & 1 or stage in (STAGE_STATUS, STAGE_COMPLETE) else None,
    }


def control_transfers(records):
    pending = {}
    for number, timestamp, packet in records:
        if len(packet) < USB_HEADER.size + 1:
            continue
        length, irp, status, _, info, bus, address, endpoint, transfer, data_length = USB_HEADER.unpack_from(packet)
        if transfer != CONTROL or endpoint & 0x7F or not USB_HEADER.size < length <= len(packet):
            continue
        stage = packet[USB_HEADER.size]
        if stage >= len(STAGE_NAMES):
            continue
        body = packet[length:length + data_length]
        key = bus, address, irp
        frame = frame_metadata(number, timestamp, bus, address, irp, stage, info, endpoint, status)
        if stage == STAGE_SETUP:
            previous = pending.pop(key, None)
            if previous:
                yield previous
            if len(body) < SETUP.size:
                continue
            request_type, command, value, index, size = SETUP.unpack_from(body)
            kind = FEATURE_REQUESTS.get((request_type, command))
            if (request_type, command, value, index) == (0x80, 6, 0x0100, 0):
                kind = "descriptor"
            elif value != 0x0300 or size != 90:
                continue
            if kind:
                payload = body[SETUP.size:] if kind == "SET" else b""
                pending[key] = {
                    "kind": kind, "interface": index, "submit": frame, "complete": None,
                    "payload_frame": frame if payload else None, "payload": payload,
                }
        elif key in pending:
            item = pending[key]
            if body and stage != STAGE_STATUS and (item["kind"] != "SET" or not item["payload"]):
                item.update(payload=body, payload_frame=frame)
            if stage in (STAGE_STATUS, STAGE_COMPLETE):
                item["complete"] = frame
                yield pending.pop(key)
    yield from pending.values()


def device_descriptor(transfer):
    data = transfer["payload"]
    complete = transfer["complete"]
    if not complete or complete["usb_status"] != 0 or len(data) < 12 or data[:2] != b"\x12\x01":
        return None
    vendor, product = Struct("<HH").unpack_from(data, 8)
    return {**transfer["payload_frame"], "vendor_id": f"{vendor:04X}", "product_id": f"{product:04X}",
            "model": NAGA_PRODUCTS.get(product) if vendor == 0x1532 else None}


def decode_report(body):
    if len(body) != 90 or body[5] > 80 or body[89] != 0:
        return None
    checksum = 0
    for value in body[2:88]:
        checksum ^= value
    if body[88] != checksum:
        return None
    status, transaction = body[:2]
    size, command_class, command = body[5:8]
    return status, transaction, command_class, command, body[8:8 + size]


def decoded_fields(command_class, command, arguments, show_bindings, reply):
    if command_class == 0x15 and 0x81 <= command <= 0x86:
        return "V2 haptic settings", dict(zip(("selector", "value"), arguments))
    code = command_class, command & 0x7F
    name, labels = COMMANDS.get(code, ("unmapped", ()))
    fields = dict(zip(labels, arguments))
    if code == (0x02, 0x0C) and show_bindings and len(arguments) > 4:
        fields["binding_data"] = arguments[4:].hex(" ")
    elif code == (0x02, 0x04) and reply and arguments:
        fields = {"count": arguments[0], "button_ids": list(arguments[1:1 + arguments[0]])}
    elif code == (0x05, 0x01) and reply and arguments:
        fields = {"count": arguments[0], "slots": [slot for slot in arguments[1:] if slot]}
    elif code == (0x04, 0x05) and arguments:
        fields["bank"] = arguments[0]
        if len(arguments) >= 5:
            fields.update(x=int.from_bytes(arguments[1:3], "big"),
                          y=int.from_bytes(arguments[3:5], "big"))
    elif code == (0x04, 0x06) and arguments:
        fields = dict(zip(("bank", "active_stage", "stage_count"), arguments))
        if len(arguments) >= 3 and 0 < arguments[2] <= 5 and len(arguments) >= 3 + 7 * arguments[2]:
            fields["stages"] = [
                {"id": arguments[i], "x": int.from_bytes(arguments[i + 1:i + 3], "big"),
                 "y": int.from_bytes(arguments[i + 3:i + 5], "big")}
                for i in range(3, 3 + 7 * arguments[2], 7)
            ]
    elif code == (0x07, 0x03) and len(arguments) == 2:
        fields["seconds"] = int.from_bytes(arguments, "big")
    elif code == (0x15, 0x07):
        fields = dict(zip(("selector", "position", "count"), arguments))
        if len(arguments) >= 3:
            fields["profiles"] = list(arguments[3:min(9, 3 + arguments[2])])
    elif code == (0x15, 0x03) and len(arguments) >= 2:
        fields = dict(zip(("selector", "profile"), arguments))
        if len(arguments) >= 26:
            fields.update(zip(("up_points", "down_points", "speed_points"),
                              Struct(">HHH").unpack_from(arguments, 20)))
    elif code == (0x15, 0x04) and len(arguments) >= 7:
        fields = dict(zip(("selector", "profile", "segment"), arguments))
        fields.update(offset=int.from_bytes(arguments[3:5], "big"), point_count=arguments[6])
    return name, fields


def audit(records, addresses=(), interface=None, auto_naga=False, show_bindings=False):
    descriptors = defaultdict(list)
    features = []
    for transfer in control_transfers(records):
        if transfer["kind"] == "descriptor":
            descriptor = device_descriptor(transfer)
            if descriptor:
                descriptors[descriptor["bus"], descriptor["address"]].append(descriptor)
        else:
            features.append(transfer)

    for entries in descriptors.values():
        entries.sort(key=lambda entry: entry["frame"])
    descriptor_frames = {address: [entry["frame"] for entry in entries]
                         for address, entries in descriptors.items()}
    devices = set(addresses)
    counts, commands = Counter(), Counter()
    transfers = []
    for item in features:
        submit = item["submit"]
        address = submit["bus"], submit["address"]
        model = None
        if auto_naga and address in descriptors:
            index = max(0, bisect_right(descriptor_frames[address], submit["frame"]) - 1)
            model = descriptors[address][index]["model"]
        if address not in devices and model is None:
            continue
        target_interface = interface if interface is not None else (0 if model and model.startswith("V2") else 3)
        if item["interface"] != target_interface:
            continue
        kind = item["kind"]
        counts[f"{kind} requests"] += 1
        body = item.pop("payload")
        report = decode_report(body)
        item["report"] = None
        if report is not None:
            status, txn, cmd_class, cmd_id, arguments = report
            code = f"{cmd_class:02X}:{cmd_id:02X}"
            name, fields = decoded_fields(cmd_class, cmd_id, arguments, show_bindings, kind == "GET")
            item["report"] = {"status": status, "txn_id": txn, "cmd_class": cmd_class,
                              "cmd_id": cmd_id, "command": code, "name": name,
                              "argument_size": len(arguments), "checksum": body[88], "fields": fields}
            commands[code] += 1
            counts["valid configuration bodies"] += 1
        elif kind == "SET" or item["payload_frame"] or item["complete"]:
            counts["invalid or incomplete bodies"] += 1
        transfers.append(item)

    waiting = defaultdict(deque)
    exchanges = []
    unpaired = []
    transfers.sort(key=lambda item: (item["payload_frame"] or item["submit"])["frame"])
    for item in transfers:
        report, submit, complete = item["report"], item["submit"], item["complete"]
        if report is None:
            unpaired.append(item)
            continue
        key = (submit["bus"], submit["address"], report["txn_id"], report["cmd_class"], report["cmd_id"])
        if item["kind"] == "SET":
            if complete and complete["usb_status"] != 0:
                unpaired.append(item)
            else:
                waiting[key].append(item)
        elif waiting[key]:
            if report["status"] == 1:
                waiting[key][0].setdefault("busy_polls", []).append(item)
            else:
                request = waiting[key].popleft()
                busy_polls = request.pop("busy_polls", [])
                exchange = {"request": request, "reply": item}
                if busy_polls:
                    exchange["busy_polls"] = busy_polls
                exchanges.append(exchange)
        else:
            unpaired.append(item)
    for queue in waiting.values():
        for item in queue:
            busy_polls = item.pop("busy_polls", [])
            unpaired.append(item)
            unpaired.extend(busy_polls)
    unpaired.sort(key=lambda item: item["submit"]["frame"])
    return {
        "schema_version": 1,
        "naga_descriptors": sorted((entry for entries in descriptors.values() for entry in entries if entry["model"]),
                                   key=lambda entry: entry["frame"]),
        "exchanges": exchanges, "counts_by_command": dict(sorted(commands.items())),
        "unpaired": unpaired, "counts": {key: counts[key] for key in
            ("SET requests", "GET requests", "valid configuration bodies", "invalid or incomplete bodies")},
    }


def device_address(text):
    try:
        bus, device = (int(value) for value in text.split(":"))
        if 0 <= bus <= 65535 and 1 <= device <= 127:
            return bus, device
    except ValueError:
        pass
    raise argparse.ArgumentTypeError("Use BUS:ADDRESS with decimal values from this capture.")


def print_summary(summary):
    rows = [(item["submit"]["frame"], [item]) for item in summary["unpaired"]]
    rows.extend((entry["request"]["submit"]["frame"], [entry["request"], entry["reply"]])
                for entry in summary["exchanges"])
    for descriptor in summary["naga_descriptors"]:
        print(f'#{descriptor["frame"]} {descriptor["time_utc"]} '
              f'{descriptor["bus"]}:{descriptor["address"]} {descriptor["vendor_id"]}:'
              f'{descriptor["product_id"]} {descriptor["model"]}')
    for _, items in sorted(rows, key=lambda row: row[0]):
        for item in items:
            frame = item["payload_frame"] or item["submit"]
            report, complete = item["report"], item["complete"]
            usb = f'0x{complete["usb_status"]:08X} (#{complete["frame"]})' if complete else "missing"
            line = (f'#{frame["frame"]} {frame["time_utc"]} {item["kind"]} '
                    f'{frame["bus"]}:{frame["address"]} if={item["interface"]} '
                    f'IRP={frame["irp_id"]} {frame["direction"]}/{frame["stage"]} USB={usb}')
            if report:
                line += (f' {report["command"]} txn={report["txn_id"]:02X} status={report["status"]:02X}'
                         f' {report["name"]} {json.dumps(report["fields"])}')
            if len(items) == 1:
                line += " [unpaired]"
            print(line)
    print(", ".join(f"{key} {value}" for key, value in summary["counts"].items()) + ".")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("--device", action="append", default=[], type=device_address,
                        help="Verified Naga USB BUS:ADDRESS. Repeat for new addresses after reconnect.")
    parser.add_argument("--auto-naga", action="store_true", help="Select Naga devices from USB descriptors.")
    parser.add_argument("--interface", type=int, metavar="INDEX",
                        help="USB HID interface index. Defaults to 3, or 0 for auto-detected V2 devices.")
    parser.add_argument("--show-bindings", action="store_true", help="Include binding payload bytes.")
    parser.add_argument("--json", action="store_true", help="Print a structured JSON audit.")
    args = parser.parse_args()
    if not args.device and not args.auto_naga:
        parser.error("Supply --device BUS:ADDRESS or --auto-naga.")
    if args.interface is not None and not 0 <= args.interface <= 255:
        parser.error("--interface must be an unsigned USB interface index.")
    try:
        with args.capture.open("rb") as stream:
            summary = audit(capture_records(stream), args.device, args.interface,
                            args.auto_naga, args.show_bindings)
    except (OSError, ValueError, OverflowError) as exc:
        parser.exit(1, f"{exc}\n")
    if args.json:
        print(json.dumps(summary, indent=2))
    else:
        print_summary(summary)


if __name__ == "__main__":
    main()
