"""Exercise the published fixture chain in an isolated extraction of a Windows player."""
import argparse
import base64
import time
import json
import os
import shutil
import sys
from isolated_desktop import active_thread_desktop, run as isolated_run
import subprocess
from pathlib import Path
from zipfile import ZipFile


def instrument(app, cecil, distribution=False):
    (app / ".tiered-test-copy").touch()
    data = app / "AffdataEdit_Data"
    script = Path(__file__).with_name("Prepare-UpdateProbe.ps1")
    subprocess.run(["pwsh", "-NoProfile", "-File", script, "-Player", app, "-CecilPath", cecil, *(["-Distribution"] if distribution else [])], check=True)
    index = data / "ScriptingAssemblies.json"
    content = json.loads(index.read_bytes())
    content["types"].append(content["types"][content["names"].index("Arcade.dll")])
    content["names"].append("UpdateWindowProbe.dll")
    index.write_text(json.dumps(content))
    hooks = data / "RuntimeInitializeOnLoads.json"
    content = json.loads(hooks.read_bytes())
    content["root"].append(dict(assemblyName="UpdateWindowProbe", nameSpace="", className="DistributionProbe" if distribution else "UpdateWindowProbe",
                                methodName="Begin", loadTypes=1, isUnityClass=False))
    hooks.write_text(json.dumps(content))


def run(args):
    app = args.work.resolve()
    app.mkdir(parents=True, exist_ok=False)
    if args.archive.is_dir():
        shutil.copytree(args.archive, app, dirs_exist_ok=True)
    else:
        with ZipFile(args.archive) as archive:
            archive.extractall(app)
    (app / ".tiered-test-copy").touch()
    data = app / "AffdataEdit_Data"
    original = json.loads((app / "build-release.json").read_bytes())
    assert original["version"] == (app / "build-version.txt").read_text().strip()
    assert original["versionSequence"] > 0
    assert json.loads((app / "updater-config.json").read_bytes())["manifestUrl"].endswith("/windows/latest.json")
    (app / "updater-config.json").write_text('{"manifestUrl":"https://127.0.0.1:1/windows/latest.json"}')
    instrument(app, args.cecil)
    manifests = {p.stem: json.loads(p.read_bytes()) for p in args.fixtures.glob("*.json")}
    fixture = app / "fixture.json"
    build = app / "build-release.json"
    version = app / "build-version.txt"
    version.write_text(manifests["legacy"]["version"])
    build.unlink()  # pre-sequence installation
    si = subprocess.STARTUPINFO()
    si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    si.wShowWindow = 0

    witness = app / "updater-started"

    def launch(case, remote, choice, reason=""):
        if remote is None:
            fixture.unlink(missing_ok=True)
        else:
            fixture.write_text(json.dumps(remote), encoding="utf-8")
        log = app / (case + ".log")
        result = subprocess.run([app / "AffdataEdit.exe", "-force-d3d11", "-screen-fullscreen", "0", "-screen-width", "960",
                                 "-screen-height", "600", "-logFile", log], cwd=app,
                                env={**os.environ, "AE_TEST_CHOICE": choice, "AE_TEST_REASON": reason},
                                startupinfo=si, timeout=70)
        output = log.read_text(encoding="utf-8", errors="replace")
        markers = [line for line in output.splitlines() if line.startswith("AE_TEST_")]
        expected = []
        if choice != "current":
            expected.append("AE_TEST_BUTTONS " + ("重试|继续使用" if choice == "offline" else "立即更新|暂不更新"))
        if choice not in ("current", "offline"):
            title = "发现新版本" if choice == "minor" else "发现新版本 | 重要更新"
            encoded = base64.b64encode(reason.encode("utf-8")).decode("ascii")
            expected.append(f"AE_TEST_PROMPT {title}|{encoded}|" + ("shown" if reason else "collapsed"))
        if choice != "install":
            expected.append("AE_TEST_EDITOR " + str(not args.portable))
            assert not witness.exists(), ("updater ran after skipping", log)
        else:
            for _ in range(40):
                if witness.is_file():
                    break
                time.sleep(.05)
            assert witness.is_file(), ("updater did not start", log)
        assert result.returncode == 0 and markers == expected, (log, result.returncode, markers, expected)
        print(app.name, case, choice, flush=True)

    major = manifests["major"]
    launch("minor", manifests["minor"], "minor")
    launch("annotated-major", major, "major", major["reason"])
    launch("lightweight-major", manifests["lightweight"], "major")
    launch("blank-annotation-major", manifests["whitespace"], "major")
    launch("first-offline", None, "offline")
    state = app / "update-state"
    state.mkdir()
    (state / "999999.floor").touch()
    (state / (version.read_text() + ".sequence")).write_text("1")
    cached = {p.name: p.read_bytes() for p in state.iterdir()}
    launch("offline-with-old-floor", None, "offline")
    launch("cached-floor-old-manifest", manifests["old-tiered"], "minor")
    launch("sha-only-old-manifest", {**manifests["legacy"], "version": major["version"]}, "minor")
    launch("cached-floor-current", manifests["legacy"], "current")
    launch("minor-after-missed-major", manifests["after"], "major", major["reason"])
    launch("minor-stray-reason", {**manifests["minor"], "reason": "隐藏"}, "minor")
    launch("reason-missing", {k: v for k, v in major.items() if k != "reason"}, "major")
    launch("reason-raw-whitespace", {**major, "reason": " \t\n　"}, "major")
    lines = "\n".join("更新说明 " + str(n) for n in range(1, 21))
    launch("long-scrollable-reason", {**major, "reason": "\n " + lines + "\n"}, "major", lines)
    version.write_text(major["version"])
    build.write_text(json.dumps({k: major[k] for k in ("version", "versionSequence")}))
    launch("installed-major-current", major, "current")
    launch("minor-after-installed-major", manifests["after"], "minor")
    launch("older-remote", manifests["minor"], "current")
    assert cached == {p.name: p.read_bytes() for p in state.iterdir()}
    launch("start-updater", manifests["lightweight"], "install")
    if args.portable:
        pref = json.loads((app / "settings.json").read_bytes())
        assert pref["hotkeyPresets"]["Preset"] == "New" and pref["sound"] == {"Chart": .7, "Effect": .7, "Guide": 0}
        general = pref["general"]
        assert (not general["ShowSpectrum"] and general["SpectrumOpacity"] == .55 and not general["PlaybackSync"]
                and general["AutoOutputLatency"] and general["GlobalAudioOffset"] == 0 and general["DisplayDelay"] == 0)
        assert pref.get("windowsAudioOutput", 0) == 0 and pref.get("windowsAudioBufferMs", 30) == 30
        appearance = data / "StreamingAssets/Appearance"
        assert len(list((app / "Background").iterdir())) == 161
        assert len(list((appearance / "Diamonds").glob("*.png"))) == 122
        assert len(json.loads((appearance / "Themes.json").read_bytes())) == 154


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("archive", "fixtures", "work", "cecil"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--portable", action="store_true")
    if not active_thread_desktop().startswith("AE-verify-"):
        sys.exit(isolated_run([sys.executable, "-B", "-X", "utf8", *sys.argv]))
    run(parser.parse_args())
