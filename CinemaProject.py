"""Single-song Cinema timeline, using the user's existing project BAT's settings."""
import math
import json
import unicodedata
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path, PureWindowsPath

WIDTH, HEIGHT, FPS = 2560, 1440, 60
LEAD, TAIL = 2 * FPS, 3 * FPS

# Numeric IDs are opaque strings: accept the existing digit-only compact forms.
SERIES_NUMBER = r"(?:[0-9]{8}|[0-9]{5}|[0-9]{4})"

def series_compat(source):
    # Adapt only known regex literals; no original file, title, or stored ID is rewritten.
    plain = ("[0-9]{8}|[0-9]{5}", "[0-9]{5}|[0-9]{8}",
             "[0-9]{8}|[0-9]{5}|[0-9]{4}", "[0-9]{4}|[0-9]{5}|[0-9]{8}", "[0-9]{5}|[0-9]{8}|[0-9]{4}")
    digits = (r"\d{5}|\d{8}", r"\d{8}|\d{5}", r"\d{5}|\d{8}|\d{4}", r"\d{8}|\d{5}|\d{4}", r"\d{4}|\d{5}|\d{8}")
    for grammar in plain + digits:
        source = source.replace("(?:" + grammar + ")", SERIES_NUMBER)
        source = source.replace("(" + grammar + ")", "(" + SERIES_NUMBER + ")")
    # Some older local variants use a single width or a range for NUMBER.
    # Replace the simple numeric-only assignment, never an arbitrary regex.
    source = re.sub(r"""(?m)^(NUMBER\s*=\s*)r(['"])(?:\(\?:)?(?:\\d|\[0-9\])\{(?:4|5|8)(?:,(?:5|8))?\}(?:\|(?:\\d|\[0-9\])\{[458]\})*(?:\))?\2[ \t]*$""",
                    lambda m: m[1] + 'r' + m[2] + SERIES_NUMBER + m[2], source)
    # Normalize bracketed ID regexes used by older project parsers as well.
    source = source.replace(r"(\d{5}|\d{8})", "(" + SERIES_NUMBER + ")")
    return source

def tag_compat(source):
    """Keep internal grouping keys separate from the actual embedded metadata."""
    marker = "def _launcher_embedded_fields("
    if marker in source:
        return source
    headers = (
        "def update_tag(old, fields, source, output, item=None):",
        "def verify_id3(tag, fields, picture):",
        "def trailing_tags(tag, fields, picture):",
    )
    if not all(h in source for h in headers):
        return source
    # The managed BAT writes standard ID3 text frames and also a trailing
    # APEv2 tag. NUMBER is a user-defined ID3 text frame, not a four-letter
    # frame ID; keep the internal series/group fields unchanged.
    writer_loop = "    for key, raw in original:\n        if key in fields or key == \"APIC\":"
    writer_frames = "    new = [frame(k, make_text(v, k == 'TRCK'), version) for k, v in fields.items()]"
    verifier = "    if seen != fields or covers != ([] if picture is None else [picture]):"
    ape_items = "    items = []\n    for key, value in entries.items():"
    if not all(anchor in source for anchor in (writer_loop, writer_frames, verifier, ape_items)):
        raise ValueError("MP3タグ処理の互換形式を確認できません。元ファイルを保持します")
    # Keep the older two-digit genre internally for scene index calculations.
    old_title = " + ([genre] if genre else [])"
    source = source.replace(old_title, " + ([genre.lstrip('0')] if genre else [])")
    helper = r"""
def _launcher_number(fields):
    code = fields.get('TPE2', '')
    if re.fullmatch(r'\[(?:[0-9]{4}|[0-9]{5}|[0-9]{8})\]', code):
        return code
    raise ValueError("管理番号を特定できません")

def _launcher_embedded_fields(fields):
    result = dict(fields)
    _launcher_number(fields)
    result['TPE2'] = result['TCOM']
    genre = result.get('TCON', '')
    if re.fullmatch(r'0?[1-4]-(?:SPRING|SUMMER|AUTUMN|WINTER)', genre):
        result['TCON'] = genre.lstrip('0')
        if result.get('TIT2', '').endswith(' ' + genre):
            result['TIT2'] = result['TIT2'][:-len(genre)] + result['TCON']
    return result

def _launcher_number_frame(raw):
    if raw[:4] != b'TXXX':
        return None
    if raw[8:10] != b'\0\0':
        raise ValueError("特殊なユーザー定義ID3フレームを検出しました")
    desc, value = take_string(raw[11:], raw[10])
    return decode_text(value, raw[10]) if desc.casefold() == 'number' else None

"""
    source = source.replace(headers[0], helper + headers[0], 1)
    for header in headers:
        source = source.replace(header, header + "\n    number = _launcher_number(fields)\n    fields = _launcher_embedded_fields(fields)", 1)
    source = source.replace(writer_loop, "    for key, raw in original:\n        if _launcher_number_frame(raw) is not None:\n            continue\n        if key in fields or key == \"APIC\":", 1)
    source = source.replace(writer_frames, writer_frames + r"""
    new.append(frame('TXXX', b'\0NUMBER\0' + number.encode('ascii'), version))""", 1)
    source = source.replace(verifier, """    if [v for v in (_launcher_number_frame(raw) for _, raw in frames) if v is not None] != [number]:
        raise ValueError("NUMBERタグの検証に失敗しました")
""" + verifier, 1)
    source = source.replace(ape_items, "    entries['NUMBER'] = number\n" + ape_items, 1)
    # Preserve account-based artist overrides; add the known winter variant
    # when the legacy configuration has only the Christmas variant.
    source = source.replace('"Lo-Fi JAZZ CHRISTMAS": "冬",', '"Lo-Fi JAZZ CHRISTMAS": "冬",\n    "Lo-Fi JAZZ NEWYEAR": "冬",') if '"Lo-Fi JAZZ NEWYEAR"' not in source else source
    return source

