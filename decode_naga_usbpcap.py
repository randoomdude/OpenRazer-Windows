"""List Naga configuration commands in an offline USBPcap capture."""

import argparse
from collections import Counter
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

# Only configuration values with known layouts are included in the timeline.
COMMANDS = {
    (0x00, 0x04): ("device mode", 2),
    (0x00, 0x05): ("USB polling", 1),
    (0x02, 0x16): ("scroll acceleration", 2),
    (0x02, 0x17): ("Smart-Reel", 2),
    (0x02, 0x22): ("acceleration level", 2),
    (0x02, 0x23): ("Smart-Reel level", 2),
    (0x02, 0x30): ("wheel preset", 2),
    (0x05, 0x04): ("profile selection", 1),
    (0x07, 0x03): ("idle timer", 2),
    (0x15, 0x00): ("V2 scroll profile position", 2),
    (0x15, 0x03): ("V2 scroll curve header", 0),
    (0x15, 0x04): ("V2 scroll curve points", 0),
    (0x15, 0x07): ("V2 scroll profile list", 9),
    (0x15, 0x0B): ("wheel mode cycle", 2),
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
    start = None
    while packet_header := stream.read(record.size):
        if len(packet_header) != record.size:
            raise ValueError("Truncated pcap packet header.")
        seconds, fraction, length, original_length = record.unpack(packet_header)
        if length > min(snaplen, original_length, MAX_RECORD):
            raise ValueError("Invalid captured packet length.")
        data = stream.read(length)
        if len(data) != length:
            raise ValueError("Truncated pcap packet.")
        timestamp = seconds * ticks_per_second + fraction
        if start is None:
            start = timestamp
        yield (timestamp - start) / ticks_per_second, data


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
    start = None
    found_usb = False
    for endian, block, data in pcapng_blocks(stream):
        if block == 0x0A0D0D0A:
            interfaces.clear()
        elif block == 1:
            if len(data) < 8:
                raise ValueError("Truncated pcapng interface description.")
            link, _, snaplen = Struct(endian + "HHI").unpack_from(data)
            interfaces.append((link, snaplen, *pcapng_clock(endian, data[8:])))
            found_usb |= link == LINKTYPE_USBPCAP
        elif block == 6:
            if len(data) < 20:
                raise ValueError("Truncated pcapng enhanced packet header.")
            interface, high, low, length, original_length = Struct(endian + "IIIII").unpack_from(data)
            if interface >= len(interfaces):
                raise ValueError("Unknown pcapng interface for packet.")
            link, snaplen, resolution, offset = interfaces[interface]
            if link != LINKTYPE_USBPCAP:
                continue
            if length > min(len(data) - 20, original_length, snaplen or MAX_RECORD):
                raise ValueError("Invalid pcapng captured packet length.")
            timestamp = (((high << 32) + low) * 10**9 // resolution) + offset * 10**9
            if start is None:
                start = timestamp
            yield (timestamp - start) / 10**9, data[20:20 + length]
    if not found_usb:
        raise ValueError("No USBPcap interface found in the pcapng capture.")


def capture_records(stream):
    magic = stream.read(4)
    stream.seek(0)
    yield from (pcapng_records(stream) if magic == PCAPNG_SECTION else pcap_records(stream))


def feature_reports(records, addresses, stats, interface=3):
    pending = {}
    for elapsed, packet in records:
        if len(packet) < USB_HEADER.size + 1:
            continue
        length, irp, status, _, _, bus, device, endpoint, transfer, data_length = USB_HEADER.unpack_from(packet)
        if (bus, device) not in addresses or transfer != CONTROL or endpoint & 0x7F:
            continue
        if not USB_HEADER.size < length <= len(packet):
            continue
        stage = packet[USB_HEADER.size]
        data = packet[length:length + data_length]
        request = (bus, device, irp)
        if stage == STAGE_SETUP:
            pending.pop(request, None)
            if len(data) < SETUP.size:
                continue
            request_type, command, value, index, size = SETUP.unpack_from(data)
            direction = FEATURE_REQUESTS.get((request_type, command))
            if direction is None or (value, index, size) != (0x0300, interface, 90):
                continue
            stats[f"{direction} requests"] += 1
            body = data[SETUP.size:]
            if direction == "SET" and body:
                yield elapsed, direction, body
            else:
                pending[request] = direction
        elif stage in (STAGE_DATA, STAGE_COMPLETE, STAGE_STATUS):
            direction = pending.get(request)
            if direction and status == 0 and data and stage != STAGE_STATUS:
                yield elapsed, direction, data
                pending.pop(request)
            elif stage != STAGE_DATA:
                pending.pop(request, None)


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


def device_address(text):
    try:
        bus, device = (int(value) for value in text.split(":"))
        if 0 <= bus <= 65535 and 1 <= device <= 127:
            return bus, device
    except ValueError:
        pass
    raise argparse.ArgumentTypeError("Use BUS:ADDRESS with decimal values from this capture.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("--device", action="append", required=True, type=device_address,
                        help="Verified Naga USB BUS:ADDRESS. Repeat for new addresses after reconnect.")
    parser.add_argument("--interface", type=int, default=3, metavar="INDEX",
                        help="USB HID interface index. The Naga V3 Pro uses 3.")
    args = parser.parse_args()
    if not 0 <= args.interface <= 255:
        parser.error("--interface must be an unsigned USB interface index.")
    stats = Counter()
    try:
        with args.capture.open("rb") as stream:
            for elapsed, direction, body in feature_reports(capture_records(stream), set(args.device), stats, args.interface):
                frame = decode_report(body)
                if frame is None:
                    stats["invalid or incomplete bodies"] += 1
                    continue
                stats["valid configuration bodies"] += 1
                status, transaction, command_class, command, arguments = frame
                name, expected_length = COMMANDS.get((command_class, command & 0x7F), ("unmapped", 0))
                details = name
                if expected_length and len(arguments) == expected_length:
                    details += " " + arguments.hex(" ")
                print(f"{elapsed:10.6f}s {direction} {command_class:02X}:{command:02X} "
                      f"txn={transaction:02X} status={status:02X} {details}")
    except (OSError, ValueError) as exc:
        parser.exit(1, f"{exc}\n")
    print(f"SET requests {stats['SET requests']}, GET requests {stats['GET requests']}, "
          f"valid configuration bodies {stats['valid configuration bodies']}, "
          f"invalid or incomplete bodies {stats['invalid or incomplete bodies']}.")


if __name__ == "__main__":
    main()
