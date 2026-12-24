"""Replay the sheng EPSS driver with mock MMIO. No system device is opened."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
import shutil
from scripts.patch_sm8550perf_turbo import stage_perf

ROOT = Path(__file__).resolve().parents[1]
PERF = ROOT / 'drivers/SM8550Perf'


class TestEpss(unittest.TestCase):
    def test_vote_recovery(self):
        self.replay(False)

    def test_diagnostics(self):
        self.replay(True)

    def test_protect_original(self):
        with self.assertRaises(ValueError):
            stage_perf(PERF, PERF)

    def replay(self, diagnostics):
        with tempfile.TemporaryDirectory() as tmp:
            tmp = Path(tmp)
            staged = stage_perf(PERF, tmp/'src-trial', diagnostics)
            drv = (staged/'src/SM8550Perf.c').read_text(encoding='utf-8')
            self.assertNotIn('best_non_turbo', drv)
            self.assertIn('best_requestable', drv)
            self.assertNotIn('if (d > 0 && (((row >> 16) & 7U) == 1U)) continue;', drv)
            self.assertEqual('EPSS_REG_INTR_STATUS' in drv, diagnostics)
            expected_version = '2.3.12.0' if diagnostics else '2.3.11.0'
            self.assertIn('[SM8550Perf] v' + expected_version, drv)
            for header in ('sm8550_thermal_policy.h', 'sm8550_thermal_nt.h'):
                self.assertEqual((PERF/'src'/header).read_bytes(), (staged/'src'/header).read_bytes())
            for op in ('SET_THERMAL_PROFILE', 'GET_THERMAL_PROFILE'):
                self.assertIn('code == IOCTL_PERF_' + op, drv)
            self.assertIn(',' + expected_version, (staged/'SM8550Perf.inf').read_text(encoding='utf-8'))
            self.assertNotIn('mmio_write32(ext->epss_va[d], EPSS_REG_INTR', drv)
            if diagnostics:
                ioctl = drv[drv.index('} else if (code == IOCTL_PERF_SAMPLE_IRQ)'):drv.index('} else if (code == IOCTL_PERF_GET_SLEEP_STATS')]
                self.assertNotIn('mmio_', ioctl)
                self.assertIn('out_len < sizeof(EPSS_DETAILS)', ioctl)
                self.assertIn('if (in_len || out_len)', ioctl)
                self.assertIn('BOOLEAN capture = epss_take_sample(ext);', drv)
            def part(a, b):
                start = drv.index(a)
                return drv[start:drv.index(b, start)]
            code = (ROOT/'tests/epss_host.c').read_text(encoding='utf-8')
            code = code.replace('/* TYPES */', part('/* Read-only, fixed-size', '#define SYS_INFO_PROC_PERF'))
            fragment = part('static inline ULONG epss_lut_khz', 'static void read_rpmh_rec') + part(
                'static void discover_epss_luts', 'static BOOLEAN read_tsens_sensor_mc') + part(
                'static void write_epss_locked', 'static void vote_l3_from_clusters') + part(
                'static ULONG compute_domain_max_idx', 'static void apply_epss_pct')
            c = tmp/'replay.c'
            c.write_text(code.replace('/* DRV */', fragment), encoding='utf-8')
            exe = tmp/('replay.exe' if os.name=='nt' else 'replay')
            cc = os.getenv('EPSS_CC') or shutil.which('clang-18') or 'clang'
            subprocess.run([cc, '-O2', '-Wall', '-Wextra', '-Werror', '-I', staged/'src', c, '-o', exe], check=True)
            subprocess.run([exe], check=True)


if __name__=='__main__':
    unittest.main()
