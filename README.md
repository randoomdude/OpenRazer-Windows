# OpenRazer-Windows

A Windows HID utility and research log for the Razer Naga V3 Pro. The utility uses Python's standard library and the Windows HID driver. Ordinary reads and writes work without administrator rights. The separate USB tracing script requires an elevated PowerShell.

## Read the mouse

Use Python 3.8 or later and run these commands from the repository:

```powershell
python .\naga_scroll_probe.py --profiles --compare-profiles
python .\naga_scroll_probe.py --compare-button 0x40
python .\naga_scroll_probe.py --watch
```

`--compare-profiles` shows the live wheel settings, the selected slot, and each saved slot's settings and name when available. `--compare-button 0x40` compares the stored assignment for button 1 on the 12-button plate with the live assignment. `--watch` prints changes in connection, device mode, selected slot, and wheel settings until Ctrl+C. Use `--connection receiver` or `--connection wired` to select a path explicitly.

## Change a setting

Exit Synapse before testing writes. Run each change separately and check the device readback. The commands below show examples.

```powershell
python .\naga_scroll_probe.py --set-wheel-cycle all
python .\naga_scroll_probe.py --set-wheel tactile
python .\naga_scroll_probe.py --set-acceleration-level 3
python .\naga_scroll_probe.py --set-smart-reel-level 1 --live
python .\naga_scroll_probe.py --set-mode normal
python .\naga_scroll_probe.py --set-profile 2
```

- Wheel modes are `tactile`, `free-spin`, and `precision-tactile`. The wheel-button cycle accepts `all` or a comma-separated list of modes. Include the current wheel mode when editing the cycle.
- Acceleration and Smart-Reel each have an `on`/`off` toggle and five levels from `0` (Low) to `4` (High), with `2` as Medium. Level changes preserve the toggle. Acceleration applies to Free-Spin. Smart-Reel controls how readily the wheel switches automatically.
- Wheel changes target the selected onboard slot by default. Add `--live` to change an acceleration or Smart-Reel toggle or level in the live bank and verify the selected stored value stayed the same.

The receiver path passed hardware testing on Windows 10. Wired validation, reconnect tracing with Synapse, and V2-style custom haptics remain open.

- [Findings, protocol, and test history](docs/naga-v3-pro.md)
- [USB capture and reconnect procedure](docs/usb-capture.md)

The first Git commit preserves the original probe and capture script.
