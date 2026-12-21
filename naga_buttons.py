"""Naga V3 Pro button functions, verified bank updates and local snapshots."""
import json
import os
import re
import struct
import tempfile
import time
import uuid
from datetime import datetime, timezone
from pathlib import Path

import naga_scroll_probe as naga


BUTTON_CATALOG = {}


def _group(name, rows):
    for order, (bid, title, short, raw) in enumerate(rows, 1):
        BUTTON_CATALOG[bid] = dict(Name=title, ShortLabel=short, Group=name,
                                   PlateOrder=order, DefaultRaw=raw)


_group("Top / Body", [
    (1, "Left Click", "LMB", "01010100000000"),
    (2, "Right Click", "RMB", "01010200000000"),
    (3, "Scroll Click", "MMB", "01010300000000"),
    (9, "Scroll Up", "Scr Up", "01010900000000"),
    (10, "Scroll Down", "Scr Dn", "01010a00000000"),
    (0x34, "Tilt Left", "Tilt L", "0e016800140000"),
    (0x35, "Tilt Right", "Tilt R", "0e016900140000"),
    (11, "Index Front", "Idx 1", "06010100000000"),
    (12, "Index Rear", "Idx 2", "06010200000000"),
    (0x6a, "Top Front", "Top 1", "12010100000000"),
    (0x80, "Top Rear", "Top 2", "00010000000000"),
    (0x39, "Pinky / Hypershift", "Pinky", "0c013900000000"),
    (14, "Underside Profile", "Profile", "07010400000000"),
])
for count, base, prefix in [(12, 64, "Side"), (6, 80, "6-Plate")]:
    keys = [*range(30, 40), 45, 46]
    _group(f"{count}-Button Plate", [
        (base+i, f"{prefix} {i+1}", str(i+1), f"020100{keys[i]:02x}000000")
        for i in range(count)])
_group("2-Button Plate", [(5, "2-Plate Forward", "Fwd", "01010500000000"),
                          (4, "2-Plate Back", "Back", "01010400000000")])

MOUSE = {1: "Left Click", 2: "Right Click", 3: "Scroll Click", 4: "Back",
         5: "Forward", 9: "Scroll Up", 10: "Scroll Down", 104: "Scroll Left", 105: "Scroll Right"}
MEDIA = {233: "Volume Up", 234: "Volume Down", 226: "Mute", 205: "Play/Pause",
         181: "Next Track", 182: "Previous Track", 183: "Stop", 184: "Eject",
         111: "Brightness Up", 112: "Brightness Down", 545: "Spotlight", 671: "Cycle Apps"}
MODS = "LCtrl LShift LAlt LWin RCtrl RShift RAlt RWin".split()
KEYS = dict(enumerate("ABCDEFGHIJKLMNOPQRSTUVWXYZ1234567890", 4))
KEYS.update(enumerate([
    "Enter", "Esc", "Backspace", "Tab", "Space", "-", "=", "[", "]", "\\",
    "Non-US #", ";", "'", "`", ",", ".", "/", "Caps Lock",
    *(f"F{i}" for i in range(1, 13)), "Prnt Scrn", "Scroll Lock", "Pause",
    "Insert", "Home", "Page Up", "Delete", "End", "Page Down", "Right Arrow",
    "Left Arrow", "Down Arrow", "Up Arrow", "Num Lock",
    *(f"Numpad {k}" for k in ["/", "*", "-", "+", "Enter", *"1234567890."]),
    "Non-US \\", "Application", "Power", "Numpad =", *(f"F{i}" for i in range(13, 25)),
    "Execute", "Help", "Menu", "Select", "Stop", "Again", "Undo", "Cut", "Copy",
    "Paste", "Find", "Mute", "Volume Up", "Volume Down", "Locking Caps Lock",
    "Locking Num Lock", "Locking Scroll Lock", "Numpad ,", "Numpad = (AS/400)",
    *(f"International {i}" for i in range(1, 10)), *(f"Lang {i}" for i in range(1, 10)),
    "Alternate Erase", "SysReq", "Cancel", "Clear", "Prior", "Return", "Separator",
    "Out", "Oper", "Clear/Again", "CrSel", "ExSel"], 40))
