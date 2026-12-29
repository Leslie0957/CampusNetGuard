"""Optional Windows integration suite. Requires local v2.0.x and v2.1.x tags and Python 3."""
from hashlib import sha256
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import unquote
import json
import os
import shutil
import subprocess
import tempfile
import threading
import time

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
REPO = "https://github.com/Leslie0957/CampusNetGuard/releases"
LEGACY = ["2.0.0", "2.0.1", "2.0.2"]
PREVIOUS = LEGACY + ["2.1.0", "2.1.1"]
CANDIDATE = "2.2.0"
ASSET_ROOT = "https://release-assets.githubusercontent.com/github-production-release-asset/1514762442/"
EXE_URL = ASSET_ROOT + "00000000-0000-4000-8000-000000000001?sig=fixture"
SUM_URL = ASSET_ROOT + "00000000-0000-4000-8000-000000000002?sig=fixture"


def build(version):
    folder = work / version
    folder.mkdir()
    legacy = version in LEGACY
    tagged = version in PREVIOUS
    if tagged:
        paths = subprocess.check_output(["git", "ls-tree", "-r", "--name-only", "v" + version, "src"],
                                        cwd=ROOT, text=True).splitlines()
    else:
        paths = [p.relative_to(ROOT).as_posix() for p in (ROOT / "src").rglob("*.cs")]
    sources = []
    for path in paths:
        if not path.endswith(".cs"):
            continue
        text = (subprocess.check_output(["git", "show", "v" + version + ":" + path], cwd=ROOT).decode("utf8")
                if tagged else (ROOT / path).read_text(encoding="utf8"))
        if path.endswith("/AppConfig.cs"):
            key = "Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)"
            assert key in text
            text = text.replace(key, "AppDomain.CurrentDomain.BaseDirectory")
            text = text.replace("cfg.StartWithWindows = IsAutoStartEnabled();", "cfg.StartWithWindows = true;")
        if "/Updater/" in path:
            for var in ("url", "manifestUrl", "apiUrl", "uri"):
                value = var if var != "uri" else "uri.AbsoluteUri"
                text = text.replace(f"WebRequest.Create({var})", f"WebRequest.Create(UpgradeFixture.Local({value}))")
            assert "WebRequest.Create(" not in text.replace("WebRequest.Create(UpgradeFixture.Local(", "")
        dest = folder / Path(path).name
        dest.write_text(text, encoding="utf8")
        sources.append(dest)
    meta = folder / "version.cs"
    meta.write_text('[assembly:System.Reflection.AssemblyInformationalVersion("' + version + '")]')
    exe = folder / "test.exe"
    flags = ["/define:LEGACY"] if legacy else []
    if not legacy:
        script = (subprocess.check_output(["git", "show", "v" + version + ":src/Updater/Replace.ps1"],
                                          cwd=ROOT).decode("utf8")
                  if tagged else (ROOT / "src/Updater/Replace.ps1").read_text(encoding="utf8"))
        start = script.index("    Add-Type")
        end = script.index("\n}", start)
        script = script[:start] + "    [IO.File]::WriteAllText(($dst + '.notice'), $message)" + script[end:]
        (folder / "Replace.ps1").write_text(script, encoding="utf8")
        flags.append("/resource:" + str(folder / "Replace.ps1") + ",Replace.ps1")
    subprocess.run([CSC, "/nologo", "/codepage:65001", "/target:winexe", "/main:CampusNetGuard.UpgradeFixture",
                    "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll", "/r:System.Security.dll",
                    "/r:System.Web.Extensions.dll", "/out:" + str(exe), *flags, *sources, meta, HERE / "Fixture.cs"],
                   check=True, cwd=folder)
    return exe


