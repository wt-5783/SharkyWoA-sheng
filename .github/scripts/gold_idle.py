"""Opt-in sheng CPU3-6 PSCI trial in a disposable 12 GiB installer build."""
import hashlib
import lzma
from pathlib import Path
import struct
import sys
import zlib

UEFI = Path(__file__).resolve().parents[2] / 'uefi/UEFI-sheng'
sys.path.insert(0, str(UEFI / 'scripts'))
from sheng_pptt import fdt_nodes

DSDT = 'DSDT_MTP.aml'
GTDT = 'GTDT.aml'
IMAGE = 'UEFI-sheng-12gb-gold-idle.img'
FD = 'SILICIUM_UEFI_12GB_GOLD_IDLE.fd'


def require(ok, message):
    if not ok:
        raise ValueError(message)


def trial_recipe(body):
    # Run through the normal 12 GiB build, rebuild in that exact layout,
    # then stop before the 16 GiB and watchdog steps. Upload only out_idle.
    anchor = 'pack_img "$FD_12GB" "UEFI-sheng-12gb.img"\n'
    require(body.count(anchor) == 1 and '#define SHENG_12GB_MEMORY_MAP 1' in body.split(anchor)[0],
            'Unexpected 12 GiB packaging recipe')
    return body.split(anchor)[0] + anchor + '''
set -eu
trial="$GITHUB_WORKSPACE/.github/scripts/gold_idle.py"
grep -qx '#define SHENG_12GB_MEMORY_MAP 1' "$MML_C"
python3 -B "$trial" prepare
(cd uefi-src && export CLANGPDB_AARCH64_PREFIX=aarch64-linux-gnu- && python3 ./build_uefi.py -d sheng -r DEBUG)
mkdir out_idle
cp "$FD_12GB" out_idle/SILICIUM_UEFI_12GB_GOLD_IDLE.fd
pack_img "$FD_12GB" "UEFI-sheng-12gb-gold-idle.img"
mv out_uefi/UEFI-sheng-12gb-gold-idle.img out_idle/
python3 -B "$trial" verify
(cd out_idle && sha256sum *.img *.fd > SHA256SUMS)
'''


def check_dtb(dtb):
    n = fdt_nodes(dtb)
    state = n['/cpus/idle-states/cpu-sleep-1-0']
    require(n['/psci']['method'] == b'smc\0' and n['/psci']['compatible'] == b'arm,psci-1.0\0', 'PSCI conduit')
    for uid in range(3, 7):
        cpu = n[f'/cpus/cpu@{uid}00']
        domain = n[f'/psci/power-domain-cpu{uid}']
        require(cpu['enable-method'] == b'psci\0' and cpu['power-domains'] == domain['phandle']
                and domain['domain-idle-states'] == state['phandle'], f'CPU{uid} power domain')
    params = tuple(int.from_bytes(state[key], 'big') for key in
                   ('arm,psci-suspend-param', 'entry-latency-us', 'exit-latency-us', 'min-residency-us'))
    require(params == (0x40000004, 600, 1300, 8136) and 'local-timer-stop' in state, 'Gold idle state')
    timer = n['/soc@0/timer@17420000']
    frame = n['/soc@0/timer@17420000/frame@17421000']
    require('always-on' not in n['/timer'] and struct.unpack('>QQ', timer['reg']) == (0x17420000, 4096)
            and struct.unpack('>4I', frame['reg']) == (0x17421000, 4096, 0x17422000, 4096)
            and struct.unpack('>8I', frame['interrupts']) == (0, 8, 4, 0, 0, 6, 4, 0), 'Wake timer')
    return params


