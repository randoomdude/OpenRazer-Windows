# Naga V3 Pro binary inventory

This inventory tracks the proprietary components separately from the feature and protocol coverage. It records identifiers and observed interfaces. The implementation in this repository is independent Windows and Python code.

| Component | Identified on the test PC | Evidence and scope |
| --- | --- | --- |
| USB bus and control stack | Windows binds the receiver parent to `usbccgp` and USB interface `MI_03` to `HidUsb` using `input.inf`. | The probe submits 90-byte HID feature reports through this control interface. No replacement Windows kernel driver is required for the tested commands. |
| Razer Windows device package | `RzDev_00e7.sys`, file version `1.0.0.78`, 65,472 bytes. Observed SHA-256 `ef05f5127319c9d50f6355b7fd8b76bb68163b59b1e06881a1ec00339f6a314d`. | File identity only. The Razer package contains other INF entries for receiver mouse and keyboard collections. Their full behavior and driver implementation remain unexamined. |
| Synapse launcher | `RazerAppEngine.exe`, bootstrap file version `1.0.39.0`. The installed Start menu entry launched it with `--url-params=apps=synapse`. | Startup and device state observations are in the [reconnect log](usb-capture.md#december-5-synapse-tests). |
| Synapse Naga middleware | Product 231 device middleware. The sampled minified JavaScript bundle was 2,373,362 bytes. | Targeted inspection covered wheel-cycle, acceleration, Smart-Reel, and resume mode handling. The full bundle and other Synapse services have no measured source coverage. |
| Mouse and receiver firmware | The wired device returned `01 00` to the two-byte `00:81` read, and `01 00 00 00` to a four-byte request. | Raw feature replies for this transport. The version encoding and identity of the component reporting these bytes still need verification. No firmware image or updater has been parsed. |

Driver mode in the app is the mouse's reported operating mode. Changing it sends a HID command and does not install, remove, or replace a Windows driver.