def numbered_wav_guard(source):
    header = "def profile(path):"
    if header not in source or "def _launcher_original_profile(path):" in source:
        return source
    helper = r"""
def profile(path):
    result = _launcher_original_profile(path)
    if path.suffix.casefold() == '.wav':
        stem = path.stem.strip()
        matched = re.match(r'^([0-9]{4}|[0-9]{5}|[0-9]{8})(?=\s|[-_])', stem)
        if matched and (not result or result.get('TPE2') != '[' + matched[1] + ']'):
            raise ValueError("管理番号付きWAVを認識できません。タグなし変換を禁止: " + path.name)
    return result

def _launcher_original_profile(path):"""
    return source.replace(header, helper, 1)

def compatible_source(source):
    result = numbered_wav_guard(tag_compat(series_compat(source)))
    anchor = "def project_profile(path):"
    if anchor in result and "def _launcher_legacy_project_profile(path):" not in result:
        result = result.replace(anchor, r"""def project_profile(path):
    match = re.fullmatch(r"FOUR SEASONS +\[(" + """ + repr(SERIES_NUMBER) + r""" + r")\] +(0?[1-4]-(?:SPRING|SUMMER|AUTUMN|WINTER)) +([0-9]{1,2})", path.stem, re.I)
    if match:
        code, genre, track = match.groups()
        return _launcher_legacy_project_profile(path.with_name(f"FOUR SEASONS [{code}] {track} {genre.upper()}" + path.suffix))
    return _launcher_legacy_project_profile(path)

def _launcher_legacy_project_profile(path):""", 1)
    return result

def read_batch_source(bat):
    data = bat.read_bytes()
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        source = data.decode("utf-16")
    else:
        try:
            source = data.decode("utf-8-sig")
        except UnicodeDecodeError:
            source = data.decode("cp932")
    return source.replace("\r\n", "\n").replace("\r", "\n")

def load_base(bat):
    source = read_batch_source(bat)
    if not source.lower().startswith("@echo off") or "def project_profile(" not in source or "def project_bytes(" not in source:
        raise ValueError("既存のMP3化/AviUtl2プロジェクト生成BATを設定してください")
    # Same user-configured executable BAT as the existing project preset;
    # load Python definitions without invoking its guarded main or render queue.
    ns = {"__name__": "cinema_settings", "__file__": str(bat)}
    exec(compile(compatible_source(source).split("\n", 1)[1], str(bat), "exec"), ns)
    return ns