def tables(acpi, dtb):
    state, entry, wake, residency = check_dtb(dtb)
    require((acpi / 'FACP.aml').read_bytes()[129:131] == b'\x01\0', 'FADT ARM boot flags')
    dsdt = bytearray((acpi / DSDT).read_bytes())
    gtdt = bytearray((acpi / GTDT).read_bytes())
    require(hashlib.sha256(dsdt).hexdigest() == '61ca9a68c5f529d7c65167382235070dbe9b1fce4673f5191bb687f810d6039b'
            and hashlib.sha256(gtdt).hexdigest() == 'c71659ce7589b69ee99a1468dda4cf80675439a7dd617c4e7ace27313ba74936',
            'Unrecognized DSDT or GTDT')
    # Keep AML object sizes and C1/WFI. Exclude PEP and parent participation.
    lo, hi = dsdt.index(b'CLS1'), dsdt.index(b'CLS2')
    old = bytes.fromhex('12 45 05 0a 0b 58 02 0b f4 01 00 00 00 0a 02 11 14 0a 11 '
                        '82 0c 00 7f 20 00 03 ff ff ff ff 00 00 00 00 79 00')
    for uid in range(3, 7):
        prefix = f'CPU{uid-3}'.encode() + b'\x08_HID\rACPI0007\0\x08_UID\x0a' + bytes([uid])
        pos = dsdt.index(prefix, lo, hi) + 130
        require(dsdt[pos-8:pos] == b'\rNCC.C1\0' and dsdt[pos:pos+len(old)] == old and
                dsdt[pos+78:pos+86] == b'\rNCC.C4\0', f'Unexpected CPU{uid} LPI')
        # Worst case includes a wake request just after the start of entry.
        struct.pack_into('<H', dsdt, pos+5, residency)
        struct.pack_into('<H', dsdt, pos+8, entry+wake)
        dsdt[pos+10:pos+12] = b'\x01\x01'  # enabled, core context lost
        dsdt[pos+14] = 0  # ByteConst parent selector
        struct.pack_into('<Q', dsdt, pos+26, state)
    # Architected timers can stop. Preserve the nonsecure always-on MMIO
    # frame and its SPI routing for broadcast wake.
    require(struct.unpack_from('<QII', gtdt, 100) == (0x17420000, 1, 20) and
            struct.unpack_from('<IQQ5I', gtdt, 116) == (0, 0x17421000, 0x17422000, 40, 0, 38, 0, 2),
            'GTDT frame 0')
    for offset in (52, 60, 68, 76):
        gtdt[offset] &= ~4
    for table in (dsdt, gtdt):
        table[9] = 0
        table[9] = -sum(table) & 255
    return {DSDT: bytes(dsdt), GTDT: bytes(gtdt)}


def verify(directory):
    fd = (directory / FD).read_bytes()
    image = (directory / IMAGE).read_bytes()
    dtb = (UEFI / 'Resources/sheng.dtb').read_bytes()
    size, = struct.unpack_from('<I', image, 8)
    header = bytearray(4096)
    struct.pack_into('<8sIIII', header, 0, b'ANDROID!', size, 0, 0, 1584)
    struct.pack_into('<I', header, 40, 4)
    require(image[:4096] == header and len(image) == 4096 + (size+4095)//4096*4096 and
            not any(image[4096+size:]) and len(fd) == 0x300000, 'Boot v4 header or padding')
    stream = zlib.decompressobj(31)
    kernel = stream.decompress(image[4096:4096+size], 0x301000)
    require(stream.eof and stream.unused_data == dtb and kernel.endswith(fd), 'Boot image contents')
    decoder = lzma.LZMADecompressor(lzma.FORMAT_ALONE, memlimit=128 << 20)
    payload = decoder.decompress(fd[fd.index(bytes.fromhex('5d00000001')):], max_length=64 << 20)
    require(decoder.eof and b'[WIN] Test build: wrote misc BCB' not in payload, 'Firmware volume')
    acpi = UEFI / 'AcpiTables'
    for name, data in tables(acpi, dtb).items():
        require(payload.count(data) == 1 and (acpi / name).read_bytes() not in payload, name)
    for marker in [(acpi / 'PPTT.aml').read_bytes(), (acpi / 'FACP.aml').read_bytes(),
                   b'Qualcomm(R) Snapdragon(TM) 8 Gen 2\0', b'[WIN] SGVR 128 MiB reservation',
                   b'DDR: SMEM 603', b'Onboard LPDDR5 (4 ch)', b'SHNGPMU1', b'SHNG0010',
                   struct.pack('<5Q', 0, 0xA3FFFF000, 0xA3FFFFFFF, 0, 4096)]:
        require(marker in payload, f'Missing 12 GiB layout marker {marker[:24]!r}')
    print('Verified 12 GiB Gold idle firmware, DTB, DDR, SGVR and CPU feedback')
    return kernel[:-len(fd)], payload


if __name__ == '__main__':
    if sys.argv[1:] == ['prepare']:
        dst = Path('uefi-src/Platforms/Xiaomi/shengPkg/AcpiTables')
        for filename, blob in tables(dst, (UEFI / 'Resources/sheng.dtb').read_bytes()).items():
            (dst / filename).write_bytes(blob)
            print(filename, hashlib.sha256(blob).hexdigest())
    elif sys.argv[1:] == ['verify']:
        shim, payload = verify(Path('out_idle'))
        require(shim == Path('out_uefi/BootShim.bin').read_bytes(), 'BootShim mismatch')
        require(Path('winuefi/Feedback/out/QcomCpuPerf.aml').read_bytes() in payload, 'CPPC mismatch')
    else:
        raise SystemExit('expected prepare or verify')
