"""Read and control a Naga V3 Pro's wheel and profile state on Windows.

Run with Python 3. No packages or driver installs are required.
Protocol references:
https://github.com/openrazer/openrazer/pull/2904
https://github.com/openrazer/openrazer/pull/2956
https://github.com/khaosdoctor/opensynapse/blob/main/PROTOCOL.md
https://github.com/infinityInfinite/secbird/blob/main/crates/secbird-core/src/commands.rs
"""

import argparse
from contextlib import contextmanager
import ctypes as c
import time
from datetime import datetime
from ctypes import wintypes as w

hid = c.WinDLL("hid", use_last_error=True)
cfg = c.WinDLL("cfgmgr32", use_last_error=True)
kernel = c.WinDLL("kernel32", use_last_error=True)

def bind(dll, name, result, *args):
    fn = getattr(dll, name)
    fn.restype = result
    fn.argtypes = args
    return fn

ptr = c.c_void_p
guid = (c.c_byte * 16)()
bind(hid, "HidD_GetHidGuid", None, ptr)(c.byref(guid))
size_of_list = bind(cfg, "CM_Get_Device_Interface_List_SizeW", w.DWORD, c.POINTER(w.ULONG), ptr, w.LPCWSTR, w.ULONG)
list_interfaces = bind(cfg, "CM_Get_Device_Interface_ListW", w.DWORD, ptr, w.LPCWSTR, ptr, w.ULONG, w.ULONG)
open_file = bind(kernel, "CreateFileW", w.HANDLE, w.LPCWSTR, w.DWORD, w.DWORD, ptr, w.DWORD, w.DWORD, w.HANDLE)
close_handle = bind(kernel, "CloseHandle", w.BOOL, w.HANDLE)
create_mutex = bind(kernel, "CreateMutexW", w.HANDLE, ptr, w.BOOL, w.LPCWSTR)
wait_for_mutex = bind(kernel, "WaitForSingleObject", w.DWORD, w.HANDLE, w.DWORD)
release_mutex = bind(kernel, "ReleaseMutex", w.BOOL, w.HANDLE)
get_preparsed = bind(hid, "HidD_GetPreparsedData", c.c_ubyte, w.HANDLE, c.POINTER(ptr))
free_preparsed = bind(hid, "HidD_FreePreparsedData", c.c_ubyte, ptr)
get_caps = bind(hid, "HidP_GetCaps", c.c_long, ptr, ptr)

CONNECTION_INTERFACES = {
    "vid_1532&pid_00e7&mi_03": "wired",
    "vid_1532&pid_00e8&mi_03": "receiver",
}

def naga_interfaces():
    size = w.ULONG()
    status = size_of_list(c.byref(size), c.byref(guid), None, 0)
    if status:
        raise RuntimeError(f"CM_Get_Device_Interface_List_SizeW: {status}")
    paths = c.create_unicode_buffer(size.value)
    status = list_interfaces(c.byref(guid), None, paths, size, 0)
    if status:
        raise RuntimeError(f"CM_Get_Device_Interface_ListW: {status}")
    for path in paths[:].split("\0"):
        parts = path.lower().split("#")
        if len(parts) > 2 and parts[1] in CONNECTION_INTERFACES:
            yield CONNECTION_INTERFACES[parts[1]], path

def capabilities(handle):
    data = ptr()
    if not get_preparsed(handle, c.byref(data)):
        raise c.WinError(c.get_last_error())
    try:
        caps = (w.USHORT * 32)()
        status = get_caps(data, c.byref(caps))
        if status != 0x00110000:
            raise RuntimeError(f"HidP_GetCaps: {status & 0xFFFFFFFF:#x}")
        return caps[:5]
    finally:
        free_preparsed(data)


REPORT_LENGTH = 91
SEND_FEATURE = bind(hid, "HidD_SetFeature", c.c_ubyte, w.HANDLE, ptr, w.ULONG)
GET_FEATURE = bind(hid, "HidD_GetFeature", c.c_ubyte, w.HANDLE, ptr, w.ULONG)
MODE_NAMES = {0: "Tactile", 1: "Free-Spin", 2: "Precision Tactile"}
WHEEL_MODES = {"tactile": 0, "free-spin": 1, "precision-tactile": 2}
BOOL_NAMES = {0: "Off", 1: "On"}
TOGGLE_VALUES = {"off": 0, "on": 1}
LEVEL_NAMES = {0: "0 (Low)", 1: "1", 2: "2 (Medium)", 3: "3", 4: "4 (High)"}
DEVICE_MODES = {"normal": 0, "driver": 3}
WHEEL_SETTINGS = (
    ("Wheel mode", 0x02, 0x30, MODE_NAMES),
    ("Acceleration", 0x02, 0x16, BOOL_NAMES),
    ("Acceleration level", 0x02, 0x22, LEVEL_NAMES),
    ("Smart-Reel", 0x02, 0x17, BOOL_NAMES),
    ("Smart-Reel level", 0x02, 0x23, LEVEL_NAMES),
    ("Wheel button modes", 0x15, 0x0B, {}),
)
WHEEL_MODE, _, _, _, _, WHEEL_CYCLE = WHEEL_SETTINGS