IMAGE_EXTENSIONS = (".png", ".jpg", ".jpeg")
SEASONS = ("SPRING", "SUMMER", "AUTUMN", "WINTER")

def probe_image(ns, image):
    probe = ns.get("probe")
    if callable(probe):
        return probe(image)
    return json.loads(subprocess.check_output(["ffprobe", "-v", "error", "-show_streams", "-of", "json", str(image)]))

def check_image(ns, data):
    check = ns.get("check_picture")
    if callable(check):
        check(data)
        return
    if not (data.startswith(b"\x89PNG\r\n\x1a\n") or data.startswith(b"\xff\xd8\xff")):
        raise ValueError("PNGまたはJPEG画像を指定してください")
    result = subprocess.run(["ffmpeg", "-v", "error", "-xerror", "-nostdin", "-i", "pipe:0",
                             "-map", "0:v:0", "-frames:v", "1", "-vf", "scale=1:1", "-pix_fmt", "rgb24",
                             "-f", "rawvideo", "pipe:1"], input=data, stdout=subprocess.PIPE, check=True)
    if len(result.stdout) != 3:
        raise ValueError("画像の読み込みに失敗しました")

def image_dimensions(ns, image):
    info = probe_image(ns, image)
    stream = next(x for x in info["streams"] if x.get("codec_type") == "video")
    w, h = int(stream["width"]), int(stream["height"])
    if min(w, h) <= 0:
        raise ValueError("画像サイズを確認できません: " + str(image))
    return w, h

def is_wide(ns, image):
    if image and image.is_file():
        try:
            w, h = image_dimensions(ns, image)
            return w > h
        except (ValueError, OSError, StopIteration, KeyError, subprocess.SubprocessError):
            pass
    return False

def normalize_theme(name):
    # Older project BATs don't expose theme_key. Keep the matching rule here.
    stem = " ".join(unicodedata.normalize("NFKC", name).split())
    stem = re.sub(r" *\[ *(\d{4}|\d{5}|\d{8}) *\] *", r" [\1] ", stem).strip()
    season = re.fullmatch(r"FOUR SEASONS +\[(?:[0-9]{4}|[0-9]{5}|[0-9]{8})\] +(?:[0-9]{1,2} +(0?[1-4]-(?:SPRING|SUMMER|AUTUMN|WINTER))|(0?[1-4]-(?:SPRING|SUMMER|AUTUMN|WINTER)) +[0-9]{1,2})", stem, re.I)
    if season:
        return "FOUR SEASONS " + (season[1] or season[2])
    match = re.fullmatch(r"(.+?) +\[(?:[0-9]{4}|[0-9]{5}|[0-9]{8})\] +[0-9]{1,2}", stem)
    if match:
        return match[1].strip()
    return re.sub(r" +\[(?:[0-9]{4}|[0-9]{5}|[0-9]{8})\]$", "", stem).strip()

def artwork_key(ns, name):
    key = normalize_theme(name)
    match = re.fullmatch(r"(?:FOUR SEASONS[ _-]+)?(?:0?[1-4][- _]+)?(SPRING|SUMMER|AUTUMN|WINTER)", key, re.I)
    if match:
        return match[1].upper()
    if (not key or key.casefold() == "four seasons" or key in (".", "..")
            or any(c in key for c in '<>:"/\\|?*') or key.endswith((".", " "))
            or any(ord(c) < 32 for c in key)
            or re.fullmatch(r"(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?", key, re.I)):
        raise ValueError("登録できないテーマ名: " + key)
    return key

def artwork_from_track(ns, track):
    fields = ns["project_profile"](track)
    if not fields:
        raise ValueError("曲名からテーマを特定できません: " + track.name)
    return artwork_key(ns, fields["TCON"].split("-", 1)[1] if fields["TALB"] == "FOUR SEASONS" else fields["TALB"])

