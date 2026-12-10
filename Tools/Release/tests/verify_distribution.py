"""Local integration checks for the single Windows player. Run from the project root."""
import argparse
import ctypes as ct
from ctypes import wintypes as wt
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import shutil
import ssl
import subprocess
import sys
import threading
import time
import traceback
import wave
from zipfile import ZipFile

from isolated_desktop import active_thread_desktop, run as isolated_run
from release_fixtures import Bucket
import publish
from portable_paths import portable_path
from verify_windows_updates import instrument


def settings(app):
    return json.loads((app / "settings.json").read_bytes())


def config(app, url):
    (app / "updater-config.json").write_text(json.dumps({"manifestUrl": url}), encoding="utf-8")


def desktop_player(exe):
    user, kernel = ct.windll.user32, ct.windll.kernel32
    user.GetThreadDesktop.restype = kernel.OpenProcess.restype = wt.HANDLE
    name = ct.create_unicode_buffer(32768)
    matches = []
    @ct.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def visit(hwnd, _):
        pid = wt.DWORD()
        user.GetWindowThreadProcessId(hwnd, ct.byref(pid))
        process = kernel.OpenProcess(0x1000, False, pid)
        if process:
            try:
                size = wt.DWORD(len(name))
                if kernel.QueryFullProcessImageNameW(wt.HANDLE(process), 0, name, ct.byref(size)) and Path(name.value) == exe:
                    kind = ct.create_unicode_buffer(256)
                    user.GetClassNameW(hwnd, kind, len(kind))
                    if kind.value == "UnityWndClass":
                        matches.append(hwnd)
            finally:
                kernel.CloseHandle(wt.HANDLE(process))
        return True
    user.EnumDesktopWindows(wt.HANDLE(user.GetThreadDesktop(kernel.GetCurrentThreadId())), visit, 0)
    return matches


def wait_for(check, timeout, label):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        result = check()
        if result:
            return result
        time.sleep(.15)
    raise AssertionError(label)


def launch(app, case, action, local):
    log = app / (case + ".log")
    proc = subprocess.run([app/"AffdataEdit.exe", "-force-d3d11", "-screen-fullscreen", "0", "-screen-width", "960",
                           "-screen-height", "600", "-logFile", log], cwd=app, timeout=60,
                          env={**os.environ,"AE_DISTRIBUTION": action, "AE_EXPECT_LOCAL": str(int(local))})
    output = log.read_text(encoding="utf-8", errors="replace")
    assert proc.returncode == 0 and "AE_FORBIDDEN_REQUEST" not in output, (log, proc.returncode)
    assert ("AE_CLICK 立即更新" if action == "install" else "AE_DISTRIBUTION_OK") in output, log
    print(case, action, local, flush=True)


def chart(app):
    root = app/"Charts/Cloud/127"
    root.mkdir(parents=True)
    for difficulty in range(4):
        (root/f"{difficulty}.aff").write_text("AudioOffset:0\n-\ntiming(0,120,4);\n")
    with wave.open(str(root/"base.wav"), "wb") as audio:
        audio.setparams((1,2,44100,0,"NONE",""))
        audio.writeframes(bytes(44100 * 4))


def prepare(app, cecil):
    config(app, "https://127.0.0.1:1/windows/latest.json")
    instrument(app, cecil, distribution=True)


def check_defaults(app, portable):
    pref = settings(app)
    assert pref["portableDefaults"] is portable
    assert pref["hotkeyPresets"]["Preset"] == ("New" if portable else "Legacy")
    assert pref["sound"] == {"Chart": .7, "Effect": .7 if portable else 0, "Guide": 0 if portable else 1}
    g = pref["general"]
    assert g["SpectrumOpacity"] == (.55 if portable else .5) and g["SpectrumTuning"]["DbCeiling"] == (-14 if portable else -20)
    if portable:
        assert not g["ShowSpectrum"] and not g["PlaybackSync"] and g["AutoOutputLatency"]
        assert pref.get("windowsAudioOutput", 0) == 0 and pref.get("windowsAudioBufferMs",30) == 30


