"""Summarize Naga USB feature transfers in a local tracerpt XML export."""

import argparse
from collections import Counter
import json
import xml.etree.ElementTree as ET


USB_UCX = "{36da592d-e43a-4e28-af6f-4bc57c5a11e8}"
REPORTS = {("0x21", "0x9"): "SET_FEATURE", ("0xA1", "0x1"): "GET_FEATURE"}


def records(filename):
    root = None
    for action, item in ET.iterparse(filename, events=("start", "end")):
        if root is None:
            root = item
        if action != "end" or item.tag.rsplit("}", 1)[-1] != "Event":
            continue
        system = item.find("{*}System")
        provider = None if system is None else system.find("{*}Provider")
        if provider is not None and provider.get("Guid", "").lower() == USB_UCX:
            data = item.find("{*}EventData")
            if data is not None:
                fields = [(row.get("Name"), (row.text or "").strip()) for row in data.findall(".//{*}Data")]
                yield system, fields
        root.clear()


def summarize(filename, port):
    handles = set()
    for system, fields in records(filename):
        if system.findtext("{*}EventID") != "5":
            continue
        location = tuple(int(value) for key, value in fields if key == "PortPath" and value != "0")
        device = dict(fields).get("fid_UsbDevice")
        if location == port and device:
            handles.add(device)

    transfers = Counter()
    payload_events = 0
    for system, fields in records(filename):
        values = dict(fields)
        if values.get("fid_UsbDevice") not in handles or values.get("fid_URB_Setup_wIndex") != "0x3":
            continue
        if values.get("fid_URB_Setup_wValue") != "0x300" or values.get("fid_URB_Setup_wLength") != "0x5A":
            continue
        kind = REPORTS.get((values.get("fid_URB_Setup_bmRequestType"), values.get("fid_URB_Setup_bRequest")))
        if kind is None:
            continue
        event_id = system.findtext("{*}EventID")
        phase = "submitted" if event_id in ("20", "23", "53") else "completed"
        transfers[f"{kind} {phase}"] += 1
        if event_id in ("22", "25"):
            payload_events += 1
    return {
        "ucx_port_path": list(port),
        "matching_device_handles": len(handles),
        "naga_feature_transfers": dict(sorted(transfers.items())),
        "events_with_payload_schema": payload_events,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("xml", help="Local tracerpt XML output.")
    parser.add_argument("--port", required=True, help="USB port chain, for example 5 or 6.2 for a port behind a hub.")
    args = parser.parse_args()
    try:
        port = tuple(int(part) for part in args.port.split("."))
        if any(part <= 0 for part in port):
            raise ValueError
    except ValueError:
        parser.error("Use a USB port chain of positive numbers, such as 5 or 6.2.")
    print(json.dumps(summarize(args.xml, port), indent=2))


if __name__ == "__main__":
    main()
