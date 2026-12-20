"""BMAX BeatSage worker. Only consumes ready jobs in the configured private SMB queue."""
import argparse
import asyncio
import json
import hashlib
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import subprocess
import tempfile
import threading
import time
import uuid
import zipfile

URL = "https://beatsage.com/"
HERE = Path(__file__).resolve().parent
LOCAL = Path(os.environ.get("LOCALAPPDATA", str(HERE))) / "BATLauncher" / "BMAX"
DIFFICULTIES = {"Normal": False, "Hard": False, "Expert": False, "Expert+": True}
MODES = {"Standard": True, "No Arrows": False, "One Saber": False, "90 Degrees": False, "360 Degrees": False}
EVENTS = {"Bombs": False, "Dot Blocks": False, "Obstacles": False, "Dynamic Light Show": False}
TERMINAL = "result.txt"
PUBLISH_LOCK = threading.Lock()
# Do not saturate the shared disk with eight simultaneous SMB transfers.
TRANSFER_SLOTS = threading.BoundedSemaphore(3)


def atomic_text(path, value):
    tmp = path.with_name(path.name + "." + uuid.uuid4().hex + ".tmp")
    try:
        tmp.write_text(str(value), encoding="utf-8")
        for attempt in range(5):
            try:
                os.replace(tmp, path)
                return
            except PermissionError:
                if attempt == 4:
                    raise
                time.sleep(.1)
    finally:
        tmp.unlink(missing_ok=True)


def archive_name(name):
    name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", Path(name).stem).strip(" .")[:120]
    if not name or re.match(r"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", name, re.I):
        name = "_" + (name or "BeatSage")
    return name


def find_winrar():
    if os.name != "nt":
        return None
    candidates = []
    for variable in ("ProgramW6432", "ProgramFiles", "ProgramFiles(x86)"):
        if os.environ.get(variable):
            candidates.append(Path(os.environ[variable]) / "WinRAR" / "WinRAR.exe")
    try:
        import winreg
        for hive in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
            for view in (winreg.KEY_WOW64_64KEY, winreg.KEY_WOW64_32KEY):
                try:
                    with winreg.OpenKey(hive, r"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WinRAR.exe",
                                        0, winreg.KEY_READ | view) as key:
                        value, _ = winreg.QueryValueEx(key, None)
                        candidates.append(Path(os.path.expandvars(value.strip('"'))))
                except OSError:
                    pass
    except ImportError:
        pass
    for candidate in candidates:
        if candidate.is_file() and candidate.name.casefold() == "winrar.exe":
            return candidate
    return None


def validated_zip(z):
    entries = z.infolist()
    if len(entries) > 5000 or sum(i.file_size for i in entries) > 2 * 1024**3:
        raise ValueError("ZIPが安全上限を超えています")
    seen = set()
    files = {}
    winrar_safe = True
    for i in entries:
        raw = i.orig_filename.replace("\\", "/")
        parts = raw.rstrip("/").split("/")
        kind = stat.S_IFMT(i.external_attr >> 16)
        if any(not p or p in (".", "..") or re.search(r'[<>:"|?*\x00-\x1f]', p)
               or p.endswith((" ", ".")) or re.match(r"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", p, re.I)
               for p in parts) or kind not in (0, stat.S_IFREG, stat.S_IFDIR) or i.external_attr & 0x400:
            raise ValueError("危険なZIPのパス: " + raw)
        if i.flag_bits & 1:
            raise ValueError("暗号化ZIPは対象外です")
        key = "/".join(parts).casefold()
        if key in seen:
            raise ValueError("ZIP内の重複パス: " + raw)
        seen.add(key)
        if not i.is_dir():
            files[key] = i.file_size
            # Check central-directory and local-header filename consistency.
            with z.open(i):
                pass
        # Alternate Unicode names, Unix link metadata, etc. are not passed
        # to an external extractor; Python uses the validated central path.
        extra = i.extra
        while len(extra) >= 4:
            code = int.from_bytes(extra[:2], "little")
            size = int.from_bytes(extra[2:4], "little")
            if code not in (0x0001, 0x5455, 0x000a):
                winrar_safe = False
            extra = extra[4 + size:]
        if extra:
            winrar_safe = False
    if sum(key.split("/")[-1] == "info.dat" for key in files) != 1:
        raise ValueError("ZIP内のInfo.datが1個ではありません")
    for key in seen:
        if any("/".join(key.split("/")[:n]) in files for n in range(1, len(key.split("/")))):
            raise ValueError("ZIP内のファイルとフォルダが競合しています: " + key)
    return entries, files, winrar_safe


def python_extract(z, entries, directory):
    for i in entries:
        parts = i.filename.replace("\\", "/").rstrip("/").split("/")
        dest = directory.joinpath(*parts)
        if i.is_dir():
            dest.mkdir(parents=True, exist_ok=True)
        else:
            dest.parent.mkdir(parents=True, exist_ok=True)
            with z.open(i) as src, dest.open("xb") as dst:
                shutil.copyfileobj(src, dst, length=1024 * 1024)


def verified_map_root(directory, expected):
    actual = {}
    infos = []
    for folder, dirs, files in os.walk(directory, followlinks=False):
        for name in dirs + files:
            path = Path(folder) / name
            attrs = path.lstat()
            if stat.S_ISLNK(attrs.st_mode) or getattr(attrs, "st_file_attributes", 0) & 0x400:
                raise ValueError("解凍先にリンク・ジャンクションがあります: " + str(path))
            if name in files:
                if not stat.S_ISREG(attrs.st_mode):
                    raise ValueError("通常ファイル以外が解凍されています")
                key = path.relative_to(directory).as_posix().casefold()
                if key in actual:
                    raise ValueError("解凍先に重複ファイルがあります")
                actual[key] = attrs.st_size
                if name.casefold() == "info.dat":
                    infos.append(path)
    if actual != expected or len(infos) != 1:
        raise ValueError("ZIP内容と解凍済みファイルが一致しません")
    return infos[0].parent