KEYS.update(enumerate(["Numpad " + s for s in (
    "00 000 ThousandsSeparator DecimalSeparator CurrencyUnit CurrencySubunit ( ) { } Tab "
    "Backspace A B C D E F XOR ^ % < > & && | || : # Space @ ! MemoryStore MemoryRecall "
    "MemoryClear MemoryAdd MemorySubtract MemoryMultiply MemoryDivide +/- Clear ClearEntry "
    "Binary Octal Decimal Hexadecimal").split()], 176))
KEYS.update(enumerate(MODS, 224))
MACROS = {3: "times", 4: "held", 5: "toggle", 15: "sequence"}
OPS = {"dpi": {1: "Up", 2: "Down", 3: "Stage", 5: "Clutch", 6: "Cycle Up", 7: "Cycle Down"},
       "profile": {1: "Up", 2: "Down", 3: "Slot", 4: "Cycle Up", 5: "Cycle Down"}}
# Function code -> kind, big-endian payload layout, parameter names.
FORMATS = {
    1: ("mouse", "B", "Button"), 2: ("keyboard", "BB", "Modifiers Usage"),
    3: ("macro", "HB", "MacroId Count"), 4: ("macro", "H", "MacroId"),
    5: ("macro", "H", "MacroId"), 15: ("macro", "H", "MacroId"),
    10: ("media", "H", "Usage"), 11: ("double_click", "B", "Button"),
    12: ("hypershift", "B", "Button"), 13: ("turbo_keyboard", "BBH", "Modifiers Usage IntervalMs"),
    14: ("turbo_mouse", "BH", "Button IntervalMs"), 18: ("scroll_mode", "B", "Mode"),
}


def _layout(code, op):
    if code in (6, 7):
        kind = "dpi" if code == 6 else "profile"
        name = OPS[kind][op]
        if op == 3:
            return kind, "BB", "Action " + name
        if name == "Clutch":
            return kind, "BHH", "Action X Y"
        return kind, "B", "Action"
    return FORMATS[code]


def _label(kind, p):
    if kind in OPS:
        name = OPS[kind][p["Action"]]
        suffix = f" {p[name]}" if name in p else ""
        if name == "Clutch":
            suffix = f" {p['X']} x {p['Y']}"
        return ("DPI " if kind == "dpi" else "Profile ") + name + suffix
    if kind == "media":
        return MEDIA.get(p["Usage"], f"Media 0x{p['Usage']:04X}")
    if kind == "macro":
        return f"Macro {p['MacroId']} " + (f"x{p['Count']}" if "Count" in p else p["Mode"])
    if kind == "hypershift":
        return {1: "Razer Hypershift", 57: "Native Hypershift"}[p["Button"]]
    if kind == "scroll_mode":
        return {1: "Wheel Mode Cycle"}[p["Mode"]]
    if "Usage" in p:
        parts = [m for i, m in enumerate(MODS) if p["Modifiers"] & (1 << i)]
        if p["Usage"] or not parts:
            parts.append(KEYS[p["Usage"]])
        label = "+".join(parts)
    else:
        label = MOUSE[p["Button"]]
    if kind.startswith("turbo"):
        return f"Repeat {label} ({p['IntervalMs']} ms)"
    return ("Double Click " if kind == "double_click" else "") + label


