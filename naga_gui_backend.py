"""JSON interface for the desktop app, backed by the same HID code as the CLI."""

import argparse
import ctypes as c
import io
import json
import re
import sys
from pathlib import Path

import naga_buttons as buttons
from collections import Counter
from contextlib import ExitStack, contextmanager, redirect_stdout
from ctypes import wintypes as w
from uuid import UUID

import naga_scroll_probe as naga
import naga_performance as performance


class DeviceProperty(c.Structure):
    _fields_ = [("guid", c.c_ubyte * 16), ("pid", w.DWORD)]


_location = DeviceProperty(
    (c.c_ubyte * 16).from_buffer_copy(UUID("a45c254e-df1c-4efd-8020-67d146a850e0").bytes_le), 15
)
_usb_flags = 0x101  # CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
_ulong_out = c.POINTER(w.ULONG)
_device_id_size = naga.bind(naga.cfg, "CM_Get_Device_ID_List_SizeW", w.DWORD, _ulong_out, w.LPCWSTR, w.ULONG)
_device_ids = naga.bind(naga.cfg, "CM_Get_Device_ID_ListW", w.DWORD, w.LPCWSTR, naga.ptr, w.ULONG, w.ULONG)
_locate = naga.bind(naga.cfg, "CM_Locate_DevNodeW", w.DWORD, _ulong_out, w.LPCWSTR, w.ULONG)
_node_status = naga.bind(naga.cfg, "CM_Get_DevNode_Status", w.DWORD, _ulong_out, _ulong_out, w.ULONG, w.ULONG)
_node_property = naga.bind(
    naga.cfg, "CM_Get_DevNode_PropertyW", w.DWORD, w.ULONG, c.POINTER(DeviceProperty),
    _ulong_out, naga.ptr, _ulong_out, w.ULONG
)


def present_usb_ids():
    # A hotplug can change the length between the size query and the read.
    for _ in range(3):
        size = w.ULONG()
        status = _device_id_size(c.byref(size), "USB", _usb_flags)
        if status:
            break
        buffer = c.create_unicode_buffer(size.value)
        status = _device_ids("USB", buffer, size.value, _usb_flags)
        if not status:
            return buffer[:].upper().split("\0")
        if status != 0x1A:  # CR_BUFFER_SMALL
            break
    raise RuntimeError(f"Windows USB inventory failed (Configuration Manager 0x{status:02X}).")


def usb_device_details(instance):
    device = w.ULONG()
    if _locate(c.byref(device), instance, 0):
        return {"Code": None, "Port": None}
    state, problem = w.ULONG(), w.ULONG()
    status = _node_status(c.byref(state), c.byref(problem), device, 0)
    code = None if status else problem.value if state.value & 0x400 else 0  # DN_HAS_PROBLEM
    buffer = c.create_unicode_buffer(256)
    kind, length = w.ULONG(), w.ULONG(c.sizeof(buffer))
    status = _node_property(device, c.byref(_location), c.byref(kind), buffer, c.byref(length), 0)
    port = re.fullmatch(r"Port_#(\d+)\.Hub_#(\d+)", buffer.value) if not status and kind.value == 0x12 else None
    return {"Code": code, "Port": f"port {int(port[1])}, hub {int(port[2])}" if port else None}


def usb_inventory():
    errors = []
    try:
        instances = present_usb_ids()
    except RuntimeError as exc:
        instances = None
        errors.append(str(exc))
    try:
        counts = Counter(connection for connection, _ in naga.naga_interfaces())
    except RuntimeError as exc:
        counts = None
        errors.append(str(exc))

    paths = []
    for connection, product in (("wired", "00E7"), ("receiver", "00E8")):
        devices = [usb_device_details(device) for device in (instances or ())
                   if device.startswith(f"USB\\VID_1532&PID_{product}\\")]
        paths.append({
            "Connection": connection,
            "Devices": devices if instances is not None else None,
            "HidCount": counts[connection] if counts is not None else None,
        })
    unknown = [usb_device_details(device) for device in (instances or ())
               if re.match(r"^USB\\(?:VID_0000&PID_000[12]|UNKNOWN)\\", device)]
    return {"Paths": paths, "Unknown": unknown, "Error": " ".join(errors)}