def extract_archive(zippath, target, name, notify=lambda message: None):
    """Extract on local disk, transfer complete map, lock only final publication."""
    target = Path(target)
    if not target.is_dir():
        raise ValueError("解凍先が存在しません: " + str(target))
    started = time.monotonic()
    with tempfile.TemporaryDirectory(prefix="beatsage-extract-") as local:
        local_dir = Path(local) / "map"
        local_dir.mkdir()
        with zipfile.ZipFile(zippath) as z:
            entries, expected, winrar_safe = validated_zip(z)
            winrar = find_winrar() if winrar_safe else None
            if winrar:
                notify("WinRARローカル書庫別解凍中")
                try:
                    subprocess.run([str(winrar), "x", "-cfg-", "-ibck", "-inul", "-o-", "-y",
                                    str(Path(zippath).resolve()), str(local_dir) + os.sep],
                                   check=True, timeout=120,
                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                    root = verified_map_root(local_dir, expected)
                except (OSError, subprocess.SubprocessError, ValueError) as exc:
                    notify("WinRAR解凍失敗・Pythonへ切替: " + str(exc))
                    shutil.rmtree(local_dir)
                    local_dir.mkdir()
                    python_extract(z, entries, local_dir)
                    root = verified_map_root(local_dir, expected)
            else:
                notify("Pythonローカル書庫別解凍中（WinRAR未検出または非対応ZIP）")
                python_extract(z, entries, local_dir)
                root = verified_map_root(local_dir, expected)
        notify(f"ローカル解凍完了 {time.monotonic()-started:.1f}秒 / メインPCへ転送待ち")
        # Keep incomplete output out of the visible map folder. Different map
        # transfers can run concurrently without holding the naming lock.
        with TRANSFER_SLOTS:
            transfer_start = time.monotonic()
            notify("メインPCへ解凍済みフォルダ転送中")
            staging = Path(tempfile.mkdtemp(prefix=".beatsage-", dir=target))
            try:
                staged = staging / "map"
                shutil.copytree(root, staged)
                base = archive_name(name)
                with PUBLISH_LOCK:
                    for index in range(1, 10000):
                        final = target / (base if index == 1 else base + " (" + str(index) + ")")
                        if final.exists():
                            continue
                        try:
                            staged.rename(final)
                            break
                        except FileExistsError:
                            continue
                    else:
                        raise ValueError("解凍先の連番上限")
                notify(f"フォルダ転送完了 {time.monotonic()-transfer_start:.1f}秒")
                return str(final)
            finally:
                shutil.rmtree(staging, ignore_errors=True)


def archive_received_zip(source, destination):
    """Copy the retained ZIP once, then publish it on the queue."""
    temp = destination.with_name(destination.name + "." + uuid.uuid4().hex + ".tmp")
    try:
        with TRANSFER_SLOTS:
            shutil.copyfile(source, temp)
            os.replace(temp, destination)
    finally:
        temp.unlink(missing_ok=True)


PATTERNS_PER_SONG = 8
GROUPED_QUEUE = "BATLauncher/2"


def grouped_job(job):
    return (job / "ready").read_text(encoding="utf-8-sig").strip() == GROUPED_QUEUE


def song_number(item):
    return (int(item.name) - 1) // PATTERNS_PER_SONG + 1


def pending_items(queue):
    # Global FIFO barrier: do not assign another song (or a later job) until
    # every attempt in the active song has a terminal result. Occupied attempts
    # still count as pending here; the worker skips them under its shared lock.
    for job in sorted(queue.glob("job-*")):
        if not job.is_dir() or not (job / "ready").is_file():
            continue
        pending = [i for i in sorted(job.iterdir())
                   if i.is_dir() and re.fullmatch(r"\d{6}", i.name)
                   and not (i / TERMINAL).exists()]
        if not pending:
            continue
        if grouped_job(job) and not (job / "cancel").exists():
            group = song_number(pending[0])
            pending = [i for i in pending if song_number(i) == group]
        for item in pending:
            yield job, item
        return


def audio_source(job, item):
    # v2 stages one source file per song. Legacy v1 jobs remain readable.
    folder = job / "sources" / f"{song_number(item):06d}" if grouped_job(job) else item
    sources = [p for p in folder.iterdir() if p.is_file() and p.suffix.lower() == ".mp3"]
    if len(sources) != 1:
        raise ValueError("MP3が1個ではありません")
    return sources[0]


def claim_item(job, item):
    if (job / "cancel").exists():
        atomic_text(item / TERMINAL, "CANCELED\n未開始分を停止")
        return False
    try:
        (item / "claim").mkdir()
        return True
    except FileExistsError:
        # Never resubmit an uncertain previous generation automatically.
        atomic_text(item / TERMINAL, "ERROR\n前回中断。再生成前にZIPと解凍先を確認してください")
        return False


async def heartbeat(queue):
    while True:
        try:
            atomic_text(queue / "agent-heartbeat.txt", time.strftime("%Y-%m-%d %H:%M:%S"))
        except OSError as e:
            print("Heartbeat:", e, flush=True)
        await asyncio.sleep(10)


async def unique(loc, name):
    if await loc.count() != 1:
        raise RuntimeError("画面の要素を一意に特定できません: " + name)
    return loc


async def find_audio_upload(page, timeout=15):
    # Prefer the native BeatSage upload label. Cover/image inputs or extension
    # inputs elsewhere on the page must never receive the music file.
    native = page.locator("label.upload.control input[type=file]")
    audio = page.locator('input[type=file][accept*=".mp3" i], input[type=file][accept*="audio/" i]')
    native_audio = page.locator('label.upload.control input[type=file][accept*=".mp3" i], label.upload.control input[type=file][accept*="audio/" i]')
    # If the native label changes, require the known BeatSage accept signature,
    # not just a generic audio/* input that might belong to an extension.
    signature = page.locator('input[type=file][accept*=".mp3" i][accept*=".wav" i][accept*=".flac" i][accept*="audio/" i]')
    deadline = time.monotonic() + timeout
    while True:
        n, a, na, sig = await native.count(), await audio.count(), await native_audio.count(), await signature.count()
        if n == 1:
            return native
        if n > 1 and na == 1:
            return native_audio
        if n == 0 and sig == 1:
            return signature
        if time.monotonic() >= deadline:
            total = await page.locator("input[type=file]").count()
            raise RuntimeError(
                f"音源入力欄を特定できません: 全ファイル入力 {total} 件 / "
                f"BeatSage専用 {n} 件 / 音源対応 {a} 件 / 専用かつ音源対応 {na} 件 / 既知の形式 {sig} 件。"
                "既存のBeatSage画面が読み込み済みか確認してください。"
            )
        await asyncio.sleep(.2)


async def find_checkbox(page, label):
    # Text suffixes such as (🧪) are allowed only for the listed controls.
    regex = re.compile(r"^\s*" + re.escape(label) + r"(?:\s*\([^)]*\))?\s*$", re.I)
    loc = page.get_by_role("checkbox", name=regex)
    if await loc.count() == 0:
        loc = page.get_by_label(regex)
    return await unique(loc, label)


async def check_control(page, label, wanted):
    from playwright.async_api import expect
    loc = await find_checkbox(page, label)
    if await loc.is_checked() != wanted:
        if not await loc.is_enabled():
            raise RuntimeError("設定変更できません: " + label)
        # BeatSage's decorative span.check intercepts physical pointer clicks.
        # Activate only the uniquely resolved native input; do not write .checked
        # directly, so normal click/input/change handlers still run.
        await loc.evaluate("""(el) => {
            if (!(el instanceof HTMLInputElement) || el.type !== 'checkbox' || el.matches(':disabled'))
                throw new Error('Not an enabled native checkbox');
            el.click();
        }""")
    try:
        await expect(loc).to_be_checked(checked=wanted, timeout=5000)
    except AssertionError as exc:
        raise RuntimeError("設定値の確認失敗: " + label) from exc


# Native values confirmed against BeatSage's actual rendered controls.
OPTION_VALUES = {("Environment", "Origins"): "Origins", ("Model Version", "V2-Flow"): "v2-flow"}


async def find_option(page, label, value):
    native_value = OPTION_VALUES[(label, value)]
    # The real model label has explanatory text in parentheses.
    regex = re.compile(r"^\s*" + re.escape(value) + r"(?:\s*\([^)]*\))?\s*$", re.I)
    matches, observed = [], []
    for select in await page.locator("select").all():
        for option in await select.locator("option").all():
            text = " ".join(((await option.text_content()) or "").split())
            raw = await option.get_attribute("value")
            observed.append(f"{text} [{raw}]")
            if raw == native_value and regex.fullmatch(text):
                matches.append((select, option, native_value))
    if len(matches) != 1:
        raise RuntimeError(
            f"設定候補を特定できません: {label} = {value} / 一致 {len(matches)} 件 / "
            + "候補: " + ", ".join(observed[:30])
        )
    return matches[0]


async def verify_option(page, label, value):
    select, option, native_value = await find_option(page, label, value)
    if not await option.evaluate("(el) => el.selected") or await select.input_value() != native_value:
        raise RuntimeError("設定値の確認失敗: " + label)


async def choose_option(page, label, value):
    select, option, native_value = await find_option(page, label, value)
    if not await select.is_enabled() or not await option.evaluate(
        "(el) => !el.disabled && !(el.parentElement.tagName === 'OPTGROUP' && el.parentElement.disabled)"
    ):
        raise RuntimeError("設定変更できません: " + label)
    if not await option.evaluate("(el) => el.selected"):
        # Native select is hidden inside the collapsed Advanced Settings.
        # Normal input/change events still fire; never set internal page state.
        await select.select_option(value=native_value, force=True, timeout=5000)
    await verify_option(page, label, value)

async def configure(page):
    for controls in (DIFFICULTIES, MODES, EVENTS):
        # Enable required choices first; a site may require at least one choice.
        for label, wanted in sorted(controls.items(), key=lambda item: not item[1]):
            await check_control(page, label, wanted)
    await choose_option(page, "Environment", "Origins")
    await choose_option(page, "Model Version", "V2-Flow")
    await verify_option(page, "Environment", "Origins")
    await verify_option(page, "Model Version", "V2-Flow")
    # Confirm all final states again in case selecting one option changes another.
    for controls in (DIFFICULTIES, MODES, EVENTS):
        for label, wanted in controls.items():
            loc = await find_checkbox(page, label)
            if await loc.is_checked() != wanted:
                raise RuntimeError("最終設定値の確認失敗: " + label)


def report(item, message):
    if item is not None:
        atomic_text(item / "status.txt", message)
        print(f"[{item.parent.name}/{item.name}] {message}", flush=True)


class RetryableSiteError(RuntimeError):
    """Site rejected or lost a generation before any ZIP was received."""
    def __init__(self, message, reuse_track=False):
        super().__init__(message)
        self.reuse_track = reuse_track


RETRY_RESET_GRACE = 3
RETRY_TOAST_GRACE = 1.5
RETRY_START_GRACE = 15
DOWNLOAD_RETRY_INTERVAL = 5
DOWNLOAD_RETRY_LIMIT = 3
DOWNLOAD_FINAL_GRACE = 8
GENERATION_POLL_SECONDS = 1
MAX_PROGRESS_LOOPS = 5
MIN_LOOP_WATCH_SECONDS = 30
PREPARE_STALL_SECONDS = 180
SLASH_STALL_SECONDS = 50
POLL_STALL_SECONDS = 65


def attempt_stage(state, phase, seconds):
    state["phase"] = phase
    state["deadline"] = time.monotonic() + seconds


async def track_ready(page, source):
    # Only reuse the exact song with visible, nonempty metadata. Do not rely
    # on the file input retaining its value after the site's upload handler.
    if await visible_match(page.get_by_text(source.name, exact=True)) is None:
        return False
    for label in ("Song Title", "Song Artist"):
        loc = page.get_by_role("textbox", name=label, exact=True).or_(page.get_by_placeholder(label, exact=True))
        if await loc.count() != 1 or not await loc.is_visible() or not (await loc.input_value()).strip():
            return False
    return True


async def generation_modal(page):
    return page.locator(".modal.is-active").filter(has_text=re.compile(r"Generating Level:", re.I))



class ProgressMessageWatch:
    """Count returns to a message after other messages, not repeated polling."""
    def __init__(self):
        self.last = ""
        self.visits = {}
        self.loops = 0

    def observe(self, message):
        message = " ".join(message.split()).casefold()
        if not message or message == self.last:
            return False
        self.last = message
        self.visits[message] = self.visits.get(message, 0) + 1
        loops = self.visits[message] - 1
        if loops <= self.loops:
            return False
        self.loops = loops
        return True


def progress_message(text):
    # Read the changing status below the bar, not the title or ETA.
    match = re.search(r"should\s+take\s+around\s+\d+(?:\.\d+)?\s+minutes?\s*\.?", text, re.I)
    if not match:
        return ""
    for line in text[match.end():].splitlines():
        line = re.sub(r"^\s*\d+(?:\.\d+)?\s*%\s*", "", line).strip()
        if line and not re.search(r"Click here if the download|Open the level visualizer", line, re.I):
            return line
    return ""


def estimated_loop_limit(text):
    match = re.search(r"should take around\s+(\d+(?:\.\d+)?)\s+minutes?", text, re.I)
    if not match:
        return None
    seconds = float(match.group(1)) * 60
    if seconds <= 0:
        return None
    return max(MIN_LOOP_WATCH_SECONDS, seconds * MAX_PROGRESS_LOOPS)


async def selected_file_details(upload):
    try:
        return await upload.evaluate(
            "(el) => Array.from(el.files || [], f => ({name:f.name,size:f.size,type:f.type}))",
            timeout=5000,
        )
    except Exception:
        return []


async def choose_audio(page, source, item):
    from playwright.async_api import TimeoutError as PlaywrightTimeout
    title = page.get_by_role("textbox", name="Song Title", exact=True).or_(
        page.get_by_placeholder("Song Title", exact=True))
    artist = page.get_by_role("textbox", name="Song Artist", exact=True).or_(
        page.get_by_placeholder("Song Artist", exact=True))

    async def confirm_track(timeout):
        await title.wait_for(state="visible", timeout=timeout)
        await artist.wait_for(state="visible", timeout=timeout)
        await page.get_by_text(source.name, exact=True).first.wait_for(state="visible", timeout=timeout)

    upload = await find_audio_upload(page, timeout=30)
    size = source.stat().st_size
    if not size:
        raise ValueError("音源ファイルが空です")
    # Memory-backed payload dispatches input/change in the existing page instead
    # of making Edge resolve a Windows path via the local debugging channel.
    # Playwright limits memory-backed transfers to 50 MB.
    if size < 45 * 1024 * 1024:
        payload = {"name": source.name, "mimeType": "audio/mpeg",
                   "buffer": await asyncio.to_thread(source.read_bytes)}
        report(item, f"音源選択中（データ転送 {size:,} bytes）")
    else:
        payload = str(source)
        report(item, f"音源選択中（大容量ファイル {size:,} bytes）")
    await upload.set_input_files(payload, timeout=30000)
    details = await selected_file_details(upload)
    report(item, f"音源入力欄: {len(details)} 件 / {sum(x['size'] for x in details):,} bytes")
    try:
        await confirm_track(12000)
    except PlaywrightTimeout:
        # No generation has been submitted. Retry once through the actual
        # visible upload label, with the intercepted native file chooser.
        report(item, "曲情報未表示・Or Upload Songから再選択")
        upload_text = page.get_by_text("Or Upload Song", exact=True)
        await unique(upload_text, "Or Upload Song")
        async with page.expect_file_chooser(timeout=10000) as chooser_info:
            await upload_text.click(timeout=10000)
        chooser = await chooser_info.value
        await chooser.set_files(payload, timeout=30000)
        details = await selected_file_details(await find_audio_upload(page))
        report(item, f"再選択後の音源入力欄: {len(details)} 件 / {sum(x['size'] for x in details):,} bytes")
        try:
            await confirm_track(30000)
        except PlaywrightTimeout as exc:
            raise RetryableSiteError(
                f"曲情報未表示: ファイル入力 {len(details)} 件 / "
                f"曲名欄 {await title.count()} 件 / アーティスト欄 {await artist.count()} 件"
                "（生成未実行）"
            ) from exc
    if not (await title.input_value()).strip():
        await title.fill(source.stem)
    if not (await artist.input_value()).strip():
        await artist.fill("Unknown Artist")
    if not (await title.input_value()).strip() or not (await artist.input_value()).strip():
        raise RuntimeError("曲名またはアーティスト名の入力確認失敗")
    report(item, "音源・曲情報確認 OK")


async def prepare(page, source=None, item=None):
    report(item, "既存画面を準備中")
    await page.goto(URL, wait_until="domcontentloaded", timeout=60000)
    await find_audio_upload(page, timeout=30)
    # Confirm rendering and settings before the audio change handler is used.
    await configure(page)
    report(item, "生成設定確認 OK")
    if source is not None:
        await choose_audio(page, source, item)
        await configure(page)


async def slash_block(page, control):
    # BeatSage requires a left-to-right mouse gesture, not a click.
    # The painted block occupies the middle half of its SVG viewBox.
    await control.scroll_into_view_if_needed(timeout=15000)
    outline = control.locator("#outline")
    shape = outline if await outline.count() == 1 else control
    box = await shape.bounding_box()
    viewport = await page.evaluate("() => ({width: innerWidth, height: innerHeight})")
    if not box or box["width"] < 40 or box["height"] < 40:
        raise RuntimeError("スラッシュブロックの座標を取得できません")
    # Real SVG outline: enter from outside, leave on the right. The
    # synthetic/alternate SVG without outline retains the old inside drag.
    if shape is outline:
        x1 = max(4, box["x"] - 35)
        x2 = min(viewport["width"] - 4, box["x"] + box["width"] + 25)
    else:
        x1, x2 = box["x"] + box["width"] * .15, box["x"] + box["width"] * .85
    y = box["y"] + box["height"] * .5
    if not (0 <= x1 < x2 < viewport["width"] and 0 <= y < viewport["height"]):
        raise RuntimeError("スラッシュブロックが画面内に収まっていません")
    await page.mouse.move(x1, y)
    await page.mouse.down()
    try:
        await page.mouse.move(x2, y, steps=16)
    finally:
        await page.mouse.up()


async def find_generate_control(page):
    # The live page uses a red SVG block under the Step 6 heading, not an HTML button.
    heading = page.get_by_role("heading", name=re.compile(r"^\s*Step 6\.\s*Slash to Download!\s*$", re.I))
    section = page.locator("nav.slash-level").filter(has=heading)
    slash = section.locator("svg#red")
    if await slash.count() > 0:
        return await unique(slash, "Step 6 red download block"), True
    # Alternate site layout: still require a unique explicit button, never another heading or feedback block.
    pattern = re.compile(r"^\s*(?:Generate(?:\s+(?:Level|Map|Beatmap|Beat Saber Level|Song))?|Slash to Download!?|Download(?:\s+(?:Level|Map|Beatmap))?)\s*$", re.I)
    return await unique(page.get_by_role("button", name=pattern), "Generate/Download"), False


async def visible_match(locator):
    for candidate in await locator.all():
        if await candidate.is_visible():
            return candidate
    return None


# Read one coherent DOM snapshot without Playwright locator actionability
# waits or repeated queries in an occluded/background Edge window.
GENERATION_SNAPSHOT_JS = r"""({filename, click}) => {
    const norm = s => (s || '').replace(/\s+/g, ' ').trim();
    const visible = e => {
        if (!e || !e.isConnected) return false;
        // No bounding boxes or innerText: those can force a layout pass on
        // an occluded Edge window. Check the element and its ancestors.
        for (let n=e; n; n=n.parentElement) {
            if (n.hidden || n.getAttribute('aria-hidden') === 'true') return false;
            const css = getComputedStyle(n);
            if (css.display === 'none' || css.visibility === 'hidden' || css.visibility === 'collapse') return false;
        }
        return true;
    };
    const text = e => norm(e.textContent);
    const exact = (root, pattern) => {
        const elements = Array.from(root.querySelectorAll('*')).filter(e => pattern.test(text(e)) && visible(e));
        return elements.filter(e => !elements.some(child => child !== e && e.contains(child)));
    };
    const modals = Array.from(document.querySelectorAll('.modal.is-active'))
        .filter(e => visible(e) && /Generating Level:/i.test(e.textContent));
    const modal = modals.length === 1 ? modals[0] : null;
    const pattern = /^Click here if the download didn.t begin$/i;
    let retry = null;
    if (modal) {
        const candidates = Array.from(modal.querySelectorAll('a,button,[role="link"],[role="button"]'))
            .filter(e => pattern.test(text(e)) && visible(e));
        const matches = candidates.length ? candidates : exact(modal, pattern);
        if (matches.length === 1) {
            const e = matches[0];
            if (!e.matches(':disabled,[aria-disabled="true"]') && !e.closest('[inert]')) retry = e;
        }
    }
    const bar = modal?.querySelector('progress');
    const song = !modal && Array.from(document.querySelectorAll('body *')).some(e =>
        text(e) === norm(filename) && visible(e));
    const toast = Array.from(document.querySelectorAll('body *')).some(e =>
        /Something weird happened\.\s*Try again\?/i.test(e.textContent || '') &&
        !Array.from(e.children).some(c => /Something weird happened\.\s*Try again\?/i.test(c.textContent || '')) &&
        visible(e));
    const readText = e => {
        if (e.nodeType === Node.TEXT_NODE) return e.nodeValue;
        if (e.nodeType !== Node.ELEMENT_NODE || !visible(e)) return '';
        if (e.tagName === 'BR') return '\n';
        const content = Array.from(e.childNodes).map(readText).join('');
        return /^(P|DIV|H[1-6]|SECTION|ARTICLE|HEADER|FOOTER|LI|PROGRESS|BUTTON|A)$/.test(e.tagName)
            ? '\n' + content + '\n' : content;
    };
    const modalText = modal ? readText(modal) : '';
    const result = {modal: !!modal, text: modalText || modal?.textContent || '', download: !!retry,
        percent: bar && bar.hasAttribute('value') ? Math.floor(100 * bar.value / (bar.max || 100)) : null,
        song, toast: !modal && toast, error_toast: toast, clicked: false,
        download_name: retry?.getAttribute('download') || '', download_href: retry?.getAttribute('href') || ''};
    // Re-check in the same evaluation, only click a unique completed-modal
    // download control. Never click the slash block or another page here.
    if (click && retry) { retry.click(); result.clicked = true; }
    return result;
}"""


async def generation_snapshot(page, source, click=False):
    args = {"filename": source.name, "click": click}
    # A dedicated CDP session avoids Playwright's execution-context and
    # navigation lifecycle waits during simultaneous browser downloads.
    session = getattr(page, "_bmax_status_session", None)
    if session is None:
        return await page.evaluate(GENERATION_SNAPSHOT_JS, args)
    payload = {"expression": "(" + GENERATION_SNAPSHOT_JS + ")(" + json.dumps(args) + ")",
               "returnByValue": True, "awaitPromise": False, "userGesture": click,
               "timeout": 12000}
    try:
        response = await asyncio.wait_for(session.send("Runtime.evaluate", payload), timeout=18)
    except (TimeoutError, asyncio.TimeoutError) as exc:
        raise RetryableSiteError("CDP直接照会がタイムアウト（生成・ZIP状態を再確認）", reuse_track=True) from exc
    if response.get("exceptionDetails") or not isinstance(response.get("result", {}).get("value"), dict):
        raise RetryableSiteError("CDP直接照会が一時的に失敗（生成・ZIP状態を再確認）", reuse_track=True)
    return response["result"]["value"]


async def attach_status_sessions(pages):
    async def attach(page):
        page._bmax_status_session = await asyncio.wait_for(page.context.new_cdp_session(page), timeout=15)
        await asyncio.wait_for(page._bmax_status_session.send("Runtime.evaluate", {
            "expression":"1", "returnByValue":True}), timeout=15)
    await asyncio.gather(*(attach(p) for p in pages))
    print(f"生成監視: {len(pages)}画面の独立CDPセッションに接続済み", flush=True)


async def generate_once(page, source, item, timeout, event, state):
    from playwright.async_api import TimeoutError as PlaywrightTimeout
    attempt_stage(state, "準備", PREPARE_STALL_SECONDS)
    resume_monitor = False
    reuse = state.pop("reuse", False)
    state["recovering"] = reuse
    try:
        reused = False
        if reuse and state.get("submitted"):
            snapshot = await generation_snapshot(page, source)
            resume_monitor = snapshot["modal"]
            if resume_monitor:
                report(item, "生成画面が復帰・再スラッシュせずZIP待ちを再開")
                reused = True
            elif await track_ready(page, source):
                report(item, "曲選択済みの画面を検知・再アップロードせず再スラッシュ準備")
                await configure(page)
                reused = await track_ready(page, source)
                if reused:
                    resume_monitor = (await generation_snapshot(page, source))["modal"]
        if not reused:
            await prepare(page, source, item)
    except PlaywrightTimeout as exc:
        raise RetryableSiteError("音源・サイトの準備がタイムアウトしました", reuse_track=reuse and state.get("submitted",False)) from exc
    if event.done():
        return
    attempt_stage(state, "スラッシュ", SLASH_STALL_SECONDS)
    button, is_slash = (None, True) if resume_monitor else await find_generate_control(page)
    if not resume_monitor:
        await button.wait_for(state="visible", timeout=30000)
    if (item.parent / "cancel").exists():
        atomic_text(item / TERMINAL, "CANCELED\n生成送信前に停止")
        return
    started = time.monotonic()
    original = (await button.text_content() or "").strip() if button is not None else ""
    if event.done():
        return
    if not resume_monitor:
        report(item, "再スラッシュ操作中" if reused and is_slash else "生成開始操作中")
        # One submission per attempt; wait for ZIP or confirmed failure.
        state["submitted"] = True
        if is_slash:
            await slash_block(page, button)
        else:
            await button.click(timeout=30000)
        if is_slash:
            report(item, "スラッシュ操作完了・生成開始を確認中")
    clicked_download = False
    download_attempts = 0
    last_download_click = None
    confirmed = resume_monitor
    confirmed_at = started if resume_monitor else None
    loop_limit = None
    watch = ProgressMessageWatch()
    completed_at = None
    last_percent = -10
    reset_since = toast_since = None
    while not event.done():
        attempt_stage(state, "生成状態監視", POLL_STALL_SECONDS)
        now = time.monotonic()
        if now - started > timeout and completed_at is None and not event.done():
            raise RetryableSiteError("生成/ZIP待機タイムアウト")
        if is_slash:
            state["detail"] = "CDP直接照会" if getattr(page, "_bmax_status_session", None) is not None else "画面照会"
            snap = await generation_snapshot(page, source)
            state["detail"] = "状態判定"
            now = time.monotonic()
            if snap["modal"]:
                reset_since = toast_since = None
                if not confirmed:
                    report(item, "BeatSage生成開始確認 OK")
                    confirmed = True
                    confirmed_at = now
                modal_text = snap["text"]
                if loop_limit is None:
                    loop_limit = estimated_loop_limit(modal_text)
                # A full bar is not completion evidence; the visible download
                # control or ZIP event is required.
                download_ready = snap["download"]
                if download_ready:
                    if completed_at is None:
                        completed_at = now
                        report(item, "生成完了・ZIP受信待ち")
                    due = completed_at + DOWNLOAD_RETRY_INTERVAL if last_download_click is None else last_download_click + DOWNLOAD_RETRY_INTERVAL
                    if download_attempts < DOWNLOAD_RETRY_LIMIT and now >= due and not event.done():
                        download_attempts += 1
                        last_download_click = now
                        report(item, f"生成済みZIPの再取得 {download_attempts}/{DOWNLOAD_RETRY_LIMIT}（再生成なし）")
                        if not event.done():
                            # One recovery click at a time for pages sharing a
                            # browser profile. Never wait for a new download
                            # while holding the lock.
                            lock = getattr(page.context, "_bmax_download_click_lock", None)
                            if lock is None:
                                lock = page.context._bmax_download_click_lock = asyncio.Lock()
                            state["detail"] = "ZIP再取得操作"
                            async with lock:
                                result = {"clicked": False} if event.done() else await generation_snapshot(page, source, click=True)
                            if not result["clicked"] and not event.done():
                                report(item, "ZIP再取得操作前に画面が変化・再確認します")
                    elif download_attempts >= DOWNLOAD_RETRY_LIMIT and now >= last_download_click + DOWNLOAD_FINAL_GRACE and not event.done():
                        raise RetryableSiteError("生成完了後もZIPを受信できませんでした")
                else:
                    completed_at = None
                    percent = snap["percent"]
                    if percent is not None and (percent >= last_percent + 10 or (percent == 100 and last_percent != 100)):
                        report(item, f"BeatSage生成中 {percent}%")
                        last_percent = percent
                    message = progress_message(modal_text)
                    if watch.observe(message):
                        report(item, f"進捗メッセージ周回 {watch.loops}/{MAX_PROGRESS_LOOPS}: {message}")
                        if watch.loops >= MAX_PROGRESS_LOOPS and not event.done():
                            raise RetryableSiteError("進捗メッセージが5周したため曲選択からやり直します")
                    if loop_limit is not None and now - confirmed_at >= loop_limit and not event.done():
                        raise RetryableSiteError(f"予想生成時間の5倍（{loop_limit:.0f}秒）を超過したため曲選択からやり直します")
            else:
                completed_at = None
                # A visible error toast or lost generation modal is a site
                # reset. Never interpret a hidden/old toast as a new failure.
                toast_visible = snap["toast"]
                song_present = snap["song"]
                reason = "生成前に戻された（曲選択済み）" if song_present else "曲選択が解除された"
                if toast_visible:
                    if toast_since is None:
                        toast_since = now
                        report(item, "生成エラー表示を検知: " + reason)
                    elif now - toast_since >= RETRY_TOAST_GRACE and not event.done():
                        raise RetryableSiteError("BeatSage生成エラー: " + reason, reuse_track=song_present)
                else:
                    toast_since = None
                if confirmed or not song_present:
                    if reset_since is None:
                        reset_since = now
                        report(item, "画面復帰検知: " + reason)
                    elif now - reset_since >= RETRY_RESET_GRACE and not event.done():
                        raise RetryableSiteError(reason + "（ZIP未受信）", reuse_track=song_present)
                if not confirmed and now - started > RETRY_START_GRACE and not event.done():
                    raise RetryableSiteError("スラッシュ後に生成開始を確認できません", reuse_track=song_present)
        if not is_slash and re.search("generate", original, re.I) and not clicked_download:
            download_button = page.get_by_role("button", name=re.compile(r"^\s*Download(?:\s+(?:Level|Map|Beatmap|ZIP))?\s*$", re.I))
            if await download_button.count() == 1 and await download_button.is_visible() and await download_button.is_enabled():
                await download_button.click(timeout=30000)
                clicked_download = True
        await asyncio.sleep(GENERATION_POLL_SECONDS)


async def store_download(download, item, output):
    report(item, "ZIPダウンロード検知")
    if not download.suggested_filename.lower().endswith(".zip"):
        raise RuntimeError("ZIP以外のダウンロードを検出しました")
    zipname = archive_name(download.suggested_filename) + ".zip"
    zip_path = item / zipname
    # Keep the download local, then send the retained ZIP once. The extractor
    # also uses this local ZIP, never reads it back from the SMB queue.
    recovery = LOCAL / "downloads"
    recovery.mkdir(parents=True, exist_ok=True)
    directory = Path(tempfile.mkdtemp(prefix="beatsage-", dir=recovery))
    local_zip = directory / zipname
    saved = False
    try:
        started = time.monotonic()
        await asyncio.wait_for(download.save_as(str(local_zip)), timeout=180)
        report(item, f"ZIPローカル保存完了 {time.monotonic()-started:.1f}秒 / {local_zip.stat().st_size:,} bytes")
        started = time.monotonic()
        report(item, "ZIP書庫を共有キューへ保存中")
        await asyncio.to_thread(archive_received_zip, local_zip, zip_path)
        saved = True
        report(item, f"ZIP共有保存完了 {time.monotonic()-started:.1f}秒")
        final = await asyncio.to_thread(extract_archive, local_zip, output, zipname, lambda message: report(item, message))
        atomic_text(item / TERMINAL, "OK\n" + final)
        report(item, "書庫別解凍完了: " + final)
    finally:
        if saved or not local_zip.exists():
            shutil.rmtree(directory, ignore_errors=True)
        else:
            print("ZIP共有保存失敗・ローカル保管先: " + str(local_zip), flush=True)


def retry_delay(failures):
    # Back off repeated transient server failures; do not hammer the service.
    return min(120, 5 * 2 ** min(failures - 1, 5)) + (uuid.uuid4().int % 4000) / 1000


async def watched_attempt(page, source, item, timeout, event, state):
    attempt_stage(state, "準備", PREPARE_STALL_SECONDS)
    task = asyncio.create_task(generate_once(page, source, item, timeout, event, state))
    try:
        while True:
            done, _ = await asyncio.wait((task,event), timeout=1, return_when=asyncio.FIRST_COMPLETED)
            if event in done:
                return
            if task in done:
                await task
                return
            if time.monotonic() >= state["deadline"]:
                phase = state.get("phase","準備")
                raise RetryableSiteError(
                    phase + "の操作応答が途絶えました" + ("（" + state["detail"] + "）" if state.get("detail") else ""),
                    reuse_track=state.get("submitted",False) and (phase in ("スラッシュ","生成状態監視") or state.get("recovering",False))
                )
    finally:
        if not task.done():
            task.cancel()
        # Retrieve exceptions without hiding the original error.
        await asyncio.gather(task, return_exceptions=True)


def transient_browser_error(exc, page):
    from playwright.async_api import Error as PlaywrightError
    if not isinstance(exc, PlaywrightError):
        return False
    if page.is_closed():
        return False
    msg = str(exc).casefold()
    return any(x in msg for x in ("timeout","timed out","execution context was destroyed","cannot find context with specified id"))


async def generate(page, source, item, output, timeout):
    from playwright.async_api import TimeoutError as PlaywrightTimeout
    failures = 0
    event = asyncio.get_running_loop().create_future()
    state = {"submitted": False}

    def on_download(download):
        if state["submitted"] and not event.done() and download.suggested_filename.lower().endswith(".zip"):
            event.set_result(download)

    # Keep the listener alive through retry cooldowns: a late ZIP from this same
    # song/slot is still a success and prevents another generation.
    page.on("download", on_download)
    try:
        while True:
            if event.done():
                await store_download(event.result(), item, output)
                return
            if (item.parent / "cancel").exists():
                atomic_text(item / TERMINAL, "CANCELED\n再生成前に停止")
                report(item, "停止")
                return
            try:
                await watched_attempt(page, source, item, timeout, event, state)
            except Exception as exc:
                if not isinstance(exc,(RetryableSiteError,PlaywrightTimeout)) and not transient_browser_error(exc,page):
                    raise
                state["reuse"] = getattr(exc,"reuse_track",False) or (
                    not isinstance(exc,RetryableSiteError) and state.get("submitted",False) and (state.get("phase") in ("スラッシュ","生成状態監視") or state.get("recovering",False))
                )
                failures += 1
                wait = retry_delay(failures)
                report(item, f"生成失敗: {exc} / {failures}回目 / {wait:.0f}秒後に再試行")
                deadline = time.monotonic() + wait
                while True:
                    if event.done():
                        await store_download(event.result(), item, output)
                        return
                    if (item.parent / "cancel").exists():
                        atomic_text(item / TERMINAL, "CANCELED\n再生成前に停止")
                        report(item, "停止")
                        return
                    if update_requested():
                        (item / "claim").rmdir()
                        report(item, "更新後に再生成を再開")
                        return
                    remaining = deadline - time.monotonic()
                    if remaining <= 0:
                        break
                    await asyncio.sleep(min(1, remaining))
            else:
                if event.done():
                    await store_download(event.result(), item, output)
                return
    finally:
        page.remove_listener("download", on_download)


EDGE_CHANNEL = "remote-debugging://msedge"
EDGE_CONNECT_TIMEOUT = 30000


class EdgeConnectionError(RuntimeError):
    """No connection to the user's existing browser; no jobs have started."""


def edge_timeout(exc):
    from playwright.async_api import TimeoutError as PlaywrightTimeout
    return isinstance(exc, (PlaywrightTimeout, TimeoutError))


def diagnostic_ws_endpoint(error):
    # Accept only the loopback browser websocket observed by Playwright.
    # Never connect to a URL scraped from a page or a remote host.
    matches = re.findall(
        r"ws://(?:localhost|127\.0\.0\.1):(\d{1,5})/devtools/browser/([A-Za-z0-9-]+)",
        str(error)
    )
    if not matches:
        return None
    port, token = matches[-1]
    if not 1 <= int(port) <= 65535:
        return None
    return f"ws://127.0.0.1:{port}/devtools/browser/{token}"


# Use the Node runtime bundled with the installed Playwright; no pip install,
# browser launch, proxy, extension, or change to remote-debugging permissions.
# Only browser version, target list and a non-mutating expression are requested.
EDGE_DIAGNOSTIC_JS = r"""
(async () => {
  let ws, id = 0;
  const pending = new Map();
  const report = {stage: 'websocket', version: '', count: 0, checked: 0, bad: []};
  const finish = (status) => {
    report.status = status;
    console.log(JSON.stringify(report));
    if (ws) ws.close();
    setTimeout(() => process.exit(0), 100);
  };
  try {
    ws = new WebSocket(process.argv[1]);
    ws.addEventListener('message', ev => {
      try {
        const m = JSON.parse(ev.data);
        const p = pending.get(m.id);
        if (!p) return;
        pending.delete(m.id); clearTimeout(p.timer);
        if (m.error) p.reject(new Error('CDP error ' + m.error.code));
        else p.resolve(m.result || {});
      } catch (_) {}
    });
    await new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('WebSocket timeout')), 10000);
      ws.addEventListener('open', () => { clearTimeout(timer); resolve(); }, {once:true});
      ws.addEventListener('error', () => { clearTimeout(timer); reject(new Error('WebSocket error')); }, {once:true});
      ws.addEventListener('close', () => { clearTimeout(timer); reject(new Error('WebSocket closed')); }, {once:true});
    });
    function call(method, params = {}, sessionId = undefined) {
      return new Promise((resolve,reject) => {
        const n = ++id;
        const timer = setTimeout(() => { pending.delete(n); reject(new Error('timeout')); }, 6500);
        pending.set(n,{resolve,reject,timer});
        try { ws.send(JSON.stringify({id:n,method,params,sessionId})); }
        catch (e) { clearTimeout(timer); pending.delete(n); reject(e); }
      });
    }
    report.stage = 'Browser.getVersion';
    const v = await call('Browser.getVersion');
    report.version = String(v.product || '').slice(0,100);
    report.stage = 'Target.getTargets';
    const t = await call('Target.getTargets');
    const pages = (t.targetInfos || []).filter(p => p.type === 'page');
    report.count = pages.length;
    report.stage = 'page response';
    // Test in parallel so one hung renderer cannot block every other check.
    // A cap avoids a flood of debugger sessions on very large browsers.
    const inspected = pages.slice(0,32);
    await Promise.all(inspected.map(async (p,i) => {
      let session;
      let phase = 'attach';
      try {
        const a = await call('Target.attachToTarget',{targetId:p.targetId,flatten:true});
        session = a.sessionId;
        phase = 'Runtime.evaluate';
        await call('Runtime.evaluate',{expression:'1',returnByValue:true},session);
      } catch(e) {
        // The tab title is displayed only locally so the user can find it;
        // no URL, page content, cookies, or title for healthy tabs is logged.
        report.bad.push({index:i+1,beatSage:String(p.url||'').startsWith('https://beatsage.com/'),
          title:String(p.title || '(no title)').replace(/[\r\n\x00-\x1f]/g,' ').slice(0,100),phase,error:String(e.message||e).slice(0,80)});
      } finally {
        report.checked++;
      }
    }));
    // Closing this websocket detaches diagnostic sessions, not browser tabs.
    finish(report.bad.length ? 'unresponsive' : report.checked !== report.count ? 'partial' : 'ok');
  } catch(e) {
    report.error = String(e.message||e).slice(0,120);
    finish('failed');
  }
})();
"""


async def diagnose_edge(error):
    from importlib.metadata import version
    endpoint = diagnostic_ws_endpoint(error)
    print("接続診断: Playwright " + version("playwright"), flush=True)
    if endpoint is None:
        print("診断対象のローカルWebSocketを特定できませんでした。", flush=True)
        return False
    print("Edgeの基本応答と各タブの生存確認（最大35秒・生成/更新/終了なし）", flush=True)
    try:
        from playwright._impl._driver import compute_driver_executable
        node, _ = compute_driver_executable()
        run = await asyncio.to_thread(
            subprocess.run, [node, "-e", EDGE_DIAGNOSTIC_JS, endpoint],
            capture_output=True, text=True, encoding="utf-8", errors="replace",
            timeout=35, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)
        )
        if run.returncode != 0 or not run.stdout.strip():
            print("診断用WebSocketクライアントを実行できませんでした。", flush=True)
            return False
        result = json.loads(run.stdout.strip().splitlines()[-1])
    except Exception as exc:
        print("接続診断失敗: " + type(exc).__name__, flush=True)
        return False
    print(f"CDP診断: {result.get('status')} / {result.get('stage')} / {result.get('version') or 'Edgeバージョン未取得'}", flush=True)
    print(f"ページ応答: {result.get('checked',0)} / {result.get('count',0)} 件確認", flush=True)
    for tab in result.get("bad", []):
        kind = "BeatSage" if tab.get("beatSage") else "その他のタブ"
        print(f"応答なし・要確認 [{kind}] {tab.get('title')} / {tab.get('phase')} / {tab.get('error')}", flush=True)
    if result.get("bad"):
        print("該当タブのみ、未保存の作業や生成がないことを確認して手動で再読み込みしてください。", flush=True)
        print("ログを共有する場合、非公開タブのタイトルは伏せて構いません。", flush=True)
    elif result.get("status") == "failed":
        print("ブラウザ自体の応答に問題があります: " + str(result.get("error","")), flush=True)
    elif result.get("status") == "partial":
        print("タブ数が多いため一部のみ確認しました。", flush=True)
    return result.get("status") == "ok" and result.get("count",0) > 0