def decode_block(block):
    block = bytes(block)
    if len(block) != 7:
        raise ValueError("Expected a seven-byte button function.")
    code, length, op = block[:3]
    raw = block.hex()
    if block in (bytes(7), bytes.fromhex("00010000000000")):
        return dict(Kind="disabled", Label="No Action" if length else "Disabled",
                    Params={"Variant": "no_action"} if length else {}, Raw=raw)
    try:
        kind, layout, names = _layout(code, op)
        values = struct.unpack_from(">" + layout, block, 2)
        params = dict(zip(names.split(), values))
        if code in MACROS:
            params["Mode"] = MACROS[code]
        if code in (2, 14):
            params["DataLength"] = length
        # Re-encoding checks both the size and every unused byte.
        spec = dict(Kind=kind, Params=params)
        if encode_block(spec) == block:
            return dict(**spec, Label=_label(kind, params), Raw=raw)
    except (KeyError, ValueError):
        pass
    return dict(Kind="raw", Label=f"Raw ({block.hex(' ').upper()})", Params={}, Raw=raw)


def encode_block(spec):
    if isinstance(spec, bytes) and len(spec) == 7:
        return spec
    if isinstance(spec, str):
        if not re.fullmatch("[0-9a-fA-F]{14}", spec):
            raise ValueError("Expected 14 hexadecimal digits.")
        return bytes.fromhex(spec)
    if not isinstance(spec, dict):
        raise ValueError("Expected a button function.")
    kind = spec.get("Kind", "raw")
    if kind == "raw":
        return encode_block(spec.get("Raw"))
    p = {"Modifiers": 0, "Count": 1, "Mode": 1}
    if kind in ("double_click", "hypershift"):
        p["Button"] = 1
    p.update(spec.get("Params", spec))
    if kind == "disabled":
        return bytes([0, int(p.get("Variant") == "no_action")]) + bytes(5)
    try:
        if kind in OPS:
            code = 6 if kind == "dpi" else 7
        elif kind == "macro":
            mode = spec.get("Params", spec).get("Mode", "times")
            code = next(c for c, m in MACROS.items() if m == mode or c == mode)
        else:
            code = next(c for c, row in FORMATS.items() if row[0] == kind)
        _, layout, names = _layout(code, p.get("Action"))
        fields = {key: p[key] for key in names.split()}
        _label(kind, fields if kind != "macro" else dict(fields, Mode=MACROS[code]))
        data = struct.pack(">" + layout, *fields.values())
        size = len(data)
        if p.get("DataLength", size) != size:
            if p["DataLength"] != 1 or not (code == 2 and not data[0] or code == 14 and data[0] in (104, 105)):
                raise ValueError("Invalid native data length.")
            size = 1
        return (bytes([code, size]) + data).ljust(7, b"\0")
    except (KeyError, StopIteration, struct.error, TypeError) as exc:
        raise ValueError(f"Invalid {kind} function parameters.") from exc


def _canonical_equiv(raw):
    if raw.startswith("020200"):
        return "020100" + raw[6:]
    if raw[:6] in ("0e0368", "0e0369"):
        return "0e01" + raw[4:]
    return raw


def is_default_block(button_id, layer, block_bytes):
    default = BUTTON_CATALOG.get(button_id, {}).get("DefaultRaw")
    raw = _canonical_equiv(block_bytes.hex())
    if layer == 1 and not any(block_bytes):
        return True
    return raw == default or (button_id, raw) in {(128, "00000000000000"), (57, "0c010100000000")}


def _inventory(handle):
    status, data = naga.query(handle, 2, 0x84, 80, 0)
    if status != 2 or not data or not 0 < data[0] < len(data):
        raise RuntimeError("Incomplete button inventory.")
    return list(dict.fromkeys(data[1:1+data[0]]))


def _read(handle, bank, bid, layer):
    # The third response byte is a stored flag, not the requested layer.
    status, data = naga.query(handle, 2, 0x8c, 10, bank, (bid, layer), echo_bytes=2)
    if status != 2 or len(data) != 10 or data[:2] != bytes([bank, bid]):
        raise RuntimeError(f"Cannot read bank {bank}, button 0x{bid:02X}, layer {layer}.")
    return data[3:], data[2]


def read_bank(handle, bank, inventory, layers=(0, 1), errors=None):
    rows = {}
    for layer in sorted(set(layers)):
        for bid in inventory:
            try:
                rows[bid, layer] = _read(handle, bank, bid, layer)
            except (OSError, RuntimeError) as exc:
                if errors is None:
                    raise
                errors[bid, layer] = str(exc)
    return rows