def public_source(args, base, bucket):
    clean = args.work / "public"
    shutil.copytree(args.player, clean)
    sha = (clean/"build-version.txt").read_text().strip()
    config(clean, base + "/windows/latest.json")
    publish.publish(bucket, "fixture", "windows", clean, "AffdataEdit.exe", sha)
    updater = args.work / "updater"
    updater.mkdir()
    shutil.copy(clean/"AffdataEdit-Updater.exe", updater)
    publish.publish(bucket, "fixture", "updater/windows", updater, "AffdataEdit-Updater.exe", sha)
    manifest = json.loads(bucket["windows/latest.json"])
    assert all(not portable_path(e["path"]) for e in manifest["files"])
    assert not any(p.name == "portable.flag" for p in clean.rglob("*"))
    (args.work/"public-manifest.json").write_bytes(bucket["windows/latest.json"])
    with ZipFile(args.portable) as z:
        extra = [k for k in z.namelist() if portable_path(k) and k != "portable.flag"]
        assert len(extra) == 286
        assert not any(k.replace("\\", "/").casefold().startswith("scripts/") for k in z.namelist())
        private_hashes = {hashlib.sha256(z.read(k)).hexdigest() for k in extra}
        # The normal build already ships these four base images. Only their extra install paths are private.
        public_hashes = {e["sha256"] for e in manifest["files"]}
        shared = {e["path"] for e in manifest["files"] if e["sha256"] in private_hashes}
        assert shared == {"AffdataEdit_Data/StreamingAssets/Appearance/Backgrounds/" + n + ".jpg"
                          for n in ("base_light","base_conflict","single_light","single_conflict")}, shared
        assert {k.rsplit("/",1)[-1] for k in bucket if k.startswith("windows/objects/")} == public_hashes
    for name in ("Themes.json", "Diamonds/Diamonds.json"):
        bad = clean/"AffdataEdit_Data/StreamingAssets/Appearance"/name
        bad.parent.mkdir(exist_ok=True)
        bad.write_bytes(b"test-only")
        empty = Bucket()
        try:
            publish.publish(empty, "fixture", "windows", clean, "AffdataEdit.exe", sha)
        except ValueError as err:
            assert "Portable-only" in str(err) and not empty
        else:
            raise AssertionError("Accepted private index " + name)
        bad.unlink()
    return manifest, extra