# A private loopback relay replaces only browser-wide automatic attachment with
# explicit attachments to the existing BeatSage tabs. All page commands/events
# still use the actual Chromium CDP and Playwright's normal locator/download API.
EDGE_TARGET_RELAY_JS = r"""
const path = require('path');
const crypto = require('crypto');
const cli = process.argv[1], endpoint = process.argv[2], required = Number(process.argv[3]);
const {ws: WS, wsServer: Server} = require(path.join(path.dirname(cli),'lib','utilsBundle.js'));
const secret = crypto.randomBytes(24).toString('hex');
const server = new Server({host:'127.0.0.1',port:0,path:'/'+secret});
let client, upstream, sequence=0, stopping=false;
const pending = new Map(), allowed = new Set(), sessions = new Set();
const rootBrowserSessions = new Set();
function stop() {
  if(stopping)return; stopping=true;
  if(upstream)upstream.terminate();
  if(client)client.terminate();
  server.close();
  setTimeout(()=>process.exit(0),100);
}
process.stdin.resume();
process.stdin.on('end',stop);
process.stdin.on('error',stop);
server.on('error',stop);
server.on('listening',()=>console.log('ws://127.0.0.1:'+server.address().port+'/'+secret));
function sendClient(m){if(client&&client.readyState===WS.OPEN)client.send(JSON.stringify(m));}
function request(method,params,sessionId,timeout=15000){
  return new Promise((resolve,reject)=>{
    const id=++sequence;
    const timer=setTimeout(()=>{pending.delete(id);reject(new Error(method+' timeout'));},timeout);
    pending.set(id,{resolve,reject,timer,method});
    try{upstream.send(JSON.stringify({id,method,params,sessionId}));}
    catch(e){clearTimeout(timer);pending.delete(id);reject(e);}
  });
}
function onUpstream(data){
  let m;try{m=JSON.parse(data.toString());}catch{return;}
  if(m.id!==undefined){
    const p=pending.get(m.id);
    if(!p)return;
    pending.delete(m.id);clearTimeout(p.timer);
    if(m.error)p.reject(new Error(p.method+': '+String(m.error.message||m.error.code)));
    else p.resolve(m.result||{});
    return;
  }
  if(m.method==='Target.attachedToTarget'){
    const t=m.params.targetInfo, sid=m.params.sessionId;
    if(!m.sessionId&&!allowed.has(t.targetId))return;
    if(m.sessionId&&!sessions.has(m.sessionId)&&!rootBrowserSessions.has(m.sessionId))return;
    sessions.add(sid);
  }else if(m.method==='Target.detachedFromTarget'){
    if(!sessions.has(m.params.sessionId)&&!rootBrowserSessions.has(m.params.sessionId))return;
    sessions.delete(m.params.sessionId);rootBrowserSessions.delete(m.params.sessionId);
  }else if(m.sessionId&&!sessions.has(m.sessionId)&&!rootBrowserSessions.has(m.sessionId))return;
  else if(!m.sessionId&&m.method&&m.method.startsWith('Target.')&&m.params?.targetInfo&&!allowed.has(m.params.targetInfo.targetId))return;
  sendClient(m);
}
let attachPromise;
async function attachSelected(){
  const list=await request('Target.getTargets',{});
  const pages=(list.targetInfos||[]).filter(t=>t.type==='page'&&String(t.url||'').startsWith('https://beatsage.com/'));
  if(pages.length!==required)throw new Error('BeatSage target count '+pages.length+'; expected '+required);
  pages.forEach(t=>allowed.add(t.targetId));
  // Explicit flatten attach does not freeze any target waiting for a debugger.
  await Promise.all(pages.map(async t=>{
    const a=await request('Target.attachToTarget',{targetId:t.targetId,flatten:true});
    if(!a.sessionId||!sessions.has(a.sessionId))throw new Error('Missing target attachment event');
  }));
}
async function handle(m){
  const method=m.method,params=m.params||{},sid=m.sessionId;
  if(['Browser.close','Target.closeTarget','Target.createTarget','Target.createBrowserContext','Target.disposeBrowserContext'].includes(method))
    throw new Error('BMAX relay forbids opening or closing browser targets');
  if(sid&&!sessions.has(sid)&&!rootBrowserSessions.has(sid))throw new Error('Unselected target session');
  if(!sid&&method==='Target.setAutoAttach'){
    if(!params.autoAttach)throw new Error('Unexpected disable auto attach');
    await (attachPromise||(attachPromise=attachSelected()));
    return {};
  }
  if(!sid&&method==='Target.getTargets'){
    const r=await request(method,params);
    return {targetInfos:(r.targetInfos||[]).filter(t=>allowed.has(t.targetId))};
  }
  if(method==='Target.attachToTarget'&&!allowed.has(params.targetId))throw new Error('Unselected target');
  const result=await request(method,params,sid,method==='Runtime.evaluate'||method==='Runtime.callFunctionOn'?60000:30000);
  if(method==='Target.attachToBrowserTarget'&&result.sessionId)rootBrowserSessions.add(result.sessionId);
  return result;
}
server.on('connection',socket=>{
  if(client){socket.close(1008,'busy');return;}
  client=socket;
  upstream=new WS(endpoint);
  const ready=new Promise((resolve,reject)=>{
    upstream.once('open',resolve);upstream.once('error',reject);
  });
  upstream.on('message',onUpstream);
  upstream.on('close',stop);
  client.on('close',stop);client.on('error',stop);
  client.on('message',async raw=>{
    let m;try{m=JSON.parse(raw.toString());await ready;const result=await handle(m);sendClient({id:m.id,result,sessionId:m.sessionId});}
    catch(e){if(m&&m.id!==undefined)sendClient({id:m.id,sessionId:m.sessionId,error:{code:-32000,message:String(e.message||e)}});}
  });
  ready.catch(stop);
});
"""