def registered_image(ns, folder, key):
    if not folder.is_dir():
        return None
    found = [p for p in folder.iterdir() if p.is_file() and p.suffix.casefold() in IMAGE_EXTENSIONS
             and normalize_theme(p.stem).casefold() == key.casefold()]
    if len(found) > 1:
        raise ValueError("同じテーマの登録画像が複数あります: " + key)
    return found[0] if found else None

def replace_artwork(ns, image, target):
    # Keep existing project references stable when format differs.
    target.parent.mkdir(parents=True, exist_ok=True)
    if image.resolve() == target.resolve():
        return
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        staged = Path(tmp) / target.name
        if image.suffix.casefold().replace(".jpeg", ".jpg") == target.suffix.casefold().replace(".jpeg", ".jpg"):
            shutil.copyfile(image, staged)
        else:
            args = ["ffmpeg", "-v", "error", "-xerror", "-nostdin", "-i", str(image), "-frames:v", "1"]
            if target.suffix.casefold() in (".jpg", ".jpeg"):
                args += ["-q:v", "2"]
            subprocess.run(args + [str(staged)], check=True)
        check_image(ns, staged.read_bytes())
        if image_dimensions(ns, staged) != image_dimensions(ns, image):
            raise ValueError("登録画像の寸法が一致しません")
        os.replace(staged, target)

def update_artwork(ns, kind, inputs):
    if kind not in ("portrait", "wide"):
        raise ValueError("不明な画像更新工程")
    images = [p for p in inputs if p.is_file() and p.suffix.casefold() in IMAGE_EXTENSIONS]
    tracks = [p for p in inputs if p not in images]
    if not images or (tracks and (len(images) != 1 or any(not p.is_file() or p.suffix.casefold() != ".mp3" for p in tracks))):
        raise ValueError("画像のみ、または画像1枚と同じテーマのMP3を指定してください")
    keys = {artwork_from_track(ns, p) for p in tracks}
    if tracks and len(keys) != 1:
        raise ValueError("同じテーマのMP3を指定してください")
    plan = []
    wide_folder = ns["WORK_DIR"] / "Cinema背景テーマ"
    portrait_folder = ns["WORK_DIR"] / "動画テーマ"
    for image in images:
        key = next(iter(keys)) if tracks else artwork_key(ns, image.stem)
        check_image(ns, image.read_bytes())
        w, h = image_dimensions(ns, image)
        if not (h > w if kind == "portrait" else w > h):
            raise ValueError(("縦長" if kind == "portrait" else "横長") + "の画像を指定してください: " + image.name)
        # Four Seasons is a per-season image; the existing BAT looks up the local season PNG.
        if kind == "wide":
            target = registered_image(ns, wide_folder, key) or wide_folder / (key + image.suffix.lower())
        elif key in SEASONS or not callable(ns.get("theme_image")):
            target = (tracks[0].parent if tracks else ns["MEDIA_DIR"]) / (key + ".png")
            if tracks and any(p.parent != target.parent for p in tracks):
                raise ValueError("MP3は同じフォルダのものを選択してください")
        else:
            target = registered_image(ns, portrait_folder, key) or portrait_folder / (key + image.suffix.lower())
        if any(old[1].as_posix().casefold() == target.as_posix().casefold() or old[2].casefold() == key.casefold() for old in plan):
            raise ValueError("同じテーマの画像を複数選択しています: " + key)
        plan.append((image, target, key))
    # Validate the whole selection first. Preserve any legacy wide artwork before a portrait overwrite.
    for image, target, key in plan:
        if kind == "portrait" and is_wide(ns, target) and not registered_image(ns, wide_folder, key):
            replace_artwork(ns, target, wide_folder / (key + target.suffix.lower()))
        replace_artwork(ns, image, target)
        print("[画像更新]", target, flush=True)
        if kind == "wide":
            refresh_theme_projects(ns, key, target)
    return [target for _, target, _ in plan]

