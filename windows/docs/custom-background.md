# Custom background on the ASUS ROG Strix LC III LCD

How this cooler (USB `0b05:1b4f`, firmware `AXLC2-S5F9-0105`) stores and shows pictures, what is known, and what is not. Everything below was measured on **one** cooler. Where a statement rests on a guess it says so.

The short version:

- The cooler stores pictures. Armoury Crate uploads a 480x480 JPEG over USB, then shows it by sending its normal display reports with three extra flag bytes set.
- On the tested cooler **picture 0 is plain black** and picture 1 is the logo Armoury Crate uploaded. `"customPicture": true` with `"background": 0` in the config is the plain black background.
- The corrected upload (`--upload-background`) follows Armoury Crate's captured sequence exactly, but **has not been run on a cooler yet**.

## What is known, and how

| Statement | Evidence |
|---|---|
| The upload sequence below, byte for byte | USB capture of Armoury Crate uploading a picture |
| The cooler confirms each upload step with its own events (`ee 12`, `ee 13`, `ee 14`) | The same capture; and the cooler's answers when this port's earlier upload was run |
| A stored picture is shown with three flag bytes (`5e` bytes 3 and 5, `5d` byte 5) set to `01` | Diff of Armoury Crate's reports against this port's; then confirmed on the cooler |
| With the flags, `background` 0 is plain black and 1 is the uploaded logo | Seen on the cooler (`--scan-backgrounds 0 1 10 --picture`) |
| Without the flags, `background` 0-2 are built-in animations and 3 is a stock picture | Seen on the cooler |
| `background` 4 and above crash the display | Seen twice; the screen stays frozen until the cooler is fully powered off |
| The Ryujin-family select command (`ec 60 00 01 10 <slot>`) does **not** work here | Tried once: no visible effect, the cooler answered `ec 60 01` (accepted commands answer `00`) |

## Showing a stored picture

Armoury Crate's display reports always carry three bytes that this port first sent as `00`. They are `01` in both captures, even at picture 0:

| Report | Byte | Armoury Crate | Built-in mode (this port, without the flags) |
|---|---|---|---|
| `ec 5e` (style) | 3 | `01` | `00` |
| `ec 5e` (style) | 5 | `01` | `00` |
| `ec 5d` (display) | 5 | `01` | `00` |

With them, byte 6 of both `5e` and `5d` (what the Linux notes call the background) is the **picture number**. Without them it selects a built-in animation. In the config:

```json
{ "mode": "monitor", "customPicture": true, "background": 0 }
```

`customPicture` needs `"mode": "monitor"` and accepts `background` 0 or 1 only, the two values seen in the captures. Other numbers are untested, and value 4 without the flags crashed the display, so they are refused rather than tried.

Captured reports (zero bytes after the last one shown are the report padding), with the colors Armoury Crate happened to use:

```
capture 1, Armoury Crate start-up, one sensor, picture 0
  5e  ec 5e 00 01 00 01 00 01 57 c2 fe 00 ff ff ff 01 57 c2 fe 00 ff ff ff 01 57 c2 fe 00 ff ff ff 00
  5d  ec 5d 00 01 21 01 00 00 00 05
capture 2, right after the upload, two sensors, picture 1
  5e  ec 5e 00 01 01 01 01 01 57 c2 fe 00 ff ff ff 01 57 c2 fe 00 ff ff ff 01 57 c2 fe 00 ff ff ff 00
  5d  ec 5d 00 01 21 01 01 00 00 05
```

Byte 4 of `5e` is the sensor layout (0 for one sensor, 1 for two), as before. `--selftest` checks that this port builds exactly these four reports.

## Uploading a picture

Needs two USB interfaces of the cooler: the HID interface 1 for the commands and the **bulk interface 0** (endpoint `0x02`) for the image. Interface 0 must be bound to a generic driver such as WinUSB; `strix-lcd-cli.exe --diagnose` says whether it is reachable. The upload is a **flash write that survives reboots**.

The captured sequence (`OUT` is host to cooler, `IN` is the answer or an unsolicited event):

| Step | OUT report | IN answer | Cooler event |
|---|---|---|---|
| begin | `ec 71 01 01` | `ec 71 00 00` | `ee 12 00 00` |
| storage query | `ec f1 00` | `ec 71 00 01 e8 7e 00 00 d0 7e 00 00 20 00 00 00 00 20 03 00` | |
| file type | `ec 72 01 01 01` | `ec 72 00 00` | |
| erase the slot | `ec 73 01` | `ec 73 00 00` | `ee 13 00 01` (slot erased, ready) |
| size | `ec 7f 02 <size, 2 bytes little endian>` | `ec 7f 00 00 10` | |
| data | the JPEG on bulk endpoint `0x02`, 4096-byte chunks, the last one zero-padded | | `ee 14 00 00 10` after each chunk (`ee 14 00 00 0c` after the last one) |
| end | `ec 73 ff` | `ec 73 00 00` | `ee 13 00 ff` (written) |

The example in the capture was 15009 bytes (`ec 7f 02 a1 3a`), so four chunks. Anything above 65535 bytes cannot be expressed in the size field and is refused.

Notes on each step:

