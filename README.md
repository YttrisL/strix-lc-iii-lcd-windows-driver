# strix-lcd

Linux support for the LCD of the **ASUS ROG Strix LC III LCD** AIO cooler (USB `0b05:1b4f`). Shows CPU, GPU and NVMe temperatures on the pump screen without Armoury Crate or a Windows VM.

> Status: early. The daemon is configured through a JSON file. A desktop app to edit it is planned.

## Windows port (created by Claude)

The [`windows/`](windows/README.md) folder is a **Windows port** of this daemon: the same LCD, the same config file and display modes, **without Armoury Crate**. It was created by **Claude** (Anthropic's AI model, through Claude Code) working with the owner of this clone, who ran every test on a real cooler. The Linux code above is unchanged and is the work of sebastian-leandro; the port is a derivative of it and carries the same GPL-3.0 license.

How it was made:

1. **Ported from the Linux sources**: the protocol constants, the report builders, the config schema and validation and the daemon loop were translated from C++ to C# (built with the compiler that ships in Windows, no SDK).
2. **Windows-specific parts written new**: HID and WinUSB access, the AMD CPU temperature through the PawnIO driver, the NVIDIA GPU through NVML, the NVMe temperature through a storage query, a tray app and a boot-time installer (a SYSTEM scheduled task).
3. **Checked against Armoury Crate's real traffic**: the self-tests compare the reports byte for byte with USB captures of Armoury Crate talking to the cooler, then the owner ran each step on the hardware and reported what the LCD did.
4. **Custom pictures reverse-engineered from captures**: a USB capture of Armoury Crate uploading and showing a picture gave the upload sequence and the three flag bytes that select a stored picture. That is how the port gets a plain black background, which the built-in animated backgrounds cannot give. It is written up in [`windows/docs/custom-background.md`](windows/docs/custom-background.md), and it also applies to the Linux protocol.

Limits: tested on **one** cooler (firmware `AXLC2-S5F9-0105`). The boot-time installer and the corrected picture upload have not been run on real hardware yet. Build and install steps are in the [Windows README](windows/README.md#quick-start).

## Requirements

- Linux with `hidraw`
- Sensors: AMD CPU (`k10temp`), NVMe (`nvme`), NVIDIA GPU through NVML (`libnvidia-ml.so.1`, shipped with the driver, loaded only when a GPU sensor is configured)
- CMake ≥ 3.28, Ninja, Clang with C++26 modules support (tested: Clang 23, CMake 4.5)
- nlohmann_json ≥ 3.11 (downloaded at configure time when not installed)
- GoogleTest, only for tests (`-DSTRIX_BUILD_TESTS=OFF` skips them)

## Install from source

```bash
cmake --preset release -DCMAKE_INSTALL_PREFIX="$HOME/.local"
cmake --build --preset release
cmake --install build/release

sudo cp udev/70-strix-lcd.rules /etc/udev/rules.d/
sudo udevadm control --reload && sudo udevadm trigger

systemctl --user enable --now ~/.local/lib/systemd/user/strix-lcd.service
```

- The udev rule gives the logged-in user access to the cooler (`uaccess`), so the daemon runs without root.
- Logs: `journalctl --user -u strix-lcd -f`

## Configuration

`$XDG_CONFIG_HOME/strix-lcd/config.json` (default `~/.config/strix-lcd/config.json`). Every key is optional; changes apply within 2 s, no restart needed.

```json
{
  "mode": "monitor",
  "sensors": [{ "label": "CPU", "source": "cpu" }, { "label": "GPU", "source": "gpu" }],
  "style": { "titleColor": "#ffffff", "titleFont": 1, "valueColor": "#ffffff", "valueFont": 0 },
  "background": 2,
  "clockFace": 0,
  "brightness": 30,
  "rotation": 0
}
```

| Key | Values | Default |
|---|---|---|
| `mode` | `monitor`, `clock`, `animation` | `monitor` |
| `sensors` | 1 or 2 entries; two split the screen. `label` ≤ 18 bytes, `source`: `cpu`, `gpu`, `nvme` | `[{ "label": "CPU", "source": "cpu" }]` |
| `style` | Colors `#rrggbb`, fonts `0`/`1` (monitor mode) | white, `1`, white, `0` |
| `background` | Built-in background `0`–`2` (monitor mode) | `2` |
| `clockFace` | `0`–`3` (clock mode) | `0` |
| `brightness` | `0`–`100` | `30` |
| `rotation` | `0`, `90`, `180`, `270` | `0` |

- Missing file: defaults. Invalid file at startup: the daemon logs the error and exits. Invalid file while running: the previous config stays and a warning is logged.
- An unreadable sensor shows `--`.

## Development

| Command | Does |
|---|---|
| `scripts/dev.sh` | Debug build (ASan/UBSan), runs the tests, then runs the daemon in the foreground |
| `scripts/build.sh` | Release build |
| `ctest --preset dev` | Tests only |

Stop the service before `scripts/dev.sh`: both would write to the cooler.

## Layout

| Path | Responsibility |
|---|---|
| `src/main.cpp` | Entry point |
| `src/config.cppm` | Loads and validates the config file, reloads it when it changes |
| `src/core/daemon.cppm` | Loop: applies the config on start, reconnect or change; sends the sensors every 2 s |
| `src/core/sensors.cppm` | Reads the temperature of a configured `source` |
| `src/hardware/cooler.cppm` | Finds the cooler's `hidraw` node and sends report sequences |
| `src/hardware/hwmon.cppm` | Finds and reads `hwmon` sensors (`k10temp`, `nvme`) |
| `src/hardware/nvidia.cppm` | Reads the GPU temperature through NVML, loaded with `dlopen` |
| `src/utils/packets.cppm` | Builds HID reports (pure) |
| `src/consts/` | Protocol constants and display settings |
| `include/` | Types, JSON mapping (`schemas/`) and logger, mirroring `src/` |
| `testing/unit/` | GoogleTest. Reports are checked byte for byte against Armoury Crate captures. Hardware tests read the real sensors and cooler and skip what is absent |
| `scripts/vm.sh`, `scripts/capture.sh` | Windows VM with USB passthrough and `usbmon` capture, to reverse more features |

## Protocol

HID interface 1, report ID `0xEC`, 64-byte reports. Reverse-engineered from Armoury Crate USB captures. `ec XX` writes register `XX`; `ec XX|0x80` reads it and the device answers `ec XX …`.

| Report | Meaning |
|---|---|
| `ec 99` → `ec 19 01` | Status. Armoury Crate sends it before every `5f` |
| `ec 5f 00 SS` + name (18 bytes, zero-padded) + value + unit (UTF-8) | Sensor text in slot `SS` (`00` first, `01` second), rendered by the firmware. Armoury Crate sends it every 5 s |
| `ec 11 c6 MM DD WD 00 hh mm ss` | Clock, decimal digits written as hex. `WD`: ISO weekday |
| `ec 5e 00 00 LL 00 BG` + 3 × `[title font, title RGB, value font, value RGB]` | Hardware monitor style. `LL`: `00` single, `01` dual. `BG`: built-in background (0–2). Fonts: `00`/`01`. The three blocks are identical in every capture |
| `ec 5d 00 01 MM XX BG 00 00 DD` | Display mode. `MM`: `21` hardware monitor, `22`/`08` clock faces, `14` animation. `BG`: built-in background. `DD`: carousel duration (s) |
| `ec 51 XX` | Sent after `5d`: `1f` for hardware monitor and clocks, `14` for animation |
| `ec dc` → `ec 5c 00 …` / `ec 5c 01 …` | Read / write settings. Bytes 3–4: rotation in degrees (LE16). Bytes 5, 9, 15: brightness (0–100) |
| `ec 71 01 01`, `ec 72 01 01`, `ec 73 01`, `ec 7f 02 <size LE16>`, bulk, `ec 73 ff` | Custom background upload: a 480×480 JPEG sent raw over the bulk endpoint `0x02` in 4096-byte chunks, zero-padded |
| `ec 82` → `ec 02` + string | Firmware version (`AXLC2-S5F9-0104`) |
| `ec d0` → `ec 50 …` | Unknown info (`0103`) |

- A display change only takes effect after the full sequence Armoury Crate sends on Apply: `dc`, `11`, `5e`, `5d`, `51`. A lone `5e` is ignored.
- The firmware draws text, clocks and built-in backgrounds itself; the bulk interface (interface 0) is only used to upload custom images.

## Design decisions

- The firmware renders the text, so the daemon only sends two 65-byte reports per sensor every 2 s: ~0 % CPU, 4.6 MB RSS with CPU/NVMe sensors.
- GPU temperature through NVML instead of spawning `nvidia-smi` every 2 s; NVML adds ~22 MB of private memory, so it is loaded only when a GPU sensor is configured.
- The config is applied as Armoury Crate does on Apply (full sequence), because the firmware ignores partial updates.
- User service: starts at login and runs without root thanks to the `uaccess` udev rule.
- C++26 modules, static classes with `static inline` state, types in `include/`.

## License

GPL-3.0. Not affiliated with ASUS.