def background(ns, track):
    key = artwork_from_track(ns, track)
    registered = registered_image(ns, ns["WORK_DIR"] / "Cinema背景テーマ", key)
    if registered:
        if not is_wide(ns, registered):
            raise ValueError("Cinema登録画像が横長ではありません: " + str(registered))
        return registered
    fields = ns["project_profile"](track)
    album = fields["TALB"]
    scenes = ns["SCENE_NUMBERS"]
    # Legacy horizontal images are accepted only if their *actual* dimensions are wide.
    candidates = []
    if album != "FOUR SEASONS":
        for folder in (ns["WORK_DIR"] / "動画テーマ", ns["MEDIA_DIR"], ns["MEDIA_DIR"] / "png（バンド画像）"):
            old = registered_image(ns, folder, key)
            if old:
                candidates += [old.with_name(re.sub(r"^3440-", "1440-", old.name)), old]
    if album.casefold() in scenes:
        layout = ns["layouts"]()[str(scenes[album.casefold()][0])][1]
        rows = ns["scene_items"](layout, "画像ファイル")
        if album == "FOUR SEASONS":
            rows = [rows[int(fields["TCON"][:2]) - 1]]
        else:
            suffix = "-" + album.casefold().replace("symphony", "synphony") + ".png"
            rows = [row for row in rows if suffix+"\n" in row[4][0].casefold()]
        for row in rows:
            preset = Path(re.search(r"(?m)^ファイル=(.+)$", row[4][0])[1])
            local = track.parent / "png（バンド画像）" / PureWindowsPath(str(preset)).name
            for image in (local, preset):
                candidates += [image.with_name(re.sub(r"^3440-", "1440-", image.name)), image]
    candidates += [track.parent / (key + ext) for ext in IMAGE_EXTENSIONS]
    for candidate in candidates:
        if is_wide(ns, candidate):
            return candidate
    raise ValueError("横長のCinema背景画像を「背景動画用画像更新」で登録してください: " + key)

def timelines(ns, track, image, duration, scale):
    frames = math.ceil(duration * FPS)
    if frames <= 0:
        raise ValueError("無効な音源長")
    end = LEAD + frames + TAIL - 1
    image_fx = [
        f"effect.name=画像ファイル\nファイル={image}\n表示番号=0,0,再生範囲,0\n再生速度=100.00\nループ再生=0\n連番ファイル=0\n",
        f"effect.name=基本出力\nX=0\nY=0\nGroup=1\n拡大率={scale:.3f}\n透明度=0.00\n合成モード=通常\n",
    ]
    audio = ns["audio_effects"](track)
    wave = [
        "effect.name=音声波形表示\n横幅=2000\n高さ=700\n再生位置=0.000,0.000,再生範囲,0\n再生速度=100.00\n音量=100.00\nファイル=\n波形の色=3e3f44\n波形のプリセット=\nスペクトラム表示=1\nミラー表示=0\n横解像度=50\n縦解像度=30\n横スペース=30\n縦スペース=50\n",
        "effect.name=基本出力\nX=0\nY=360\nGroup=1\n拡大率=100.000\n透明度=0.00\n合成モード=通常\n",
        "effect.name=縁取り\nサイズ=2\nぼかし=0\n縁色=ffffff\nパターン画像=\n",
    ]
    return [(0,0,end,image_fx),(11,LEAD,LEAD+frames-1,audio),(12,0,end,wave)],end

def project_sections(raw):
    # Preserve the original line endings, BOM, ordering and all unrelated effects.
    sections = {}
    headers = list(re.finditer(r"(?m)^\[([^\]\r\n]+)\]\r?$", raw))
    for i, match in enumerate(headers):
        ident = match[1]
        if ident in sections:
            raise ValueError("プロジェクトのセクションが重複しています")
        end = headers[i+1].start() if i+1 < len(headers) else len(raw)
        sections[ident] = (match.end(), end, raw[match.end():end])
    return sections

def prop(section, key):
    values = re.findall(r"(?m)^"+re.escape(key)+r"=([^\r\n]*)", section)
    return values[0] if len(values)==1 else None

def read_project(project):
    original = project.read_bytes()
    return original, original.decode("utf-8")