def candidate_paths(usb, selection):
    return [path for path in usb["Paths"] if selection is None or path["Connection"] == selection]


def no_reply_message(paths):
    attempted = [path for path in paths if path.get("Reply") == "unavailable"]
    if attempted:
        target = "The receiver is present" if len(attempted) == 1 and attempted[0]["Connection"] == "receiver" else "USB is present"
        return target + ", but the mouse settings did not respond. See Diagnostics for details."
    if any(path["Devices"] for path in paths):
        return "Windows sees the USB device, but its Naga control interface is unavailable."
    if all(path["Devices"] is None for path in paths):
        return "Windows USB inventory is unavailable. See Diagnostics for details."
    if len(paths) == 1 and paths[0]["Connection"] == "wired":
        return "Windows has not detected a wired Naga data connection (1532:00E7)."
    return "No Naga wired or receiver control path is available." if len(paths) > 1 else "Windows has not detected the Naga receiver (1532:00E8)."


@contextmanager
def responding_device(usb, selection):
    # The inventory is ordered wired-first. Auto can fall back on reads;
    # the app supplies an explicit transport for mutations.
    paths = candidate_paths(usb, selection)
    for path in paths:
        if path["HidCount"] == 0:
            continue
        with ExitStack() as stack:
            try:
                connection, handle = stack.enter_context(naga.device_connection(path["Connection"]))
                state = naga.profile_state(handle)
            except (RuntimeError, OSError) as exc:
                path["Reply"] = "unavailable"
                path["Detail"] = str(exc)
                continue
            path["Reply"] = "responsive"
            yield handle, connection, state
            return
    raise RuntimeError(no_reply_message(paths))


def snapshot(handle, connection, full, state=None):
    mode, slot = state if state is not None else naga.profile_state(handle)
    result = {
        "Connection": connection,
        "Mode": mode,
        "Slot": slot,
        "Live": naga.wheel_values(handle, 0),
    }
    if full:
        profiles = []
        for profile in naga.onboard_slots(handle):
            entry = {"Id": profile}
            try:
                entry["Name"] = naga.onboard_name(handle, profile)
                entry["Wheel"] = naga.wheel_values(handle, profile)
            except (RuntimeError, OSError) as exc:
                entry["Error"] = str(exc)
            profiles.append(entry)
        status, maximum = naga.query(handle, 0x05, 0x8A, 1, first_argument=0)
        result["Maximum"] = maximum[0] if status == 2 and maximum else None
        result["Profiles"] = profiles
    return result


def button_bindings(handle, button):
    status, inventory = naga.query(handle, 0x02, 0x84, 0x50, first_argument=0)
    if status != 2 or not inventory or button not in inventory[1:1 + inventory[0]]:
        raise RuntimeError(f"The mouse does not list button 0x{button:02x}.")
    rows = []
    for target in (0, *naga.onboard_slots(handle)):
        status, payload = naga.query(handle, 0x02, 0x8C, 10, target, (button, 0), echo_bytes=2)
        assignment = (naga.binding_description(payload[3:]) if status == 2 and len(payload) == 10
                      else f"Unavailable (status 0x{status:02x})")
        rows.append({"Id": target, "Assignment": assignment})
    return rows


def power_details(handle):
    def read(command):
        try:
            status, payload = naga.query(handle, 0x07, command, 2, first_argument=0)
        except (RuntimeError, OSError):
            return None
        return payload if status == 2 and len(payload) == 2 else None

    battery = read(0x80)
    charging = read(0x84)
    idle = read(0x83)
    charging_byte = charging[1] if charging else None
    if charging_byte not in (0, 1) and battery and battery[0] in (0, 1):
        charging_byte = battery[0]
    if battery is None and charging_byte not in (0, 1) and idle is None:
        raise RuntimeError("Power telemetry is unavailable on this connection.")
    return {
        "BatteryPercent": round(battery[1] * 100 / 255) if battery else None,
        "Charging": bool(charging_byte) if charging_byte in (0, 1) else None,
        "IdleSeconds": int.from_bytes(idle, "big") if idle else None,
    }


