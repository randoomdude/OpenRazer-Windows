"""JSON interface for the desktop app, backed by the same HID code as the CLI."""

import argparse
import io
import json
from contextlib import redirect_stdout

import naga_scroll_probe as naga


def snapshot(handle, connection, full):
    mode, slot = naga.profile_state(handle)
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("status", "snapshot", "wheel", "mode", "profile", "binding", "v2", "power"))
    parser.add_argument("--connection", choices=("wired", "receiver"))
    parser.add_argument("--index", type=int, choices=range(len(naga.WHEEL_SETTINGS)))
    parser.add_argument("--value", type=int)
    parser.add_argument("--expected-mode", type=int)
    parser.add_argument("--expected-slot", type=int)
    parser.add_argument("--live", action="store_true")
    args = parser.parse_args()
    message = io.StringIO()
    try:
        with naga.device_connection(args.connection) as (connection, handle), redirect_stdout(message):
            action = args.action
            if action in ("wheel", "mode", "profile"):
                mode, slot = naga.profile_state(handle)
                if (mode, slot) != (args.expected_mode, args.expected_slot):
                    raise RuntimeError("The device mode or selected slot changed. Refresh before changing settings.")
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
            result = snapshot(handle, connection, action in ("snapshot", "wheel", "mode", "profile"))
            if action == "binding":
                if args.value is None or not 1 <= args.value <= 255:
                    raise RuntimeError("Enter a button ID between 1 and 255.")
                result["Bindings"] = button_bindings(handle, args.value)
            elif action == "v2":
                status, payload = naga.query(handle, 0x15, 0x87, 9)
                message.write(f"V2 wheel list read: status 0x{status:02x}, data {payload.hex(' ')}")
            elif action == "power":
                result["Power"] = power_details(handle)
    except (RuntimeError, OSError) as exc:
        result = {"Error": str(exc)}
    result["Message"] = message.getvalue().strip()
    print(json.dumps(result))


if __name__ == "__main__":
    main()
