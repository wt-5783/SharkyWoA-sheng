"""Read only. Verify the sheng SGVR v1 reservation after a Windows restart."""
import ctypes as c
import json
from pathlib import Path
import struct
import subprocess
import sys
import winreg

BASES, SIZE = (0x940000000, 0xA40000000), 0x08000000


def ram_ranges(data):
    if len(data) < 20 or struct.unpack_from('<I', data)[0] != 1:
        raise ValueError('unexpected resource list')
    count = struct.unpack_from('<I', data, 16)[0]
    if not count or len(data) != 20 + count * 20:
        raise ValueError('unexpected RAM descriptor size')
    for kind, _, flags, start, size, _ in struct.iter_unpack('<BBHQII', data[20:]):
        if kind == 7:
            size <<= {0x200: 8, 0x400: 16, 0x800: 32}[flags & 0xe00]
        elif kind != 3:
            raise ValueError('unexpected RAM descriptor type')
        if not size or start + size > 2**64:
            raise ValueError('invalid RAM range')
        yield start, start + size


def os_memory():
    cmd = "$os=Get-CimInstance Win32_OperatingSystem;@{Boot=$os.LastBootUpTime.ToString('o');VisibleKiB=$os.TotalVisibleMemorySize}|ConvertTo-Json -Compress"
    now = json.loads(subprocess.check_output(['powershell.exe', '-NoProfile', '-Command', cmd]))
    return now


def save_baseline(folder):
    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                        r'HARDWARE\RESOURCEMAP\System Resources\Physical Memory') as key:
        raw = winreg.QueryValueEx(key, '.Translated')[0]
    if not any(a <= base and base+SIZE <= b for a,b in ram_ranges(raw) for base in BASES):
        raise ValueError('SGVR range must be ordinary RAM before the test')
    now = os_memory()
    folder.mkdir(parents=True, exist_ok=False)
    (folder / 'ram-before.bin').write_bytes(raw)
    (folder / 'before.json').write_text(json.dumps(now), encoding='utf-8')


def check(folder):
    before = json.loads((folder / 'before.json').read_text(encoding='utf-8-sig'))
    old = list(ram_ranges((folder / 'ram-before.bin').read_bytes()))
    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                        r'HARDWARE\RESOURCEMAP\System Resources\Physical Memory') as key:
        ranges = list(ram_ranges(winreg.QueryValueEx(key, '.Translated')[0]))
    query = c.WinDLL('kernel32', use_last_error=True).GetSystemFirmwareTable
    query.argtypes = [c.c_uint, c.c_uint, c.c_void_p, c.c_uint]
    query.restype = c.c_uint
    buf = c.create_string_buffer(52)
    n = query(0x41435049, 0x52564753, buf, len(buf))
    base = struct.unpack_from("<Q", buf.raw, 36)[0]
    header = struct.pack('<4sIBB6s8sI4sIQQ', b'SGVR', 52, 1, 0, b'XIAOMI', b'SHNGVR01',
                         1, b'SHNG', 1, base, SIZE)
    valid = base in BASES and n == 52 and sum(buf.raw) % 256 == 0 and buf.raw[:9]+buf.raw[10:] == header[:9]+header[10:]
    now = os_memory()
    delta = (before['VisibleKiB']-now['VisibleKiB'])*1024
    loss = sum(b-a for a,b in old)-sum(b-a for a,b in ranges)
    result = dict(restarted=now['Boot'] != before['Boot'], validSGVR=valid,
                  formerlyRAM=any(a <= base and base+SIZE <= b for a,b in old),
                  outsideRAM=all(a >= base+SIZE or b <= base for a,b in ranges),
                  visibleDeltaOK=abs(delta-SIZE) <= 16*1024**2,
                  physicalDeltaOK=abs(loss-SIZE) <= 16*1024**2)
    print(json.dumps(dict(**result, address=hex(base), visibleLoss=delta, physicalLoss=loss, boot=now['Boot']), indent=2))
    return all(result.values())


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[1] == '--baseline':
        save_baseline(Path(sys.argv[2]))
    else:
        sys.exit(0 if check(Path(sys.argv[1]) if len(sys.argv)>1 else Path(__file__).parent) else 1)
