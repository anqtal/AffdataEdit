"""Exercise first launch of the previous ordinary and portable players, then overlay the unified build."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import traceback
from zipfile import ZipFile

from isolated_desktop import active_thread_desktop, run as isolated_run
from verify_distribution import prepare, launch, settings, config


def verify(args):
    for old, local in ((args.old_regular,False),(args.old_portable,True)):
        app = args.work/("old-portable" if local else "old-regular")
        with ZipFile(old) as z:
            z.extractall(app)
        config(app, "https://127.0.0.1:1/windows/latest.json")
        managed = app/"AffdataEdit_Data/Managed"
        # This minimal observer works with both old binaries, including the cloud-free one.
        source = app/"OldInstallProbe.cs"
        source.write_text("""using UnityEngine;
using UnityEngine.UI;
using Arcade.Compose;
public class OldInstallProbe : MonoBehaviour {
    public static void Begin() {
        var o = new GameObject("OldInstallProbe");
        DontDestroyOnLoad(o);
        o.AddComponent<OldInstallProbe>();
    }
    void Update() {
        var go = GameObject.Find("ContinueAction");
        if (go && go.GetComponent<Button>().IsInteractable()) go.GetComponent<Button>().onClick.Invoke();
        if (AdeSettingsDialog.Instance && AdeSettingsDialog.Instance.Ready) {
            Debug.Log("AE_OLD_READY");
            Application.Quit();
        }
    }
}
""",encoding="utf-8")
        csc=Path("C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe")
        refs=["mscorlib","netstandard","UnityEngine.CoreModule","UnityEngine.UI","UnityEngine.UIModule","Arcade","LitMotion"]
        subprocess.run([csc,"/nologo","/target:library","/nostdlib",*["/r:"+str(managed/(name+".dll")) for name in refs],
                        "/out:"+str(managed/"OldInstallProbe.dll"),source],check=True)
        index=app/"AffdataEdit_Data/ScriptingAssemblies.json"
        content=json.loads(index.read_bytes())
        content["types"].append(content["types"][content["names"].index("Arcade.dll")])
        content["names"].append("OldInstallProbe.dll")
        index.write_text(json.dumps(content))
        hooks=app/"AffdataEdit_Data/RuntimeInitializeOnLoads.json"
        content=json.loads(hooks.read_bytes())
        content["root"].append(dict(assemblyName="OldInstallProbe",nameSpace="",className="OldInstallProbe",
                                    methodName="Begin",loadTypes=1,isUnityClass=False))
        hooks.write_text(json.dumps(content))
        log=app/"old.log"
        subprocess.run([app/"AffdataEdit.exe","-logFile",log,"-screen-fullscreen","0"],cwd=app,timeout=65,check=True)
        assert "AE_OLD_READY" in log.read_text(encoding="utf-8")
        previous=settings(app)
        assert "localMode" not in previous and not (app/"portable.flag").exists()
        assert (previous.get("migrationVersion") == 2) != local
        previous["sound"]["Effect"] = .43
        (app/"settings.json").write_text(json.dumps(previous),encoding="utf-8")
        shutil.copytree(args.player, app, dirs_exist_ok=True)
        prepare(app,args.cecil)
        launch(app,"migrated","inspect",local)
        migrated=settings(app)
        assert migrated["localMode"] is local and migrated["portableDefaults"] is local
        assert migrated["sound"] == previous["sound"] and migrated["hotkeyPresets"] == previous["hotkeyPresets"]
        assert migrated["general"]["SpectrumTuning"] == previous["general"]["SpectrumTuning"]
        print(old.name,"migrated",local,flush=True)


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("player","old_regular","old_portable","cecil","work"):
        parser.add_argument(key,type=Path)
    args=parser.parse_args()
    if not active_thread_desktop().startswith("AE-verify-"):
        args.work.mkdir(parents=True,exist_ok=False)
        sys.exit(isolated_run([sys.executable,"-B","-X","utf8",*sys.argv]))
    with (args.work/"checks.log").open("w",encoding="utf-8",buffering=1) as log:
        sys.stdout=sys.stderr=log
        try:
            verify(args)
        except Exception:
            traceback.print_exc()
            sys.exit(1)
