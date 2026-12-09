# strix-lcd for Windows

Drives the LCD of the **ASUS ROG Strix LC III LCD** (USB `0b05:1b4f`) on Windows **without Armoury Crate**. Same protocol, config file and display modes as the Linux daemon in the parent folder; only the hardware access is different.

> Status: first Windows build. The protocol layer is verified byte for byte against the Armoury Crate captures (`--selftest`). `--diagnose` on a real machine confirmed: the cooler answers on HID, GPU, NVMe and AMD CPU temperatures are read. The LCD output is confirmed on one cooler (CPU and GPU text, rotation, 1 s refresh, a plain black picture through `customPicture`). Still to confirm on real hardware: the installed boot task.

## Quick start

1. **Build** (the C# compiler that ships with Windows is enough, no SDK or download): `.\build.ps1`
2. **Try it** from an **elevated** PowerShell, as the installed task will run it (Ctrl+C stops it): `.\bin\strix-lcd-cli.exe --headless --config .\config.json`
3. **Install** it so it starts at every boot, from an **elevated** PowerShell: `.\install.ps1` (`.\uninstall.ps1` removes it)

Close or uninstall Armoury Crate first: two programs writing to the LCD fight each other. For the AMD CPU temperature put the PawnIO module `AMDFamily17.bin` in `bin\` **before** step 3 (see below); GPU and NVMe need nothing. To install on another PC, build here, then copy `bin\`, `install.ps1`, `uninstall.ps1` and `config.json` together. Details for each step follow.

## What you need

- Windows 10 or 11, 64-bit. Nothing else for the GPU and NVMe sensors.
- **GPU temperature**: an NVIDIA driver (it ships `nvml.dll`).
- **NVMe temperature**: nothing (documented Windows storage query, no admin needed).
- **CPU temperature** (AMD Ryzen): Windows has no API for it. It is read through the [PawnIO](https://pawnio.eu) driver and its signed `AMDFamily17.bin` module, from the [PawnIO.Modules releases](https://github.com/namazso/PawnIO.Modules/releases). Put `AMDFamily17.bin` next to `strix-lcd.exe`. Without it the CPU sensor shows `--` and everything else works.
- Armoury Crate must **not** be running: two programs writing to the LCD fight each other.

## Build

No SDK, no downloads: it uses the C# compiler that ships inside Windows.

```powershell
.\build.ps1
```

Produces `bin\strix-lcd.exe` (tray app, no console) and `bin\strix-lcd-cli.exe` (console), and runs the self-test.

## First run on the machine with the cooler

From an **elevated** PowerShell (the CPU sensor needs administrator rights; everything else does not):

```powershell
.\bin\strix-lcd-cli.exe --diagnose > diagnose.txt
```

Read-only: it lists the HID interfaces, asks the cooler for its status, settings and firmware version, and reads every sensor. Then run it in the foreground, exactly as the installed task will run it (logs on screen, Ctrl+C stops):

```powershell
.\bin\strix-lcd-cli.exe --headless --config .\config.json
```

`config.json` in this folder is the config that `install.ps1` copies to `C:\ProgramData\strix-lcd\` on the first install (an existing one is never overwritten).

## Install (starts at boot)

From an **elevated** PowerShell:

```powershell
.\install.ps1
```

This registers the `StrixLcd` scheduled task: it runs `strix-lcd.exe --headless` **as SYSTEM at every boot**, with no window, no tray icon, no logon and no UAC prompt. SYSTEM is used because the PawnIO driver needs administrator rights, and it works whichever account you log in with (including a standard account that elevates through a separate admin account). `.\uninstall.ps1` removes it.

- Program files: `C:\Program Files\strix-lcd\` (administrators only, since they run as SYSTEM).
- Config and log: `C:\ProgramData\strix-lcd\`. Everyone can read them; any user can edit `config.json` (nothing else in that folder).
- A copy started by hand while the task runs is refused (one writer at a time).

`strix-lcd.exe` without `--headless` is a per-user tray app (**Open config**, **Open log**, **Exit**) for trying things out: unelevated it shows `--` for the CPU.

## Configuration

Which file is used, in order: `--config <path>`; a `config.json` next to the executable (portable use, not with `--headless`); `C:\ProgramData\strix-lcd\config.json` with `--headless` (the installed task); otherwise `%APPDATA%\strix-lcd\config.json`. The log's first lines say which one was picked and what is applied. Same keys and defaults as the [Linux config](../README.md#configuration); the sensors are sent every second and changes apply within 1 s. One addition:

| Key | Values | Default |
|---|---|---|
| `sensors[].device` | GPU index (`gpu`) or physical drive number (`nvme`, as in `\\.\PhysicalDriveN`) | automatic: first GPU, first NVMe drive |
| `background` | `0`-`2` are the built-in backgrounds (all animated). `3` shows a stock picture. Armoury Crate's stored pictures are another mode, see `customPicture` and [Custom background](#custom-background). Nothing above `3` is accepted: `4` made the display crash twice, and it stays frozen until the cooler is fully powered off | `2` |
| `customPicture` | `true` shows a **stored picture** instead of a built-in animation: the reports carry the three flag bytes Armoury Crate always sets (`5e` bytes 3 and 5, `5d` byte 5), and `background` is then the picture number, `0` or `1` (the values seen in its captures). Needs `"mode": "monitor"`. **On the tested cooler picture 0 is plain black, which is the plain black background**, and 1 is the logo Armoury Crate uploaded | `false` |

`rotation` is in degrees as the cooler reads it. On the tested cooler `90` came out counter-clockwise on screen, so `270` gives a clockwise quarter turn.

Log: `strix-lcd.log` next to the config for `--headless`, `%LOCALAPPDATA%\strix-lcd\` otherwise (rotated at 512 KB). After sleep (a gap of 15 s or more between updates) the full configuration is sent to the cooler again.

## Custom background

The three built-in backgrounds are animated. Armoury Crate can show a plain picture instead, stored in the cooler (a 480x480 JPEG uploaded over USB). A USB capture of Armoury Crate doing exactly that (the cooler on a Windows PC, `USBPcap`, the cooler's device only) gives the real sequence:

The full write-up (byte tables, the capture method, what was tried, open questions) is in [docs/custom-background.md](docs/custom-background.md).

1. `ec 71 01 01` (the cooler answers, then reports `ee 12`), `ec f1` (storage query), `ec 72 01 01 01`, `ec 73 01` (erase the slot; the cooler reports `ee 13 00 01` when it is ready).
2. `ec 7f 02 <size, 2 bytes little endian>` (the cooler answers `ec 7f 00 00 10`: 4096-byte chunks), then the JPEG on **bulk endpoint 0x02 of USB interface 0**, in 4096-byte zero-padded chunks. After every chunk the cooler reports `ee 14`.
3. `ec 73 ff` (the cooler reports `ee 13 00 ff` when the picture is stored).
4. Armoury Crate then runs its normal apply (`dc`, `5f`, `11`, `5e`, `5d`, `51 1f`, the same order as here) with **background byte `1`** (byte 6 of both `5e` and `5d`) instead of `0`. Its `5e` and `5d` reports also have three bytes (`5e` bytes 3 and 5, `5d` byte 5) that are `01` in both captures, even at background `0`; this port sent them as `00`. No other command selects the picture: the Ryujin-style `ec 60 ...` is not used (and the LC III answers it `ec 60 01`, which looks like a rejection).

Three details differ from what the community notes of the related coolers say, and an earlier version of this port missed them: `ec 72` carries a **fifth byte, `01`** (consistent with the picture number: Armoury Crate sent it, and the picture then shows as picture 1; never seen with another value), and the `5e`/`5d` reports carry the **three flag bytes** above. Plain `"background": 1` without the flags shows a built-in animation (tested); with `"customPicture": true` it shows the stored picture. Everything is sent exactly as captured.

- **Confirmed** on one Strix LC III LCD (firmware `AXLC2-S5F9-0105`): the HID commands and the bulk transfer are accepted, the cooler confirms the write, `4` crashes the display, and `"customPicture": true` with `"background": 0` shows a **plain black screen** while `"background": 1` shows the picture Armoury Crate uploaded (the sensor text is drawn on top).
- **Not confirmed**: where picture 0 comes from. It was already black when tested, which is either the factory content or an earlier upload of this port (before the fix an upload had no slot byte and probably landed in 0). The corrected `--upload-background` writes picture 1, like Armoury Crate (its fifth `ec 72` byte), and has **not been run on a cooler yet**. On a cooler whose picture 0 is not black, upload the black picture, then use `"background": 1`.
- **The upload is a flash write that survives reboots**: run it once, never at every start. The daemon does not upload.

`strix-lcd-cli.exe --upload-background [image]` follows that sequence and logs it, waiting for each of the cooler's events. If the cooler reports the storage slot as not ready (`ee 13 10 01`) the command stops without sending data: shut the PC down, switch the PSU off for 10 s, and try **once** more, never in a loop. Stop the daemon first (two programs must not write to the LCD at once: `Stop-ScheduledTask -TaskName StrixLcd`, then `Start-ScheduledTask -TaskName StrixLcd`), and close Armoury Crate if it is installed.

It needs USB interface 0 (the bulk interface, endpoint `0x02`) to be reachable, which means a generic driver, WinUSB, bound to **that interface alone**. `strix-lcd-cli.exe --diagnose` says in its last section whether it is `reachable`. If not, bind WinUSB to interface 0 only (for example with Zadig, picking the cooler's **Interface 0** entry). Never replace the driver of the HID interface (Interface 1): it carries the LCD commands.

`strix-lcd-cli.exe --scan-backgrounds [from [to [seconds]]]` (0 to 3 at most, 6 s each by default, the number printed on the LCD) compares the backgrounds. `strix-lcd-cli.exe --storage` sends one read-only query (`ec f1`) and prints the answer; on one cooler the first fields read as total and free storage in KB (32488 and 32464 after the factory state), the rest is undecoded.

The handshake events and the chunking were first described in the community notes of related coolers: [zaclanzon/ryujin-iii-lcd-linux](https://github.com/zaclanzon/ryujin-iii-lcd-linux) (`docs/protocol.md`) and [kuroame-dev/killryujin](https://github.com/kuroame-dev/killryujin). Those are other models (3.5" LCD), not this one.

## How it maps to the Linux version

| Linux | Windows |
|---|---|
| `hidraw` + `poll` | `SetupAPI` + `hid.dll`, overlapped `ReadFile`/`WriteFile` with a 1 s timeout |
| `k10temp` hwmon | PawnIO `AMDFamily17` module, SMN register `0x00059800` (Tctl), same decoding as LibreHardwareMonitor |
| `nvme` hwmon | `IOCTL_STORAGE_QUERY_PROPERTY` / `StorageDeviceTemperatureProperty` |
| NVML through `dlopen` | NVML through `LoadLibrary` (`nvml.dll` from System32 or `NVSMI`) |
| systemd user service | Task Scheduler task at boot, as SYSTEM (`--headless`) |
| journald | rotating log file |
| `$XDG_CONFIG_HOME` | `%ProgramData%` (installed task) or `%APPDATA%` |

## Layout

| Path | Responsibility |
|---|---|
| `src/Protocol.cs` | Constants and HID report builders (port of `packets.cppm`, `protocol.cppm`) |
| `src/Config.cs` | Config model, validation and reload |
| `src/HidDevice.cs` | HID enumeration and I/O, `Cooler` (the report sequences) |
| `src/UsbBulk.cs`, `src/BackgroundTools.cs` | WinUSB access to interface 0, black JPEG, `--upload-background`, `--scan-backgrounds` |
| `src/Sensors.cs` | Sensor dispatch, NVML, NVMe |
| `src/AmdCpu.cs` | PawnIO driver access and the AMD CPU temperature |
| `src/Daemon.cs` | The 1 s loop |
| `src/Diagnose.cs` | `--diagnose` |
| `src/Program.cs`, `src/Tray.cs` | Entry point, tray icon |
| `tests/SelfTest.cs` | Port of the Linux unit tests plus Windows-specific ones |
| `tools/UsbCaptureDecode.cs` | Reads a USBPcap capture and prints the cooler's traffic (see the custom background document) |
| `docs/custom-background.md` | Stored pictures: how they are shown and uploaded, what is known and not |

## Known limits

- The corrected `--upload-background` (picture 1, as Armoury Crate does) has not been run on a cooler yet. A plain black background works through picture 0, which was already black on the tested cooler (see [Custom background](#custom-background)).
- The CPU temperature needs administrator rights, by design of the driver: PawnIO's INF restricts its device to SYSTEM and Administrators (`D:P(A;;GA;;;SY)(A;;GA;;;BA)`). The installed boot task runs as SYSTEM, so nobody has to elevate at runtime. Opening the device up to standard users would hand them kernel-level hardware access, so this port does not do it. GPU (NVML) and NVMe need no elevation.
- CPU temperature is AMD only (Zen 1 to Zen 5).
- Not affiliated with ASUS. GPL-3.0, like the rest of the repository.

## Origin and license

This is a Windows port of [sebastian-leandro/strix-lcd](https://github.com/sebastian-leandro/strix-lcd), the Linux daemon in the parent folder. The protocol constants and report builders (`Protocol.cs`), the config schema and its validation, and the structure of the daemon loop are translated from that project's C++ sources; the Linux sources themselves are unchanged. Everything that touches Windows (HID and WinUSB access, the AMD, NVIDIA and NVMe temperatures, the tray app, the installer, diagnostics, the picture upload, the capture decoder) is new code. It was written by Claude, Anthropic's AI model, with the repository owner testing on a real cooler; see the note at the top of the [root README](../README.md).

It is licensed under the **GNU GPL v3**, like the rest of the repository ([LICENSE](../LICENSE)). As a derivative work of a GPL-3.0 project it has to stay so, and the upstream copyright applies to the parts taken from it.

Not part of this repository, and under their own licenses: the [PawnIO](https://pawnio.eu) driver and its `AMDFamily17.bin` module (downloaded separately), and NVIDIA's `nvml.dll` (shipped with the NVIDIA driver). The AMD temperature offsets follow the same table as LibreHardwareMonitor and the Linux `k10temp` driver. The protocol notes of the related Ryujin coolers are credited in [docs/custom-background.md](docs/custom-background.md). Armoury Crate was only observed (its USB traffic with the owner's own cooler was captured to document the protocol); none of its code or files are included.