async def stop_target_relay(process):
    if process is None:
        return
    if process.stdin:
        process.stdin.close()
    try:
        await asyncio.wait_for(process.wait(), timeout=3)
    except asyncio.TimeoutError:
        process.kill()
        await process.wait()


async def connect_selected_targets(pw, error, probe, slots, native=True):
    endpoint = diagnostic_ws_endpoint(error)
    if not endpoint:
        raise EdgeConnectionError("既存EdgeのローカルWebSocketを特定できません")
    from playwright._impl._driver import compute_driver_executable
    node, cli = compute_driver_executable()
    process = await asyncio.create_subprocess_exec(
        node, "-e", EDGE_TARGET_RELAY_JS, cli, endpoint, str(slots),
        stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE,
        stderr=asyncio.subprocess.DEVNULL,
        creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0)
    )
    try:
        line = await asyncio.wait_for(process.stdout.readline(), timeout=8)
        relay = line.decode("ascii").strip()
        if not re.fullmatch(r"ws://127\.0\.0\.1:\d{1,5}/[0-9a-f]{48}", relay):
            raise EdgeConnectionError("BeatSage限定接続の中継を起動できません")
        print(f"BeatSage限定接続: 既存{slots}画面へ直接接続（その他のページを初期化しません）", flush=True)
        browser = await pw.chromium.connect_over_cdp(relay, no_defaults=native or probe, is_local=True, timeout=25000)
        browser._bmax_relay = process
        return browser
    except BaseException:
        await stop_target_relay(process)
        raise


