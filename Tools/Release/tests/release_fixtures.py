"""Run the real editor publisher against an in-memory bucket and write its test manifests."""
import hashlib
import io
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import publish


class StorageError(Exception):
    def __init__(self, code):
        self.response = {"Error": {"Code": code}}


class Bucket(dict):
    class exceptions:
        ClientError = StorageError

    def get_object(self, Bucket, Key):
        if Key not in self:
            raise StorageError("NoSuchKey")
        return {"Body": io.BytesIO(self[Key]), "ETag": hashlib.sha256(self[Key]).hexdigest()}

    def head_object(self, Bucket, Key):
        if Key not in self:
            raise StorageError("404")
        return {"ContentLength": len(self[Key])}

    def upload_file(self, path, bucket, key, ExtraArgs):
        self[key] = Path(path).read_bytes()

    def put_object(self, Bucket, Key, Body, **kwargs):
        if Key == "windows/latest.json":
            if Key in self:
                assert kwargs["IfMatch"] == self.get_object(Bucket, Key)["ETag"]
            else:
                assert kwargs["IfNoneMatch"] == "*"
        self[Key] = Body


def generate(output):
    output.mkdir(parents=True, exist_ok=True)
    bucket = Bucket()
    key = "windows/latest.json"
    git = lambda *args: subprocess.check_output(["git", *args], encoding="utf-8").strip()
    cwd = Path.cwd()
    with tempfile.TemporaryDirectory() as tmp:
        try:
            os.chdir(tmp)
            git("init", "-q", "-b", "master")
            git("config", "user.name", "Fixture")
            git("config", "user.email", "test@example.invalid")
            player = Path("player")
            player.mkdir()
            (player / "AffdataEdit.exe").write_bytes(b"test-player")
            with patch.object(publish, "check_preview_bundle"):
                for index, name in enumerate(("legacy", "old-tiered", "minor", "major", "after", "lightweight", "whitespace"), 1):
                    git("-c", "commit.gpgsign=false", "commit", "--allow-empty", "-qm", name)
                    sha = git("rev-parse", "HEAD")
                    (player / "build-version.txt").write_text(sha, encoding="ascii")
                    reason = "修复谱面保存\n\n保留 <b>原文</b> 和 \\n。"
                    if name in ("major", "whitespace"):
                        message = "  " + reason + "  \n" if name == "major" else "  \n\t\n"
                        Path("annotation.txt").write_bytes(message.encode("utf-8"))
                        git("-c", "tag.gpgSign=false", "tag", "-a", "important-" + name,
                            "--cleanup=verbatim", "-F", "annotation.txt", sha)
                    elif name == "lightweight":
                        git("tag", "--no-sign", "important-lightweight", sha)
                    if name in ("legacy", "old-tiered"):
                        metadata = {"versionSequence": index, "minimumSupportedSequence": index} if name == "old-tiered" else {}
                        bucket[key] = json.dumps({"schema": 1, "version": sha, **metadata, "files": []}).encode()
                    else:
                        for attempt in range(2):  # same release can be retried
                            publish.publish(bucket, "local", "windows", player, "AffdataEdit.exe", sha)
                            manifest = json.loads(bucket[key])
                            assert manifest["versionSequence"] == index
                            assert manifest["minimumSupportedSequence"] == 0
                            assert manifest["important"] is (name in ("major", "lightweight", "whitespace"))
                            assert manifest["reason"] == (reason if name == "major" else "")
                            build = json.loads((player / "build-release.json").read_bytes())
                            assert build == {"version": sha, "versionSequence": index}
                            assert bucket[f"windows/releases/{sha}.json"] == bucket[key]
                    (output / (name + ".json")).write_bytes(bucket[key])
                before = bucket[key]
                git("checkout", "-q", "HEAD~1")
                sha = git("rev-parse", "HEAD")
                (player / "build-version.txt").write_text(sha, encoding="ascii")
                try:
                    publish.publish(bucket, "local", "windows", player, "AffdataEdit.exe", sha)
                except ValueError:
                    assert bucket[key] == before
                else:
                    raise AssertionError("Stale release accepted")
        finally:
            os.chdir(cwd)
    print("Verified legacy, old floor, minor, annotated major, successor minor, lightweight and blank tags, retries and stale release.")


if __name__ == "__main__":
    generate(Path(sys.argv[1]).resolve())
