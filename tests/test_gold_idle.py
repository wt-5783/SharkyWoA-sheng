"""Validate the opt-in 12 GiB LPI experiment without touching a device."""
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import yaml

ROOT = Path(__file__).resolve().parents[1]
with patch.object(sys, 'path', [str(ROOT / '.github/scripts'), *sys.path]):
    import component_build
    import gold_idle as idle


class IdleTest(unittest.TestCase):
    acpi = idle.UEFI / 'AcpiTables'
    dtb = (idle.UEFI / 'Resources/sheng.dtb').read_bytes()

    def test_only_gold_can_collapse(self):
        result = idle.tables(self.acpi, self.dtb)
        for name, raw in result.items():
            self.assertEqual(len(raw), (self.acpi / name).stat().st_size)
            self.assertEqual(sum(raw) % 256, 0)
        original = (self.acpi / idle.DSDT).read_bytes()
        new = result[idle.DSDT]
        expected = bytearray(original)
        expected[9] = new[9]
        pos = 0
        for cpu in range(8):
            pos = original.index(b'NCC.C4\0', pos+1)
            if 3 <= cpu <= 6:
                offset = pos - 79
                expected[offset+4:offset+15] = bytes.fromhex('0b c8 1f 0b 6c 07 01 01 00 0a 00')
                expected[offset+22:offset+34] = bytes.fromhex('7f 20 00 03 04 00 00 40 00 00 00 00')
        self.assertEqual(new, expected)
        expected = bytearray((self.acpi / idle.GTDT).read_bytes())
        expected[9] = result[idle.GTDT][9]
        for offset in (52, 60, 68, 76):
            self.assertEqual(struct.unpack_from('<I', expected, offset)[0], 4)
            expected[offset] = 0
        self.assertEqual(result[idle.GTDT], expected)

    def test_reject_mismatched_tables_and_dtb(self):
        with tempfile.TemporaryDirectory() as tmp:
            tmp = Path(tmp)
            for name in (idle.DSDT, idle.GTDT, 'FACP.aml'):
                shutil.copyfile(self.acpi / name, tmp / name)
            with self.assertRaises(ValueError):
                idle.tables(tmp, self.dtb.replace(bytes.fromhex('40000004'), bytes.fromhex('40000005')))
            for name in (idle.DSDT, idle.GTDT, 'FACP.aml'):
                (tmp / name).write_bytes(b'invalid')
                with self.assertRaises(ValueError):
                    idle.tables(tmp, self.dtb)
                shutil.copyfile(self.acpi / name, tmp / name)

    def test_manual_only(self):
        flow = yaml.safe_load((ROOT / '.github/workflows/uefi-dev.yml').read_text(encoding='utf-8'))
        self.assertIs(flow[True]['workflow_dispatch']['inputs']['gold_idle_12gb']['default'], False)
        regular = component_build.recipe('uefi')[2][-1][1]
        trial = idle.trial_recipe(regular)
        self.assertNotIn('gold_idle', regular)
        self.assertNotIn('SHENG_16GB_MEMORY_MAP', trial)
        self.assertNotIn('SHENG_FASTBOOT_TEST_BUILD', trial)
        self.assertLess(trial.index('SHENG_12GB_MEMORY_MAP'), trial.index('"$trial" prepare'))
        self.assertIn('"$trial" verify', trial)
        self.assertIn(idle.IMAGE, trial)
        self.assertIn(idle.FD, trial)
        with self.assertRaises(ValueError):
            idle.trial_recipe(regular.replace('FD_12GB', 'DIFFERENT_FD'))
        if shutil.which('bash'):
            subprocess.run(['bash', '-n'], input=trial, text=True, check=True)