def checksum(report):
    value = 0
    for byte in report[3:89]:
        value ^= byte
    return value

def make_report(command_class, command_id, size, arguments):
    report = (c.c_ubyte * REPORT_LENGTH)()
    report[2] = 0x1F
    report[6:9] = [size, command_class, command_id]
    report[9:9 + len(arguments)] = arguments
    report[89] = checksum(report)
    return report

def send_report(handle, report):
    if not SEND_FEATURE(handle, report, REPORT_LENGTH):
        raise c.WinError(c.get_last_error())

def query(handle, command_class, command_id, size, first_argument=1, extra_arguments=(), echo_bytes=0):
    arguments = [first_argument, *extra_arguments]
    request = make_report(command_class, command_id, size, arguments)

    # Razer GET commands use a feature report to submit the query, then a
    # second report carries the reply. Accept only replies to our command.
    for delay in (0, 0.017, 0.043):
        time.sleep(delay)
        send_report(handle, request)
        for reply_delay in (0.001, 0.003, 0.009, 0.027, 0.081):
            time.sleep(reply_delay)
            response = (c.c_ubyte * REPORT_LENGTH)()
            if not GET_FEATURE(handle, response, REPORT_LENGTH):
                raise c.WinError(c.get_last_error())
            if (
                response[2] == request[2]
                and response[7:9] == request[7:9]
                and response[1] not in (0, 1)
                and response[89] == checksum(response)
                and response[6] <= 80
            ):
                payload = bytes(response[9:9 + response[6]])
                if response[1] != 2 or payload[:echo_bytes] == bytes(arguments[:echo_bytes]):
                    return response[1], payload
    raise RuntimeError("No matching device reply. Wake the mouse and retry with Synapse exited.")

def wheel_value(handle, setting, target):
    label, command_class, command, _ = setting
    status, payload = query(handle, command_class, command | 0x80, 2, first_argument=target, echo_bytes=1)
    if status != 2 or len(payload) != 2 or payload[0] != target:
        raise RuntimeError(
            f"{label}, bank {target}: unexpected reply "
            f"(status 0x{status:02x}, data {payload.hex(' ')})"
        )
    return payload[1]


def wheel_values(handle, target):
    return tuple(wheel_value(handle, setting, target) for setting in WHEEL_SETTINGS)


def value_name(setting, value):
    if setting == WHEEL_CYCLE and 1 <= value <= 7:
        return ", ".join(name for mode, name in MODE_NAMES.items() if value & (1 << mode))
    return setting[3].get(value, f"Unknown (0x{value:02x})")


def wheel_description(values):
    return " | ".join(value_name(setting, value) for setting, value in zip(WHEEL_SETTINGS, values))


def onboard_slots(handle):
    status, payload = query(handle, 0x05, 0x81, 0x50, first_argument=0)
    if status != 2 or not payload:
        raise RuntimeError(f"Onboard profile list unavailable (status 0x{status:02x}).")
    return tuple(slot for slot in payload[1:] if slot != 0)


def onboard_name(handle, slot):
    # Synapse reads 64 metadata bytes at a time. The 100-byte UTF-8
    # name field follows a 16-byte profile ID.
    name = bytearray()
    for offset, first, stop in ((0, 21, 69), (64, 5, 57)):
        status, payload = query(handle, 0x05, 0x88, 80, slot, (0, offset, 0, 0), echo_bytes=3)
        if status != 2 or len(payload) < stop:
            return None
        chunk, end, _ = payload[first:stop].partition(b"\0")
        name.extend(chunk)
        if end:
            break
    return name.decode("utf-8", errors="replace") if name else None


def compare_profiles(handle):
    print(" | ".join(setting[0] for setting in WHEEL_SETTINGS))
    print(f"Live: {wheel_description(wheel_values(handle, 0))}")
    active = profile_state(handle)[1]
    for slot in onboard_slots(handle):
        name = onboard_name(handle, slot)
        display_name = f" {name!r}" if name is not None else ""
        marker = " (selected)" if slot == active else ""
        print(f"Slot {slot}{display_name}{marker}: {wheel_description(wheel_values(handle, slot))}")


