"""Sign a single staged driver after compilation and hardware-free tests."""
import argparse
import base64
import os
from pathlib import Path
import shutil
import tempfile

from scripts import verify_release_package as verify
from scripts.release_signing import Signer


def sign_driver(name: str, package: Path, output: Path):
    cert = os.environ.pop("CERT_B64", "")
    key = os.environ.pop("KEY_B64", "")
    if not cert or not key:
        raise ValueError("Both V2 signing secrets are required")
    if {p.name for p in package.iterdir()} != {name + ".inf", name + ".sys"}:
        raise ValueError("Unexpected driver package contents")
    src = package / (name + ".sys")
    image, err = verify.parse_pe_image(src)
    if err or image["machine"] != verify.IMAGE_FILE_MACHINE_ARM64:
        raise ValueError(f"{src}: {err or 'expected ARM64'}")
    with tempfile.TemporaryDirectory() as tmp:
        directory = Path(tmp)
        for suffix, value in (("pem", cert), ("key", key)):
            path = directory / ("winsheng_test." + suffix)
            path.write_bytes(base64.b64decode("".join(value.split()), validate=True))
        signer = Signer(directory)
        output.mkdir(parents=True, exist_ok=False)
        shutil.copyfile(package / (name + ".inf"), output / (name + ".inf"))
        signer.sign(src, output / src.name)
        verify.verify_signed_pe(output / src.name, signer.der, verify.CANONICAL_TEST_CERT_SHA256)
        signer.catalog(output)
        err = verify.verify_pkcs7_catalog(output / (name + ".cat"), verify.CANONICAL_TEST_CERT_SHA256)
        if err:
            raise ValueError(f"{name}: {err}")
        print(f"Verified {name} with certificate SHA-256 {signer.sha256}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("name", choices=("SM8550Perf", "QcomAudio", "QcomPower"))
    args = parser.parse_args()
    work = Path(os.environ["RUNNER_TEMP"])
    sign_driver(args.name, work / "modular" / "drivers" / args.name, work / (args.name.lower() + "-dev"))
