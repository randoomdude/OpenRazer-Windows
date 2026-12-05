# USB capture and reconnect testing

## Capture history

An initial attempt to launch Synapse and capture traffic ended in application dialogs. It yielded no usable packets. An elevated PowerShell run of the original script later produced a 20-second USB-UCX trace. Windows decoded 17,064 events across 87 buffers and reported zero dropped events. The USB device on the receiver's port had 2,999 bulk or interrupt submissions and 2,999 completions. The trace contained no decoded control transfer events with wheel settings and no matching checksum-valid wheel reports in the raw trace.

The updated script adds USB xHCI and hub providers, covers the separate USB 2 host stack, and writes timestamped action markers. Its calibration action sends known HID feature-report reads. The updated script passed PowerShell parsing and the unelevated error-path check. An elevated calibration or targeted reconnect capture remains to be collected.

In Naga Desk, use the **USB trace** tab to choose an action and start the capture. Windows prompts for administrator permission. The app pauses hardware polling during the capture and offers an early stop for timed captures. Use **Open capture folder** to see the local ETL and text markers under `%LOCALAPPDATA%\Naga Desk\Captures`.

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
