"""Read and control a Naga V3 Pro's wheel and profile state on Windows.

Run with Python 3. No packages or driver installs are required.
Protocol references:
https://github.com/openrazer/openrazer/pull/2904
https://github.com/openrazer/openrazer/pull/2956
https://hyperb1iss.github.io/uchroma/reference/razer-protocol-reference.html
https://github.com/khaosdoctor/opensynapse/blob/main/PROTOCOL.md
"""

import argparse
import ctypes as c
import time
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
BOOL_NAMES = {0: "Off", 1: "On"}
DEVICE_MODES = {"normal": 0, "driver": 3}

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

def query(handle, command_class, command_id, size, first_argument=1):
    request = make_report(command_class, command_id, size, [first_argument])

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
                and response[1] not in (0, 1, 3)
                and response[89] == checksum(response)
                and response[6] <= 80
            ):
                return response[1], bytes(response[9:9 + response[6]])
    raise RuntimeError("No matching device reply. Wake the mouse and retry with Synapse exited.")

def setting(handle, label, command, names):
    status, payload = query(handle, 0x02, command, 2)
    if status != 2 or len(payload) != 2 or payload[0] != 1:
        raise RuntimeError(f"{label}: unexpected reply (status 0x{status:02x}, data {payload.hex(' ')})")
    print(f"{label}: {names.get(payload[1], f'Unknown ({payload[1]})')}")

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
        raise RuntimeError("Could not read device mode and active onboard profile.")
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
        status, profiles = query(handle, 0x05, 0x81, 0x50, first_argument=0)
        if status != 2 or not profiles or profile not in profiles[1:]:
            raise RuntimeError("That profile ID is not in the mouse's onboard profile list.")
        requested = (before[0], profile)
        command_class, arguments = 0x05, [profile]

    if before != requested:
        send_report(handle, make_report(command_class, 0x04, len(arguments), arguments))
        time.sleep(0.12)
    observed = profile_state(handle)
    print(f"After: {state_description(observed)}")
    if observed != requested:
        raise RuntimeError("The requested state did not read back. Exit Synapse and check the reported state.")

def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--connection", choices=("receiver", "wired"),
                        help="Select the USB path if both are connected.")
    parser.add_argument("--profiles", action="store_true",
                        help="Also query device mode and onboard profile metadata.")
    changes = parser.add_mutually_exclusive_group()
    changes.add_argument("--set-mode", choices=DEVICE_MODES, help="Set device mode and verify the active onboard profile.")
    changes.add_argument("--set-profile", type=int, metavar="ID", help="Select an existing onboard profile and verify device mode.")
    parser.add_argument("--probe-v2", action="store_true",
                        help="Also send the V2 Pro wheel profile-list GET and print the raw reply.")
    args = parser.parse_args()
    try:
        interfaces = [
            (connection, path) for connection, path in naga_interfaces()
            if args.connection is None or connection == args.connection
        ]
        if not interfaces:
            raise RuntimeError("No matching Naga V3 Pro USB connection found.")
        if len(interfaces) != 1:
            raise RuntimeError("Multiple USB paths found. Select a connection or disconnect the other device.")
        connection, path = interfaces[0]
        print(f"Connection: {connection}")
        handle = open_file(path, 0, 3, None, 3, 0, None)
        if handle == ptr(-1).value:
            raise c.WinError(c.get_last_error())
        try:
            if capabilities(handle) != [3, 1, 0, 0, REPORT_LENGTH]:
                raise RuntimeError("The HID collection does not match the expected V3 Pro control interface.")
            if args.set_mode is not None:
                change_state(handle, mode=DEVICE_MODES[args.set_mode])
            elif args.set_profile is not None:
                change_state(handle, profile=args.set_profile)
            setting(handle, "Wheel mode", 0xB0, MODE_NAMES)
            setting(handle, "Acceleration", 0x96, BOOL_NAMES)
            setting(handle, "Smart-Reel", 0x97, BOOL_NAMES)
            if args.profiles:
                show_profiles(handle)
            if args.probe_v2:
                status, payload = query(handle, 0x15, 0x87, 9)
                print(f"V2 profile-list query: status 0x{status:02x}, data {payload.hex(' ')}")
        finally:
            close_handle(handle)
    except (RuntimeError, OSError) as exc:
        parser.exit(1, f"Error: {exc}\n")

if __name__ == "__main__":
    main()