async def connect_existing_edge(pw, endpoint, probe, slots):
    print("既存Edge接続確認（最大30秒） / Edgeに接続許可が表示された場合は確認してください", flush=True)
    try:
        return await pw.chromium.connect_over_cdp(endpoint, no_defaults=True, is_local=True, timeout=EDGE_CONNECT_TIMEOUT)
    except Exception as exc:
        if not edge_timeout(exc):
            raise EdgeConnectionError(str(exc)) from exc
        # The browser-level websocket is reachable but whole-browser attach
        # may hang on auto-attach or an unrelated page. Try only the selected
        # existing BeatSage targets; never retry an explicit permission denial.
        if diagnostic_ws_endpoint(exc):
            try:
                print("全タブ初期化を避け、BeatSage限定接続へ切り替えます。", flush=True)
                return await connect_selected_targets(pw, exc, probe, slots)
            except Exception as retry:
                print("BeatSage限定接続失敗: " + str(retry), flush=True)
                await diagnose_edge(exc)
                raise EdgeConnectionError("BeatSage限定接続: " + str(retry)) from retry
        await diagnose_edge(exc)
        raise EdgeConnectionError(str(exc)) from exc


def local_endpoint(config):
    endpoint = config.get("cdp_endpoint", "").strip()
    if not endpoint or endpoint in ("msedge", EDGE_CHANNEL):
        return EDGE_CHANNEL
    if re.fullmatch(r"http://(?:127\.0\.0\.1|localhost):\d{1,5}", endpoint):
        if 1 <= int(endpoint.rsplit(":", 1)[1]) <= 65535:
            return endpoint
    raise ValueError("CDPは既存のローカルEdgeのみ指定可能です")