def refresh_project(ns, project, track, image, original=None, raw=None):
    if original is None:
        original, raw = read_project(project)
    sections = project_sections(raw)
    scene = sections.get("scene.0", (0,0,""))[2]
    output = ns["MEDIA_DIR"] / (project.stem+".mp4")
    def same_path(a, b):
        return a is not None and os.path.normcase(os.path.normpath(a)) == os.path.normcase(os.path.normpath(str(b)))
    audio = [body for ident, (_,_,body) in sections.items()
             if re.fullmatch(r"\d+\.\d+",ident) and prop(body,"effect.name")=="音声ファイル"]
    if (prop(scene,"name")!="背景動画用" or prop(scene,"video.width")!=str(WIDTH)
            or prop(scene,"video.height")!=str(HEIGHT) or prop(scene,"video.rate")!=str(FPS)
            or prop(scene,"video.scale")!="1" or not same_path(prop(scene,"output.file"),output)
            or len(audio)!=1 or not same_path(prop(audio[0],"ファイル"),track)):
        raise ValueError("Cinemaプロジェクトの形式・音源が一致しません: "+str(project))
    images = []
    for ident, (_,_,body) in sections.items():
        if re.fullmatch(r"\d+\.\d+",ident) and prop(body,"effect.name")=="画像ファイル":
            parent=ident.split(".")[0]
            obj=sections.get(parent,(0,0,""))[2]
            if prop(obj,"layer")=="0" and re.fullmatch(r"0,\d+",prop(obj,"frame") or ""):
                images.append((ident,parent))
    if len(images)!=1:
        raise ValueError("背景画像のレイヤーを一意に特定できません: "+str(project))
    ident,parent=images[0]
    outputs=[i for i,(_,_,body) in sections.items()
             if re.fullmatch(re.escape(parent)+r"\.\d+",i) and prop(body,"effect.name")=="基本出力"]
    if len(outputs)!=1:
        raise ValueError("背景画像の基本出力を一意に特定できません: "+str(project))
    w,h=image_dimensions(ns,image)
    if w<=h:
        raise ValueError("Cinema背景画像は横長である必要があります")
    scale=f"{min(WIDTH/w,HEIGHT/h)*100:.3f}"
    edits=[]
    for sec,key,value in ((ident,"ファイル",str(image)),(outputs[0],"拡大率",scale)):
        start,end,body=sections[sec]
        if prop(body,key) is None:
            raise ValueError("背景画像設定が見つかりません: "+str(project))
        body=re.sub(r"(?m)^"+re.escape(key)+r"=[^\r\n]*",lambda _:key+"="+value,body)
        edits.append((start,end,body))
    for start,end,body in sorted(edits,reverse=True):
        raw=raw[:start]+body+raw[end:]
    updated=raw.encode("utf-8")
    if updated==original:
        return False
    # Backup before an atomic replacement. Refuse to overwrite a changed project.
    with tempfile.TemporaryDirectory(dir=project.parent) as folder:
        staged=Path(folder)/"timeline.aup2"
        staged.write_bytes(updated)
        if project.read_bytes()!=original:
            raise ValueError("編集中にプロジェクトが変更されました: "+str(project))
        with tempfile.NamedTemporaryFile(prefix=project.name+".",suffix=".backup",dir=project.parent,delete=False) as backup:
            backup.write(original)
        if project.read_bytes()!=original:
            raise ValueError("編集中にプロジェクトが変更されました: "+str(project))
        os.replace(staged,project)
    print("[Cinema背景反映]",project,"/ 拡大率",scale,flush=True)
    return True

def refresh_theme_projects(ns, key, image):
    count=0
    problems=[]
    for project in ns["WORK_DIR"].glob("[[]MOVIE] *.aup2"):
        # Match the project filename first, then cross-check the exact audio reference.
        track_name=project.stem[len("[MOVIE] "):]+".mp3"
        try:
            if artwork_from_track(ns,Path(track_name)).casefold()!=key.casefold():
                continue
        except ValueError:
            continue
        try:
            original,raw=read_project(project)
            audio_paths=[prop(body,"ファイル") for ident,(_,_,body) in project_sections(raw).items()
                         if re.fullmatch(r"\d+\.\d+",ident) and prop(body,"effect.name")=="音声ファイル"]
            if len(audio_paths)!=1 or not audio_paths[0] or Path(audio_paths[0]).name.casefold()!=track_name.casefold():
                raise ValueError("音源を一意に特定できません")
            count+=refresh_project(ns,project,Path(audio_paths[0]),image,original,raw)
        except (ValueError,OSError,StopIteration,KeyError,subprocess.SubprocessError) as exc:
            problems.append(str(project)+": "+str(exc))
    print("[Cinema背景反映] 更新済み",count,"件（開いているプロジェクトは再度開いてください）",flush=True)
    if problems:
        raise ValueError("画像は登録済みですが、次のプロジェクトは安全のため変更しませんでした: "+"; ".join(problems))

