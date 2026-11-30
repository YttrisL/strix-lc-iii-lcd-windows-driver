#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
vm="$root/vm"
ovmf=/usr/share/edk2/x64
iso="${1:-}"

mkdir -p "$vm/tpm"
[[ -f "$vm/disk.qcow2" ]] || qemu-img create -f qcow2 "$vm/disk.qcow2" 64G
[[ -f "$vm/OVMF_VARS.fd" ]] || cp "$ovmf/OVMF_VARS.4m.fd" "$vm/OVMF_VARS.fd"

swtpm socket --tpm2 --tpmstate dir="$vm/tpm" --ctrl type=unixio,path="$vm/tpm/sock" --daemon --terminate

cdrom=()
[[ -n "$iso" ]] && cdrom=(-drive file="$iso",media=cdrom,if=none,id=cd0 -device ide-cd,drive=cd0,bus=ide.1)

exec qemu-system-x86_64 \
  -name lc3-capture -enable-kvm -machine q35 \
  -cpu host,hv_relaxed,hv_vapic,hv_spinlocks=0x1fff,hv_time \
  -smp 8 -m 8G \
  -drive if=pflash,format=raw,readonly=on,file="$ovmf/OVMF_CODE.4m.fd" \
  -drive if=pflash,format=raw,file="$vm/OVMF_VARS.fd" \
  -chardev socket,id=chrtpm,path="$vm/tpm/sock" \
  -tpmdev emulator,id=tpm0,chardev=chrtpm -device tpm-tis,tpmdev=tpm0 \
  -drive file="$vm/disk.qcow2",if=none,id=disk0 -device ide-hd,drive=disk0,bus=ide.0 \
  "${cdrom[@]}" \
  -nic user,model=e1000e \
  -vga std \
  -device qemu-xhci,id=xhci \
  -device usb-tablet,bus=xhci.0 \
  -device usb-host,vendorid=0x0b05,productid=0x1b4f,bus=xhci.0