async def browser_pages(pw, config, probe=False):
    endpoint = local_endpoint(config)
    print("既存Edgeへ接続: " + endpoint, flush=True)
    if endpoint == EDGE_CHANNEL:
        browser = await connect_existing_edge(pw, endpoint, probe, config["slots"])
    else:
        try:
            browser = await pw.chromium.connect_over_cdp(
                endpoint, no_defaults=True, is_local=True, timeout=15000
            )
        except Exception as exc:
            # Modern Edge may not expose the legacy HTTP discovery endpoint.
            # Only the known local default port is eligible for channel fallback.
            if endpoint in ("http://127.0.0.1:9222", "http://localhost:9222") and ("404" in str(exc) or edge_timeout(exc)):
                print("従来のHTTP照会に失敗: 既存Edgeのチャンネル接続へ切り替えます", flush=True)
                browser = await connect_existing_edge(pw, EDGE_CHANNEL, probe, config["slots"])
            elif edge_timeout(exc):
                browser = await connect_existing_edge(pw, endpoint, probe, config["slots"])
            else:
                raise EdgeConnectionError(str(exc)) from exc
    pages = [p for c in browser.contexts for p in c.pages if p.url.startswith(URL)]
    count = len(pages)
    required = config["slots"]
    if count != required:
        await stop_target_relay(getattr(browser,"_bmax_relay",None))
        raise RuntimeError(
            f"既存BeatSage画面は {count} 件です。必要数は {required} 件。"
            "対象を一意にできないため停止します（新規ウィンドウ起動なし）"
        )
    print(f"既存BeatSage {count}画面に接続しました。新規起動・配置変更なし。", flush=True)
    return browser, pages, False


async def restore_download_behavior(browser):
    # Playwright's existing-context download capture temporarily uses its
    # managed download directory. Return Edge to normal downloads on exit.
    session = None
    try:
        session = await browser.new_browser_cdp_session()
        await session.send("Browser.setDownloadBehavior", {"behavior": "default", "eventsEnabled": False})
    except Exception as exc:
        print("Edgeダウンロード設定の復元を確認できません:", exc, flush=True)
    finally:
        if session is not None:
            try:
                await session.detach()
            except Exception:
                pass


def update_requested():
    """Honor a stop marker only while the updater actually owns its lock."""
    marker = LOCAL / "update.request"
    if not marker.exists():
        return False
    import msvcrt
    with (LOCAL / "update.lock").open("a+b") as handle:
        if handle.tell() == 0:
            handle.write(b"0")
            handle.flush()
        handle.seek(0)
        try:
            msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            return True
        # Updater was interrupted: ignore the stale marker.
        return False


async def worker(page, queue, output, config, lock, occupied, drained=None):
    while True:
        item = job = None
        async with lock:
            if drained is not None and drained.is_set():
                return
            if update_requested():
                # Idle workers wait without claiming until active attempts drain.
                # If the updater cancels before then, the entire pool can resume.
                if not occupied:
                    if drained is not None:
                        drained.set()
                    return
            else:
                for j, i in pending_items(queue):
                    if i in occupied:
                        continue
                    if claim_item(j, i):
                        job, item = j, i
                        occupied.add(i)
                        break
        if item is None:
            await asyncio.sleep(2)
            continue
        try:
            original = audio_source(job, item)
            atomic_text(item / "status.txt", "ブラウザ準備中")
            # Avoid browser issues with network paths; only one selected MP3 is copied.
            with tempfile.TemporaryDirectory(prefix="beatsage-") as temp:
                source = Path(temp) / original.name
                await asyncio.to_thread(shutil.copy2, original, source)
                await generate(page, source, item, output, config["timeout_seconds"])
        except Exception as e:
            message = type(e).__name__ + ": " + str(e)
            print(item, message, flush=True)
            atomic_text(item / TERMINAL, "ERROR\n" + message)
            try:
                await page.screenshot(path=str(item / "error.png"), timeout=5000)
            except Exception:
                pass
        finally:
            occupied.discard(item)


def load_config():
    config = json.loads((LOCAL / "config.json").read_text(encoding="utf-8-sig"))
    if not 1 <= int(config["slots"]) <= 8 or not 60 <= int(config["timeout_seconds"]) <= 7200:
        raise ValueError("slots=1～8 / timeout_seconds=60～7200")
    queue, output = Path(config["queue"]), Path(config["output"])
    if not queue.is_dir() or not output.is_dir():
        raise ValueError("共有キューまたは解凍先が存在しません")
    if queue.resolve() == output.resolve() or queue.resolve() in output.resolve().parents or output.resolve() in queue.resolve().parents:
        raise ValueError("キューと解凍先は独立したフォルダにしてください")
    return config, queue, output


# Native Edge download workflow: the directory, not a browser download event,
# is the source of truth. Never move/delete pre-existing ZIPs.
NATIVE_MAP_FILES = {"info.dat", "song.ogg", "cover.jpg", "expertplus.dat"}


