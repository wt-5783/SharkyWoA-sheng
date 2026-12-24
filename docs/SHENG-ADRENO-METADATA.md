# Adreno 740 2.19.15.0 driver hardware metadata

The 2.19.15.0 driver publishes the sheng hardware metadata from the KMD. It keeps the 128 MiB SGVR segment and reports the effective LPDDR transfer rate as 8448 MT/s through WDDM adapter performance data. The driver also writes standard display registry values for 128 MiB and the architecture string, then publishes bounded device properties under the `4265e5c8-0794-4268-8643-97908706a91d` key.

The published properties are C510v2, TSMC 4 nm, 6 shader processors, chip ID 0x43050A01, 128 MiB reserved video memory, 8448 MT/s, Xiaomi board vendor, detected memory vendor, 64-bit width, and LPDDR5 or LPDDR5X tags from the SMBIOS record. The raw SMBIOS parser is bounded and rejects malformed records. It does not invent TDP, ROP/TMU, silicon revision, serial number, part number, or production week when the platform does not provide verified values.

CI applies the Xiaomi metadata patch in scripts/adreno740-shared-memory.patch. The KMD includes SGVR, recovery, VSYNC and DWM fixes. The effective transfer rate is a fixed display value based on a 4224 MHz clock plan. The driver does not change clocks. CPU-Z ARM64 1.06 may display 1056 MHz and omit custom PnP fields.

## 2.19.16.0 fault recovery test build

The hardware metadata stays unchanged. A confirmed SMMU translation fault with a GPU hang interrupt now blocks further submissions until recovery. The driver preserves the first fault snapshot and records the last submit PID for the matching hardware ASID and page table. That PID is a diagnostic hint and may have submitted multiple commands.

Buffer retirement snapshots the last fence on each mapped address space's rings. A newer completed fence on a separate ring no longer hides an older pending reference. Run `python3 tests/replay_adreno_fault.py drivers/adreno740/kmd clang --sanitize` after applying the patches to test the wait and hangcheck policies offline. This test does not identify the origin of a bad GPU address or exercise hardware resets.

## 2.19.18.0 GPU recovery and upstream display changes

This build pairs KMD 8341675 with the matching D3D11, D3D12 and Mesa updates for DPU9 UBWC 4.0. It keeps the 128 MiB reservation, 8448 MT/s reporting and OpenCL 1.0.8. Presentation checks all producer rings in the current recovery epoch and defers frames with unpublished writes. CPU copies skip compressed surfaces.

The first CP error interrupt can contain the only live SMMU translation fault. The driver latches it before clearing the status and recovers after releasing the submission locks. The log records a best-effort mapping lookup using the hardware page table and fault address. A busy lookup is inconclusive.

GPU address changes and VidMm mapping updates now finish under the buffer lock. Close rechecks ownership after waiting. The software shrinker skips WILLNEED buffers with live GPU addresses because a shader can reference them indirectly. This can increase resident memory use. Explicit DONTNEED and Windows-managed eviction remain available.

## 2.19.22.0 display and VidMm integration

The package pairs upstream Adreno740-KMD 69cff96 with the MDSS interrupt in the updated UEFI. The driver falls back to a software timer when hardware VSYNC is unavailable. The 128 MiB reservation and the 8448 MT/s memory reporting setting are unchanged.

Clearing a GPU address in GemInfo now holds the detached mapping's address-space reference until the common cleanup releases both mutexes and the temporary buffer reference. The VidMm host test checks the lock and reference counts after the call. A hardware login test is still needed to verify the earlier APC_INDEX_MISMATCH report.

## 2.19.23.0 shared panel VSYNC recovery

Late shared MDSS interrupts can repeatedly restart the 20 ms watchdog. If three distinct hardware edges expire within 500 ms while the panel is visible and its interrupt mask is intact, the driver switches to the existing scanline-corrected timer at 60, 120 or 144 Hz. A single continuous outage counts once. Low-power entry or driver restart clears the selection so hardware timing can be retried.

The MPO log field `timerOnly=1` indicates this mode. In that mode `swWd` counts scheduled software ticks. Direct MDSS interrupts and external DisplayPort timing are unchanged. Run `tests/test_vsync.py` in the patched KMD tree to exercise the watchdog and timer transitions.

## 2.19.25.0 D3D11 back buffer reuse

The legacy D3D11 acquire path could wait for an unrelated desktop flip even after DWM had finished reading a back buffer. For shared D3D11 back buffers, the driver first checks physical scanout, pending submissions and consumer fences with the existing per-image waiter. It can return as soon as that image retires, even when a windowed rotation did not reach RedirectedFlip. Buffers that are physically active or inconclusive retain the old composition guard. The per-image check uses up to 25 ms of the existing sequence timeout.

Run `tests/test_submit_waits.py` in the patched KMD tree. The sampled `legacy-acquire` log reports whether the driver could track the image and confirm retirement, plus the elapsed time in microseconds. Compare application frame intervals at the same refresh rate and check for flicker when switching between full screen and windowed presentation.