def _bank(handle, bank, slot):
    bank = slot if bank is None else bank
    if type(bank) is not int or (bank and bank not in naga.onboard_slots(handle)):
        raise ValueError("Invalid button bank.")
    return bank


def read_button_map(handle, bank=None, layers=(0, 1), include_live=True):
    mode, slot = naga.profile_state(handle)
    bank = _bank(handle, bank, slot)
    layers = sorted(set(layers))
    if not layers or set(layers) - {0, 1}:
        raise ValueError("Choose layer 0, 1 or both.")
    ids = _inventory(handle)
    errors, live_errors = {}, {}
    saved = read_bank(handle, bank, ids, layers, errors)
    live = {}
    if include_live:
        live = read_bank(handle, 0, ids, layers, live_errors) if bank else saved
    warnings = list(live_errors.values())
    if mode == 3:
        warnings.append("Driver mode: Windows may receive driver/factory output even when onboard bindings read back correctly.")
    buttons = []
    for bid in ids:
        hex_id = f"0x{bid:02X}"
        meta = BUTTON_CATALOG.get(bid, dict(Name="Button " + hex_id, ShortLabel=hex_id,
                                           PlateOrder=bid, Group="Other", DefaultRaw=None))
        row = dict(ButtonId=bid, HexId=hex_id, Standard=None, Hypershift=None, **meta)
        for layer in layers:
            key = bid, layer
            entry = dict(Kind="raw", Label="Unavailable", Raw="", Params={}, IsDefault=False,
                         MatchesLive=None, LiveRaw=None, LiveLabel=None, StoredFlag=None,
                         Error=errors.get(key, ""))
            if key in saved:
                block, flag = saved[key]
                entry.update(decode_block(block), StoredFlag=flag, IsDefault=is_default_block(*key, block))
            if key in live:
                other = decode_block(live[key][0])
                entry.update(
                    LiveRaw=other["Raw"], LiveLabel=other["Label"],
                    MatchesLive=(_canonical_equiv(entry["Raw"]) == _canonical_equiv(other["Raw"])) if key in saved else None,
                )
            row[("Standard", "Hypershift")[layer]] = entry
        buttons.append(row)
    return dict(Bank=bank, ActiveSlot=slot, Mode=mode, Layers=layers, Inventory=ids,
                Warnings=warnings, Buttons=buttons)


def snapshot_buttons(mapping):
    rows = []
    for row in mapping["Buttons"]:
        for layer in mapping["Layers"]:
            item = row[("Standard", "Hypershift")[layer]]
            if item["Error"]:
                raise RuntimeError(item["Error"])
            rows.append(dict(ButtonId=row["ButtonId"], Layer=layer, Raw=item["Raw"], Label=item["Label"]))
    return dict(SourceBank=mapping["Bank"], Buttons=rows)


def _entries(rows):
    if isinstance(rows, dict):
        rows = rows.get("Buttons")
    if not isinstance(rows, (tuple, list)):
        raise ValueError("Expected a Buttons array.")
    result = {}
    for row in rows:
        bid, layer = row["ButtonId"], row["Layer"]
        if type(bid) is not int or not 1 <= bid <= 255 or type(layer) is not int or layer not in (0, 1):
            raise ValueError("Invalid button ID or layer.")
        if (bid, layer) in result:
            raise ValueError("Duplicate button assignment.")
        result[bid, layer] = encode_block(row.get("Binding", row.get("Spec", row)))
    return result


def _directory(profiles_dir):
    if profiles_dir is not None:
        return Path(profiles_dir)
    return Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData/Local")) / "Naga Desk/Profiles"


def _path(profile_id, profiles_dir):
    if (not isinstance(profile_id, str) or not re.fullmatch(r"[a-zA-Z0-9_-]{1,100}", profile_id)
            or re.fullmatch(r"CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]", profile_id, re.I)):
        raise ValueError("Invalid profile ID.")
    root = _directory(profiles_dir)
    path = root / (profile_id + ".json")
    if path.is_symlink() or path.resolve().parent != root.resolve():
        raise ValueError("Invalid profile path.")
    return path


