"""Windows x64. Run from a new staging folder containing only python.zip and sdk.zip.
python.zip: https://www.python.org/ftp/python/3.14.11/python-3.14.11-embed-amd64.zip
sdk.zip: https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.2210.55/microsoft.web.webview2.1.0.2210.55.nupkg
"""
from pathlib import Path
import hashlib
import os
import subprocess
from shutil import copyfile
from zipfile import ZipFile, ZIP_DEFLATED

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent
LICENSES = ("LICENSE", "LICENSES/GPL-3.0.txt", "NOTICE.md")
MODULES = ("project_meta examples group_folders group_phrase manager sample_windows theme_actions "
           "recycle trial_room typography wind workspace works wtm_data").split()
SCRIPTS = "app batch group mode navigation preferences room works".split()
STYLES = "batch group mode navigation room style works".split()
NAME = "WTM-0.6.0-windows-x64"
BUILD = Path.cwd() / "build"
checks = {
    "sdk": "c0945ddfe38272f10f24673a1cb07b54b018f614eec85d3e830628369039ad3d",
    "python": "52b9775fe08eb7344068fb2ea161482cd78fdccbbe921603271cd60aaaec5964",
}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def build():
    BUILD.mkdir()
    for kind, expected in checks.items():
        path = Path(kind+".zip")
        if digest(path) != expected:
            raise ValueError(kind+" checksum mismatch")
        with ZipFile(path) as archive:
            archive.extractall(BUILD/kind)
    app = BUILD/"app"
    (app/"desktop").mkdir(parents=True)
    for name in ("build.ps1", "desktop/App.cs", "desktop/SceneEncoder.cs", "desktop/app.ico"):
        copyfile(SOURCE/name, app/name)
    subprocess.run(["pwsh.exe", "-NoProfile", "-File", app/"build.ps1",
                    "-SdkRoot", BUILD/"sdk"], check=True)
    launcher = BUILD/"清风输入法主题管理器.exe"
    csc = Path(os.environ["WINDIR"])/r"Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    subprocess.run([csc, "/nologo", "/target:winexe", "/platform:x64", "/optimize+",
                    "/codepage:65001", "/r:System.Windows.Forms.dll",
                    "/win32icon:"+str(app/"desktop/app.ico"), "/out:"+str(launcher),
                    HERE/"Launcher.cs"], check=True)
    runtime = BUILD/"python"
    (runtime/"python314._pth").write_text("python314.zip\n.\n..\n", encoding="ascii")
    files = {launcher.name: launcher, "使用说明.txt": HERE/"使用说明.txt"}
    files.update({name: SOURCE/name for name in LICENSES})
    for name in ("清风主题管理器.exe", "desktop/SceneEncoder.exe", "WebView2Loader.dll",
                 "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll"):
        files["Modules/"+name] = app/name
    for name in ("desktop/index.html", "desktop/brand.png",
                 *(m+".py" for m in MODULES), *("desktop/"+s+".js" for s in SCRIPTS),
                 *("desktop/"+s+".css" for s in STYLES)):
        files["Modules/"+name] = SOURCE/name
    for filename in ("LICENSE.txt", "NOTICE.txt"):
        files["Modules/licenses/WebView2-"+filename] = BUILD/"sdk"/filename
    for p in runtime.iterdir():
        files["Modules/runtime/"+p.name] = p
    out = Path(NAME+".zip")
    with ZipFile(out, "x", compression=ZIP_DEFLATED, compresslevel=9) as z:
        for name, path in sorted(files.items()):
            z.write(path, NAME+"/"+name)
    with ZipFile(out) as z:
        if z.testzip() or len(z.namelist()) != len(files):
            raise ValueError("ZIP verification failed")
        print(len(files), "files", out.stat().st_size, "bytes zipped",
              sum(f.file_size for f in z.infolist()), "bytes unpacked")
    out.with_suffix(".zip.sha256").write_text(digest(out)+"  "+out.name+"\n", encoding="ascii")
    print(digest(out))


if __name__ == "__main__":
    build()
