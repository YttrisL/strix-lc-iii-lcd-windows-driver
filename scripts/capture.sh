#!/usr/bin/env bash
set -euo pipefail

label="${1:?usage: capture.sh <label>}"
root="$(cd "$(dirname "$0")/.." && pwd)"
raw="$root/captures/raw/$label.pcapng"
out="$root/captures/$label.pcapng"
read -r bus address < <(lsusb -d 0b05:1b4f | awk '{print $2 + 0, $4 + 0}')

mkdir -p "$root/captures/raw"
sudo modprobe usbmon
echo "Capturing bus $bus, device $address. Ctrl+C to stop."
trap : INT
sudo dumpcap -q -i "usbmon$bus" -w - > "$raw"
trap - INT
tshark -r "$raw" -Y "usb.device_address == $address" -w "$out"
echo "Saved: $out"
