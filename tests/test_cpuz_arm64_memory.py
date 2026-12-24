"""Test the display correction with synthetic data, without shipping CPU-Z."""
import hashlib
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from scripts import patch_cpuz_arm64_memory as clock


class CpuZMemoryTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.source = Path(temp.name) / 'cpuz_arm64.exe'
        self.output = self.source.with_name('cpuz_arm64_sheng.exe')
        self.original = bytes(0x1E028) + bytes.fromhex('0510281e') + b'tail'
        self.expected = bytes(0x1E028) + bytes.fromhex('05102e1e') + b'tail'
        self.source.write_bytes(self.original)

    def test_unrecognized_build(self):
        with self.assertRaisesRegex(ValueError, 'SHA-256 mismatch'):
            clock.create_copy(self.source)
        self.assertFalse(self.output.exists())
        self.assertEqual(self.source.read_bytes(), self.original)

    def test_output_hash_checked_before_write(self):
        with patch.object(clock, 'ORIGINAL_SHA256', hashlib.sha256(self.original).hexdigest()):
            with self.assertRaisesRegex(ValueError, 'Unexpected result'):
                clock.create_copy(self.source)
        self.assertFalse(self.output.exists())

    def test_only_display_multiplier_changes_and_no_overwrite(self):
        with patch.multiple(clock, ORIGINAL_SHA256=hashlib.sha256(self.original).hexdigest(),
                            CORRECTED_SHA256=hashlib.sha256(self.expected).hexdigest()):
            self.assertEqual(clock.create_copy(self.source), self.output)
            self.assertEqual(self.output.read_bytes(), self.expected)
            self.assertEqual(self.source.read_bytes(), self.original)
            with self.assertRaises(FileExistsError):
                clock.create_copy(self.source)