def native_filename_key(name):
    name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", str(name)).strip(" .")
    return re.sub(r" \(\d+\)(?=\.zip$)", "", name, flags=re.I).casefold()


def native_baseline(directory):
    return {p.name.casefold() for p in directory.iterdir()
            if p.is_file() and p.suffix.casefold() == ".zip"}


def inspect_native_archive(path, titles):
    """Reject incomplete, unrelated or non-Expert+ archives; retain the file."""
    before = path.stat()
    if before.st_size <= 0 or before.st_size > 128 * 1024 * 1024:
        return None
    with zipfile.ZipFile(path) as z:
        entries, expected, _ = validated_zip(z)
        if set(expected) != NATIVE_MAP_FILES or len(entries) != 4:
            return None
        info_path = next(e.filename for e in entries if e.filename.casefold() == "info.dat")
        if z.getinfo(info_path).file_size > 1024 * 1024:
            return None
        info = json.loads(z.read(info_path).decode("utf-8-sig"))
        title = str(info.get("_songName", info.get("songName", ""))).strip().casefold()
        if title not in titles or z.testzip() is not None:
            return None
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    after = path.stat()
    if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
        return None
    return {"path": path, "sha": digest, "size": after.st_size,
            "key": native_filename_key(path.name)}


def scan_native_archives(directory, baseline, titles, cache):
    result = []
    for path in directory.iterdir():
        if path.suffix.casefold() != ".zip" or path.name.casefold() in baseline:
            continue
        try:
            st = path.stat()
            fingerprint = (st.st_size, st.st_mtime_ns, tuple(sorted(titles)))
            entry = cache.get(path)
            if entry is None or entry[0] != fingerprint:
                valid = inspect_native_archive(path, titles)
                if valid is None:
                    continue
                entry = cache[path] = (fingerprint, valid)
            result.append(entry[1])
        except (OSError, ValueError, RuntimeError, zipfile.BadZipFile, UnicodeError):
            # Browser may still be writing; don't count until fully readable.
            continue
    return sorted(result, key=lambda x: x["path"].name.casefold())


def match_native_archives(slots, archives):
    """Prioritize per-tab blob digest, then exact download name. One path per slot."""
    used, result, fallback_hashes = set(), {}, set()
    for slot in sorted(slots, key=lambda s: not bool(s.get("sha"))):
        if not slot.get("complete") or not slot.get("name"):
            continue
        key = native_filename_key(slot["name"])
        for arc in archives:
            if arc["path"] in used or arc["key"] != key:
                continue
            if slot.get("sha"):
                if arc["sha"] != slot["sha"]:
                    continue
            elif arc["sha"] in fallback_hashes:
                # A repeated click may create a duplicate of an existing ZIP.
                continue
            result[slot["item"]] = arc
            used.add(arc["path"])
            fallback_hashes.add(arc["sha"])
            break
    return result


class NativeDownload:
    def __init__(self, archive):
        self.archive = archive
        self.suggested_filename = archive["path"].name

    async def save_as(self, path):
        def copy_check():
            shutil.copyfile(self.archive["path"], path)
            if hashlib.sha256(Path(path).read_bytes()).hexdigest() != self.archive["sha"]:
                raise ValueError("ネイティブZIPが照合後に変更されました")
        await asyncio.to_thread(copy_check)


async def native_choose_audio(page, source, item):
    # Use a local absolute path via native chooser, as in the verified workflow.
    upload = await find_audio_upload(page, timeout=30)
    try:
        async with page.expect_file_chooser(timeout=10000) as chooser_info:
            if await upload.is_visible():
                await upload.click(timeout=6000)
            else:
                await page.get_by_text("Or Upload Song", exact=True).click(timeout=6000)
        chooser = await chooser_info.value
        await chooser.set_files(str(source.resolve()), timeout=30000)
        await page.get_by_text(source.name, exact=True).first.wait_for(state="visible",timeout=15000)
        if await track_ready(page, source):
            report(item, "ローカル絶対パスの曲選択確認 OK")
            return
    except Exception as exc:
        report(item, "ファイル選択ダイアログ方式を再確認: " + type(exc).__name__)
    # Alternate proven upload path remains available only if needed.
    if not await track_ready(page, source):
        await choose_audio(page, source, item)


async def native_submit(slot, source, fresh=False):
    page, item = slot["page"], slot["item"]
    if fresh or not await track_ready(page, source):
        await page.goto(URL,wait_until="domcontentloaded",timeout=60000)
        await configure(page)
        await native_choose_audio(page, source, item)
    await configure(page)
    if not await track_ready(page, source):
        raise RetryableSiteError("曲・設定の再確認が必要です", reuse_track=True)
    title = page.get_by_role("textbox", name="Song Title", exact=True).or_(
        page.get_by_placeholder("Song Title", exact=True))
    slot["title"] = (await title.input_value()).strip().casefold()
    button, slash = await find_generate_control(page)
    if not slash:
        raise RuntimeError("スラッシュブロックがありません")
    slot.update(attempts=slot["attempts"]+1, submitted=True, started=time.monotonic(),
                confirmed=False, complete=False, name="", sha="", last_percent=None,
                watch=ProgressMessageWatch(), click_at=0, clicked=0)
    report(item, f"スラッシュ操作 {slot['attempts']}回目")
    await slash_block(page, button)


async def native_blob_digest(page, href):
    # Read only the already-generated blob; no new HTTP request to BeatSage.
    if not href.startswith("blob:https://beatsage.com/"):
        return ""
    session = getattr(page,"_bmax_status_session",None)
    if session is None:
        return ""
    expression = """(async (u)=>{const b=await (await fetch(u)).blob();
      if(b.size>134217728)return '';const h=await crypto.subtle.digest('SHA-256',await b.arrayBuffer());
      return Array.from(new Uint8Array(h),v=>v.toString(16).padStart(2,'0')).join('');})(""" + json.dumps(href) + ")"
    try:
        reply = await asyncio.wait_for(session.send("Runtime.evaluate", {
            "expression":expression,"returnByValue":True,"awaitPromise":True}),timeout=10)
        value = reply.get("result",{}).get("value","")
        return value if isinstance(value,str) and re.fullmatch(r"[0-9a-f]{64}",value) else ""
    except Exception:
        return ""


async def native_click_download(page, source, expected):
    # Use the actual browser link action, matching the successful UI workflow.
    snap = await generation_snapshot(page, source)
    if not snap["modal"] or not snap["download"] or snap.get("download_name") != expected:
        return False
    modal = await generation_modal(page)
    link = modal.get_by_text("Click here if the download didn't begin",exact=True)
    if await link.count()!=1 or not await link.is_visible():
        return False
    await link.click(timeout=8000)
    return True


async def native_close_error(page):
    # Close only the error toast and the generating modal, never the tab.
    promise = page.get_by_text("I PROMISE",exact=True)
    if await promise.count()==1 and await promise.is_visible():
        await promise.click(timeout=4000)
    modal = await generation_modal(page)
    if await modal.count()==1 and await modal.is_visible():
        close = modal.locator('button[aria-label="close"],button.delete,[aria-label="Close"]')
        if await close.count()==1 and await close.is_visible():
            await close.click(timeout=4000)


async def native_observe(slot, source):
    page, item = slot["page"],slot["item"]
    snap = await asyncio.wait_for(generation_snapshot(page,source),timeout=12)
    now = time.monotonic()
    # Actual complete link and filename, not progress percentage.
    if snap["modal"] and snap["download"] and snap.get("download_name","").lower().endswith(".zip"):
        if not slot["complete"]:
            if source.name.casefold() not in snap["text"].casefold() and not (
                    slot.get("title") and slot["title"] in snap["text"].casefold()):
                raise RuntimeError("生成結果の曲名が今回の音源と一致しません")
            slot.update(complete=True,name=snap["download_name"],complete_at=now)
            slot["sha"] = await native_blob_digest(page,snap.get("download_href",""))
            report(item,"生成完了リンク確認" + ("・Blob照合値取得" if slot["sha"] else "・ZIP名照合"))
        return "complete"
    if slot["complete"]:
        # Never regenerate a previously confirmed completed screen.
        return "complete"
    if snap.get("error_toast",snap["toast"]):
        report(item,"サイトエラー検知・該当画面のみ再スラッシュ")
        return "retry"
    if snap["modal"]:
        slot["confirmed"] = True
        percent = snap["percent"]
        if percent != slot["last_percent"]:
            slot["watch"] = ProgressMessageWatch()
            slot["last_percent"] = percent
            if percent is not None:
                report(item,f"BeatSage生成中 {percent}%")
        if slot["watch"].observe(progress_message(snap["text"])):
            report(item,f"同一進捗メッセージ周回 {slot['watch'].loops}/5")
            if slot["watch"].loops >= 5:
                # One more observation before touching a potentially finished map.
                again = await generation_snapshot(page,source)
                if not again["download"] and again["percent"] == percent and again["modal"]:
                    return "loop"
        return "wait"
    if now-slot["started"] >= 15:
        return "retry"
    return "wait"


async def native_target_ids(pages):
    await attach_status_sessions(pages)
    result = {}
    for page in pages:
        data = await asyncio.wait_for(page._bmax_status_session.send("Target.getTargetInfo"),timeout=10)
        target = data.get("targetInfo",{}).get("targetId")
        if not target or target in result:
            raise EdgeConnectionError("既存BeatSage画面IDを一意に確認できません")
        result[target]=page
    return result