def binding_description(block):
    action, length, modifiers, usage, *_ = block
    if action != 2 or length not in (1, 2) or modifiers != 0:
        return block.hex(" ")
    if 0x04 <= usage <= 0x1D:
        key = chr(ord("A") + usage - 0x04)
    elif 0x1E <= usage <= 0x27:
        key = "1234567890"[usage - 0x1E]
    else:
        arrows = {0x4F: "Right Arrow", 0x50: "Left Arrow", 0x51: "Down Arrow", 0x52: "Up Arrow"}
        key = arrows.get(usage, f"usage 0x{usage:02x}")
    return f"Keyboard {key} ({block.hex(' ')})"


def compare_button(handle, button):
    status, inventory = query(handle, 0x02, 0x84, 0x50, first_argument=0)
    if status != 2 or not inventory or button not in inventory[1:1 + inventory[0]]:
        raise RuntimeError(f"The device does not list button ID 0x{button:02x}.")
    active = profile_state(handle)[1]
    print(f"Button 0x{button:02x} assignment readback")
    for target in (0, *onboard_slots(handle)):
        label = "Live" if target == 0 else f"Slot {target}"
        if target == active and target != 0:
            label += " (selected)"
        status, payload = query(handle, 0x02, 0x8C, 10, target, (button, 0), echo_bytes=2)
        if status != 2 or len(payload) != 10 or payload[:2] != bytes((target, button)):
            print(f"{label}: unavailable (status 0x{status:02x})")
            continue
        print(f"{label}: {binding_description(payload[3:])}")


def change_wheel(handle, setting, value, live_only):
    label, command_class, command, _ = setting
    before = profile_state(handle)
    target = 0 if live_only else before[1]
    if target == 0 and not live_only:
        raise RuntimeError("No numbered profile is selected. Select a slot or use --live.")

    baseline = wheel_value(handle, setting, target)
    other_target = before[1] if live_only else 0
    other_before = wheel_value(handle, setting, other_target)
    if setting == WHEEL_MODE:
        cycle = wheel_value(handle, WHEEL_CYCLE, 0) & wheel_value(handle, WHEEL_CYCLE, target)
        if not cycle & (1 << value):
            raise RuntimeError(
                f"{MODE_NAMES[value]} is disabled. Include it with --set-wheel-cycle before selecting it."
            )
    elif setting == WHEEL_CYCLE:
        current_modes = (wheel_value(handle, WHEEL_MODE, 0), wheel_value(handle, WHEEL_MODE, target))
        if any(mode not in MODE_NAMES or not value & (1 << mode) for mode in current_modes):
            raise RuntimeError("Keep the current live and stored wheel modes enabled. Switch mode first to exclude one.")

    if baseline != value or (not live_only and other_before != value):
        send_report(handle, make_report(command_class, command, 2, [target, value]))
        # Wheel-mode changes can take longer than the firmware's command acknowledgment.
        time.sleep(0.9 if setting == WHEEL_MODE else 0.12)
    observed = wheel_value(handle, setting, target)
    other_after = wheel_value(handle, setting, other_target)
    bank = "Live" if live_only else f"Slot {target}"
    print(f"{bank} {label}: {value_name(setting, baseline)} -> {value_name(setting, observed)}")
    if not live_only:
        print(f"Live {label}: {value_name(setting, other_after)}")
    if before != profile_state(handle):
        raise RuntimeError("Device mode or selected slot changed during the operation.")
    if live_only and other_target != 0 and other_after != other_before:
        raise RuntimeError(f"Stored {label} for slot {other_target} changed to {value_name(setting, other_after)}.")
    if observed != value or (not live_only and other_after != value):
        raise RuntimeError(f"Requested {value_name(setting, value)}. The device reports the values above.")

def show_profiles(handle):
    queries = [
        ("Device mode", 0x00, 0x84, 2),
        ("Active profile ID", 0x05, 0x84, 1),
        ("Reported profile count", 0x05, 0x80, 1),
        ("Reported maximum profiles", 0x05, 0x8A, 1),
        ("Profile list (raw hex)", 0x05, 0x81, 0x50),
    ]
    for name, command_class, command, size in queries:
        status, payload = query(handle, command_class, command, size, first_argument=0)
        if status != 2 or not payload:
            print(f"{name}: unavailable (status 0x{status:02x})")
        elif command_class == 0x00:
            description = {0: "Normal", 3: "Driver"}.get(payload[0], "Unknown")
            print(f"{name}: {description} (0x{payload[0]:02x})")
        elif size == 1 and len(payload) == 1:
            print(f"{name}: {payload[0]}")
        else:
            print(f"{name}: {payload.hex(' ')}")

