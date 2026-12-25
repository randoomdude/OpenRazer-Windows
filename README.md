# OpenRazer-Windows

A Windows HID utility and research log for the Razer Naga V3 Pro. The utility uses Python's standard library and the Windows HID driver. Ordinary reads and writes work without administrator rights. The separate USB tracing script requires an elevated PowerShell.

## Naga Desk

The light-mode Windows desktop app shows the current USB transport, onboard slot, and device mode.

- **Wheel** switches among the three presets, edits the physical wheel-button cycle, and changes either assist toggle and its five levels. Assistance can go to the selected slot or the live bank.
- **Staged scroll** adds a user-mode staged scroll engine (default **Precision Staged**: tick 1 → 1 line, ticks 2–8 → 2 lines, ticks 9–16 → 3 lines, then +1 line every 6 continuous ticks up to 16 lines/tick) alongside extra presets, editable stages and continuous ramp, live curve preview, pause/direction reset timing, anti-bounce guard, velocity boost, Naga-only and per-wheel-mode targeting (paused in Free-Spin by default), reverse vertical/horizontal scroll, Shift+Wheel horizontal scroll, horizontal/tilt multiplier, Ctrl+Wheel zoom bypass, automatic pass-through when the cursor is on another PC via Mouse Without Borders / software KVM, automatic native wheel pass-through over UWP apps, the Start Menu, and XAML Shell surfaces, app exclusions, session-only Windows 1-line sync (restored on stop/exit), live telemetry HUD, a 220-line scroll test pad, and optional minimize-to-tray.
- **Scroll delivery** uses Direct `PostMessage` without calling `SendInput`. The original wheel event passes through when Windows denies delivery or Mouse Without Borders is controlling another PC.
- **Buttons** reads all 33 onboard buttons (Top/Body plus 12-, 6-, and 2-button side plates) across Standard and Hypershift layers directly from the mouse, highlights customized bindings and slot-vs-live mismatches, edits bindings with interactive key capture and a Left Click safeguard, applies verified changes with rollback, and saves/loads/compares local JSON profiles.
- **Onboard profiles** lists the stored names and wheel values read from the mouse. You can switch the slot and toggle Driver mode independently.
- **Diagnostics** records mouse button down/up and wheel deltas during a test. Each trial summarizes the vertical report count, signed net delta, per-report range, and time between first and last reports. The focused key test lets you compare actual remap output with device mode and assignment readback. **Inspect USB** shows which paths Windows detects even when the mouse is unavailable. **Power & wake** reads battery, charging state, and the configured idle timer. Pause monitoring for an idle or wake test.
- **USB trace** runs the capture script with administrator permission and shows the resulting local files. You can stop a timed capture early.
- **Performance** reads and edits the active onboard slot's DPI table, including separate horizontal and vertical values. It also reads and sets the supported standard USB polling rates and the power-saving idle timer.

Extract the portable build to a local folder and run `NagaDesk.exe`. Keep the files in the extracted folder together.

**Auto-detect** tries a responding wired path first, then the receiver. A manual connection choice restricts control to that path. [Connection troubleshooting](docs/usb-capture.md#check-the-usb-data-path).

### Build the desktop app

Run on x64 Windows 10 or 11 with .NET Framework 4.8 or later. The script uses the Windows .NET Framework compiler. For a source build with an installed Python on PATH:

```powershell
powershell -NoProfile -File .\desktop\build.ps1
.\desktop\bin\NagaDesk.exe
```

For a portable build, supply a [Windows x64 CPython embeddable ZIP](https://www.python.org/downloads/windows/) as `-PythonArchive`. The build includes the runtime and Python modules alongside the app. The original command-line probe remains available.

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

The receiver and direct wired paths passed hardware readback on Windows 10. Wired performance writes and restoration were also verified. Synapse reconnect and V2-style custom haptics evidence is tracked in the research notes.

- [Findings, protocol, and test history](docs/naga-v3-pro.md)
- [Coverage audit and remaining checks](docs/naga-v3-pro.md#coverage-audit)
- [USB capture and reconnect procedure](docs/usb-capture.md)
- [Driver, middleware, and firmware inventory](docs/binaries.md)

The first Git commit preserves the original probe and capture script.
