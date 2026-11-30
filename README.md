# strix-lcd

Linux support for the LCD of the **ASUS ROG Strix LC III LCD** AIO cooler (USB `0b05:1b4f`). Shows the CPU temperature on the pump screen without Armoury Crate or a Windows VM.

> Status: early. The daemon shows the CPU temperature (`k10temp`, AMD). A desktop app to pick sensors and colors is planned.

## Requirements

- Linux with `hidraw`, AMD CPU (`k10temp`)
- CMake ≥ 3.28, Ninja, Clang with C++26 modules support (tested: Clang 23, CMake 4.5)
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
| `src/core/daemon.cppm` | Loop: reads the CPU temperature, sends it every 2 s, reconnects after unplug or suspend |
| `src/hardware/cooler.cppm` | Finds the cooler's `hidraw` node and sends reports |
| `src/hardware/hwmon.cppm` | Finds and reads `k10temp` |
| `src/utils/packets.cppm` | Builds HID reports (pure) |
| `src/consts/` | Protocol constants and display settings |
| `include/` | Types and logger, mirroring `src/` |
| `testing/unit/` | GoogleTest. `cooler.cpp` talks to the real device and is skipped when it is absent |
| `scripts/vm.sh`, `scripts/capture.sh` | Windows VM with USB passthrough and `usbmon` capture, to reverse more features |

## Protocol

HID interface 1, report ID `0xEC`, 64-byte reports. Reverse-engineered from Armoury Crate USB captures. `ec XX` writes register `XX`; `ec XX|0x80` reads it and the device answers `ec XX …`.

| Report | Meaning |
|---|---|
| `ec 99` → `ec 19 01` | Status. Armoury Crate sends it before every `5f` |
| `ec 5f 00 00` + name (18 bytes, zero-padded) + value + unit (UTF-8) | Sensor text, rendered by the firmware. Armoury Crate sends it every 5 s |
| `ec 11 c6 11 30 01 00 22 11 03 01` | Clock, decimal digits written as hex: month, day, weekday, hh, mm, ss |
| `ec 5e`, `ec 5d`, `ec 51` | Colors, display mode, unknown. Not used yet |
| `ec 82` → `ec 02` + string | Firmware version (`AXLC2-S5F9-0104`) |
| `ec d0` → `ec 50 …` | Unknown info (`0103`) |

The firmware draws the screen: in this mode no image data goes through the bulk interface (interface 0).

## Design decisions

- The firmware renders the text, so the daemon only sends two 65-byte reports every 2 s: 4.5 MB RSS, ~0 % CPU.
- User service: starts at login and runs without root thanks to the `uaccess` udev rule.
- C++26 modules, static classes with `static inline` state, types in `include/`.

## License

GPL-3.0. Not affiliated with ASUS.