def profile_state(handle):
    mode_status, mode = query(handle, 0x00, 0x84, 2, first_argument=0)
    slot_status, slot = query(handle, 0x05, 0x84, 1, first_argument=0)
    if mode_status != 2 or len(mode) != 2 or slot_status != 2 or len(slot) != 1:
        raise RuntimeError(
            f"Device mode status 0x{mode_status:02X}, profile select status 0x{slot_status:02X}."
        )
    return mode[0], slot[0]

def state_description(state):
    mode, profile = state
    name = {0: "Normal", 3: "Driver"}.get(mode, "Unknown")
    return f"{name} mode (0x{mode:02x}), onboard profile {profile}"

def change_state(handle, mode=None, profile=None):
    before = profile_state(handle)
    print(f"Before: {state_description(before)}")
    if mode is not None:
        requested = (mode, before[1])
        command_class, arguments = 0x00, [mode, 0]
    else:
        if profile not in onboard_slots(handle):
            raise RuntimeError("That profile ID is not in the mouse's onboard profile list.")
        requested = (before[0], profile)
        command_class, arguments = 0x05, [profile]

    if before != requested:
        send_report(handle, make_report(command_class, 0x04, len(arguments), arguments))
        time.sleep(0.12)
    observed = profile_state(handle)
    if (mode is not None and observed[0] == mode and observed[1] != before[1]
            and before[1] in onboard_slots(handle)):
        # Entering Driver mode can select slot 1. Re-select the original slot
        # in the new mode and confirm both values before reporting success.
        print(f"Device selected slot {observed[1]} during the mode switch. Restoring slot {before[1]}.")
        send_report(handle, make_report(0x05, 0x04, 1, [before[1]]))
        time.sleep(0.12)
        observed = profile_state(handle)
    print(f"After: {state_description(observed)}")
    if observed != requested:
        raise RuntimeError("The requested state did not read back. Exit Synapse and check the reported state.")


@contextmanager
def probe_lock():
    # A feature query sends a request and then reads from the same mailbox.
    # Serialize this tool's operations so a second copy cannot take the reply.
    mutex = create_mutex(None, False, r"Local\NagaV3ProScrollProbe")
    if not mutex:
        raise c.WinError(c.get_last_error())
    try:
        status = wait_for_mutex(mutex, 5000)
        if status == 258:
            raise RuntimeError("Another instance of the Naga probe is busy. Retry shortly.")
        if status not in (0, 128):  # acquired, including an abandoned lock
            raise c.WinError(c.get_last_error())
        try:
            yield
        finally:
            release_mutex(mutex)
    finally:
        close_handle(mutex)


@contextmanager
def device_connection(selection):
    interfaces = [
        (connection, path) for connection, path in naga_interfaces()
        if selection is None or connection == selection
    ]
    if not interfaces:
        suffix = f" for {selection}" if selection else ""
        raise RuntimeError(f"No Naga V3 Pro USB control interface found{suffix}.")
    if len(interfaces) != 1:
        raise RuntimeError("Multiple USB paths found. Use --connection wired or --connection receiver.")
    connection, path = interfaces[0]
    handle = open_file(path, 0, 3, None, 3, 0, None)
    if handle == ptr(-1).value:
        raise c.WinError(c.get_last_error())
    try:
        if capabilities(handle) != [3, 1, 0, 0, REPORT_LENGTH]:
            raise RuntimeError("The HID collection does not match the expected V3 Pro control interface.")
        with probe_lock():
            yield connection, handle
    finally:
        close_handle(handle)


def watch_device(selection):
    previous = None
    print("Watching mode, selected slot, and live wheel settings. Press Ctrl+C to stop.", flush=True)
    try:
        while True:
            try:
                with device_connection(selection) as (connection, handle):
                    state = state_description(profile_state(handle))
                    description = f"{connection}: {state} | {wheel_description(wheel_values(handle, 0))}"
            except (RuntimeError, OSError) as exc:
                description = str(exc)
            if description != previous:
                print(f"{datetime.now().astimezone().isoformat(timespec='seconds')} {description}", flush=True)
                previous = description
            time.sleep(2)
    except KeyboardInterrupt:
        print("\nWatch stopped.")