BUTTON_WRITES = ("set-button", "apply-buttons", "reset-buttons")
LOCAL = ("local-profiles", "local-profile-read", "local-profile-save", "local-profile-delete")


def payload(args):
    if args.payload_file:
        return json.loads(Path(args.payload_file).read_text(encoding="utf-8-sig"))
    if args.payload_stdin:
        return json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))
    return json.loads(args.payload_json) if args.payload_json is not None else {}


def save_profile(args, data):
    if isinstance(data, list):
        data = {"Buttons": data}
    if not isinstance(data, dict):
        raise ValueError("Expected a profile object.")
    for key, value in (("Id", args.profile_id), ("Name", args.profile_name), ("Notes", args.profile_notes)):
        if value is not None:
            data[key] = value
    return buttons.save_local_profile(data, args.profiles_dir)


def offline(args):
    root = args.profiles_dir
    result = {}
    if args.action == "local-profile-read":
        result["LocalProfile"] = buttons.read_local_profile(args.profile_id, root)
    elif args.action == "local-profile-save":
        result["LocalProfile"] = save_profile(args, payload(args))
    elif args.action == "local-profile-delete":
        buttons.delete_local_profile(args.profile_id, root)
    result["LocalProfiles"] = buttons.list_local_profiles(root)
    return result


