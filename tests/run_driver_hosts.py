#!/usr/bin/env python3
"""Build and run the pinned drivers' portable tests with simulated devices only."""
import argparse
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
# Each row specifies a test name and any implementation files it needs to link.
CASES = {
    'NanosicKeyboard': [('backlight_hid',), ('slate_posture',), ('tablet_switch',), ('touch_smooth',)],
    'QcomCamera': [('cam', 'src/camss_core.c'), ('raw10',)],
    'QcomAudio': [('battmgr_ucsi', 'src/qcom_battmgr_mipps.c'), ('mic_hw', 'src/qcom_mic_hw.c'),
                  ('mic_playback_concurrency',), ('spk_eq',), ('spk_vol_and_altmode', 'src/qcom_battmgr_mipps.c')],
    'QcomPower': [('qcompower_rate',), ('shengkeys_hall',), ('shengkeys_fpc_wake',), ('sheng_key_chords',),
                  ('shengkeys_timer',), ('sheng_torch',)],
    'QcomWcn7850': [('bt_rx_policy',)],
    'QcomUsb': [('usb_orient_policy',), ('usb_recovery_policy',)],
    'QcomSensors': [('fastrpc_listener',), ('qsh_als', 'src/qcom_adsp/QcomQrtr.c'), ('sensor_fastrpc',)],
    'QcomIris': [('win_iris_mft', '-Ikmd', '-Imft', '-Iinclude')],
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('cc', nargs='?', default='clang')
    parser.add_argument('--sanitize', action='store_true')
    args = parser.parse_args()
    flags = ['-O1', '-g', '-Isrc']
    if args.sanitize:
        flags += ['-fsanitize=address,undefined', '-fno-sanitize-recover=all']
    contract = 'src/WinShengFpcWakeIpc.h'
    if (ROOT / 'drivers/FpcFingerprint' / contract).read_bytes() != (ROOT / 'drivers/QcomPower' / contract).read_bytes():
        raise ValueError('Fingerprint and keys wake contracts differ')
    count = 0
    with tempfile.TemporaryDirectory() as work:
        for driver, tests in CASES.items():
            source = ROOT / 'drivers' / driver
            for name, *extra in tests:
                test = source / 'tests' / f'test_{name}_host.c'
                if name == 'sheng_key_chords':
                    test = source / 'tests/test_sheng_key_chords.c'
                if name == 'sensor_fastrpc':
                    test = ROOT / 'tests/test_sensor_fastrpc.c'
                exe = Path(work) / f'{name}.exe'
                print(f'Checking {driver}/{name}', flush=True)
                subprocess.run([args.cc, *flags, test, *extra, '-o', exe, '-lm'], cwd=source, check=True)
                subprocess.run([exe], cwd=work, check=True, timeout=60)
                count += 1
    print(f'Passed {count} driver host tests across {len(CASES)} modules')


if __name__ == '__main__':
    main()