async def native_batch(pages_by_id, items, source, directory, output, timeout, reconnect=None):
    # All eight slot states and the baseline live until physical validation.
    baseline = await asyncio.to_thread(native_baseline,directory)
    cache = {}
    slots = [{"id":target,"page":page,"item":item,"attempts":0,"complete":False,
              "submitted":False,"sha":"","name":"","started":0}
             for (target,page),item in zip(pages_by_id.items(),items)]
    started = time.monotonic()
    atomic_text(items[0].parent / ("native-" + items[0].name + ".json"),
                json.dumps({"source":source.name,"before":sorted(baseline),
                            "targets":[s["id"] for s in slots]},ensure_ascii=False))
    titles={source.stem.casefold()}
    # Sequential opening/slashing, without waiting for preceding generation.
    for slot in slots:
        if (slot["item"].parent / "cancel").exists():
            raise asyncio.CancelledError()
        try:
            await native_submit(slot,source,fresh=True)
        except Exception as exc:
            report(slot["item"],"初回送信の状態を再確認: "+str(exc))
        if slot.get("title"):
            titles.add(slot["title"])
    last_count=-1
    last_reconnect=0
    last_click=0
    while True:
        if (items[0].parent/"cancel").exists():
            raise asyncio.CancelledError()
        archives=await asyncio.to_thread(scan_native_archives,directory,baseline,titles,cache)
        matches=match_native_archives(slots,archives)
        if len(archives)!=last_count:
            print(f"今回の完成ZIP: {len(archives)} 件 / 画面照合 {len(matches)}/{len(slots)}",flush=True)
            last_count=len(archives)
        if len(matches)==len(slots):
            # Each verified tab must map to a distinct new physical archive.
            # Save and extract all before permitting the next song.
            for slot in slots:
                await store_download(NativeDownload(matches[slot["item"]]),slot["item"],output)
            print(f"今回の{len(slots)} ZIP・{len(slots)}フォルダ・{len(slots)*4}ファイルの検証完了",flush=True)
            return
        failed=0
        for slot in slots:
            if slot["complete"]:
                continue
            try:
                if not slot.get("submitted"):
                    await native_submit(slot,source,fresh=True)
                    if slot.get("title"):
                        titles.add(slot["title"])
                    continue
                action=await native_observe(slot,source)
                if action in ("retry","loop"):
                    # Keep new files; do not repeat a submission on a transport error.
                    await native_close_error(slot["page"])
                    await native_submit(slot,source,fresh=(action=="loop"))
            except Exception as exc:
                failed += 1
                report(slot["item"],"画面照会不能・生成失敗とは判定しません: "+str(exc))
        if failed and reconnect and time.monotonic()-last_reconnect >= 45:
            last_reconnect=time.monotonic()
            try:
                replacement=await reconnect()
                if set(replacement)!=set(pages_by_id):
                    raise EdgeConnectionError("既存画面IDの一致を確認できません")
                pages_by_id.update(replacement)
                for slot in slots:
                    slot["page"]=replacement[slot["id"]]
            except Exception as exc:
                print("既存画面再接続待ち:",exc,flush=True)
        # Re-read the actual directory immediately before considering fallback clicks.
        archives=await asyncio.to_thread(scan_native_archives,directory,baseline,titles,cache)
        matches=match_native_archives(slots,archives)
        now=time.monotonic()
        atomic_text(items[0].parent / ("native-" + items[0].name + ".json"),
                    json.dumps({"source":source.name,"before":sorted(baseline),
                                "targets":[{"id":s["id"],"item":s["item"].name,
                                "attempts":s["attempts"],"complete":s["complete"],
                                "name":s["name"],"sha":s["sha"],
                                "progress":s.get("last_percent"),
                                "archive":str(matches[s["item"]]["path"]) if s["item"] in matches else ""}
                                for s in slots]},ensure_ascii=False))
        if len(matches)<len(slots) and len({a["sha"] for a in archives})<len(slots) and now-last_click>15:
            for slot in slots:
                if not slot["complete"] or slot["item"] in matches or now-slot["complete_at"]<15 or slot["clicked"]>=3:
                    continue
                try:
                    # If every generated archive is already present, never click.
                    if len(matches)==len(slots):
                        break
                    if await native_click_download(slot["page"],source,slot["name"]):
                        slot["clicked"]+=1
                        last_click=now
                        report(slot["item"],"未照合ZIPの完了リンクを1回クリック・保存先再確認待ち")
                except Exception as exc:
                    print("ZIP再取得操作の応答なし・保存先を再確認:",exc,flush=True)
                    last_click=now
                break
        if time.monotonic()-started > timeout:
            raise RuntimeError("今回の全画面と全ZIPの照合が完了していません。既存結果を保持し、次曲へ進みません")
        if update_requested() and failed:
            raise RuntimeError("更新要求・通信不良のため未確定バッチを停止（既存ZIPは保持）")
        await asyncio.sleep(5)


async def native_queue(pw,browser,pages,queue,output,config):
    current=browser
    targets=await native_target_ids(pages)
    directory=Path(config.get("download_dir") or output)
    if not directory.is_dir():
        raise ValueError("Edge標準ZIP保存先が存在しません: "+str(directory))
    print("Edge標準ZIP保存先を監視:",directory,flush=True)
    async def reconnect():
        nonlocal current
        # Release only our relay; never close the user's Edge or change layout.
        await stop_target_relay(getattr(current,"_bmax_relay",None))
        current,new_pages,_=await browser_pages(pw,config)
        return await native_target_ids(new_pages)
    beat=asyncio.create_task(heartbeat(queue))
    try:
        while not update_requested():
            pending=list(pending_items(queue))
            if not pending:
                await asyncio.sleep(2)
                continue
            job=pending[0][0]
            items=[i for j,i in pending if j==job]
            if not items:
                continue
            if not grouped_job(job):
                items=items[:1]
            if grouped_job(job) and len(targets)!=PATTERNS_PER_SONG:
                raise RuntimeError("1曲8画面の処理には既存8画面が必要です")
            if len(items)>len(targets):
                raise RuntimeError("画面数と処理数が一致しません")
            if (job/"cancel").exists():
                for item in items:
                    claim_item(job,item)
                continue
            if any((i/"claim").exists() for i in items):
                raise RuntimeError("未確定の既存処理があります。結果を保護するため自動再送信・次曲移行を停止します")
            claimed=[i for i in items if claim_item(job,i)]
            if len(claimed)!=len(items):
                raise RuntimeError("処理の確保に失敗しました。自動再送信を停止します")
            try:
                original=audio_source(job,items[0])
                if any(audio_source(job,i)!=original for i in items):
                    raise RuntimeError("同時処理の音源が一致しません")
                with tempfile.TemporaryDirectory(prefix="beatsage-") as td:
                    source=Path(td)/original.name
                    await asyncio.to_thread(shutil.copy2,original,source)
                    await native_batch(targets,items,source,directory,output,config["timeout_seconds"],reconnect)
            except asyncio.CancelledError:
                for item in items:
                    if not (item/TERMINAL).exists():
                        atomic_text(item/TERMINAL,"CANCELED\nユーザー停止・既存ZIP保持")
                if not (job/"cancel").exists():
                    raise
            except Exception as exc:
                for item in items:
                    if not (item/TERMINAL).exists():
                        report(item,"未確定・次曲停止: "+str(exc))
                raise
    finally:
        beat.cancel()
        await asyncio.gather(beat,return_exceptions=True)
        if current is not browser:
            await stop_target_relay(getattr(current,"_bmax_relay",None))


async def run_agent(probe=False):
    from playwright.async_api import async_playwright
    config, queue, output = load_config()
    async with async_playwright() as pw:
        browser, pages, owned = await browser_pages(pw, config, probe=probe)
        try:
            # Fail closed: no queued track may submit before all settings are confirmed.
            try:
                # Probe existing idle page without reloading or submitting a song.
                await find_audio_upload(pages[0])
                await configure(pages[0])
                control, _ = await find_generate_control(pages[0])
                await control.wait_for(state="visible", timeout=10000)
            except Exception:
                LOCAL.mkdir(parents=True, exist_ok=True)
                try:
                    await pages[0].screenshot(path=str(LOCAL / "probe-error.png"), timeout=5000)
                except Exception:
                    pass
                raise
            print("BeatSage 設定確認 OK（生成は未実行）", flush=True)
            if probe:
                return
            # No Browser.setDownloadBehavior allowAndName or Playwright download
            # listeners: use the actual existing Edge profile's destination.
            await native_queue(pw,browser,pages,queue,output,config)

        finally:
            try:
                if owned:
                    await browser.close()
            finally:
                await stop_target_relay(getattr(browser,"_bmax_relay",None))


def setup():
    LOCAL.mkdir(parents=True, exist_ok=True)
    print("BMAXとメインPCの両方から読み書きできる、専用のSMB共有キューを指定してください。")
    queue = input("共有キューのUNCパス: ").strip().strip('"')
    output = input("メインPCの書庫別解凍先UNCパス: ").strip().strip('"')
    if not queue.startswith("\\\\") or not output.startswith("\\\\"):
        raise ValueError("UNCパスを指定してください")
    print("既存Edgeで edge://inspect/#remote-debugging を開き、リモートデバッグを許可してください。")
    print("CDPは既存ブラウザに接続する方式です。空欄は既存Edge自動検出（新規起動なし）。")
    endpoint = local_endpoint({"cdp_endpoint": input("既存Edge CDP（Enterで自動接続）: ").strip()})
    cfg = {"queue": queue, "output": output, "slots": 8, "timeout_seconds": 1800, "cdp_endpoint": endpoint}
    for p in (Path(queue), Path(output)):
        if not p.is_dir():
            raise ValueError("先に共有フォルダを作成してください: " + str(p))
        test = p / (".bmax-test-" + uuid.uuid4().hex)
        test.write_text("ok")
        test.unlink()
    atomic_text(LOCAL / "config.json", json.dumps(cfg, ensure_ascii=False, indent=2))
    print("保存:", LOCAL / "config.json")


def main():
    import sys
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser()
    parser.add_argument("--setup", action="store_true")
    parser.add_argument("--probe", action="store_true")
    args = parser.parse_args()
    print("BMAX Agent v" + (HERE / "version.txt").read_text(encoding="utf-8-sig").strip(), flush=True)
    if args.setup:
        setup()
        return
    if (LOCAL / "edge-enabled").exists():
        print("BMAX Edge拡張機能モードです。StartAgent.batは不要です。", flush=True)
        return
    # Windows per-user singleton. File is released automatically on process exit.
    import msvcrt
    LOCAL.mkdir(parents=True, exist_ok=True)
    with (LOCAL / "agent.lock").open("a+b") as handle:
        if handle.tell()==0:
            handle.write(b"0");handle.flush()
        handle.seek(0)
        try:
            msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            raise SystemExit("BMAX Agentは起動済みです")
        try:
            asyncio.run(run_agent(args.probe))
        except EdgeConnectionError as exc:
            print("既存Edgeの接続を完了できませんでした。生成・既存画面の操作は未実行です。", flush=True)
            print("上にCDP診断結果が出た場合は、その内容に従ってください。同じ接続の繰り返しは不要です。", flush=True)
            print("応答なしのタブが特定できた場合のみ、未保存作業がないことを確認して再読み込みしてください。", flush=True)
            print("接続エラー詳細: " + str(exc), flush=True)
            raise SystemExit(1)


if __name__ == "__main__":
    main()