def button_action(args, handle, connection, state, result):
    bank = args.from_bank if args.action == "local-profile-save" else args.bank
    layers = [int(x) for x in args.layers.split(",")] if args.layers else (
        [args.layer] if args.layer is not None else [0, 1])
    result.update(Connection=connection, Mode=state[0], Slot=state[1])
    if args.action in BUTTON_WRITES:
        options = dict(expected_state=state, sync_live=not args.no_sync_live,
                       force_no_left_click=args.force_no_left_click, rollback=not args.no_rollback,
                       profiles_dir=args.profiles_dir)
        data = payload(args)
        if args.action == "set-button":
            if isinstance(data, dict):
                data = data.get("Binding", data.get("Spec", data))
            report = buttons.set_button(handle, bank, args.button, args.layer or 0, data, **options)
        elif args.action == "apply-buttons":
            if args.profile_id:
                data = buttons.read_local_profile(args.profile_id, args.profiles_dir)
            report = buttons.apply_buttons(handle, bank, data, **options)
        else:
            ids = [args.button] if args.button is not None else None
            report = buttons.reset_buttons(handle, bank, layers=layers, button_ids=ids, **options)
        result["ButtonReport"] = report
        bank = report["Bank"]
        layers = (0, 1)
    mapping = buttons.read_button_map(handle, bank, layers, args.include_live or args.action in BUTTON_WRITES)
    result["ButtonMap"] = mapping
    if args.action == "local-profile-save":
        data = buttons.snapshot_buttons(mapping)
        if args.include_wheel:
            data["Wheel"] = naga.wheel_values(handle, bank)
        if args.include_dpi:
            data["Dpi"] = performance.decode_stage_bank(
                performance.read_command(handle, 4, 0x86, 38, bank, echo=1))
        result["LocalProfile"] = save_profile(args, data)
        result["LocalProfiles"] = buttons.list_local_profiles(args.profiles_dir)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    writes = ("wheel", "mode", "profile", "set-dpi", "set-poll", "set-idle", *BUTTON_WRITES)
    parser.add_argument("action", choices=("status", "snapshot", "binding", "v2", "power", "usb", "performance", "buttons", *LOCAL, *writes))
    parser.add_argument("--connection", choices=("wired", "receiver"))
    parser.add_argument("--index", type=int, choices=range(len(naga.WHEEL_SETTINGS)))
    parser.add_argument("--value", type=int)
    parser.add_argument("--stages", help="Comma-separated ID:X:Y DPI stages for set-dpi.")
    parser.add_argument("--expected-mode", type=int)
    parser.add_argument("--expected-slot", type=int)
    parser.add_argument("--live", action="store_true")
    for name in ("bank", "button", "from-bank"):
        parser.add_argument("--" + name, type=lambda value: int(value, 0))
    parser.add_argument("--layer", type=int, choices=(0, 1))
    for name in ("layers", "profile-id", "profile-name", "profile-notes", "profiles-dir"):
        parser.add_argument("--" + name)
    for name in ("include-live", "no-sync-live", "force-no-left-click", "no-rollback",
                 "include-wheel", "include-dpi"):
        parser.add_argument("--" + name, action="store_true")
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--payload-json")
    source.add_argument("--payload-file")
    source.add_argument("--payload-stdin", action="store_true")
    args = parser.parse_args()
    message = io.StringIO()
    action = args.action
    result = {}
    if action in LOCAL and (action != "local-profile-save" or args.from_bank is None):
        try:
            result = offline(args)
        except (RuntimeError, OSError, ValueError, TypeError, KeyError, AttributeError) as exc:
            result = {"Error": str(exc)}
        print(json.dumps(result))
        return
    usb = usb_inventory()
    if action == "usb":
        print(json.dumps({"Usb": usb}))
        return
    try:
        mutation = action in writes
        if mutation and args.connection is None:
            raise RuntimeError("Choose the USB path before changing mouse settings.")
        with responding_device(usb, args.connection) as (handle, connection, state), redirect_stdout(message):
            if mutation:
                if state != (args.expected_mode, args.expected_slot):
                    raise RuntimeError("The device mode or selected slot changed. Refresh before changing settings.")
            if action in (*BUTTON_WRITES, "buttons", "local-profile-save"):
                button_action(args, handle, connection, state, result)
            else:
                if action == "wheel":
                    if args.index is None:
                        raise RuntimeError("Select a wheel setting.")
                    setting = naga.WHEEL_SETTINGS[args.index]
                    valid = range(1, 8) if setting == naga.WHEEL_CYCLE else setting[3]
                    if args.value not in valid or (args.live and args.index not in (1, 2, 3, 4)):
                        raise RuntimeError("The selected value or write target is unavailable for this setting.")
                    naga.change_wheel(handle, setting, args.value, args.live)
                elif action == "mode":
                    if args.value not in naga.DEVICE_MODES.values():
                        raise RuntimeError("Select Normal or Driver mode.")
                    naga.change_state(handle, mode=args.value)
                elif action == "profile":
                    naga.change_state(handle, profile=args.value)
                elif action == "set-dpi":
                    try:
                        stages = []
                        for row in (args.stages or "").split(","):
                            stage_id, x, y = (int(value) for value in row.split(":"))
                            stages.append({"Id": stage_id, "X": x, "Y": y})
                    except ValueError as exc:
                        raise RuntimeError("Provide DPI stages as ID:X:Y entries.") from exc
                    print(performance.set_stages(handle, state[1], args.value, stages))
                elif action == "set-poll":
                    print(performance.set_polling(handle, args.value))
                elif action == "set-idle":
                    print(performance.set_idle(handle, args.value))
                settings = action in ("performance", "set-dpi", "set-poll", "set-idle")
                result = snapshot(handle, connection, action == "snapshot" or (mutation and not settings),
                                  None if mutation else state)
                if mutation and (result["Mode"], result["Slot"]) != state and settings:
                    raise RuntimeError("The selected mode or slot changed during the operation. Refresh before trying again.")
                if settings:
                    result["Performance"] = performance.read_performance(handle, result["Slot"])
                if action == "binding":
                    if args.value is None or not 1 <= args.value <= 255:
                        raise RuntimeError("Enter a button ID between 1 and 255.")
                    result["Bindings"] = button_bindings(handle, args.value)
                elif action == "v2":
                    status, payload = naga.query(handle, 0x15, 0x87, 9)
                    message.write(f"V2 wheel list read: status 0x{status:02x}, data {payload.hex(' ')}")
                elif action == "power":
                    result["Power"] = power_details(handle)
    except (RuntimeError, OSError, ValueError, TypeError, KeyError, AttributeError) as exc:
        result = {key: result[key] for key in ("ButtonReport",) if key in result}
        result["Error"] = str(exc)
        if isinstance(exc, buttons.ButtonOperationError):
            result["ButtonReport"] = exc.report
    result["Message"] = message.getvalue().strip()
    result["Usb"] = usb
    print(json.dumps(result))


if __name__ == "__main__":
    main()
