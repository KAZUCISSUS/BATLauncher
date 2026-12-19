"""Update only the BMAX application files from its fixed GitHub release."""
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import time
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


def try_lock(handle):
    import msvcrt
    handle.seek(0)
    try:
        msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
        return True
    except OSError:
        return False


def ensure_lock_byte(handle):
    if handle.tell() == 0:
        handle.write(b"0")
        handle.flush()


def acquire_agent_lock(handle, marker):
    ensure_lock_byte(handle)
    if try_lock(handle):
        return False
    marker.write_text("drain for update", encoding="utf-8")
    print("Agentに安全な停止を要求しました。実行中の譜面は完了まで待機します。", flush=True)
    start = time.monotonic()
    next_report = start + 10
    while not try_lock(handle):
        now = time.monotonic()
        if now - start > 3 * 3600:
            raise TimeoutError("Agentの安全な停止を確認できません。更新を中止しました。")
        if now >= next_report:
            print("実行中の処理の終了待ち...", flush=True)
            next_report = now + 10
        time.sleep(1)
    return True


def start_agent():
    # Start the existing BAT in a separate console; its normal error pause and
    # built-in settings check remain in effect. No browser is launched here.
    subprocess.Popen(
        [os.environ.get("ComSpec", "cmd.exe"), "/d", "/c", "StartAgent.bat"],
        cwd=str(HERE),
        creationflags=getattr(subprocess, "CREATE_NEW_CONSOLE", 0),
    )
    print("StartAgent.bat を起動しました。Edgeの接続許可が表示された場合は許可してください。", flush=True)


def main():
    LOCAL.mkdir(parents=True, exist_ok=True)
    marker = LOCAL / "update.request"
    with (LOCAL / "update.lock").open("a+b") as update_lock:
        ensure_lock_byte(update_lock)
        if not try_lock(update_lock):
            raise SystemExit("別のBMAX更新が実行中です。")
        marker.unlink(missing_ok=True)
        latest, expected = parse_manifest(download(BASE + "latest/download/update-manifest.txt", 4096).decode("utf-8"))
        version_path = HERE / "version.txt"
        current = version_path.read_text(encoding="utf-8-sig").strip() if version_path.exists() else "0.0.0"
        if version_tuple(latest) <= version_tuple(current):
            print("BMAX is up to date:", current)
            return
        if input(f"Update BMAX {current} -> {latest}? [y/N] ").strip().lower() != "y":
            return
        # Download, validate and stage before requesting an Agent shutdown.
        payload = download(BASE + "download/v" + latest + "/BMAX.zip", 20_000_000)
        if hashlib.sha256(payload).hexdigest() != expected:
            raise ValueError("SHA-256 mismatch")
        restart = False
        try:
            with tempfile.TemporaryDirectory(prefix=".bmax-update-", dir=HERE) as tmp:
                stage = Path(tmp) / "stage"
                stage.mkdir()
                unpack(payload, stage, latest)
                with (LOCAL / "agent.lock").open("a+b") as lock:
                    was_running = acquire_agent_lock(lock, marker)
                    restart = was_running
                    backup = HERE / (".previous-" + current + "-" + Path(tmp).name.split("-")[-1])
                    backup.mkdir()
                    install(stage, backup)
                    restart = True
                    print("Updated to", latest, "| Backup:", backup)
        finally:
            marker.unlink(missing_ok=True)
            if restart:
                start_agent()


if __name__ == "__main__":
    main()
