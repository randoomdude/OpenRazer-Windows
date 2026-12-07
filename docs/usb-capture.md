# USB capture and reconnect testing

## Capture history

An initial attempt to launch Synapse and capture traffic ended in application dialogs. It yielded no usable packets. An elevated PowerShell run of the original script later produced a 20-second USB-UCX trace. Windows decoded 17,064 events across 87 buffers and reported zero dropped events. The USB device on the receiver's port had 2,999 bulk or interrupt submissions and 2,999 completions. The trace contained no decoded control transfer events with wheel settings and no matching checksum-valid wheel reports in the raw trace.

The updated script adds USB xHCI and hub providers, covers the separate USB 2 host stack, and writes timestamped action markers. Its calibration action sends known HID feature-report reads. An elevated calibration on December 5 captured 11 SET_FEATURE and 22 GET_FEATURE completions for the receiver's interface 3. It exposed transfer headers without the 90-byte report bodies. A successful USB SET_FEATURE completion alone does not identify the Razer command, since both reads and writes begin with a SET_FEATURE.

In Naga Desk, use the **USB trace** tab to choose an action and start the capture. Windows prompts for administrator permission. The app pauses hardware polling during the capture and offers an early stop for timed captures. Use **Open capture folder** to see the local ETL and text markers under `%LOCALAPPDATA%\Naga Desk\Captures`.

## Check the USB data path

Start with **Diagnostics → Inspect USB**. This check reads Windows Plug and Play and HID inventory without sending mouse commands. With hardware monitoring on, the activity log also records changes in path detection and whether the settings probe gets a response.

Use **Reconnect test** to take three labeled snapshots. Disconnect the cable at the mouse, wait five seconds, and choose **Mark removed**. Reconnect it, wait five seconds, and choose **Check reconnected**. **Alt+R** advances each step when the Diagnostics tab is open. The test checks whether an unidentified device followed the cable and tries a wired settings read if Windows exposes the wired HID control. **Save log** exports the three snapshots and the result.

| Result | What to check |
| --- | --- |
| Wired `00E7` is absent while the mouse appears to charge | The mouse has power. To establish a wired data link, connect the mouse itself directly to a computer USB port with the supplied or a known-good data cable. Try a second computer port. |
| Receiver `00E8` is present and the probe gets no reply | Windows sees the receiver. If the mouse is in the center **OFF** position and the cable is supplying power only, the receiver remains listed even though the mouse cannot respond through it. |
| An unidentified USB device shows a problem code | Compare before unplugging, while unplugged, and after reconnecting. An error that follows the cable or device is useful evidence. An existing unidentified device on another port can be unrelated. |
| Wired `00E7` is present, but the HID control is missing | Windows recognized the mouse, so the USB data link reached enumeration. Record the USB problem code and inspect the HID interface in Device Manager. |

