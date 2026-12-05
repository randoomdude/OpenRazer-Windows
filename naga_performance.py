"""Naga V3 Pro DPI tables, standard USB polling, and idle timer."""

import time

import naga_scroll_probe as naga


DPI_MIN = 100
DPI_MAX = 50000
POLL_CODES = {1000: 0x01, 500: 0x02, 125: 0x08}
POLL_HZ = {code: hz for hz, code in POLL_CODES.items()}


def read_command(handle, command_class, command, size, bank=0, echo=0):
    status, payload = naga.query(handle, command_class, command, size, bank, echo_bytes=echo)
    if status != 2 or len(payload) != size:
        raise RuntimeError(f"Read {command_class:02X}:{command:02X} returned status 0x{status:02X}.")
    return payload


def decode_stage_bank(payload):
    if len(payload) != 38:
        raise RuntimeError("The mouse did not return a complete DPI stage table.")
    count = payload[2]
    if not 1 <= count <= 5:
        raise RuntimeError(f"The mouse reported an invalid DPI stage count ({count}).")
    rows = []
    for index in range(count):
        offset = 3 + index * 7
        rows.append({
            "Id": payload[offset],
            "X": int.from_bytes(payload[offset + 1:offset + 3], "big"),
            "Y": int.from_bytes(payload[offset + 3:offset + 5], "big"),
        })
    ids = {row["Id"] for row in rows}
    if len(ids) != count or payload[1] not in ids:
        raise RuntimeError("The active DPI stage ID is missing from the mouse's stage table.")
    return {"Active": payload[1], "Stages": rows}


def read_performance(handle, slot):
    live = read_command(handle, 0x04, 0x85, 7, echo=1)
    saved = read_command(handle, 0x04, 0x86, 38, bank=slot, echo=1)
    poll = read_command(handle, 0x00, 0x85, 1)[0]
    idle = read_command(handle, 0x07, 0x83, 2)
    return {
        "LiveX": int.from_bytes(live[1:3], "big"),
        "LiveY": int.from_bytes(live[3:5], "big"),
        "Table": decode_stage_bank(saved),
        "PollingHz": POLL_HZ.get(poll),
        "PollingCode": poll,
        "IdleSeconds": int.from_bytes(idle, "big"),
    }


def encode_stage_bank(previous, stage_id, rows):
    if len(previous) != 38 or not 1 <= len(rows) <= 5:
        raise RuntimeError("A V3 DPI table requires one to five stages.")
    ids = {row["Id"] for row in rows}
    if len(ids) != len(rows) or stage_id not in ids or not all(1 <= value <= 5 for value in ids):
        raise RuntimeError("Use unique DPI stage IDs from 1 to 5 and select an active stage.")
    if any(not DPI_MIN <= row[axis] <= DPI_MAX for row in rows for axis in ("X", "Y")):
        raise RuntimeError(f"Set each DPI axis to {DPI_MIN}–{DPI_MAX}.")

    reserved = {}
    for index, _ in enumerate(decode_stage_bank(previous)["Stages"]):
        offset = 3 + index * 7
        reserved[previous[offset]] = previous[offset + 5:offset + 7]
    payload = bytearray((previous[0], stage_id, len(rows)))
    for row in rows:
        payload.append(row["Id"])
        payload.extend(row["X"].to_bytes(2, "big"))
        payload.extend(row["Y"].to_bytes(2, "big"))
        payload.extend(reserved.get(row["Id"], b"\0\0"))
    return bytes(payload.ljust(38, b"\0"))


def write_and_read(handle, command_class, command_id, arguments, bank=0, echo=0):
    naga.send_report(handle, naga.make_report(command_class, command_id, len(arguments), arguments))
    time.sleep(0.14)
    return read_command(handle, command_class, command_id | 0x80, len(arguments), bank, echo)


def set_stages(handle, slot, stage_id, rows):
    if slot == 0:
        raise RuntimeError("Select a numbered onboard slot before editing DPI stages.")
    previous = read_command(handle, 0x04, 0x86, 38, bank=slot, echo=1)
    requested = encode_stage_bank(previous, stage_id, rows)
    observed = write_and_read(handle, 0x04, 0x06, requested, bank=slot, echo=1)
    if decode_stage_bank(observed) != {"Active": stage_id, "Stages": rows}:
        raise RuntimeError("The saved DPI table did not match the request.")
    live_table = read_command(handle, 0x04, 0x86, 38, echo=1)
    if decode_stage_bank(live_table) != decode_stage_bank(observed):
        raise RuntimeError("The saved DPI table was verified, but the live table differs.")
    return f"Verified {len(rows)} saved and live DPI stages, with active stage {stage_id}."


def set_polling(handle, hz):
    if hz not in POLL_CODES:
        raise RuntimeError("Choose 125, 500, or 1000 Hz.")
    requested = bytes((POLL_CODES[hz],))
    if read_command(handle, 0x00, 0x85, 1) != requested:
        if write_and_read(handle, 0x00, 0x05, requested) != requested:
            raise RuntimeError("The polling rate did not match the request.")
    return f"Verified configured polling rate: {hz} Hz."


def set_idle(handle, seconds):
    if seconds is None or not 60 <= seconds <= 900:
        raise RuntimeError("Choose an idle timer from 60 to 900 seconds.")
    requested = seconds.to_bytes(2, "big")
    if read_command(handle, 0x07, 0x83, 2) != requested:
        if write_and_read(handle, 0x07, 0x03, requested) != requested:
            raise RuntimeError("The idle timer did not match the request.")
    return f"Verified configured idle timer: {seconds} seconds."
