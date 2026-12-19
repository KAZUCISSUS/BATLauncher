"""Update only the BMAX application files from its fixed GitHub release."""
import hashlib
import os
from pathlib import Path
import re
import shutil
import tempfile
import urllib.request
import zipfile

BASE = "https://github.com/KAZUCISSUS/BATLauncher/releases/"
HERE = Path(__file__).resolve().parent
LOCAL = Path(os.environ.get("LOCALAPPDATA", str(HERE))) / "BATLauncher" / "BMAX"
FILES = {"agent.py", "update_agent.py", "Setup.bat", "Probe.bat", "StartAgent.bat",
         "InstallStartup.bat", "RemoveStartup.bat", "README.txt", "version.txt",
         "test_agent.py", "test_checkbox.py", "test_browser_fixture.py", "test_update_agent.py"}
REQUIRED = {"agent.py", "update_agent.py", "version.txt"}


def parse_manifest(text):
    match = re.fullmatch(r"version=(\d+\.\d+\.\d+)\r?\nlauncher=([0-9a-fA-F]{64})\r?\nagent=([0-9a-fA-F]{64})", text.strip())
    if not match:
        raise ValueError("Invalid update manifest")
    return match.group(1), match.group(3).lower()


def version_tuple(text):
    if not re.fullmatch(r"\d+\.\d+\.\d+", text):
        raise ValueError("Invalid version: " + text)
    return tuple(map(int, text.split(".")))


def download(url, limit):
    request = urllib.request.Request(url, headers={"User-Agent": "BATLauncher-BMAX"})
    with urllib.request.urlopen(request, timeout=30) as response:
        content = response.read(limit + 1)
    if len(content) > limit:
        raise ValueError("Update file too large")
    return content


def unpack(payload, folder, version):
    import io
    with zipfile.ZipFile(io.BytesIO(payload)) as archive:
        names = set(archive.namelist())
        if (not REQUIRED <= names or not names <= FILES | {"UpdateAgent.bat"}
                or len(names) != len(archive.namelist())):
            raise ValueError("Unexpected update package files")
        if sum(i.file_size for i in archive.infolist()) > 20_000_000:
            raise ValueError("Update package too large")
        for name in names & FILES:
            (folder / name).write_bytes(archive.read(name))
    if (folder / "version.txt").read_text(encoding="utf-8-sig").strip() != version:
        raise ValueError("Update version mismatch")


def install(stage, backup):
    changed = []
    try:
        for source in sorted(stage.iterdir(), key=lambda p: p.name == "version.txt"):
            target = HERE / source.name
            existed = target.exists()
            if existed:
                shutil.copy2(target, backup / source.name)
            os.replace(source, target)
            changed.append((target, existed))
    except Exception:
        for target, existed in reversed(changed):
            if existed:
                os.replace(backup / target.name, target)
            else:
                target.unlink(missing_ok=True)
        raise


def main():
    import msvcrt
    LOCAL.mkdir(parents=True, exist_ok=True)
    with (LOCAL / "agent.lock").open("a+b") as lock:
        if lock.tell() == 0:
            lock.write(b"0")
            lock.flush()
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            raise SystemExit("Stop BMAX Agent and Probe before updating.")
        latest, expected = parse_manifest(download(BASE + "latest/download/update-manifest.txt", 4096).decode("utf-8"))
        version_path = HERE / "version.txt"
        current = version_path.read_text(encoding="utf-8-sig").strip() if version_path.exists() else "0.0.0"
        if version_tuple(latest) <= version_tuple(current):
            print("BMAX is up to date:", current)
            return
        if input(f"Update BMAX {current} -> {latest}? [y/N] ").strip().lower() != "y":
            return
        payload = download(BASE + "download/v" + latest + "/BMAX.zip", 20_000_000)
        if hashlib.sha256(payload).hexdigest() != expected:
            raise ValueError("SHA-256 mismatch")
        with tempfile.TemporaryDirectory(prefix=".bmax-update-", dir=HERE) as tmp:
            stage = Path(tmp) / "stage"
            stage.mkdir()
            unpack(payload, stage, latest)
            backup = HERE / (".previous-" + current + "-" + Path(tmp).name.split("-")[-1])
            backup.mkdir()
            install(stage, backup)
            print("Updated to", latest, "| Backup:", backup)
        print("Run Probe.bat, then StartAgent.bat. Configuration was preserved.")


if __name__ == "__main__":
    main()
