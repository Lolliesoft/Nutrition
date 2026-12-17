"""Recompress code in an unsigned release APK, then align and verify the payload."""

import argparse
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile


def compact(source, output, seven_zip, zipalign, native=False):
    if output.exists():
        raise FileExistsError(f"Choose a new output path. {output} exists.")
    with tempfile.TemporaryDirectory(dir=output.parent) as scratch, ZipFile(source) as apk:
        root = Path(scratch)
        names = apk.namelist()
        if len(set(names)) != len(names) or any(re.fullmatch(r"META-INF/.*\.(RSA|DSA|EC|SF)", n, re.I) for n in names):
            raise ValueError("Use the original unsigned APK with no duplicate entries.")
        if "META-INF/NOTICE.txt" not in names or "assets/third-party-notices.txt" not in names:
            raise ValueError("Missing CalorieContext dependency notices. Rebuild from clean Release outputs.")
        entries = [name for name in names if re.fullmatch(r"classes[0-9]*\.dex", name)
                   and apk.getinfo(name).compress_type == ZIP_DEFLATED]
        if not entries:
            raise ValueError("No compressed DEX files found.")
        if native:
            # Only touch large, already deflated libraries. Stored libraries must stay
            # directly mappable and keep their page alignment.
            entries.extend(info.filename for info in apk.infolist()
                           if info.compress_type == ZIP_DEFLATED and info.compress_size >= 512 * 1024
                           and re.fullmatch(r"lib/(?:arm64-v8a|x86_64)/lib[\w.-]+\.so", info.filename))
        for name in entries:
            (root / name).parent.mkdir(parents=True, exist_ok=True)
            (root / name).write_bytes(apk.read(name))
        package = root / "compact.zip"
        aligned = root / "aligned.apk"
        shutil.copyfile(source, package)
        subprocess.run([seven_zip, "u", "-tzip", "-mm=Deflate", "-mx=9", "-mmt=2",
                        "-up1q1r2x2y2z2w2", package, *entries], cwd=root, check=True)
        subprocess.run([zipalign, "-P", "16", "4", package, aligned], check=True)
        subprocess.run([zipalign, "-c", "-P", "16", "4", aligned], check=True)
        with ZipFile(aligned) as check:
            if sorted(names) != sorted(check.namelist()):
                raise ValueError("APK entries changed.")
            for name in names:
                if (apk.getinfo(name).compress_type != check.getinfo(name).compress_type
                        or apk.read(name) != check.read(name)):
                    raise ValueError(f"APK payload changed for {name}.")
        print(f"Verified {len(names)} entries. Unsigned size {aligned.stat().st_size:,} bytes.")
        with output.open("xb") as target, aligned.open("rb") as stream:
            shutil.copyfileobj(stream, target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Unsigned .apk from the release build")
    parser.add_argument("output", type=Path, help="New unsigned .apk for signing")
    parser.add_argument("--seven-zip", default="7z", help="7-Zip executable")
    parser.add_argument("--zipalign", default="zipalign", help="Android build-tools zipalign executable")
    parser.add_argument("--native", action="store_true", help="Also recompress large deflated native libraries")
    args = parser.parse_args()
    compact(args.source, args.output, args.seven_zip, args.zipalign, args.native)
