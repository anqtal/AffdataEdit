"""Publish immutable, hash-addressed files, then switch latest.json.

Usage: publish.py <prefix> <root> <required path>
  publish.py windows Build/Windows AffdataEdit.exe
  publish.py macos Build/macOS AffdataEdit.app/Contents/MacOS/AffdataEdit
  publish.py updater/windows <dir> AffdataEdit-Updater.exe
"""
import hashlib
import json
import os
import re
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from urllib.parse import urlparse

from preview_bundle import check_preview_bundle
from release_policy import release_fields
from portable_paths import portable_path


def main():
    import boto3
    from botocore.config import Config

    prefix, root, required = sys.argv[1].strip("/"), Path(sys.argv[2]), sys.argv[3]
    base = os.environ["R2_PUBLIC_URL"].rstrip("/")
    if urlparse(base).scheme != "https":
        raise ValueError("R2_PUBLIC_URL must be an HTTPS public bucket URL")
    bucket = os.environ["R2_BUCKET"]
    client = boto3.client(
        "s3", endpoint_url=f'https://{os.environ["R2_ACCOUNT_ID"]}.r2.cloudflarestorage.com',
        region_name="auto",
        config=Config(max_pool_connections=16),
    )
    sha = os.environ["GITHUB_SHA"]
    count = publish(client, bucket, prefix, root, required, sha)
    print(f"Published {count} files: {base}/{prefix}/latest.json")
    obsolete = obsolete_keys(client, bucket, prefix, sha)
    for start in range(0, len(obsolete), 1000):
        batch = [{"Key": key} for key in obsolete[start:start + 1000]]
        result = client.delete_objects(Bucket=bucket, Delete={"Objects": batch, "Quiet": True})
        if result.get("Errors"):
            raise RuntimeError(f"Could not delete obsolete {prefix} files: {result['Errors']}")
    print(f"Removed {len(obsolete)} obsolete objects from {prefix}")


def obsolete_keys(client, bucket, prefix, sha):
    # The release workflow serializes publishers; the two platforms own distinct prefixes.
    if prefix not in ("windows", "macos", "updater/windows", "updater/macos"):
        raise ValueError(f"Unknown release prefix: {prefix}")
    with client.get_object(Bucket=bucket, Key=f"{prefix}/latest.json")["Body"] as stream:
        latest = json.load(stream)
    if latest["schema"] != 1 or latest["version"] != sha or not latest["files"]:
        raise ValueError(f"Cannot clean {prefix}: latest manifest does not match the release")

    required = {f"{prefix}/objects/{entry['sha256']}": entry["size"] for entry in latest["files"]}
    release_key = f"{prefix}/releases/{sha}.json"
    obsolete = []
    pages = client.get_paginator("list_objects_v2").paginate(Bucket=bucket, Prefix=f"{prefix}/")
    for page in pages:
        for item in page.get("Contents", []):
            key = item["Key"]
            if key in required:
                if item["Size"] != required.pop(key):
                    raise ValueError(f"Unexpected object size: {key}")
            elif key != release_key and re.fullmatch(
                r"objects/[0-9a-f]{64}|releases/[0-9a-f]{40}\.json", key[len(prefix) + 1:]
            ):
                obsolete.append(key)
    if required:
        raise ValueError(f"Cannot clean {prefix}: {len(required)} latest objects are missing")
    return obsolete


def publish(client, bucket, prefix, root, required, sha):
    latest_key = f"{prefix}/latest.json"
    fields = {}
    precondition = {}
    if prefix in ("windows", "macos"):
        try:
            previous = client.get_object(Bucket=bucket, Key=latest_key)
        except client.exceptions.ClientError as error:
            if error.response["Error"]["Code"] not in ("404", "NoSuchKey", "NotFound"):
                raise
            old = None
            precondition = {"IfNoneMatch": "*"}
        else:
            with previous["Body"] as stream:
                old = json.load(stream)
            precondition = {"IfMatch": previous["ETag"]}
        fields = release_fields(sha, old)
        if (root / "build-version.txt").read_text(encoding="utf-8").strip() != sha:
            raise ValueError("Build SHA differs from release")
        (root / "build-release.json").write_text(json.dumps({
            "version": sha, "versionSequence": fields["versionSequence"],
        }), encoding="utf-8")
    entries = []
    seen = set()
    for path in sorted(root.rglob("*")):
        relative = path.relative_to(root).as_posix()
        # Runtime data belongs to the installation and must never be shipped as an update.
        root_name = relative.split("/", 1)[0].lower()
        if prefix in ("windows", "macos") and portable_path(relative):
            raise ValueError("Portable-only path in public build: " + relative)
        if prefix == "windows" and relative.lower() == "affdataedit-updater.exe":
            continue  # distributed via updater/windows
        if root_name in ("charts", "update-state") or root_name.startswith(("settings.json", "account.json")):
            continue
        # Burst writes debug information beside the player that is not shipped.
        if "_DoNotShip" in relative or not path.is_file():
            continue
        if path.is_symlink() or relative.lower() in seen:
            raise ValueError(f"Unsupported or duplicate path: {relative}")
        seen.add(relative.lower())
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        entry = {"path": relative, "sha256": digest, "size": path.stat().st_size}
        # macOS programs and libraries keep their execute permission.
        if prefix.endswith("macos") and path.stat().st_mode & 0o111:
            entry["executable"] = True
        entries.append(entry)

    check_preview_bundle(prefix, root, entries)

    def ensure_object(entry):
        key = f"{prefix}/objects/{entry['sha256']}"
        try:
            existing = client.head_object(Bucket=bucket, Key=key)
            if existing["ContentLength"] != entry["size"]:
                raise ValueError(f"Unexpected object size: {key}")
        except client.exceptions.ClientError as error:
            if error.response["Error"]["Code"] not in ("404", "NoSuchKey", "NotFound"):
                raise
            client.upload_file(str(root / entry["path"]), bucket, key, ExtraArgs={
                "CacheControl": "public, max-age=31536000, immutable",
                "ContentType": "application/octet-stream",
            })

    # Most objects already exist, so the time is network round trips: check and upload
    # concurrently. Any failure propagates before the manifest is written.
    with ThreadPoolExecutor(max_workers=16) as executor:
        for _ in executor.map(ensure_object, entries):
            pass
    if required.lower() not in seen:
        raise ValueError(f"{required} missing from {root}")
    manifest = json.dumps({
        "schema": 1, "version": sha, **fields, "files": entries,
    }, ensure_ascii=False, indent=2).encode("utf-8")
    # Publish the pointer last: clients always see one complete build.
    for key in (f"{prefix}/releases/{sha}.json", latest_key):
        client.put_object(Bucket=bucket, Key=key, Body=manifest,
                          ContentType="application/json", CacheControl="no-store",
                          **(precondition if key == latest_key else {}))
    return len(entries)


if __name__ == "__main__":
    main()