For an isolated wired test, set the underside wireless selector to the center **OFF** position and plug the data cable directly into the mouse and computer. If a spare pointer is available, disconnect the receiver side as well. A successful wired probe shows `Wired 00E7` and a mouse reply. **Auto-detect** tries this path first and falls back to a responding receiver. Use **Wired USB** in the connection picker to prevent fallback during the test. [Razer setup guide, wired mode](https://manuals.plus/m/afa0e9fe106199cc376a4e2045a90b9e787178c21e6b6e3debce14a4cbedb226_optim.pdf#page=9), [Microsoft USB enumeration troubleshooting](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/case-study--troubleshooting-an-unknown-usb-device-).

## Calibrate the capture

With Synapse closed and the mouse awake, open **Administrator PowerShell** in the repository and run:

```powershell
powershell -NoProfile -File .\capture_naga_usb.ps1 -Action probe -Connection receiver
```

Use `-Connection wired` for a cable test. Check that Windows enumerates USB PID `00E7` first. To isolate the connection, use a USB data cable directly to the computer and disconnect the HyperSpeed receiver. The script writes an ETL and a matching text file to `naga-captures`. Inspect the ETL for the known wheel and profile feature reads before using the same capture path to draw conclusions about Synapse.

## Trace Synapse

With Synapse open and the wheel panel already visible, take one short trace per action. Use an already enabled slider for a level test.

| Action argument | Change during the capture |
| --- | --- |
| `acceleration-level` | Move one stop, wait two seconds, then return to the starting acceleration level. |
| `smart-reel-level` | Move one stop, wait two seconds, then return to the starting Smart-Reel level. |
| `wheel-cycle` | Toggle an inactive wheel mode, wait two seconds, then restore it. |
| `reconnect` | Reconnect the cable during a dedicated capture. |

```powershell
powershell -NoProfile -File .\capture_naga_usb.ps1 -Action reconnect -Seconds 30
```

For a profile comparison, start with the same numbered slot and side plate in each test. Compare the state with Synapse fully exited, after Synapse starts, and after reconnecting by cable. Record one known remap and check the actual key emitted in each state. Use the HID probe for snapshots before and after Synapse changes. Active polling with `--watch` sends HID requests and can interfere with a test of idle behavior or obscure the source of traffic in an ETL.

Decode a trace locally with Windows' built-in tools:

```powershell
$trace = Get-ChildItem .\naga-captures -Filter '*.etl' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
$xml = [IO.Path]::ChangeExtension($trace.FullName, '.xml')
tracerpt $trace.FullName -o $xml -of XML -lr
```

Filter by the Naga's USB address or device handle and look for feature-report transfers during the marked interval. Compare report IDs and arguments with the [protocol table](naga-v3-pro.md#protocol-reference). USB traces and decoded XML can include input traffic and identifiers from connected devices. Publish the relevant command bytes and sanitized observations after reviewing them locally.

[Microsoft USB event tracing and capture instructions](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/how-to-capture-a-usb-event-trace).

### Summarize feature transfers

The XML decoder summarizes USB HID feature transfer headers for the UCX port path you provide. It omits device instance IDs, packet payloads, and raw trace contents from its output. A port chain such as `5` is the UCX topology from the Windows location path. A port behind a hub uses a dotted chain such as `6.2`.

```powershell
python .\summarize_naga_usb.py $xml --port 5
```

This decoder uses device rundown to map a port to an event handle. A device that arrives after rundown can use a new handle with no matching entry in this decoder. Compare the reported handle count with a separate Plug and Play timeline before treating the counts as complete.

For a Windows-initiated receiver restart, the capture script also supports `-Action reconnect -Connection receiver -RestartReceiver`. This uses Windows Plug and Play to request a restart of the single attached Naga V3 Pro receiver. A restart that returns `3010` is deferred until reboot. The script records that outcome without rebooting.

### Decode feature report bodies from USBPcap

If a PC already has USBPcap installed, use its capture interface for the target root hub and save as `.pcap` or `.pcapng`. Use USB device descriptors or the USBPcap device list to verify the address belongs to `1532:00E7` (wired) or `1532:00E8` (receiver). Check the address again after a USB re-enumeration. Supply each verified bus and address to the offline decoder.

```powershell
python .\decode_naga_usbpcap.py .\local-reconnect.pcap --device 1:4 --device 1:7
```

The decoder matches interface 3 by default, feature report ID 0, and 90-byte report bodies. It checks the Razer checksum and prints command IDs, status, and the bytes of the known short configuration fields. It omits other report arguments and ordinary input transfers. The capture file itself can include those transfers and should stay local. The decoder passed the generated classic pcap fixtures and decoded a public USBPcap pcapng from the V2 Pro, which uses `--interface 0` in that capture. A V3 Pro USBPcap capture on the test PC is still pending. [USBPcap capture format](https://desowin.org/usbpcap/captureformat.html), [Public V2 Pro captures](https://github.com/TimurSl/razer-naga-v2-pro-wireshark-scrollprofiles-dumps).

For command attribution, first calibrate the decoder with a known probe command. In the actual run, close Naga Desk and stop other HID probes. Compare idle and reconnect captures with Synapse exited and with Synapse running. Mark the physical reconnect or wake time independently. USBPcap records traffic on the bus and does not report which Windows process issued a command. Any claim about the source must include the controlled comparison and its limits.

### Capture driver setup

On the test desktop, USBPcap 1.5.4.0 installed successfully. Its service could be started manually, but the command-line tool still reported no capture interfaces. The USB root hubs had been initialized before installation and the PC had not restarted. The USBPcap setup guide calls for a restart when the installed driver exposes no interfaces. Keep this separate from a capture that runs successfully and records zero matching reports. [USBPcap setup and troubleshooting](https://desowin.org/usbpcap/tour.html).

## December 5 Synapse tests

| Stage | Transport | Device mode | Onboard slot | Live binding for 12-button plate button 1 |
| --- | --- | --- | --- | --- |
| Before launching Synapse | Receiver | Normal | 2 | Right Arrow |
| After launching Synapse through the installed shortcut | Receiver | Driver | 1 | Keyboard `1` |
| After the 60-second receiver capture | Receiver | Driver | 1 | Keyboard `1` |
| After wired enumeration, with Synapse still running | Wired | Driver | 1 | Keyboard `1` |
| After the captured physical cable reconnect | Wired | Driver | 1 | Keyboard `1` |

Slot 2 still reported its stored Right Arrow assignment throughout. The startup transition changed the active slot and live assignment. Prior manual tests established that switching into Driver mode can itself select slot 1. Since the startup USB command bodies were not captured, this run cannot determine whether Synapse also sent a separate slot-selection command. Stored and live binding reads are also distinct from the Windows keyboard event.

The 60-second receiver capture recorded 1,648 SET_FEATURE and 768 GET_FEATURE completions at the selected receiver port, without configuration payloads. The receiver's Windows arrival state remained unchanged. The separate 9-second Windows restart attempt captured 47 SET_FEATURE and 25 GET_FEATURE completions before Windows returned `3010`. No reboot was performed.

Wired USB later enumerated successfully as `1532:00E7`, and the mouse answered feature requests even with the 2.4 GHz receiver plugged in. Synapse logged timeouts for its device-profile polling-period calls around wired arrival. The timestamps do not establish which later operation restored responsiveness. Direct wired tests then confirmed DPI-table, polling-rate, and idle-timer reads and writes.

The physical cable trace ran from 11:28:37 to 11:29:24 Phoenix time. Windows recorded wired removal at 11:29:04 and reappearance at 11:29:13. The 2.4 GHz receiver stayed present. The cable path later answered the probe and reported the same mode, selected slot, wheel values, and saved/live button assignments as before removal.

Windows decoded 44,163 events and reported no dropped events. The header decoder found 653 SET_FEATURE and 72 GET_FEATURE completions on the one wired handle linked by rundown to the `3.2` port path. The handle count limits this subset, especially after re-enumeration. The trace contained no payload events for that subset and a raw scan found no checksum-valid bodies for the sampled wheel and profile commands. The physical reconnect is established. The exact Synapse command sequence still needs report-level capture.

## December 7 isolated Driver-mode test

With Synapse and Naga Desk closed, the receiver reported Normal mode and slot 2. A read-only control left that state and the Right Arrow assignment unchanged. The only write during each test interval was `00:04` with payload `03 00`. Starting from slot 2 and then from slot 3, that write entered Driver mode and selected slot 1. The live assignment for thumb button 1 read keyboard `1` after each test. Saved slot 2 continued to read Right Arrow. Normal mode and slot 2 were restored, and both live and saved assignments read Right Arrow again.

Repeating the `03 00` write while the mouse was already in Driver mode also moved it from slot 2 to slot 1. Repeating `00 00` in Normal mode kept slot 2, and changing from Driver mode to Normal with `00 00` kept slot 2 once it had been reselected. A redundant Driver-mode write can therefore reset slot selection on this receiver. The probe's mode helper skips the write when the requested mode already matches.

The installed Synapse middleware handles the system resume event by applying the device's configured startup mode. Its mode helper can read `00:84` first and skip the `00:04` write if both mode bytes already match. The active-profile setter is a separate method and sends `05:04` with a one-byte profile ID. Synapse logs in the V3 Pro middleware report successful `3,0` mode writes. The isolated test shows that the mode write alone can explain the observed fallback. A live capture is still needed to establish which commands Synapse actually sent during a particular reconnect or resume.