def read_local_profile(profile_id, profiles_dir=None):
    data = json.loads(_path(profile_id, profiles_dir).read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict) or data.get("SchemaVersion") != 1 or data.get("Id") != profile_id:
        raise ValueError("Invalid local profile.")
    for field in ("Name", "Notes", "CreatedAt", "UpdatedAt", "DeviceModel"):
        if not isinstance(data.get(field), str):
            raise ValueError("Invalid profile metadata.")
    if "SourceBank" not in data or not isinstance(data.get("Buttons"), list):
        raise ValueError("Missing profile fields.")
    for row in data["Buttons"]:
        if not isinstance(row, dict) or not isinstance(row.get("Label"), str):
            raise ValueError("Invalid saved binding.")
        encode_block(row["Raw"])
    _entries(data["Buttons"])
    return data


def list_local_profiles(profiles_dir=None):
    profiles = []
    for path in _directory(profiles_dir).glob("*.json"):
        try:
            profiles.append(read_local_profile(path.stem, profiles_dir))
        except (ValueError, OSError, KeyError, TypeError, RuntimeError, AttributeError):
            continue
    return sorted(profiles, key=lambda p: p["UpdatedAt"], reverse=True)


def delete_local_profile(profile_id, profiles_dir=None):
    _path(profile_id, profiles_dir).unlink()


def save_local_profile(data, profiles_dir=None):
    pid = data.get("Id") if data.get("Id") is not None else uuid.uuid4().hex
    path = _path(pid, profiles_dir)
    now = datetime.now(timezone.utc).isoformat()
    old = read_local_profile(pid, profiles_dir) if path.exists() else {}
    fields = {**old, **data}
    rows = [dict(ButtonId=b, Layer=l, Raw=v.hex(), Label=decode_block(v)["Label"])
            for (b, l), v in _entries(fields).items()]
    profile = dict(SchemaVersion=1, Id=pid, Name=fields.get("Name", "Naga Profile"),
                   Notes=fields.get("Notes", ""), DeviceModel=fields.get("DeviceModel", "Naga V3 Pro"),
                   CreatedAt=old.get("CreatedAt", now), UpdatedAt=now,
                   SourceBank=fields.get("SourceBank"), Buttons=rows)
    if not all(isinstance(profile[k], str) for k in ("Name", "Notes", "DeviceModel")):
        raise ValueError("Invalid profile metadata.")
    for field in ("Wheel", "Dpi"):
        if field in fields:
            profile[field] = fields[field]
    path.parent.mkdir(parents=True, exist_ok=True)
    out = tempfile.NamedTemporaryFile(dir=path.parent, delete=False, mode="w", encoding="utf8")
    temp = Path(out.name)
    try:
        with out:
            json.dump(profile, out, indent=2, allow_nan=False)
        os.replace(temp, path)
    finally:
        temp.unlink(missing_ok=True)
    return profile


class ButtonOperationError(RuntimeError):
    def __init__(self, msg, report):
        super().__init__(msg)
        self.report = report


LEFT = bytes.fromhex("01010100000000")


def _write(handle, bank, key, block):
    bid, layer = key
    status, _ = naga.query(handle, 2, 12, 10, bank, (bid, layer, *block), echo_bytes=2)
    if status != 2:
        raise RuntimeError(f"Write rejected for bank {bank}, button {bid}, layer {layer}.")
    for attempt in range(2):
        try:
            if _read(handle, bank, bid, layer)[0] == block:
                return
        except (RuntimeError, OSError):
            if attempt:
                raise
        if not attempt:
            time.sleep(.05)
    raise RuntimeError(f"Verification failed for bank {bank}, button {bid}, layer {layer}.")