def generate(ns, track):
    work, media = ns["WORK_DIR"], ns["MEDIA_DIR"]
    label = "[MOVIE] " + track.stem
    project, output = work / (label+".aup2"), media / (label+".mp4")
    if os.path.lexists(output):
        print("既存の動画は変更せず保持します:", output, flush=True)
    if os.path.lexists(project):
        image=background(ns,track)
        refresh_project(ns,project,track,image)
        return project
    work.mkdir(parents=True, exist_ok=True)
    before=track.stat()
    image=background(ns,track)
    print("背景画像:",image,flush=True)
    duration = ns["timing"](track)[2]
    w,h=image_dimensions(ns,image)
    scale=min(WIDTH/w, HEIGHT/h)*100
    rows,end=timelines(ns,track,image,duration,scale)
    raw=ns["project_bytes"](project,output,"背景動画用",rows,end)
    raw=re.sub(rb"(?m)^video.width=\d+",b"video.width=2560",raw)
    raw=re.sub(rb"(?m)^video.height=\d+",b"video.height=1440",raw)
    ns["ensure_same"](track,before)
    # Publish atomically without overwriting another file.
    with tempfile.TemporaryDirectory(dir=work) as folder:
        staged=Path(folder)/"timeline.aup2"
        staged.write_bytes(raw)
        if os.name=="nt":os.rename(staged,project) # Windows refuses an existing destination
        else:os.link(staged,project)
    return project

def main():
    if len(sys.argv)>3 and sys.argv[1]=="--run-legacy":
        bat=Path(sys.argv[2]).absolute()
        source=read_batch_source(bat)
        if not source.lower().startswith("@echo off") or "def project_profile(" not in source or "def project_bytes(" not in source:
            raise ValueError("内蔵実行に対応しないBAT")
        sys.argv=sys.argv[2:]
        sys.path.insert(0,str(bat.parent))
        ns={"__name__":"__main__","__file__":str(bat)}
        patched = compatible_source(source)
        if any(Path(a).suffix.casefold() == '.wav' or Path(a).is_dir() for a in sys.argv[1:]):
            if "def _launcher_embedded_fields(" not in patched or "def _launcher_original_profile(path):" not in patched:
                raise ValueError("MP3化のタグ互換処理が適用できません。タグなし変換を中止しました")
        print("[Launcher] MP3/AviUtl2 4/5/8桁・NUMBER互換処理を使用", flush=True)
        exec(compile(patched.split("\n",1)[1],str(bat),"exec"),ns)
        return
    if len(sys.argv)>3 and sys.argv[2] in ("--portrait", "--wide"):
        ns=load_base(Path(sys.argv[1]).absolute())
        update_artwork(ns, sys.argv[2][2:], [Path(p).absolute() for p in sys.argv[3:]])
        return
    bat,track=map(lambda s:Path(s).absolute(),sys.argv[1:])
    if not track.is_file() or track.suffix.casefold()!=".mp3":
        raise ValueError("MP3を1曲選択してください")
    ns=load_base(bat)
    project=generate(ns,track)
    print("Cinema AUP2:",project,flush=True)
    if ns["RENDER_SETTINGS"].is_file():
        exe=Path(ns["load_render_settings"]()["exe"])
        if not exe.is_file() or exe.name.casefold()!="aviutl2.exe":
            raise ValueError("AviUtl2の設定先を確認してください")
        subprocess.Popen([str(exe),str(project)],cwd=str(exe.parent),stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    else:
        os.startfile(str(project))
if __name__=="__main__":
    main()