def update(args, app):
    bucket = Bucket()
    received = []
    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            key = self.path.lstrip("/")
            received.append((key, self.headers.get("User-Agent","")))
            data = bucket.get(key)
            self.send_response(200 if data is not None else 404)
            self.send_header("Content-Length", str(len(data or b"")))
            self.end_headers()
            if data:
                self.wfile.write(data)
        def log_message(self, *unused):
            pass
    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    base = "https://127.0.0.1:" + str(server.server_port)
    manifest, extras = public_source(args, base, bucket)
    # Exact, short-lived localhost server leaf. The Windows updater uses the current user's trust store.
    cert_script = Path(__file__).with_name("loopback-cert.ps1")
    subprocess.run(["pwsh","-NoProfile","-File",cert_script,args.work],check=True)
    thumb = (args.work/"thumb.txt").read_text().strip()
    serving = None
    try:
        subprocess.run(["certutil","-user","-addstore","Root",args.work/"leaf.cer"],check=True,stdout=subprocess.DEVNULL)
        tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        tls.load_cert_chain(args.work/"leaf.pem", args.work/"key.pem")
        server.socket = tls.wrap_socket(server.socket, server_side=True)
        serving = threading.Thread(target=server.serve_forever, daemon=True)
        serving.start()
        config(app, base + "/windows/latest.json")
        old = "1" * 40
        (app/"build-version.txt").write_text(old)
        (app/"build-release.json").write_text(json.dumps({"version":old,"versionSequence":1}))
        bucket["windows/releases/"+old+".json"] = json.dumps({"schema":1,"version":old,"files":manifest["files"]}).encode()
        (app/"fixture.json").write_bytes(bucket["windows/latest.json"])
        before = settings(app)
        assert before["localMode"] is False and before["portableDefaults"] is True
        launch(app, "actual-install", "install",False)
        wait_for(lambda: (app/"build-version.txt").read_text().strip() == manifest["version"], 50,"updater did not apply")
        wait_for(lambda: desktop_player(app/"AffdataEdit.exe"), 50,"real player did not restart on test desktop")
        wait_for(lambda: any(k == "windows/latest.json" and "Unity" in agent for k,agent in received), 40,"restarted player did not check local update source")
        time.sleep(3)
        for hwnd in desktop_player(app/"AffdataEdit.exe"):
            ct.windll.user32.PostMessageW(wt.HWND(hwnd), 0x0010, 0, 0)
        wait_for(lambda: not desktop_player(app/"AffdataEdit.exe"), 25,"restarted test player did not close")
        core = "AffdataEdit_Data/Managed/Arcade.dll"
        sha = hashlib.sha256((args.player/core).read_bytes()).hexdigest()
        assert hashlib.sha256((app/core).read_bytes()).hexdigest() == sha
        assert any(k == "windows/objects/"+sha for k,_ in received), "core was not downloaded"
        assert any(k == "windows/latest.json" and "Go" in a for k,a in received), received
        with ZipFile(args.portable) as z:
            assert all((app/k).read_bytes() == z.read(k) for k in extras)
        after = settings(app)
        for key in ("localMode","portableDefaults","hotkeyPresets","sound","skin"):
            assert before.get(key) == after.get(key), key
        assert before["general"]["SpectrumTuning"] == after["general"]["SpectrumTuning"]
        assert (app/"portable.flag").exists()
        (args.work/"requests.json").write_text(json.dumps(received,indent=2))
    finally:
        if serving is not None and serving.is_alive():
            server.shutdown()
            serving.join()
        server.server_close()
        subprocess.run(["certutil","-user","-delstore","Root",thumb],check=True,stdout=subprocess.DEVNULL)
        (args.work/"key.pem").unlink(missing_ok=True)
    # The real updater restored the clean program and boot indexes. Attach the UI probe again.
    (app/"fixture.json").unlink(missing_ok=True)
    prepare(app,args.cecil)
    launch(app,"updated-select-assets","assets",False)


def main(args):
    normal, port = args.work/"normal", args.work/"portable"
    shutil.copytree(args.player, normal)
    with ZipFile(args.portable) as z:
        z.extractall(port)
    for app, portable in [(normal,False),(port,True)]:
        prepare(app, args.cecil)
        launch(app,"first-use","routes",portable)
        check_defaults(app,portable)
        launch(app,"switch","flip",portable)
        launch(app,"opposite-restart","routes",not portable)
        launch(app,"switch-back","flip",not portable)
        launch(app,"original-restart","inspect",portable)
        check_defaults(app,portable)
    chart(normal)
    launch(normal,"dirty-cloud-to-local","chart",False)
    launch(port,"portable-choose-cloud","flip",True)
    # Simulate overlay extraction of the same ZIP, including its first-start marker.
    with ZipFile(args.portable) as z:
        z.extractall(port)
    prepare(port,args.cecil)
    launch(port,"overlay-preserves-choice","inspect",False)
    update(args,port)


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("player","portable","cecil","work"):
        parser.add_argument(key,type=Path)
    args=parser.parse_args()
    if not active_thread_desktop().startswith("AE-verify-"):
        args.work.mkdir(parents=True,exist_ok=False)
        sys.exit(isolated_run([sys.executable,"-B","-X","utf8",*sys.argv]))
    with (args.work/"checks.log").open("w",encoding="utf-8",buffering=1) as log:
        sys.stdout=sys.stderr=log
        try:
            main(args)
        except Exception:
            traceback.print_exc()
            sys.exit(1)