def apply_buttons(handle, bank, buttons, expected_state, sync_live=True, force_no_left_click=False,
                  rollback=True, profiles_dir=None):
    report = dict(Bank=bank, AppliedCount=0, SkippedCount=0, LiveSyncedCount=0,
                  Warnings=[], Failed=None, RolledBack=False, RollbackErrors=[])
    journal = {}
    originals = {}

    def check():
        if naga.profile_state(handle) != expected_state:
            raise RuntimeError("Mode or selected slot changed during button operation.")

    try:
        check()
        bank = report["Bank"] = _bank(handle, bank, expected_state[1])
        ids = _inventory(handle)
        changes = _entries(buttons)
        if not changes or any(b not in ids for b, _ in changes):
            raise ValueError("Missing or unavailable button assignment.")
        sync = sync_live and bank != 0 and bank == expected_state[1]
        for target in ([bank, 0] if sync else [bank]):
            before = {k: v[0] for k, v in read_bank(handle, target, ids).items()}
            originals[target] = before
            after = {**before, **changes}
            if not force_no_left_click and not any(after[b, 0] == LEFT for b in ids):
                raise ValueError(f"Bank {target} must retain a Standard Left Click.")
        if any(before[k] != v for before in originals.values() for k, v in changes.items()):
            try:
                save_local_profile(dict(Name=f"Before bank {bank} update", SourceBank=bank,
                                        Buttons=[dict(ButtonId=b, Layer=l, Raw=v.hex())
                                                 for (b, l), v in originals[bank].items()]),
                                   _directory(profiles_dir) / "_backups")
            except (OSError, ValueError, RuntimeError) as exc:
                report["Warnings"].append(f"Backup failed: {exc}")
        for key, block in sorted(changes.items(), key=lambda item: item[1] != LEFT):
            check()
            if originals[bank][key] == block:
                report["SkippedCount"] += 1
            else:
                journal[bank, key] = originals[bank][key]
                _write(handle, bank, key, block)
                report["AppliedCount"] += 1
            if sync:
                check()
                if _read(handle, 0, *key)[0] != block:
                    check()
                    journal[0, key] = originals[0][key]
                    _write(handle, 0, key, block)
                    report["LiveSyncedCount"] += 1
        check()
        return report
    except Exception as exc:
        report["Failed"] = str(exc)
        if rollback and journal:
            # Restore saved values first, then undo any automatic live mirroring.
            if 0 in originals and bank:
                for target, key in list(journal):
                    if target == bank:
                        journal[0, key] = originals[0][key]
            for (target, key), original in sorted(journal.items(), key=lambda item: (
                    item[0][0] == 0, item[1] != LEFT)):
                try:
                    if target == 0:
                        check()
                    if _read(handle, target, *key)[0] != original:
                        if report["RollbackErrors"] and key[1] == 0 and original != LEFT and not force_no_left_click:
                            if _read(handle, target, *key)[0] == LEFT:
                                raise RuntimeError("Keeping Left Click after incomplete rollback.")
                        _write(handle, target, key, original)
                except Exception as error:
                    report["RollbackErrors"].append(f"Bank {target}, {key}: {error}")
            report["RolledBack"] = not report["RollbackErrors"]
        raise ButtonOperationError(str(exc), report) from exc


def set_button(handle, bank, button_id, layer, spec, expected_state, **options):
    return apply_buttons(handle, bank, [dict(ButtonId=button_id, Layer=layer, Binding=spec)],
                         expected_state, **options)


def reset_buttons(handle, bank, expected_state, layers=(0, 1), button_ids=None, **options):
    if button_ids is not None and any(b not in BUTTON_CATALOG for b in button_ids):
        raise ValueError("No default for the selected button.")
    ids = _inventory(handle) if button_ids is None else button_ids
    rows = [dict(ButtonId=b, Layer=l, Raw=BUTTON_CATALOG[b]["DefaultRaw"] if l == 0 else "00"*7)
            for l in layers for b in ids if b in BUTTON_CATALOG]
    return apply_buttons(handle, bank, rows, expected_state, **options)
