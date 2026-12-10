"""Assemble and verify a Windows ZIP, retaining the privately bundled portable assets."""
import argparse
import hashlib
from pathlib import Path
from tempfile import NamedTemporaryFile
from zipfile import ZIP_DEFLATED, ZipFile

from portable_paths import portable_asset, portable_path


# SHA-256 of sorted path + uncompressed content hash for the 286 appearance assets.
BASELINE = "0e389577e6242a5f5b983c2c7ae6f24904c31330eea6b3c4409641841c239cd8"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--assets-from", required=True, type=Path, help="Verified 20261208-optional portable ZIP")
    args = parser.parse_args()
    runtime = {p.relative_to(args.player).as_posix(): p for p in args.player.rglob("*") if p.is_file()}
    required = {"AffdataEdit.exe", "AffdataEdit-Updater.exe", "AffdataEdit_Data/Managed/Arcade.dll", "updater-config.json",
                "build-version.txt", "build-release.json"}
    if not required <= runtime.keys() or any(portable_path(n) for n in runtime) or any(n.split("/")[0].lower() in {"update-state", "cache", "charts"}
            or n.lower().startswith(("settings.json", "account.json")) or "dontship" in n.lower() for n in runtime):
        raise ValueError("Expected a clean build output with its release metadata")
    if args.output.exists():
        raise FileExistsError(args.output)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(dir=args.output.parent, delete=False, suffix=".tmp") as tmp:
        staging = Path(tmp.name)
    expected = {}
    try:
        with ZipFile(staging, "w", ZIP_DEFLATED, compresslevel=5) as target, ZipFile(args.assets_from) as baseline:
            def add(name, data):
                if name in expected:
                    raise ValueError(f"Duplicate member: {name}")
                expected[name] = hashlib.sha256(data).digest()
                target.writestr(name, data)

            for name, path in sorted(runtime.items()):
                add(name, path.read_bytes())
            extras = sorted(n for n in baseline.namelist() if portable_asset(n))
            manifest = []
            for name in extras:
                data = baseline.read(name)
                manifest.append(name + " " + hashlib.sha256(data).hexdigest())
                add(name, data)
            if len(extras) != 286 or hashlib.sha256("\n".join(manifest).encode()).hexdigest() != BASELINE:
                raise ValueError("Portable resources do not match the verified 20261208-optional baseline")
            add("portable.flag", b"")
        with ZipFile(staging) as result:
            if len(result.infolist()) != len(expected):
                raise ValueError("ZIP member count mismatch")
            for name, digest in expected.items():
                if hashlib.sha256(result.read(name)).digest() != digest:
                    raise ValueError(f"ZIP verification failed: {name}")
        staging.rename(args.output)
        print(f"Verified {len(expected)} files in {args.output}")
    finally:
        staging.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