def wheel_cycle_arg(text):
    if text == "all":
        return 7
    modes = {name.strip() for name in text.split(",")}
    if not modes <= WHEEL_MODES.keys():
        raise argparse.ArgumentTypeError("Use all or a comma-separated list of tactile, free-spin, precision-tactile.")
    return sum(1 << WHEEL_MODES[name] for name in modes)

def button_arg(text):
    try:
        value = int(text, 0)
    except ValueError:
        value = 0
    if not 1 <= value <= 255:
        raise argparse.ArgumentTypeError("Use a decimal or hexadecimal button ID from 1 to 255.")
    return value


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--connection", choices=("receiver", "wired"),
                        help="Select the USB path if both are connected.")
    parser.add_argument("--profiles", action="store_true",
                        help="Also query device mode and onboard profile metadata.")
    parser.add_argument("--compare-profiles", action="store_true",
                        help="Read the live wheel settings and existing onboard slots without switching.")
    parser.add_argument("--compare-button", type=button_arg, metavar="ID",
                        help="Read one button across live and saved slots. 0x40 is button 1 of the 12-button plate.")
    parser.add_argument("--watch", action="store_true",
                        help="Print state changes while comparing profiles or USB connections.")
    changes = parser.add_mutually_exclusive_group()
    changes.add_argument("--set-mode", choices=DEVICE_MODES, help="Set device mode and verify the active onboard profile.")
    changes.add_argument("--set-profile", type=int, metavar="ID", help="Select an existing onboard profile and verify device mode.")
    changes.add_argument("--set-wheel", choices=WHEEL_MODES, help="Set wheel mode on the selected onboard profile.")
    changes.add_argument("--set-wheel-cycle", type=wheel_cycle_arg, metavar="MODES",
                         help="Enable all modes or a comma-separated list for the wheel mode button.")
    changes.add_argument("--set-acceleration", choices=TOGGLE_VALUES, help="Toggle scroll acceleration.")
    changes.add_argument("--set-acceleration-level", type=int, choices=LEVEL_NAMES, help="Set acceleration level without changing its toggle.")
    changes.add_argument("--set-smart-reel", choices=TOGGLE_VALUES, help="Toggle Smart-Reel.")
    changes.add_argument("--set-smart-reel-level", type=int, choices=LEVEL_NAMES, help="Set Smart-Reel level without changing its toggle.")
    parser.add_argument("--live", action="store_true",
                        help="Change only the live acceleration or Smart-Reel setting.")
    parser.add_argument("--probe-v2", action="store_true",
                        help="Also send the V2 Pro wheel profile-list GET and print the raw reply.")
    args = parser.parse_args()
    wheel_change = (
        WHEEL_MODES.get(args.set_wheel),
        TOGGLE_VALUES.get(args.set_acceleration),
        args.set_acceleration_level,
        TOGGLE_VALUES.get(args.set_smart_reel),
        args.set_smart_reel_level,
        args.set_wheel_cycle,
    )
    if args.live and all(value is None for value in wheel_change[1:5]):
        parser.error("--live requires an acceleration or Smart-Reel setting.")
    if args.watch:
        other_options = (args.set_mode, args.set_profile is not None, args.profiles,
                         args.compare_profiles, args.compare_button is not None, args.probe_v2)
        if any(value is not None for value in wheel_change) or any(other_options):
            parser.error("--watch only accepts --connection alongside it.")
        watch_device(args.connection)
        return
    try:
        with device_connection(args.connection) as (connection, handle):
            print(f"Connection: {connection}", flush=True)
            if args.set_mode is not None:
                change_state(handle, mode=DEVICE_MODES[args.set_mode])
            elif args.set_profile is not None:
                change_state(handle, profile=args.set_profile)
            for setting, value in zip(WHEEL_SETTINGS, wheel_change):
                if value is not None:
                    change_wheel(handle, setting, value, args.live)
            if args.compare_profiles:
                compare_profiles(handle)
            else:
                for setting, value in zip(WHEEL_SETTINGS, wheel_values(handle, 0)):
                    print(f"{setting[0]}: {value_name(setting, value)}")
            if args.profiles:
                show_profiles(handle)
            if args.compare_button is not None:
                compare_button(handle, args.compare_button)
            if args.probe_v2:
                status, payload = query(handle, 0x15, 0x87, 9)
                print(f"V2 profile-list query: status 0x{status:02x}, data {payload.hex(' ')}")
    except (RuntimeError, OSError) as exc:
        parser.exit(1, f"Error: {exc}\n")

if __name__ == "__main__":
    main()
