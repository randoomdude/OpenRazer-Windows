# Naga V3 Pro research

## Scope

The project started with two questions. The first was how much of the Naga V3 Pro wheel Synapse controls and whether the V2 Pro's physical tuning can carry over. The second was why button assignments and wheel settings can change after unplugging, sleeping, switching computers, or opening Synapse.

Razer documents **24 detents per turn** for Tactile and **48 detents per turn** for Precision Tactile on the V3 Pro. Free-Spin disengages the detents. Smart-Reel switches between a tactile preset and Free-Spin according to scroll speed. The V2 Pro officially supports **8–96 steps per turn**, **0–100 tension**, and independent up/down force curves. Software such as X-Mouse Button Control or SmoothScroll can change the amount the page moves per input tick. Physical detents are a separate setting. [Razer V3 Pro support](https://mysupport.razer.com/app/answers/detail/a_id/21025), [Razer V2 Pro wheel guide](https://mysupport.razer.com/app/answers/detail/a_id/9757), [X-Mouse Button Control](https://www.highrez.co.uk/downloads/XMouseButtonControl.htm), [SmoothScroll for Windows](https://www.smoothscroll.net/win/).

OpenRazer provides Linux drivers and protocol references. The Windows utility in this repository speaks to the HID interface through the built-in Windows driver. [OpenRazer](https://github.com/openrazer/openrazer), [V3 Pro development and hardware testing](https://github.com/openrazer/openrazer/pull/2904), [separate Windows OpenRazer port](https://github.com/Ar4ikov/openrazer-win).

## Coverage audit

**December 13, 2026.** The wheel and profile investigation now has **16 verified checks out of 18 (89%)**. Check 13 was closed for the tested Synapse build and V2 protocol using a calibrated live USBPcap capture on the V3 receiver (`1532:00E8`) alongside positive-control replays of the V2 captures. USBPcap is now active on this PC (`\\.\USBPcap3` decoded 122 checksum-valid 90-byte V3 feature reports with zero errors), unblocking the remaining Check 18 Synapse startup/reconnect attribution capture. Each check counts once and a pass requires evidence from the Windows test mouse.

| # | Check | Status |
| --- | --- | --- |
| 1 | Select and read back Tactile, Free-Spin, and Precision Tactile | Verified over the receiver |
| 2 | Edit the modes the physical wheel button can select and restore a skipped mode | Verified over the receiver |
| 3 | Set and read back the scroll acceleration toggle | Verified over the receiver |
| 4 | Set and read back all five scroll acceleration levels | Verified over the receiver |
| 5 | Set and read back the Smart-Reel toggle | Verified over the receiver |
| 6 | Set and read back all five Smart-Reel threshold levels | Verified over the receiver |
| 7 | Distinguish live and saved wheel settings, and verify isolated live assist changes | Verified over the receiver |
| 8 | Read assigned onboard IDs and any available slot names | Verified over the receiver. Slot 1 returned a name-read error. |
| 9 | Switch assigned profiles and verify the device mode and resulting slot | Verified over the receiver |
| 10 | Switch Normal and Driver mode and verify the original slot, including firmware fallback | Verified over the receiver |
| 11 | Read a known thumb button's live and saved assignments across slots | Verified over the receiver |
| 12 | Measure actual scroll deltas and where Smart-Reel changes the wheel's behavior | Partial. Two slow Tactile trials produced `+120` per notch. Timed tests at levels 0, 2, and 4 correlated Free-Spin transitions with Windows wheel input. The physical trigger speed has not been measured. |
| 13 | Establish whether the V3 supports V2-style adjustable detent counts, tension, or custom force curves | Verified (unavailable on tested V3 / Synapse build). Local wired V2 (`1532:00A7`) returned an active stage and five profiles (`15:80`, `15:87`), and all three public V2 captures decoded `15:00`/`15:80`/`15:03`/`15:04`/`15:07` with zero errors through `decode_naga_usbpcap.py`. On the V3 receiver (`1532:00E8`) under calibrated USBPcap (`\\.\USBPcap3`, 113 valid bodies), supported V3 reads (`02:B0`, `15:8B`) succeeded on the same handle while all eight V2 haptic reads (`15:80`–`15:87`) returned zero-filled payloads, and Synapse's V3 middleware registers only presets and assists. |
| 14 | Verify the actual Windows key events from the same remapped button in both Normal and Driver mode | Verified over the receiver. Slot 2 button 1 sent Right Arrow in Normal mode, digit `1` in Driver mode, and Right Arrow on returning to Normal. The live and saved readbacks were Right Arrow throughout. |
| 15 | Verify wired USB enumeration, readback, and settings persistence across a cable reconnect on this PC | Verified with Synapse running. Windows recorded cable removal and reappearance. The slot, mode, wheel settings, and selected button readback matched before and after. |
| 16 | Verify slot and mode behavior after wireless sleep/wake and a cold power cycle | Verified with Synapse exited. Both the 60-second sleep/wake and an OFF/ON cycle changed Driver to Normal while retaining slot 2 and its live and saved readbacks. |
| 17 | Verify a saved slot and its effective remap after moving the mouse to a second PC | Verified over the same 2.4 GHz receiver with Synapse closed. Nitro read Normal mode and slot 2. Both binding banks read Right Arrow, and pressing thumb button 1 sent Right Arrow to Windows. |
| 18 | Capture and attribute the commands Synapse sends during a reconnect or resume | Partial (unblocked). Synapse's resume handler requests device mode, and a controlled `00:04` write reproduced the slot-1 fallback. USBPcap is now live (`\\.\USBPcap3` calibrated with 122 valid 90-byte V3 feature reports and IRP/mailbox pairing). Controlled Synapse exit/startup and reconnect captures are ready to run. |

Rows 1–6 cover the six wheel setting groups currently implemented in Naga Desk. The readbacks verify the firmware accepted the values on the tested receiver. Row 12 requires measuring the effect on real input, and row 13 is an investigation into a capability Razer documents for the V2 Pro. Keep row 13 separate when measuring parity with the official **V3** feature set.

### Broader feature coverage

| Area | Local coverage | Evidence outside this project |
| --- | --- | --- |
| Onboard and Synapse profiles | Read and select assigned slots, read available names, inspect live vs. saved values, and change device mode. Slot creation, renaming, deletion, import/export, and full profile content round trips remain unverified. | Tools for other Razer models provide protocol references. Treat their profile write behavior as model-specific. |
| Buttons, layers, and macros | Button inventory, a known stored/live action readback, and a repeatable difference in the actual Windows key by mode. The GUI can log mouse input and test keyboard remaps with focus. General remap writes, Hypershift behavior, and macro creation/playback are open locally. | OpenSnek reports validating all three side plates and the physical body buttons on a V3 Pro. |
| DPI and polling | Receiver and wired reads showed 1600 DPI on both axes and three configured stages at 1600/1700/1800 DPI. Wired writes verified independent X/Y for one inactive stage, expansion from three stages to five, active-stage selection with a new live DPI, and 125/500 Hz readbacks before restoring the original table and 1000 Hz. Naga Desk now exposes these controls. | OpenSnek reports DPI writes, independent X/Y DPI, stage control, and standard USB polling on a V3 Pro. |
| Sensor tuning | Frame Sync, calibration, and lift-off/landing behavior lack local verification. | Razer documents Frame Sync and related sensor controls. |
| Power and charging | Battery, charging state, and configured idle timer are readable. Wired testing verified a 360-second idle timer. Receiver testing verified a 60-second idle timer and the state after sleep and after an OFF/ON cycle. Both tests restored 300 seconds. Wired low-battery threshold command `07:81` returned raw value `0D`. Threshold writes remain open. | OpenSnek includes V3 Pro sleep timeout and power reads. Contributors to OpenRazer documented a wireless idle transition out of Driver mode under Linux. |
| Lighting and Chroma | Wired brightness reads returned raw value `11` for scroll wheel, logo, and the 12-button plate zones. Lighting controls have yet to be implemented in Naga Desk. | OpenSnek reports three lighting zones and validated built-in effects. Chroma Studio scenes and app integration remain separate work. |
| Connection and pairing | Wired and 2.4 GHz settings readback passed on Windows, including Auto's wired preference when both paths appear. Nitro detected the Bluetooth HID device and vendor GATT service. Bluetooth settings readback, accessory pairing, and high polling through compatible accessories remain open. | OpenSnek reports contributor testing across wired, receiver, and Bluetooth. Secretarybird reports the scroll settings working on a V3 Pro through Mouse Dock Pro. |
| Synapse on the PC | Targeted review of the V3 device's minified JavaScript middleware and local logs. Readable Windows code was written independently around the observed HID commands. | Public implementations provide protocol and behavior references for specific features. Full Synapse game/app linking, Chroma workflows, and account/cloud behavior remain outside this audit. |
| Razer driver, mouse/receiver firmware, and updater | The installed vendor driver binary was identified by file and version. Driver and firmware internals were not translated into source code. | The public tools above describe behavior through device interfaces. Their code does not establish how much of the vendor binaries is understood. |

The audit uses [Razer's V3 Pro feature list](https://mysupport.razer.com/app/answers/detail/a_id/21025) and [product page](https://www.razer.com/gaming-mice/razer-naga-v3-pro) as the starting scope. Independent hardware references include [OpenSnek's tested device capabilities](https://github.com/gh123man/OpenSnek/blob/main/docs/DEVICE_SUPPORT.md#naga-v3-pro), its [V3 Pro USB capture and mapping](https://github.com/gh123man/OpenSnek/blob/main/captures/usb/2026-10-17-naga-v3-pro/README.md), [OpenRazer's V3 patch and idle tests](https://github.com/openrazer/openrazer/pull/2904), and [Secretarybird's wheel work](https://github.com/infinityInfinite/secbird/pull/62). Results from other projects and transports do not count as a local pass.

### Measuring full coverage

The measurable long-term target is **100% of a declared V3 Pro feature matrix**, with evidence for each supported connection and a known firmware version. For a firmware setting, record the request, response, and effect. For a Synapse workflow, record the visible outcome and whether it survives a reconnect, reboot, or transfer to another PC where relevant. Track local firmware controls, Windows-only workflows, and proprietary services independently.

The source coverage of Razer's driver, mouse and receiver firmware, and Synapse services remains unknown. The protocol work makes selected behavior readable and reproducible without Synapse. The [binary inventory](binaries.md) is the separate baseline for vendor components and source reconstruction.

## Hardware tests from both sessions

The initial local hardware results below are from Windows 10 on one Naga V3 Pro through its HyperSpeed receiver. Windows enumerated `1532:00E8` even while the mouse was thought to be connected by cable. Later tests established a direct wired connection as `1532:00E7`. Local Bluetooth behavior remains outside the verified set.

| Test | Observed result |
| --- | --- |
| Initial probe with Synapse running | Free-Spin, acceleration on, Smart-Reel off, Driver mode, onboard profile ID 1. |
| Device mode | Entering Driver mode from either slot 2 or 3 switched the hardware to slot 1. Repeating the Driver-mode write while already in Driver on slot 2 also selected slot 1. The utility skips redundant writes, reselects the original assigned slot after a mode change, and verifies both values. |
| Profile selection | The probe switched between onboard slots 1 and 2 while keeping Driver mode. The firmware reported different wheel settings and button assignments when it loaded the next slot. |
| Wheel presets and cycle | Tactile, Free-Spin, and Precision Tactile all read back after selection. With Tactile excluded from slot 1's cycle, a Tactile write got a success reply and the mouse settled on Free-Spin. Enabling Tactile in the cycle let the Tactile preset stick. |
| Acceleration and Smart-Reel | Both toggles and every slider level `0–4` passed write and readback. Each level was checked in the live bank and in the selected saved slot. A later test observed automatic Smart-Reel mode changes while scrolling. Exact trigger speed and physical acceleration remain unmeasured. |
| Live vs. stored wheel values | A live-only toggle or slider change appeared in bank 0 while the selected saved value stayed the same. Writes to the selected saved slot updated both views. Live-only wheel-mode writes could also update the selected saved slot, so the utility offers that distinction for the two toggles and sliders. |
| Slot inventory and names | Four assigned slots, IDs 1–4, with maximum 5. The inventory reply was `05 01 02 03 04`. Profile names read successfully from slots 2–4. Slot 1's name command returned status `03`. |
| Button assignment | For button 1 of the 12-button plate, slot 2 stored Right Arrow and slots 1, 3, and 4 stored the keyboard digit `1`. The live readback followed the selected slot. A focused key test found different Windows output by mode with the slot held constant. |
| Synapse resume | The local Synapse log recorded repeated USB timeouts while reading device mode from receiver PID 232 (`00E8`) during an attempt to reapply Driver mode on resume. A later attempt logged success. This is one observed failure path. |
| V2-style haptics | The V2 wheel-profile list replied with status `02` and payload `01 00 00 00 00 00 00 00 00`. Active and maximum haptic-stage reads and the tested tick, generator settings, and generator-table reads returned zeroes beyond the supplied arguments for the live bank and all four assigned slots. The tests did not establish V3 support for writing custom force curves, notch counts, or tension. |

The multi-step write test restored and verified its starting state in slot 1, including Normal mode, Precision Tactile, acceleration on at level 0, Smart-Reel off at level 2, and a two-mode wheel cycle. A subsequent read showed another onboard slot selected. No cause was assigned to that later change.

### Receiver-only remap and power tests

The wired path was absent and Synapse was exited. A focused test window recorded a single deliberate press of thumb button 1 on the 12-button plate per trial. The probe confirmed onboard slot 2, the operating mode, and the live and saved binding immediately around each press. Entering Driver mode initially selected slot 1. The mode helper reselected slot 2 and confirmed it before the button press.

| Trial | Live and slot 2 readback | Windows key |
| --- | --- | --- |
| Normal | Right Arrow | Right Arrow |
| Driver | Right Arrow | Digit `1` |
| Normal, repeated | Right Arrow | Right Arrow |

For sleep, Naga Desk monitoring was disabled, the idle timer was temporarily set to 60 seconds, and the receiver started in Driver mode on slot 2. The mouse was left untouched and its lights went out around the configured idle time. The first settings read after the operator woke it showed Normal mode, slot 2, and the same wheel settings and button assignment. The original 300-second idle timer was restored and read back.

For the OFF/ON cycle, Driver mode and slot 2 were reestablished. With the physical switch in the center OFF position and the cable disconnected, Windows listed the receiver while configuration reads timed out. After switching back to 2.4 GHz, the first read showed Normal mode, slot 2, and the same settings and assignment. These power tests establish the recovered state. They do not pinpoint the stage of the transition at which the mode changed.

### Wheel input and Smart-Reel

On the receiver in Normal mode and slot 2, with Tactile selected and both assists off, the operator performed two trials of six slow forward notches. Windows Raw Input recorded six reports of `+120` in each trial, for `+720` total. The intervals from the first report to the last were 3.623 and 3.999 seconds. The app filters mouse wheel reports to the V3 USB IDs and summarizes vertical reports separately from click events. [Microsoft Raw Input wheel values](https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-rawmouse).

The live Smart-Reel toggle was then enabled at level `2` with scroll acceleration still off. During the operator's wheel tests, the app's hardware monitor logged Free-Spin twice, with Tactile back in the next sample each time. One later flick did not noticeably coast. The monitor samples every three seconds. Short transitions can fall between samples, and wheel delta timing alone cannot establish the mechanical trigger speed. The original live wheel settings and pre-test mode, slot, and idle timer were restored and read back.

#### Synapse scroll-lines behavior and NagaDesk Staged Scroll (December 21)

Inspection of the cached V3 Pro Synapse middleware (`work/synapse-assets/naga-v3-middleware.js`) confirmed that hardware scroll acceleration (`02:16`/`02:22`) is scoped to Free-Spin only and that no firmware command exposes staged per-tick line multipliers in Precision Tactile. For smooth/high-resolution browser scrolling, Synapse itself calls Windows `getWheelScrollLines` / `setWheelScrollLines(1)`. NagaDesk therefore implements staged Precision Tactile acceleration and general scroll tweaks in user mode (`desktop/ScrollEngine.cs`, dedicated `WH_MOUSE_LL` + `SetWinEventHook` + Raw Input thread, zero unsigned/kernel drivers), defaulting to tick 1 = 1 line, ticks 2–8 = 2 lines, ticks 9–16 = 3 lines, and +1 line every 6 ticks up to 16 lines/tick with session-only `SPI_SETWHEELSCROLLLINES` (`SPIF_SENDCHANGE`) restoration.

#### December 7 timing trials

Three 18-second trials over the receiver started in Normal mode, slot 2, Tactile, and with acceleration off. Each trial temporarily enabled Smart-Reel and adjusted only its live level. A Raw Input listener timestamped vertical wheel reports from the Naga, and the probe sampled live `02:B0` readback on the same Windows performance-counter clock. The operator rolled slowly, paused, and flicked the wheel by hand. All 1,682 mode reads succeeded. Consecutive reads put the observed mode changes inside windows of about 38 milliseconds.

| Live Smart-Reel level | Vertical wheel reports | Tactile → Free-Spin | Free-Spin → Tactile |
| --- | ---: | ---: | ---: |
| 0 | 1,871 | 4 | 3 |
| 2 | 286 | 3 | 3 |
| 4 | 813 | 2 | 2 |

The fourth release at level 0 was still active when the trial ended. It settled back to Tactile before the next trial. Where there were at least three same-direction `120`-unit reports within the preceding 200 milliseconds, the observed rates ranged from about 100 to 504 Windows reports per second. These are rates from individual manual trials. A calibrated wheel rotation measurement would be needed to determine the trigger speed and compare thresholds across levels. After the last trial, both live and saved slot-2 wheel settings read back at their original values.

### V2 Pro wheel protocol comparison

A public Windows Synapse capture from a V2 Pro receiver (`1532:00A8`) shows the `15:80` query returning the active position from 1 through 6 as profiles change. Enabling Custom sends `15:07` with six entries, and saving Custom sends one `15:03` curve header followed by five `15:04` curve packets. Checksum validation passed for those requests and their success responses. [Public V2 Pro captures and test notes](https://github.com/TimurSl/razer-naga-v2-pro-wireshark-scrollprofiles-dumps), [OpenRazer V2 Pro implementation](https://github.com/openrazer/openrazer/pull/2956).

The V3 Pro receiver in Normal mode on slot 2 repeatedly answered the same `15:80` query with status `02` and data `01 00`, and the V2 list read `15:87` with status `02` and data `01 00 00 00 00 00 00 00 00`. Neither response supplies a usable V2 wheel profile. The V3 tests were read-only. This supports leaving V2 custom detent and curve controls out of the V3 editor unless a V3-specific protocol is established. Razer lists those custom controls for the V2's HyperScroll Pro Wheel and lists fixed tactile presets and speed assists for the V3's HyperScroll Tilt Wheel Gen-2. [Razer wheel technology comparison](https://www.razer.com/technology/razer-scroll-wheels).

#### December 8 wired V2 comparison

Windows detected the older V2 Pro directly over USB as `1532:00A7` with no Plug and Play problem code. Interface 0 exposed a 91-byte Windows HID feature report. The read-only probe confirmed Normal mode with `00:84` → `00 00`, and then compared the wheel queries with the earlier V3 receiver results.

| Query | Wired V2 Pro | V3 Pro receiver |
| --- | --- | --- |
| `15:80`, active wheel position | Status `02`, `01 01` | Status `02`, `01 00` |
| `15:87`, wheel profile list | Status `02`, `01 01 05 81 82 83 84 85 00` | Status `02`, `01 00 00 00 00 00 00 00 00` |

The V2 reported five wheel profiles with position 1 selected. The V3 receiver values in the table come from earlier successful reads. This is a positive control for the V2 protocol despite the older mouse's input fault.

In a 20-second Windows Raw Input test filtered to the wired V2, the operator moved the cursor and tried clicking and scrolling. Windows delivered 1,506 movement reports and no button or vertical or horizontal wheel reports. The onboard inventory (`05:81`) reported one assigned slot, ID 3, while the active ID (`05:84`) read `00`. The V2 returned zero blocks for these assignment queries in bank 0. Saved bank 3 returned left and right click assignments, a middle-button assignment to left click, and reversed scroll directions. These are stored values and do not establish how bank 0 behaves. The test leaves the cause of the input fault open. No V2 settings were changed. [Windows Raw Input mouse report fields](https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-rawmouse), [V2 Pro button table reference](https://github.com/gh123man/OpenSnek/tree/main/captures/usb/2026-10-06-naga-v2-pro-wireless).

The follow-up test selected the existing slot 3 with `05:04 03`. The active-slot readback changed from `00` to `03` and the mouse stayed in Normal mode. Effective bank 0 then returned the same five click and scroll assignments as the saved bank. The five saved bindings read back byte-for-byte unchanged.

Repeating the 20-second wired V2 input test recorded 872 movement reports, six left-button press/release pairs, two right-button press/release pairs, and 184 vertical wheel reports. Selecting slot 3 restored click and vertical scroll input during the test. Wheel-click was assigned to left click, so the logger cannot distinguish it from a physical left-button press. Slot 3 was left active.

## Profiles and reconnects

Three separately observable states matter:

| State | Where to check |
| --- | --- |
| The named Synapse profile | The device page in Synapse. A linked game or application can make Synapse select another configuration. |
| The selected onboard profile and its stored settings | `--profiles --compare-profiles` in the Windows utility and the profile LED under the mouse. Razer's manual lists white for Active Profile and red, green, blue, and cyan for the four numbered slots. |
| The device mode and live settings | `--watch` or `--profiles`. Mode is a separate hardware value. Bank `0` is the live target for the wheel settings and button read used here. |

At a problematic reconnect, record the transport, mode, selected ID, live binding, saved binding, and actual result from a recognizable button. If the ID changed, check slot selection first. If the selected slot and saved assignment stayed the same, compare the live assignment and actual key event before attributing the symptom to a lost profile. A successful binding read does not establish that Windows emitted the corresponding key. Use the [capture procedure](usb-capture.md) to correlate any mode or slot change with Synapse's traffic. [Razer V3 Pro manual](https://device.report/m/afa0e9fe106199cc376a4e2045a90b9e787178c21e6b6e3debce14a4cbedb226).

To repeat the cross-PC check, exit Synapse, select a saved slot in Normal mode, and verify a distinctive remap in **Diagnostics → Start input test → Click here, then test a key remap**. Move the receiver and mouse to a second Windows PC with Synapse closed. Verify mode, slot, live and saved assignment, and the same physical button in the test area before selecting or editing a profile on the second PC. Record any fallback observed during the move. This test fits a portable Naga Desk build.

In the Bluetooth-only trial, Nitro detected the V3 Pro and its Razer vendor GATT service while the receiver was still on the desktop. The Naga Desk activity log contained `Focused test key Right` during the trial. The focused test logs Windows key events without identifying the keyboard source, and this build has no Bluetooth settings readback for mode or slot.

The desktop baseline was Normal mode (`00`), onboard slot 2, and Right Arrow for binding `0x40` in both the live bank and saved bank 2. After moving the V3 receiver (`1532:00E8`) to Nitro, the receiver initially appeared before the mouse answered. Once it replied, the same mode, slot, and both binding values (`02 02 00 4F 00 00 00`) were read on Nitro before any settings writes. With Synapse closed, pressing thumb button 1 in the focused test area logged `Focused test key Right` alongside the 2.4 GHz, slot 2, Normal mode readback.

## Protocol reference

The Windows transport enumerates the V3 Pro's USB HID configuration collection on interface `MI_03`. The receiver collection reports usage page `0x01`, usage `0x03`, and a 91-byte feature report buffer. Windows uses the leading report ID byte `00`. The remaining 90 bytes contain the protocol report, including transaction ID `1F`, argument length, command class and ID, arguments, and an XOR checksum over protocol offsets 2–87 inclusive. The probe uses `HidD_SetFeature` to submit each request and `HidD_GetFeature` to read the reply. Multi-process use of the probe is serialized while the HID handle is in use.

All IDs below are hexadecimal.

| Function | Class | Read | Write | Notes |
| --- | --- | --- | --- | --- |
| Device mode | `00` | `84` | `04` | Normal `00` and Driver `03`, with a second parameter of `00` on writes. |
| Assigned profile count / list | `05` | `80` / `81` | | The list begins with the maximum profile count and then the assigned IDs. |
| Selected profile | `05` | `84` | `04` | One profile ID. Select an assigned slot. |
| Maximum profile count | `05` | `8A` | | One-byte response. |
| Profile metadata | `05` | `88` | | Profile ID and offset in the request. The observed metadata starts with a 16-byte identifier followed by a UTF-8 name field. |
| V3 wheel mode | `02` | `B0` | `30` | Value `00` Tactile, `01` Free-Spin, `02` Precision Tactile. |
| Acceleration toggle | `02` | `96` | `16` | Value `00` or `01`. |
| Acceleration level | `02` | `A2` | `22` | Value `00` through `04`. |
| Smart-Reel toggle | `02` | `97` | `17` | Value `00` or `01`. |
| Smart-Reel level | `02` | `A3` | `23` | Value `00` through `04`. |
| Wheel-button cycle | `15` | `8B` | `0B` | Enabled-mode mask. `01` Tactile, `02` Free-Spin, `04` Precision Tactile. `07` enables all three. |
| Button inventory | `02` | `84` | | Count followed by button IDs. |
| Button assignment | `02` | `8C` | `0C` | Bank, button ID, layer (`00` Standard / `01` Hypershift), and 7-byte function block. Note: `02:8C` reply byte 2 is a stored flag (not a layer echo), while bytes 3–9 return distinct Standard and Hypershift blocks. Naga Desk now reads all 33 buttons and supports guarded writes (`02:0C`) with Left Click protection, readback verification, rollback, and local JSON profiles. |
| Current DPI | `04` | `85` | | Live bank and big-endian horizontal and vertical DPI. |
| DPI stages | `04` | `86` | `06` | Bank, active stage ID, count, and seven-byte records containing stage ID and independent X/Y values. |
| Standard USB polling | `00` | `85` | `05` | Codes `01`, `02`, and `08` denote the editor's 1000, 500, and 125 Hz settings. This field is the configured rate. |
| Power-saving idle time | `07` | `83` | `03` | Big-endian seconds. |
| V2 wheel-profile list | `15` | `87` | | Read-only diagnostic using the V2 nine-byte format. |

Wheel arguments use `[bank, value]`, with bank `00` for live settings or the assigned profile ID for saved settings. Verify wheel mode after it has time to settle. A reply can acknowledge a request before the mechanism finishes moving. The older mode read `02:94` returned `05` (unsupported) on the tested V3. The V3 mode command, sliders, and button-cycle mask were cross-checked against Synapse code or logs and independent implementations. [OpenRazer V3 mode work](https://github.com/openrazer/openrazer/pull/2904), [OpenRazer V2 force curve work](https://github.com/openrazer/openrazer/pull/2956), [OpenSynapse report and profile reference](https://github.com/khaosdoctor/opensynapse/blob/main/PROTOCOL.md), [Secretarybird HyperScroll hardware work](https://github.com/infinityInfinite/secbird/pull/62), [OpenSnek receiver and button captures](https://github.com/gh123man/OpenSnek/tree/main/captures/usb/2026-10-17-naga-v3-pro).