class Local(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        url = unquote(self.path[1:])
        version = self.server.version
        case = self.server.case
        binary = self.server.binary
        digest = sha256(binary).hexdigest()
        name = f"CampusNetGuard-v{version}-win.exe"
        base = REPO + "/download/v" + version + "/"
        code = 200
        assets = [dict(name=file, browser_download_url=base + file, state="uploaded",
                       digest="sha256:" + digest if case not in ("missing", "github-sums") and file == name else None)
                  for file in (name, "SHA256SUMS.txt")]
        location = "http://invalid.invalid/forbidden"
        if url == EXE_URL:
            self.server.direct = True
            data = binary
        elif url == SUM_URL:
            self.server.sums = True
            data = (digest + "  " + name + "\n").encode()
        elif case.startswith("github-") and url in (base + name, base + "SHA256SUMS.txt"):
            data, code = b"", 302
            location = EXE_URL if url == base + name else SUM_URL
        elif case == "cache" and self.headers.get("If-None-Match") == '"v1"':
            data, code = b"", 304
        elif url.endswith("/releases/latest") or "/releases/tags/" in url:
            if case == "stale" or (case == "limited" and url.endswith("/latest")):
                code = 403
            data = json.dumps(dict(tag_name="v" + version, draft=False, prerelease=False,
                                   html_url=REPO + "/tag/v" + version, assets=assets)).encode()
        elif url.endswith("latest.json"):
            v = "2.0.0" if case in ("stale", "missing") and self.server.first else version
            if case in ("limited", "github-sums") and url.startswith("https://raw."):
                code = 503
            self.server.first = False
            file = f"CampusNetGuard-v{v}-win.exe"
            prefix = REPO + "/download/v" + v + "/"
            data = json.dumps(dict(version=v, tag="v" + v, asset_name=file, sha256=digest,
                                   release_url=REPO + "/tag/v" + v, download_url=prefix + file,
                                   checksum_url=prefix + "SHA256SUMS.txt")).encode()
        elif url.endswith(base + name):
            data = binary
            if case == "interrupted" and url == base + name:
                data = binary[:1000]
            elif case == "redirect" and url == base + name:
                code = 302
            elif url != base + name:
                self.server.mirror = True
        elif url == base + "SHA256SUMS.txt":
            if case == "missing":
                code = 503
            data = (digest + "  " + name + "\n").encode()
        else:
            data, code = b"", 404
        self.send_response(code)
        if case == "cache":
            self.send_header("ETag", '"v1"')
        if code == 302:
            self.send_header("Location", location)
        self.send_header("Content-Length", str(len(binary) if case == "interrupted" and url == base + name else len(data)))
        self.end_headers()
        self.wfile.write(data)


def run(version, case):
    target = CANDIDATE if version in PREVIOUS else "2.2.1"
    folder = work / (version + " " + case)
    folder.mkdir()
    exe = folder / "工具.exe"
    shutil.copyfile(builds[version], exe)
    server.version, server.case, server.first = target, case, True
    server.binary = builds[target].read_bytes()
    server.mirror = server.direct = server.sums = False
    if case in ("crash", "hang"):
        (folder / case).touch()
    if case == "invalid":
        server.binary = b"MZ" + bytes(70000)
    lock = exe.open("rb") if case == "locked" else None
    try:
        env = dict(os.environ, FIXTURE_PORT=str(server.server_port), FIXTURE_TARGET=target,
                   TEMP=str(folder), TMP=str(folder))
        proc = subprocess.run([exe, case], cwd=folder, timeout=30, env=env)
        if proc.returncode:
            raise RuntimeError((folder / "error").read_text() if (folder / "error").exists() else proc.returncode)
        if case in ("stale", "missing"):
            assert exe.read_bytes() == builds[version].read_bytes()
            print("Reproduced", version, case, flush=True)
            return
        if case == "manual":
            assert sha256(server.binary).digest() == sha256(builds[target].read_bytes()).digest()
            shutil.copyfile(builds[target], exe)
            subprocess.run([exe], cwd=folder, check=True, timeout=10, env=env)
        if case in ("interrupted", "redirect"):
            assert server.mirror
        if case.startswith("github-"):
            if version == "2.1.0":
                assert server.mirror and not server.direct
            else:
                assert server.direct and not server.mirror
                assert server.sums == (case == "github-sums")
        rollback = case in ("locked", "changed", "crash", "invalid", "hang")
        expected = version if rollback else target
        for _ in range(400 if case == "hang" else 160):
            if (folder / "error").exists():
                raise RuntimeError((folder / "error").read_text())
            if (folder / "booted").exists() and (not rollback or (folder / "工具.exe.notice").exists()):
                break
            time.sleep(.1)
        time.sleep(.3)
        assert (folder / "booted").read_text().splitlines() == [expected]
        assert exe.read_bytes() == builds[expected].read_bytes()
        assert not list(folder.glob("*.new")) and not list(folder.glob("*.bak"))
        print("Passed", version, case, "=>", expected, flush=True)
    finally:
        if lock:
            lock.close()


if __name__ == "__main__":
    (ROOT / "obj").mkdir(exist_ok=True)
    work = Path(tempfile.mkdtemp(dir=ROOT / "obj", prefix="upgrade-"))
    print("Isolated fixtures:", work, flush=True)
    builds = {v: build(v) for v in PREVIOUS + [CANDIDATE, "2.2.1"]}
    with ThreadingHTTPServer(("127.0.0.1", 0), Local) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        for old in LEGACY:
            run(old, "stale")
            if old == "2.0.0":
                run(old, "missing")
            run(old, "manual")
            run(old, "normal")
        run("2.1.0", "github-exe")
        run("2.1.0", "manual")
        for mode in ("github-exe", "github-sums", "normal", "crash", "changed", "locked", "invalid",
                     "cache", "limited", "interrupted", "redirect", "hang"):
            run("2.1.1", mode)
        for mode in ("github-exe", "github-sums", "crash"):
            run(CANDIDATE, mode)
        server.shutdown()
