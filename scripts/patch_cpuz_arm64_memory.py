"""Create a local CPU-Z ARM64 1.06 copy that displays WDDM memory MHz directly."""
import argparse
import hashlib
from pathlib import Path


ORIGINAL_SHA256 = 'd29d82e5df4af962e5f2b266d822818a44a1157809c8fc63ef5e5cade3cf616b'
CORRECTED_SHA256 = 'bc74ebc6eadca255a5023ac0dae876d4fbb883007c5dbecdb6e59e70039e22cd'
# File offset in the exact build above. Only the Graphics memory multiplier
# uses this immediate. Keep the Hz-to-MHz conversion and other clocks intact.
OFFSET = 0x1EC28 - 0x1000 + 0x400
OLD = bytes.fromhex('05 10 28 1e')  # fmov s5, #0.125
NEW = bytes.fromhex('05 10 2e 1e')  # fmov s5, #1.0


def create_copy(source: Path) -> Path:
    original = source.read_bytes()
    if hashlib.sha256(original).hexdigest() != ORIGINAL_SHA256:
        raise ValueError('Expected the supported original CPU-Z ARM64 1.06 build (SHA-256 mismatch)')
    if original[OFFSET:OFFSET + len(OLD)] != OLD:
        raise ValueError('Unexpected Graphics memory multiplier')
    corrected = original[:OFFSET] + NEW + original[OFFSET + len(OLD):]
    if hashlib.sha256(corrected).hexdigest() != CORRECTED_SHA256:
        raise ValueError('Unexpected result, no file written')
    output = source.with_name('cpuz_arm64_sheng.exe')
    with output.open('xb') as stream:
        stream.write(corrected)
    return output


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, epilog=(
        'The copy loses the original digital signature. The original is preserved.'))
    parser.add_argument('source', type=Path, help='Path to the original cpuz_arm64.exe')
    args = parser.parse_args()
    try:
        output = create_copy(args.source)
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
    print(f'Created {output} (local copy, original signature invalid).')


if __name__ == '__main__':
    main()
