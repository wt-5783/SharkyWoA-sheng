# Sheng 8, 12 and 16 GiB SGVR

The v1.9.3 installer requests 128 MiB for DXGI DedicatedVideoMemory. It reduces the RAM available to Windows. The GPU has no new allocation path and no expected performance gain. Both boot failure and display failure are possible. Keep a boot image backup, the previous display package and an external recovery method available.

## Firmware and verification

Release CI sets `SHENG_SGVR_INSTALLER=1`. On the Windows Boot Manager path, the 8 GiB image requests `[0x940000000, 0x948000000)` and the 12 and 16 GiB images request `[0xA40000000, 0xA48000000)`. UEFI publishes SGVR v1 only after successfully reserving the entire range and frees the pages if publication fails. The KMD falls back to shared memory without a valid table.

Before changing firmware, run `python scripts/check_sheng_vram.py --baseline <new-directory>` on a tablet without a reservation. After restarting into Windows with the previous display driver, run `python scripts/check_sheng_vram.py <same-directory>`. Require exit code 0 before installing the experimental KMD. The check compares the boot time, SGVR record, Windows physical ranges and the drop in usable RAM (128 MiB with 16 MiB tolerance). For upgrades from the 1 GiB test, reuse the original baseline from before any SGVR reservation. Windows should regain 896 MiB. Keep baseline files local.

## KMD 2.19.26.0 with driver metadata

Use a clean `6668e03` KMD checkout. Apply the metadata patch from the project root.

```sh
git -C drivers/adreno740/kmd apply ../../../scripts/adreno740-shared-memory.patch
clang -Wall -Wextra -Werror drivers/adreno740/kmd/tests/test_a740_vram_host.c -o test_sgvr
./test_sgvr
```

The ARM64 WDK job applies both patches and links `aux_klib.lib`. The experimental driver checks the record and excludes overlap with Windows RAM at device start. It reports the reserved range as a second segment through QUERYSEGMENT4 and publishes the bounded sheng hardware metadata described in SHENG-ADRENO-METADATA.md through PnP. All application allocation and eviction masks retain the original shared-memory path. No mapping or transfer into the reservation is implemented.

Verify the active driver, DXGI and the Windows About page independently. WMI AdapterRAM alone does not establish success. To roll back, restore the previous display driver and the original boot image, then restart and check the visible RAM.