- **`ec 72` has a fifth byte, `01`.** The community notes of the related Ryujin coolers (and the Linux README of this repository) list `ec 72 01 01` only. The byte is consistent with the **picture number**: Armoury Crate sent `01`, and afterwards the picture shows as picture 1. It was never seen with another value, so this is an inference, not a measurement.
- **`ec f1` answer.** The first two numbers read as total and free storage in KB: 32488 and 32464. The `f1` answer comes back with the command byte `71`. The same values (24 KB in use) were read on the tested cooler before Armoury Crate's upload, which was after several earlier test uploads of this port, so it says nothing about the factory content. The remaining fields (`32` and `204800`) are undecoded.
- **Wait for the events.** The cooler reports its progress with unsolicited input reports (report ID `0xEE`). The tool waits for `ee 13 00 01` before the size, for `ee 14` after every chunk and for `ee 13 00 ff` at the end. `ee 13 10 01` instead of `ee 13 00 01` means the slot is not ready; the tool stops without sending data (see Recovery).
- **Pacing.** In the capture Armoury Crate waited about 2.2 s between chunks, and the cooler acknowledged each chunk within about 60 ms. This tool sends the next chunk as soon as the acknowledgement arrives. Whether that is fast enough to be safe is **unknown**: it has not run on a cooler since the sequence was corrected.

### The image

Armoury Crate's picture was a baseline JFIF JPEG, 480x480, 4:2:0, 15009 bytes. `--upload-background [image]` produces the same kind from any image the .NET imaging code reads: letterboxed onto 480x480 (black bars), encoded with the quality lowered until it fits 65535 bytes. Black without an argument. Sizes other than 480x480 and progressive JPEGs were not tested.

The sensor text is drawn by the cooler on top of the picture, so a dark or simple picture reads best.

### Recovery

- If the screen freezes, shut the PC down, switch the PSU off for 10 s, power on.
- If the cooler answers `ee 13 10 01` (not ready), do the same and try **once** more. Retrying in a loop makes it worse.
- A related project (polylux, issue 3) reports a different cooler left black after a guessed command, even after a cold boot. That is why no command outside the captured ones is sent.

## What was tried (in order)

1. Built-in backgrounds 0-2 (animated), as the Linux notes say.
2. Background 3: a stock picture, never the uploaded one.
3. Background 4: the display crashed, twice.
4. An upload with the community notes' sequence (no fifth `ec 72` byte): the cooler confirmed it, nothing visible changed with any unflagged background.
5. The Ryujin select command: no effect, answer `ec 60 01`.
6. A USB capture of Armoury Crate at start-up, then during an upload and apply.
7. The flags: picture 0 is black, picture 1 is the logo.

## Open questions

- Does the fifth byte of `ec 72` really choose the picture? Does `00` write picture 0, and is that safe?
- How many pictures does the cooler hold? Only 0 and 1 are known.
- Is picture 0 the factory content, or did an earlier upload of this port (which had no fifth byte) land there?
- Is the unpaced chunk upload accepted, or does the cooler need Armoury Crate's pause?
- Does the cooler take other image sizes, and what is the largest JPEG it keeps?
- What do the `ec f1` fields `32` and `204800` mean?

## How the captures were made

On the Windows host with Armoury Crate installed temporarily, [USBPcap](https://desowin.org/usbpcap/):

1. Start `USBPcapCMD.exe`, pick the root hub that carries the cooler (the listing shows "ROG STRIX LC III LCD" under it) and an output file. Select only the cooler's device if the tool offers it. A capture of a hub also records the other devices on it (audio, input), so keep it quiet and do not share the raw file.
2. Do the steps in Armoury Crate with a pause of about 10 s between them: open it, go to the LCD page, set a custom picture, apply.
3. Stop with Ctrl+C.

`tools/UsbCaptureDecode.cs` reads the file (build it with the compiler that ships in Windows: `csc /nologo /out:UsbCaptureDecode.exe UsbCaptureDecode.cs`):

```powershell
.\UsbCaptureDecode.exe capture.pcap --summary          # per-device counts and times, no payloads
.\UsbCaptureDecode.exe capture.pcap                    # timeline of the cooler only
.\UsbCaptureDecode.exe capture.pcap --full --dump dir  # whole reports, bulk payloads written to dir
```

By default it prints only the device that exchanges `0xEC` reports (the cooler). `--all` prints every device, which can include payloads of unrelated devices. A good capture shows bulk OUT bytes above 0 for the cooler in `--summary`. Captures are gitignored (`*.pcap`, `*.pcapng`, `windows/capture/`).

## Sources

- The upload row (`ec 71`, `72`, `73`, `7f`, bulk, `73 ff`) and the protocol layout of the display reports come from [sebastian-leandro/strix-lcd](https://github.com/sebastian-leandro/strix-lcd), the Linux project this port is built on (see the README of this repository).
- The event handshake (`ee 13`, `ee 14`) and the 4096-byte chunking are described in the notes of the related Ryujin coolers: [zaclanzon/ryujin-iii-lcd-linux](https://github.com/zaclanzon/ryujin-iii-lcd-linux) (`docs/protocol.md`) and [kuroame-dev/killryujin](https://github.com/kuroame-dev/killryujin). Those are other models.
- The caution about guessed commands is from [vladulus/polylux issue 3](https://github.com/vladulus/polylux/issues/3).
- Everything marked "seen on the cooler" or "captured" was measured on one tested cooler.
