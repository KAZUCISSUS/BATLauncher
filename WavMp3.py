"""Embedded WAV conversion; no external batch file or bundled account data."""
import os, re, sys, json, shutil, struct, tempfile, subprocess, hashlib, math
from pathlib import Path
from functools import lru_cache


class ConversionIssue(Exception):
    def __init__(self, stage, reason, action, detail=""):
        self.stage, self.reason, self.action, self.detail = stage, reason, action, detail
        super().__init__(reason)

def one_line(value, limit=1600):
    return " ".join(str(value).split())[:limit]

def failure(exc, stage):
    if isinstance(exc, ConversionIssue):
        return exc
    message = one_line(exc) or type(exc).__name__
    win = getattr(exc, "winerror", None)
    if win == 6:
        reason = "Windows入出力ハンドル異常 (WinError 6)"
        action = "Launcherを再起動して再実行。再発時は詳細の工程とツール名を確認"
    elif win in (32, 33) or isinstance(exc, PermissionError):
        reason = "ファイル使用中・アクセス拒否"
        action = "対象ファイルをプレイヤー・Mp3tag等で閉じ、保存先の書込権限を確認"
    elif win == 112 or getattr(exc, "errno", None) == 28:
        reason, action = "保存先の空き容量不足", "出力先ドライブの空き容量を確保"
    elif isinstance(exc, FileNotFoundError):
        reason, action = "必要なファイルが見つからない", "詳細のパスが存在するか確認し、再選択"
    elif "既存MP3" in message or "上書き" in message:
        reason, action = message, "既存MP3を確認し、必要なら別フォルダへ退避して再実行"
    elif "複数" in message and ("表紙" in message or "ジャケット" in message):
        reason, action = message, "該当する画像を確認して、正しい1枚だけを検索対象に残す（他は別フォルダへ退避）"
    elif "ジャケット" in message or "表紙" in message or "COVER" in message:
        reason, action = message, "正しい曲のJPEG/PNGまたはWebPをWAVと同名で同じフォルダに置く。曲ID指定の場合は該当曲の素材を再取得"
    elif any(x in message for x in ("曲長", "曲ID", "曲順", "PCM", "録音", "リスト", "ID3", "RIFF", "WAV chunk")):
        reason, action = message, "元WAVを再生確認し、必要なら正しいプレイリストの曲順・ジャケットを再取得または再録音"
    elif any(x in message for x in ("管理番号", "日付形式", "出力名", "名前", "連番")):
        reason, action = message, "元WAV名と連番を確認。例: 2711 Dark Gothic TANGO (1).wav。出力重複の場合は対象を分ける"
    elif any(x in message for x in ("無音", "音量", "duration", "channel", "sample rate", "320 kbps", "decode", "Encoded", "Audio stream")):
        reason, action = message, "元WAVを正常に再生できるか確認し、音量・長さ・形式が異常なら再録音"
    else:
        reason, action = message, "詳細の工程・対象ファイル・元エラーを確認。入力や保存先を確認してから再実行"
    return ConversionIssue(stage, reason, action, type(exc).__name__ + ": " + message)

def error_line(source, exc, stage):
    issue = failure(exc, stage)
    return "[ERROR] 工程: " + one_line(issue.stage) + " / 原因: " + one_line(issue.reason, 260) + " / 対処: " + one_line(issue.action, 350) + " / 対象: " + str(source) + " / 詳細: " + one_line(issue.detail) + " / 元WAV保持"

def checked(stage, fn, *args):
    try:
        return fn(*args)
    except ConversionIssue:
        raise
    except Exception as exc:
        raise failure(exc, stage) from exc

def media_run(stage, command, *, input=None, stdout=subprocess.PIPE, text=False):
    # BATLauncher is a GUI process: never inherit its possibly invalid stdin,
    # stdout or stderr. -nostdin alone does not fix CreateProcess handle setup.
    tool = str(command[0])
    options = dict(stdout=stdout, stderr=subprocess.PIPE,
                   creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
    if input is None:
        options["stdin"] = subprocess.DEVNULL
    else:
        options["input"] = input
    if text:
        options.update(text=True, encoding="utf-8", errors="replace")
    try:
        result = subprocess.run(command, **options)
    except OSError as exc:
        if getattr(exc, "winerror", None) == 6:
            raise ConversionIssue(stage, tool + " 起動時の入出力ハンドル異常 (WinError 6)",
                "Launcherを再起動して再実行。再発時はFFmpeg/ffprobeの実行ファイルを確認",
                type(exc).__name__ + ": " + one_line(exc)) from exc
        if isinstance(exc, FileNotFoundError):
            raise ConversionIssue(stage, tool + " が見つかりません",
                "FFmpeg一式をLauncherフォルダまたはPATHに配置", one_line(exc)) from exc
        raise failure(exc, stage) from exc
    if result.returncode:
        detail = result.stderr.decode("utf-8", "replace") if isinstance(result.stderr, bytes) else (result.stderr or "")
        short = one_line(detail, 350)
        if "no space left" in short.lower():
            action = "出力先ドライブの空き容量を確保"
        elif "permission denied" in short.lower() or "access is denied" in short.lower():
            action = "対象ファイルを閉じ、保存先の書込権限を確認"
        elif "unknown encoder" in short.lower() or "no such filter" in short.lower():
            action = "libmp3lameとloudnorm対応のFFmpegに入れ替え"
        else:
            action = "詳細のツール出力を確認。元WAVまたは指定画像を正常に開けるか確認"
        raise ConversionIssue(stage, f"{tool} 終了コード {result.returncode}", action,
                              one_line(detail) or "ツールのエラー出力なし")
    return result

DELETE_AFTER_VERIFY = False

BITRATE = "320k"

COMPOSER = "春夏秋冬"

SEASONS = {
    "SPRING": ("春", "01-SPRING"),
    "SUMMER": ("夏", "02-SUMMER"),
    "AUTUMN": ("秋", "03-AUTUMN"),
    "WINTER": ("冬", "04-WINTER"),
}

ALBUMS = {
    "迎春雅楽": "春",
    "Dark Gothic TANGO": "春",
    "Chant with JK": "夏",
    "Celtic Rock SYMPHONY": "秋",
    "Lo-Fi JAZZ": "冬",
    "Dark Gothic CHRISTMAS": "春",
    "Date CHRISTMAS": "夏",
    "Celtic Rock CHRISTMAS": "秋",
    "Lo-Fi JAZZ CHRISTMAS": "冬",
    "Lo-Fi JAZZ NEWYEAR": "冬",
}

NUMBER = r"(?:[0-9]{8}|[0-9]{5}|[0-9]{4})"

SEQ = re.compile(r"(?P<name>.+?) *\((?P<n>[0-9]+)\)$")

INPUT = re.compile(r"(?P<code>" + NUMBER + r")(?![0-9])\s*(?P<label>\S.*)")

FINISHED = re.compile(r"(.+?) +\[(" + NUMBER + r")\] +([0-9]{1,2})(?: +(.+))?")

SEASON_FINISHED = re.compile(r"FOUR SEASONS +\[(" + NUMBER + r")\] +(0?[1-4]-(?:SPRING|SUMMER|AUTUMN|WINTER)) +([0-9]{1,2})", re.I)

SEASON_RX = re.compile(r"(?:FOUR SEASONS[ _-]+)?(?:0?([1-4])[-_ ]+)?(SPRING|SUMMER|AUTUMN|WINTER)", re.I)

def source_number(path):
    """録音時の名前に付いた重複番号を使う。選択順やファイルの時刻は使わない。"""
    stem = re.sub(r"⚠\ufe0f?", "", path.stem).strip()
    m = SEQ.fullmatch(stem)
    if not m:
        return stem, 1
    n = int(m['n'])
    return m['name'].strip(), n + 1 if n else 0

TRACK_OVERRIDES = {}

def profile(path):
    if re.match(r"^[0-9]{4}[-_.][0-9]{1,2}[-_.][0-9]{1,2}(?:\D|$)", path.stem):
        raise ValueError("日付形式のタグ規則は未確定。元WAVを保持します: " + path.name)
    result = _launcher_original_profile(path)
    if path.suffix.casefold() == '.wav':
        stem = path.stem.strip()
        matched = re.match(r'^([0-9]{4}|[0-9]{5}|[0-9]{8})(?=\s|[-_])', stem)
        if matched and (not result or result.get('TPE2') != '[' + matched[1] + ']'):
            raise ValueError("管理番号付きWAVを認識できません。タグなし変換を禁止: " + path.name)
    return result

def _launcher_original_profile(path):
    name, track = source_number(path)
    binding = recording_binding(path) if path.is_file() and path.suffix.casefold()=='.wav' else None
    if binding:
        name = binding['title']
        if binding['position']:
            track = binding['position']
    track = TRACK_OVERRIDES.get(path, track)
    m = INPUT.fullmatch(name)
    if m:
        code, label = m.groups()
    else:
        # タイトルでリネーム済みのWAVにも対応。
        season_match = SEASON_FINISHED.fullmatch(path.stem)
        m = FINISHED.fullmatch(path.stem)
        if season_match:
            code, season, index = season_match.groups()
            label = 'FOUR SEASONS ' + season
            track = int(index)
        elif not m:
            return None
        else:
            label, code, index, season = m.groups()
            track = int(index)
            if season:
                if label.upper() != 'FOUR SEASONS':
                    return None
                label = 'FOUR SEASONS ' + season
    genre = None
    sm = SEASON_RX.fullmatch(label)
    if sm:
        prefix, key = sm.groups()
        artist, genre = SEASONS[key.upper()]
        if prefix and int(prefix) != int(genre[:2]):
            raise ValueError("季節番号と名前が一致しません")
        album = 'FOUR SEASONS'
    else:
        artist = next((a for title, a in ALBUMS.items() if title.casefold() == label.casefold()), None)
        album = next((t for t in ALBUMS if t.casefold() == label.casefold()), label.strip())
        artist = artist or ""
    if not 1 <= track <= 99:
        raise ValueError("2桁の曲番号を決められません")
    album = material_title(album).rstrip(" .")
    if not album:
        return None
    num = f"{track:02d}"
    aa = "[" + code + "]"
    title = " ".join([album, aa] + ([genre.lstrip('0')] if genre else []) + [num])
    fields = {'TALB': album, 'TPE1': (f"{COMPOSER} BAND [{artist}]" if artist else f"{COMPOSER} BAND"),
              'TPE2': aa, 'TCOM': COMPOSER, 'TRCK': num, 'TIT2': title}
    if genre:
        fields['TCON'] = genre
    return fields

BASE_DIR = Path(__file__).resolve().parent

MEDIA_DIR = Path.cwd()

WORK_DIR = MEDIA_DIR / "全自動化"

CACHE_DIR = WORK_DIR / "Suno素材"

MAX_COVER_SIZE = 12 * 1024 * 1024

MAX_LENGTH_DIFFERENCE = 2.0

UUID_PART = r'[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}'

def material_title(title):
    return re.sub(r'[<>:"/\\|?*\x00-\x1f]', '_', title)

def recording_key(fields):
    series = fields['TCON'].split('-', 1)[1] if fields.get('TCON') else fields['TALB']
    return fields['TPE2'][1:-1] + ' ' + series

def material_roots(folder):
    roots = [CACHE_DIR, folder, WORK_DIR, MEDIA_DIR, BASE_DIR, Path.home() / 'Downloads']
    if os.name == 'nt':
        try:
            import winreg
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r'Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders') as key:
                value, _ = winreg.QueryValueEx(key, '{374DE290-123F-4565-9164-39C4925E467B}')
                roots.append(Path(os.path.expandvars(value)))
        except OSError:
            pass
        # Chromeの各プロファイルで設定されたダウンロード先も対象。
        chrome = Path(os.environ.get('LOCALAPPDATA', '')) / 'Google/Chrome/User Data'
        for pref in chrome.glob('*/Preferences'):
            try:
                value = json.loads(pref.read_text(encoding='utf-8')).get('download', {}).get('default_directory')
                if value and Path(value).is_absolute():
                    roots.append(Path(value))
            except (OSError, ValueError, TypeError):
                pass
    return list(dict.fromkeys(roots))

def material_map(path):
    if path.is_symlink() or path.stat().st_size > 131072:
        raise ValueError('invalid material file')
    data = json.loads(path.read_text(encoding='utf-8-sig'))
    title = data['title']
    tracks = data['tracks']
    if (data.get('schema') != 1 or not re.fullmatch(UUID_PART, data['playlist'])
            or not path.name.casefold().startswith(('SunoOrder_' + material_title(title) + '_').casefold())
            or not isinstance(tracks, list) or not tracks or len({t['id'] for t in tracks}) != len(tracks)
            or not all(re.fullmatch(UUID_PART, t['id']) and 0 < float(t['duration']) <= 7200 for t in tracks)):
        raise ValueError('invalid material map')
    return data

def apply_account_artist(fields, folder, uid):
    # 四季曲は楽曲の季節を優先。その他は確認済みの曲IDに対応する作者を使用。
    if not fields or fields.get('TCON') in {v[1] for v in SEASONS.values()}:
        return
    seasons = set()
    for root in material_roots(folder):
        for path in root.glob('SunoOrder_*.json'):
            try:
                data = material_map(path)
                if material_title(data['title']).casefold() != recording_key(fields).casefold():
                    continue
                for track in data['tracks']:
                    if track['id'] == uid:
                        season = track.get('season', '')
                        if season in ('春','夏','秋','冬','補','補完'):
                            seasons.add(season)
            except (OSError, ValueError, KeyError, TypeError):
                continue
    if len(seasons) > 1:
        raise ValueError('曲IDのアカウント情報が一致しません')
    if seasons:
        season = next(iter(seasons))
        fields['TPE1'] = f"{COMPOSER} BAND [{season}]"



@lru_cache(maxsize=None)
def order_candidates(folder, title):
    """曲順ファイルは作業場所、録音元、従来の保存場所のいずれでも読み込める。"""
    found = []
    roots = material_roots(folder)
    for root in roots:
        if not root.is_dir():
            continue
        for f in root.glob('SunoOrder_*.json'):
            if not f.name.casefold().startswith(('SunoOrder_' + material_title(title) + '_').casefold()):
                continue
            if f.stat().st_size > 131072:
                raise ValueError('曲順ファイルが大きすぎます')
            data = json.loads(f.read_text(encoding='utf-8-sig'))
            if (data.get('schema') != 1 or not re.fullmatch(UUID_PART, str(data.get('playlist','')))
                    or material_title(data.get('title','')).casefold() != title.casefold()):
                raise ValueError('対象の曲順が一致しません ' + f.name)
            songs = data.get('tracks', [])
            if not isinstance(songs, list) or not songs:
                raise ValueError('リストに曲がありません')
            lines = []
            for s in songs:
                uid = s['id']
                duration = float(s['duration'])
                if not re.fullmatch(UUID_PART, uid) or not 0 < duration <= 7200:
                    raise ValueError('曲順ファイルの形式が正しくありません')
                lines.append((uid, duration, ''))
            if len({s[0] for s in lines}) != len(lines):
                raise ValueError('リストに同じ楽曲IDが含まれています')
            found.append(lines)
    if not found:
        return None
    unique = {}
    for rows in found:
        key = tuple(r[0] for r in rows)
        unique.setdefault(key, rows)
    return list(unique.values())

SELECTED_ITEMS = {}

def order_data(folder, title):
    candidates = order_candidates(folder, title)
    if not candidates:
        return None
    longest = max(candidates, key=len)
    if any([r[0] for r in rows] != [r[0] for r in longest[:len(rows)]] for rows in candidates):
        raise ValueError('複数の曲順候補。音源照合が必要です')
    return longest

def resolve_group(group, title):
    candidates = order_candidates(group[0].parent, title) or []
    if not candidates:
        return
    marked = any('⚠' in p.stem for p in group)
    if marked:
        group.sort(key=lambda p: (getattr(p.stat(), 'st_birthtime', p.stat().st_ctime), p.name))
    else:
        group.sort(key=lambda p: source_number(p)[1])
    durations = [get_audio_info(p)['duration'] for p in group]
    embedded = []
    for p in group:
        tag = read_id3(p)
        ids = set()
        if tag:
            for k, raw in split_id3(tag)[1]:
                if k == 'WOAF':
                    m = re.fullmatch(rb'https://suno.com/song/(' + UUID_PART.encode() + rb')/?', raw[10:].rstrip(b'\0'))
                    if m: ids.add(m[1].decode('ascii'))
        if len(ids)>1: raise ValueError('WAVの曲IDが複数あります')
        embedded.append(next(iter(ids), None))
    # Download suffixes are global, playlist positions are local.
    # Match contiguous runs across playlists, including a selected subset.
    matches = {}
    def walk(i, chosen, used):
        if len(matches) > 1:
            return
        if i == len(group):
            matches.setdefault(tuple(r[0][0] for r in chosen), chosen)
            return
        for rows in candidates:
            for start in range(len(rows)):
                run = []
                for j in range(start, len(rows)):
                    k = i + len(run)
                    if k >= len(group): break
                    row = rows[j]
                    if row[0] in used or abs(row[1]-durations[k]) > MAX_LENGTH_DIFFERENCE or (embedded[k] and embedded[k] != row[0]): break
                    run.append((row,j+1))
                    # A playlist boundary or end of selection, not an arbitrary switch.
                    if j == len(rows)-1 or k == len(group)-1:
                        walk(k+1, chosen+run, used | {r[0][0] for r in run})
    walk(0, [], set())
    if len(matches)!=1:
        raise ValueError(f'{title}: 曲長・曲順で一意に特定できません（候補 {len(matches)} 件）。元WAV保持')
    chosen = next(iter(matches.values()))
    # Reserve existing numbers first; reuse only an identical song ID.
    occupied = {}
    for index in range(1,100):
        TRACK_OVERRIDES[group[0]]=index
        name=profile(group[0])['TIT2']+'.mp3'
        path=MEDIA_DIR/name
        if path.exists():
            with path.open('rb') as stream: tag=take_encoder_tag(stream)
            ids=[raw[10:].rstrip(b'\0') for k,raw in split_id3(tag)[1] if k=='WOAF'] if tag else []
            occupied[index]=ids
    TRACK_OVERRIDES.pop(group[0],None)
    reserved=set()
    assignments=[]
    for p,(row,local) in zip(group,chosen):
        expected=[('https://suno.com/song/'+row[0]).encode('ascii')]
        same=[n for n,ids in occupied.items() if ids==expected]
        if len(same)>1: raise ValueError('既存曲ID重複')
        if same: n=same[0]
        else:
            preferred=source_number(p)[1]
            n=preferred if 1<=preferred<=99 and preferred not in occupied and preferred not in reserved else next((i for i in range(1,100) if i not in occupied and i not in reserved),None)
        if n is None or n in reserved: raise ValueError('空き曲番なし、または曲番重複')
        reserved.add(n)
        assignments.append((p,row,local,n))
    for p,row,local,n in assignments:
        TRACK_OVERRIDES[p]=n
        SELECTED_ITEMS[p]=(*row,title,local)
    print('[ORDER]',title,'曲長・曲順照合成功',len(group),'曲')

def identify_track(source, fields, duration, original_id3=None):
    if not fields:
        return None
    if source in SELECTED_ITEMS:
        return SELECTED_ITEMS[source]
    title = recording_key(fields)
    binding = recording_binding(source, original_id3)
    if binding:
        if abs(duration-binding['samples']/binding['rate']) > .02:
            raise ValueError("録音PCMと埋め込み曲長が不一致")
        return (binding['id'], duration, '', title, int(fields['TRCK']))
    order = order_data(source.parent, title)
    n = int(fields['TRCK'])
    embedded = []
    if original_id3:
        for key, raw in split_id3(original_id3)[1]:
            if key == 'WOAF':
                m = re.fullmatch(rb'https://suno.com/song/(' + UUID_PART.encode() + rb')/?', raw[10:].rstrip(b'\0'))
                if m:
                    embedded.append(m[1].decode('ascii'))
    if len(set(embedded)) > 1:
        raise ValueError('WAVの曲IDが複数あります')
    if not order:
        return (embedded[0], duration, '', title, n) if embedded else None
    if not 1 <= n <= len(order):
        raise ValueError(f'{n}曲目はリストの範囲外です')
    uid, seconds, digest = order[n - 1]
    if embedded and embedded[0] != uid:
        raise ValueError("WAVと曲順の曲IDが不一致")
    if abs(seconds - duration) > MAX_LENGTH_DIFFERENCE:
        raise ValueError(f'{title} {n:02d} 曲長不一致。WAV {duration:.2f}秒、Suno {seconds:.2f}秒。変換を保留')
    return (uid, seconds, digest, title, n)

def playlist_cover(source, item):
    uid, _, digest, title, n = item
    if digest:
        stem = title + (f' ({n-1})' if n > 1 else '')
        for root in dict.fromkeys([WORK_DIR, BASE_DIR, source.parent]):
            path = root / ('Suno_' + title.split(' ',1)[0]) / (stem + '.jpg')
            if path.is_file():
                data = path.read_bytes()
                if hashlib.sha256(data).hexdigest() != digest:
                    raise ValueError('同梱の表紙が一致しません ' + path.name)
                print('[COVER] ' + path.name)
                return data
    for root in material_roots(source.parent):
        path = root / ('SunoCover_' + uid + '.jpg')
        if path.is_file():
            data = path.read_bytes()
            if len(data) > MAX_COVER_SIZE or not data.startswith(b'\xff\xd8\xff'):
                raise ValueError('保存済みジャケット形式不正 ' + path.name)
            if digest and hashlib.sha256(data).hexdigest() != digest:
                raise ValueError('保存済みジャケット不一致 ' + path.name)
            print('[COVER] ' + str(path))
            return data
    raise ValueError('Chrome保存済みジャケットなし: ' + uid)

def cover_file(source, output):
    """元のWAV名または完成タイトルと完全に一致する画像だけを採用。"""
    matches = []
    names = {source.stem.casefold(), output.stem.casefold()}
    # Older local cover folders may use the original recording name.
    code = re.match(NUMBER, source.stem)
    roots = [source.parent, WORK_DIR]
    if code:
        roots += [WORK_DIR / ('Suno_' + code[0]), MEDIA_DIR / ('Suno_' + code[0])]
    for root in dict.fromkeys(roots):
        if not root.is_dir():
            continue
        for p in root.iterdir():
            if (p.stem.casefold() in names and p.suffix.lower() in ('.jpg', '.jpeg', '.png', '.webp')
                    and p.is_file() and not p.is_symlink()):
                matches.append(p)
    if len(matches) > 1 and all(p.read_bytes() == matches[0].read_bytes() for p in matches[1:]):
        matches = matches[:1]
    if len(matches) > 1:
        raise ValueError("対応する表紙が複数あります。取り違え防止のため保留")
    if not matches:
        return None
    p = matches[0]
    data = p.read_bytes()
    if p.suffix.lower() == '.webp':
        data = media_run("WebPジャケット変換",
            ["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-i", "pipe:0",
             "-frames:v", "1", "-c:v", "png", "-f", "image2pipe", "pipe:1"],
            input=data).stdout
    print("[COVER] " + p.name)
    return data

def picture_type(data):
    if data.startswith(b'\xff\xd8\xff'):
        return 'image/jpeg', 'jpg'
    if data.startswith(b'\x89PNG\r\n\x1a\n'):
        return 'image/png', 'png'
    raise ValueError("表紙は JPEG / PNG に対応しています")

def check_picture(data):
    picture_type(data)
    # 画像として実際にデコードできることを検証。元のJPEG・PNGは再圧縮しない。
    r = media_run("ジャケット画像検証",
        ["ffmpeg", "-v", "error", "-xerror", "-nostdin", "-i", "pipe:0",
         "-map", "0:v:0", "-frames:v", "1", "-vf", "scale=1:1", "-pix_fmt", "rgb24",
         "-f", "rawvideo", "pipe:1"], input=data)
    if len(r.stdout) != 3:
        raise ValueError("表紙の読み込みに失敗しました")

def as_size(value):
    if not 0 <= value < 1 << 28:
        raise ValueError("ID3 tag too large")
    return bytes((value >> s) & 127 for s in (21, 14, 7, 0))

def from_size(data):
    if len(data) != 4 or max(data) >= 128:
        raise ValueError("Invalid syncsafe integer")
    return sum(b << s for b, s in zip(data, (21, 14, 7, 0)))

def split_id3(data):
    if not data:
        return 3, []
    if len(data) < 10 or data[:3] != b'ID3' or data[3] not in (3, 4) or data[4:6] != b'\x00\x00':
        raise ValueError("特殊なID3形式です。元タグを保護するため保留")
    ver = data[3]
    stop = 10 + from_size(data[6:10])
    if stop > len(data) or any(data[stop:]):
        raise ValueError("ID3 length mismatch")
    offset, frames = 10, []
    while offset < stop and data[offset]:
        raw = data[offset:offset+10]
        if len(raw) != 10 or not re.fullmatch(rb'[A-Z0-9]{4}', raw[:4]):
            raise ValueError("Invalid ID3 frame")
        size = from_size(raw[4:8]) if ver == 4 else int.from_bytes(raw[4:8], 'big')
        if size < 1 or offset + 10 + size > stop:
            raise ValueError("Truncated ID3 frame")
        frames.append((raw[:4].decode('ascii'), data[offset:offset+10+size]))
        offset += 10 + size
    if any(data[offset:stop]):
        raise ValueError("Invalid ID3 padding")
    return ver, frames

def frame(name, data, ver):
    size = as_size(len(data)) if ver == 4 else struct.pack('>I', len(data))
    return name.encode('ascii') + size + b'\0\0' + data

def make_text(val, ascii_only=False):
    if ascii_only:
        return b'\0' + val.encode("ascii") + b'\0'
    return b'\x01\xff\xfe' + val.encode('utf-16le') + b'\0\0'

def decode_text(data, enc):
    charset = ('latin1', 'utf-16', 'utf-16be', 'utf-8')[enc]
    if enc == 1 and not data.startswith((b'\xff\xfe', b'\xfe\xff')):
        charset = 'utf-16le'
    return data.decode(charset).rstrip('\0')

def take_string(data, enc):
    step = 2 if enc in (1, 2) else 1
    for i in range(0, len(data)-step+1, step):
        if data[i:i+step] == b'\0' * step:
            return decode_text(data[:i], enc), data[i+step:]
    raise ValueError("Missing ID3 string terminator")

def front_image(raw):
    enc = raw[0]
    _, body = raw[1:].split(b'\0', 1)
    if body[0] != 3:
        return None
    return take_string(body[1:], enc)[1]

def make_apic(pic):
    mime, ext = picture_type(pic)
    return b'\0' + mime.encode('ascii') + b'\0\x03Cover Art (Front).' + ext.encode() + b'\0' + pic

def marked_track(source, item):
    uid = item[0]
    for root in material_roots(source.parent):
        for path in root.glob('SunoOrder_*.json'):
            try:
                data = json.loads(path.read_text(encoding='utf-8-sig'))
                if re.fullmatch(UUID_PART, str(data.get('playlist',''))) and any(t.get('id') == uid and t.get('marked') for t in data.get('tracks', [])):
                    return True
            except (OSError, ValueError, TypeError):
                continue
    return False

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
    if result.get('TALB') == 'FOUR SEASONS' and re.fullmatch(r'0?[1-4]-(?:SPRING|SUMMER|AUTUMN|WINTER)', genre):
        result['TCON'] = genre.lstrip('0')
        code = _launcher_number(fields)[1:-1]
        year = code[:4] if len(code) == 8 else '20' + code[:2]
        season = genre.split('-', 1)[1]
        result['TALB'] = f"FOUR SEASONS {year} <{season}>"
        result['TIT2'] = f"FOUR SEASONS [{code}] {result['TCON']} {result['TRCK']}"
    return result

def _launcher_custom_fields(fields):
    result = {'NUMBER': _launcher_number(fields)}
    if fields.get('TALB') == 'FOUR SEASONS' and fields.get('TCON'):
        result['ALBUM_KZ'] = 'FOUR SEASONS'
    return result

def _launcher_custom_frame(raw):
    if raw[:4] != b'TXXX' or raw[8:10] != b'\0\0':
        return None
    desc, value = take_string(raw[11:], raw[10])
    return desc.upper(), decode_text(value, raw[10])

def _launcher_number_frame(raw):
    if raw[:4] != b'TXXX':
        return None
    if raw[8:10] != b'\0\0':
        raise ValueError("特殊なユーザー定義ID3フレームを検出しました")
    desc, value = take_string(raw[11:], raw[10])
    return decode_text(value, raw[10]) if desc.casefold() == 'number' else None

def update_tag(old, fields, source, output, item=None):
    custom = _launcher_custom_fields(fields)
    fields = _launcher_embedded_fields(fields)
    version, original = split_id3(old)
    kept, pictures = [], []
    for key, raw in original:
        defined = _launcher_custom_frame(raw)
        if defined and defined[0] in custom:
            continue
        if key == 'TXXX' and take_string(raw[11:],raw[10])[0]=='SUNO_RECORDING':
            continue
        if key in fields or key == "APIC":
            if raw[8:10] != b'\0\0':
                raise ValueError("編集対象の特殊なID3フレームを検出しました")
        if key in fields:
            if key == 'TRCK':
                num = decode_text(raw[11:], raw[10]).split('/')[0].strip()
                if num.isdecimal() and int(num) and int(num) != int(fields[key]):
                    raise ValueError("既存の曲番号とファイル名が一致しません")
            continue
        if key == 'APIC':
            pic = front_image(raw[10:])
            if pic is not None:
                pictures.append(pic)
        kept.append(raw)
    if '⚠' in source.stem or (item and marked_track(source, item)):
        comments = []
        remaining = []
        for raw in kept:
            if raw[:4] == b'COMM':
                data = raw[10:]
                desc, val = take_string(data[4:], data[0])
                if not desc:
                    comments.append(decode_text(val, data[0]))
                    continue
            remaining.append(raw)
        comment = '\n'.join(dict.fromkeys([c for c in comments if c] + ['⚠️']))
        kept = remaining + [frame('COMM', b'\x01jpn\xff\xfe\0\0' + make_text(comment)[1:], version)]
    if item:
        url = ('https://suno.com/song/' + item[0]).encode('ascii')
        existing = [raw[10:].rstrip(bytes(1)) for key,raw in original if key == 'WOAF']
        if existing and (len(existing) > 1 or existing[0] != url):
            raise ValueError('WAVの曲URLがプレイリストと不一致')
        if not existing:
            kept.append(frame('WOAF', url, version))
    if len(pictures) > 1:
        raise ValueError("WAV内に表紙が複数あります")
    if pictures:
        print("[COVER] WAV内の表紙を維持")
        picture = pictures[0]
    else:
        try:
            picture = playlist_cover(source, item) if item else cover_file(source, output)
        except (OSError, ValueError) as error:
            print('[WARN] ジャケット取得失敗:', error)
            picture = None
        if picture is not None:
            kept.append(frame("APIC", make_apic(picture), version))
    if picture is not None:
        check_picture(picture)
    else:
        raise ValueError("ジャケット未取得。タグ・画像なしMP3を作成せず元WAVを保持します")
    new = [frame(k, make_text(v, k == 'TRCK'), version) for k, v in fields.items()]
    new.extend(frame('TXXX', b'\0' + key.encode('ascii') + b'\0' + value.encode('ascii'), version) for key, value in custom.items())
    body = b''.join(new + kept) + bytes(2048)
    return b'ID3' + bytes([version, 0, 0]) + as_size(len(body)) + body, picture

def verify_id3(tag, fields, picture):
    custom = _launcher_custom_fields(fields)
    fields = _launcher_embedded_fields(fields)
    _, frames = split_id3(tag)
    seen = {}
    covers = []
    for key, raw in frames:
        if key in fields:
            if key in seen:
                raise ValueError("Duplicate ID3 field " + key)
            seen[key] = decode_text(raw[11:], raw[10])
        if key == 'APIC':
            pic = front_image(raw[10:])
            if pic is not None:
                covers.append(pic)
    defined = [v for v in (_launcher_custom_frame(raw) for _, raw in frames) if v and v[0] in custom]
    if len(defined) != len(custom) or dict(defined) != custom:
        raise ValueError("NUMBER / ALBUM_KZタグの検証に失敗しました")
    if seen != fields or covers != ([] if picture is None else [picture]):
        raise ValueError("ID3 tag verification failed")

APE_FIELDS = {
    'TIT2':'TITLE', 'TPE1':'ARTIST', 'TPE2':'ALBUMARTIST', 'TALB':'ALBUM',
    'TCOM':'COMPOSER', 'TRCK':'TRACK', 'TCON':'GENRE', 'TEXT':'LYRICIST',
    'TPOS':'DISCNUMBER', 'TYER':'YEAR', 'TDRC':'YEAR', 'TBPM':'BPM',
}

def trailing_tags(tag, fields, picture):
    custom = _launcher_custom_fields(fields)
    fields = _launcher_embedded_fields(fields)
    """実例に合わせてAPEv2とID3v1.1を付加。ID3v2を正本とする。"""
    entries = {}
    for name, raw in split_id3(tag)[1]:
        if raw[8:10] != b'\0\0':
            continue
        data = raw[10:]
        try:
            if name in APE_FIELDS:
                entries[APE_FIELDS[name]] = decode_text(data[1:], data[0])
            elif name in ('COMM', 'USLT'):
                desc, val = take_string(data[4:], data[0])
                text = decode_text(val, data[0])
                if name == 'USLT':
                    entries.setdefault('UNSYNCEDLYRICS', data[1:4].decode('ascii') + '|' + desc + '|' + text)
                elif not desc:
                    entries.setdefault('COMMENT', text)
            elif name == 'WOAF':
                entries['WWWAUDIOFILE'] = data.rstrip(b'\0').decode('latin1')
        except (UnicodeError, ValueError, IndexError):
            # 未知の既存フレームは、元のID3v2のバイト列を維持する。
            continue
    entries.update(custom)
    items = []
    for key, value in entries.items():
        b = value.encode('utf-8')
        items.append(struct.pack('<II', len(b), 0) + key.encode('ascii') + b'\0' + b)
    if picture is not None:
        ext = picture_type(picture)[1].encode()
        b = b'Cover Art (Front).' + ext + b'\0' + picture
        items.append(struct.pack('<II', len(b), 2) + b'Cover Art (Front)\0' + b)
    payload = b''.join(sorted(items, key=len))

    def ape_header(flags):
        return struct.pack('<8sIIII8x', b'APETAGEX', 2000, len(payload)+32, len(items), flags)

    def legacy(s, size):
        data = s.encode('cp932', errors='replace')[:size]
        return data.decode('cp932', errors='ignore').encode('cp932').ljust(size, b'\0')

    ape = ape_header(0xA0000000) + payload + ape_header(0x80000000)
    old = (b'TAG' + legacy(fields['TIT2'],30) + legacy(fields['TPE1'],30)
           + legacy(fields['TALB'],30) + legacy(entries.get('YEAR',''),4)
           + legacy(entries.get('COMMENT',''),28) + bytes([0,int(fields['TRCK']),255]))
    return ape + old

def take_encoder_tag(stream):
    """FFmpegがRIFF INFOから起こしたタグも、規則外のフレームは残す。"""
    hdr = stream.read(10)
    if not hdr.startswith(b"ID3"):
        stream.seek(0)
        return None
    n = from_size(hdr[6:10])
    data = stream.read(n)
    if len(data) != n:
        raise ValueError("Truncated ID3v2 tag")
    return hdr + data

def verify_bytes(path, tag, tail, expected_length):
    if path.stat().st_size != expected_length:
        raise ValueError("MP3 size mismatch")
    with path.open('rb') as src:
        if tag is not None and src.read(len(tag)) != tag:
            raise ValueError("ID3v2 metadata mismatch")
        if tail:
            src.seek(-len(tail), 2)
            if src.read() != tail:
                raise ValueError("APEv2 / ID3v1 metadata mismatch")

def publish(partial, output):
    # 同じドライブの作業フォルダから公開。処理中に別途作成されたファイルも上書きしない。
    if os.name == 'nt':
        partial.rename(output)
    else:
        os.link(partial, output)

def ensure_same(path, before):
    after = path.stat()
    if (before.st_dev, before.st_ino, before.st_size, before.st_mtime_ns) != (
            after.st_dev, after.st_ino, after.st_size, after.st_mtime_ns):
        raise RuntimeError("Source changed during conversion")

def read_id3(source):

    tags = []

    with open(source, "rb") as f:

        header = f.read(12)

        if (
            header[:4] != b"RIFF"
            or header[8:12] != b"WAVE"
        ):
            raise RuntimeError(
                "Unsupported WAV container"
            )

        file_size = source.stat().st_size

        while True:

            header = f.read(8)

            if not header:
                break

            if len(header) != 8:
                raise RuntimeError(
                    "Incomplete WAV chunk header"
                )

            chunk_id, size = struct.unpack(
                "<4sI", header
            )

            if f.tell() + size > file_size:
                raise RuntimeError(
                    "Incomplete WAV chunk"
                )

            if chunk_id.lower() == b"id3 ":

                data = f.read(size)

                if (
                    len(data) < 10
                    or data[:3] != b"ID3"
                ):
                    raise RuntimeError(
                        "Invalid ID3 tag"
                    )

                tags.append(data)

            else:

                f.seek(size, 1)

            if size % 2:
                f.seek(1, 1)

    if len(tags) > 1:
        raise RuntimeError(
            "Multiple ID3 chunks detected"
        )

    return tags[0] if tags else None

def recording_binding(path, original_id3=None):
    """Direct recorder: RIFF PCM and metadata are saved atomically together."""
    tag = original_id3 if original_id3 is not None else read_id3(path)
    if not tag:
        return None
    _, frames = split_id3(tag)
    markers = []
    for key, raw in frames:
        if key != 'TXXX':
            continue
        desc, data = take_string(raw[11:], raw[10])
        if desc == 'SUNO_RECORDING':
            markers.append(json.loads(decode_text(data, raw[10])))
    if not markers:
        return None
    if len(markers)!=1:
        raise ValueError("録音識別タグが重複しています")
    b=markers[0]
    if (b.get('schema')!=1 or not re.fullmatch(UUID_PART,b.get('id',''))
        or not isinstance(b.get('title'),str) or not b['title'].strip()
        or not isinstance(b.get('position'),int) or not 0<=b['position']<=9999
        or not isinstance(b.get('samples'),int) or b['samples']<=0
        or not isinstance(b.get('rate'),int) or not 8000<=b['rate']<=192000
        or not isinstance(b.get('duration'),(float,int)) or not math.isfinite(b['duration'])
        or abs(b['samples']/b['rate']-b['duration'])>1.25):
        raise ValueError("録音識別タグが不正です")
    expected=('https://suno.com/song/'+b['id']).encode('ascii')
    if [raw[10:].rstrip(b'\0') for k,raw in frames if k=='WOAF'] != [expected]:
        raise ValueError("録音IDと曲URLが不一致")
    if [decode_text(raw[11:], raw[10]) for k,raw in frames if k=='TIT2'] != [b['title']]:
        raise ValueError("録音曲名とタグが不一致")
    if verified_front(tag) is None:
        raise ValueError("録音ジャケットがありません")
    # Verify actual PCM length directly rather than matching only the rounded song seconds.
    with path.open('rb') as stream:
        if stream.read(12)[8:12]!=b'WAVE': raise ValueError("録音WAV形式不正")
        fmt=None;size=None
        while header:=stream.read(8):
            if len(header)!=8: raise ValueError("録音WAV形式不正")
            kind,n=struct.unpack('<4sI',header)
            if kind==b'fmt ':
                if n!=16: raise ValueError("録音PCM形式不正")
                fmt=struct.unpack('<HHIIHH',stream.read(n))
            else:
                if kind==b'data':
                    if size is not None: raise ValueError("録音PCM重複")
                    size=n
                stream.seek(n+n%2,1)
        if fmt!=(1,2,b['rate'],b['rate']*4,4,16) or size!=b['samples']*4:
            raise ValueError("録音PCMサイズと埋め込み情報が不一致")
    return b

def probe(path):

    result = media_run("音声情報取得 (ffprobe)",
        [
            "ffprobe",
            "-v", "error",
            "-show_streams",
            "-show_format",
            "-of", "json",
            str(path)
        ],
        text=True
    )

    return json.loads(result.stdout)

def get_audio_info(path):

    data = probe(path)

    for stream in data.get("streams", []):

        if stream.get("codec_type") == "audio":

            duration = (
                stream.get("duration")
                or data.get("format", {}).get("duration")
            )

            return {
                "codec": stream.get("codec_name"),
                "bitrate": stream.get("bit_rate"),
                "duration": float(duration),
                "channels": stream.get("channels"),
                "sample_rate": stream.get("sample_rate")
            }

    raise RuntimeError("Audio stream not found")

def normalize_measure(path):
    result = media_run("音量測定 (-13 LUFS)", ["ffmpeg", "-hide_banner", "-nostdin", "-xerror", "-i", str(path),
        "-map", "0:a:0", "-af", "loudnorm=I=-13:TP=-1:LRA=50:print_format=json",
        "-f", "null", "-"], stdout=subprocess.DEVNULL)
    report = result.stderr.decode("utf-8", "replace")
    match = re.search(r'\{\s*"input_i".*?\}', report, re.S)
    if not match:
        raise ValueError("音量測定値が取得できません")
    return json.loads(match[0])

def normalize_filter(source, rate):
    stats = normalize_measure(source)
    keys = {"input_i":"measured_I", "input_tp":"measured_TP", "input_lra":"measured_LRA",
            "input_thresh":"measured_thresh", "target_offset":"offset"}
    if not all(math.isfinite(float(stats[k])) for k in keys):
        raise ValueError("無音または音量測定不能。元WAVを保持します")
    print("[LOUDNESS]", stats["input_i"], "→ -13 LUFS / TP -1 dBTP")
    return "loudnorm=I=-13:TP=-1:LRA=50:" + ":".join(
        v+"="+stats[k] for k,v in keys.items()) + ":linear=true", str(rate)

def verified_front(tag):
    pictures = [front_image(raw[10:]) for key,raw in split_id3(tag)[1] if key == 'APIC']
    pictures = [pic for pic in pictures if pic is not None]
    if len(pictures) > 1:
        raise ValueError("表紙が複数あります")
    return pictures[0] if pictures else None

def preserve_with_cover(tag, source, output):
    version, frames = split_id3(tag)
    picture = verified_front(tag)
    if picture is None:
        picture = cover_file(source, output)
        if picture is None:
            raise ValueError("ジャケット未取得。元WAVを保持します")
        body = b''.join(raw for _,raw in frames) + frame("APIC", make_apic(picture),version) + bytes(2048)
        tag = b'ID3'+bytes([version,0,0])+as_size(len(body))+body
    check_picture(picture)
    return tag, picture

def convert(source, fields, output, test_mode):
    if output.exists():
        with output.open('rb') as f:
            existing_tag = take_encoder_tag(f)
        cover = verified_front(existing_tag)
        if cover is None:
            raise ValueError("既存MP3に表紙がありません。上書きしません")
        check_picture(cover)
        actual = float(normalize_measure(output)["input_i"])
        if not math.isfinite(actual) or abs(actual + 13) > 1.0:
            raise ValueError("既存MP3が -13 LUFS ではありません。上書きしません")
        if fields:
            with output.open('rb') as f:
                tag = take_encoder_tag(f)
            pictures = [front_image(raw[10:]) for key,raw in split_id3(tag)[1] if key == 'APIC']
            pictures = [p for p in pictures if p is not None]
            if len(pictures) != 1:
                raise ValueError('既存MP3に表紙がありません。上書きせず保留: ' + output.name)
            item = identify_track(source, fields, get_audio_info(source)['duration'], read_id3(source))
            if item:
                apply_account_artist(fields, source.parent, item[0])
            verify_id3(tag, fields, pictures[0])
        print("[SKIP] 既存MP3を維持 " + output.name)
        return "skip"

    original_stat = source.stat()
    original_info = checked("元WAV音声情報", get_audio_info, source)
    original_id3 = checked("元WAVタグ読取", read_id3, source)
    checked("録音メタデータ検証", recording_binding, source, original_id3)
    item = checked("曲ID・曲順照合", identify_track, source, fields, original_info['duration'], original_id3)
    if item:
        apply_account_artist(fields, source.parent, item[0])
    if fields:
        print("[TAGS] " + fields['TPE1'] + " / " + fields['TIT2'])
    elif looks_numbered(source):
        print("[WARN] 未登録。元の名前・タグを使い、WAVを残します")
    audio_filter, rate = normalize_filter(source, original_info["sample_rate"])
    with tempfile.TemporaryDirectory(prefix="WAV_MP3_", dir=str(WORK_DIR)) as tmp:
        encoded = Path(tmp) / "encoded.mp3"
        partial = Path(tmp) / "verified.mp3"
        command = [
            "ffmpeg", "-hide_banner", "-loglevel", "error", "-nostdin",
            "-stats", "-xerror", "-y", "-i", str(source), "-map", "0:a:0",
            "-af", audio_filter, "-ar", rate, "-c:a", "libmp3lame", "-b:a", BITRATE,
            "-write_xing", "1", "-write_id3v1", "0"
        ]
        if original_id3 is not None:
            command += ["-map_metadata", "-1", "-id3v2_version", "0"]
        else:
            command += ["-map_metadata", "0", "-id3v2_version", "3"]
        media_run("MP3 320kbps変換", command + [str(encoded)], stdout=subprocess.DEVNULL)
        if not encoded.is_file() or not encoded.stat().st_size:
            raise RuntimeError("Encoded file missing or empty")

        tail = b""
        picture = None
        with encoded.open("rb") as src:
            baseline = take_encoder_tag(src)
            tag = original_id3 if original_id3 is not None else baseline
            if fields:
                tag, picture = checked("タグ・ジャケット埋め込み", update_tag, tag, fields, source, output, item)
                verify_id3(tag, fields, picture)
                if item and [x[10:].rstrip(bytes(1)) for k,x in split_id3(tag)[1] if k == 'WOAF'] != [
                        ('https://suno.com/song/' + item[0]).encode('ascii')]:
                    raise ValueError('Suno URL verification failed')
                tail = trailing_tags(tag, fields, picture)
            else:
                tag, picture = checked("ジャケット取得", preserve_with_cover, tag, source, output)
            expected_length = encoded.stat().st_size - src.tell() + len(tag or b'') + len(tail)
            with partial.open("xb") as dst:
                dst.write(tag or b'')
                shutil.copyfileobj(src, dst)
                dst.write(tail)
                dst.flush()
                os.fsync(dst.fileno())
        verify_bytes(partial, tag, tail, expected_length)
        converted_info = get_audio_info(partial)
        if converted_info["codec"] != "mp3" or converted_info["bitrate"] != "320000":
            raise RuntimeError("Output is not MP3 320 kbps")
        tolerance = max(0.15, original_info["duration"] * 0.001)
        if tail and abs(original_info["duration"] - converted_info["duration"]) > tolerance:
            # 大きい末尾タグを音声とみなす読み込みソフトがある。元の音声長が
            # 正しければ、先頭のID3v2に全情報を残して重複するAPEv2だけ外し、再検証。
            clean = get_audio_info(encoded)
            if abs(original_info["duration"] - clean["duration"]) > tolerance:
                raise RuntimeError("Encoded audio duration mismatch")
            expected_length -= len(tail) - 128
            tail = tail[-128:]
            with partial.open("r+b") as dst:
                dst.seek(expected_length - len(tail))
                dst.write(tail)
                dst.truncate()
                dst.flush()
                os.fsync(dst.fileno())
            print("[INFO] 再生時間の誤認を避けるため、ID3v2とID3v1.1で保存")
            verify_bytes(partial, tag, tail, expected_length)
            converted_info = get_audio_info(partial)
        if abs(original_info["duration"] - converted_info["duration"]) > tolerance:
            raise RuntimeError("Audio duration mismatch")
        if converted_info["channels"] != original_info["channels"]:
            raise RuntimeError("Audio channel mismatch")
        if converted_info["sample_rate"] != original_info["sample_rate"]:
            raise RuntimeError("Audio sample rate mismatch")
        loudness = float(normalize_measure(partial)["input_i"])
        if not math.isfinite(loudness) or abs(loudness + 13) > 1.0:
            raise ValueError(f"目標音量と不一致: {loudness:.2f} LUFS")
        print(f"[LOUDNESS] 検証 {loudness:.2f} LUFS")
        result = media_run("完成MP3デコード検証", [
            "ffmpeg", "-hide_banner", "-loglevel", "error", "-nostdin", "-xerror",
            "-nostats", "-progress", "pipe:1",
            "-i", str(partial), "-map", "0:a:0", "-f", "null", "-"
        ])
        times = re.findall(rb"(?m)^out_time_(?:us|ms)=([0-9]+)", result.stdout)
        if not times or b"progress=end" not in result.stdout:
            raise RuntimeError("Failed to verify decoded audio length")
        duration = int(times[-1]) / 1000000
        if abs(original_info["duration"] - duration) > tolerance:
            raise RuntimeError("Decoded audio duration mismatch")
        print(f"[CHECK] WAV {original_info['duration']:.3f}s / MP3 {duration:.3f}s")
        ensure_same(source, original_stat)
        os.utime(partial, ns=(original_stat.st_atime_ns, original_stat.st_mtime_ns))
        verified_stat = partial.stat()
        checked("完成MP3保存", publish, partial, output)
        verify_bytes(output, tag, tail, expected_length)
        ensure_same(output, verified_stat)
        print(f"[OK] {output}  {original_stat.st_size/1048576:.2f} -> {expected_length/1048576:.2f} MB")

        safe_to_delete = picture is not None
        if DELETE_AFTER_VERIFY and not test_mode and safe_to_delete:
            ensure_same(source, original_stat)
            source.unlink()
            print("[DELETE] 変換・検証済みの元WAV")
        else:
            print("[KEEP] 元WAVを保持")
        return "ok"

def looks_numbered(path):
    return re.match(NUMBER + r"[ \t_-]", path.stem) or re.search(r"\[" + NUMBER + r"\]", path.stem)

def get_files(args):
    paths = set()
    for arg in args:
        p = Path(arg)
        for item in p.iterdir() if p.is_dir() else (p,):
            if item.suffix.lower() == ".wav" and item.is_file() and not item.is_symlink():
                paths.add(item.absolute())
    return sorted(paths, key=lambda p: (str(p.parent).casefold(),
                                        source_number(p)[0].casefold(), source_number(p)[1]))

def main():
    global MEDIA_DIR, WORK_DIR, CACHE_DIR
    # Inputs are passed through a UTF-8 JSON manifest; no cmd.exe argument limit.
    request = json.loads(Path(sys.argv[1]).read_text(encoding='utf-8-sig'))
    args = [Path(p) for p in request['inputs']]
    stop = Path(request['stop'])
    files = get_files(args)
    if not files:
        raise ValueError('WAVファイルがありません')
    # Match the original workflow: output to the selected drive root.
    MEDIA_DIR = Path(request['media']).resolve()
    WORK_DIR = MEDIA_DIR / '全自動化'
    CACHE_DIR = WORK_DIR / 'Suno素材'
    WORK_DIR.mkdir(parents=True, exist_ok=True)
    print('[内蔵] WAV → MP3 320kbps / -13 LUFS / NUMBER / ジャケット必須')
    for folder in {p.parent for p in files}:
        print('[素材検索]', folder)
    # Read all locally saved material without moving or deleting it.
    groups, blocked = {}, {}
    for src in files:
        try:
            f = profile(src)
            if f and not recording_binding(src):
                groups.setdefault((src.parent, recording_key(f)), []).append(src)
        except Exception as exc:
            blocked[src] = failure(exc, "ファイル名・録音タグ解析")
    for (_, title), group in groups.items():
        if stop.exists(): return 130
        try:
            resolve_group(group, title)
        except Exception as exc:
            for src in group: blocked[src] = failure(exc, "曲順・曲ID照合")
    plan, counts = [], {}
    failed = success = skipped = 0
    for src in files:
        try:
            if src in blocked: raise blocked[src]
            fields = profile(src)
            if not fields and looks_numbered(src):
                raise ValueError('管理番号付き曲の名前を認識できません')
            output = MEDIA_DIR / (fields['TIT2'] + '.mp3' if fields else src.with_suffix('.mp3').name)
            key = str(output).casefold()
            counts[key] = counts.get(key, 0) + 1
            plan.append((src, fields, output, key))
        except Exception as exc:
            failed += 1
            print(error_line(src, exc, '変換前のファイル名・タグ確認'))
    print(f'[WAV_PROGRESS] {failed} {len(files)}')
    for index, (source, fields, output, key) in enumerate(plan, 1):
        if stop.exists(): return 130
        print(f'[{index}/{len(plan)}] {source.name}')
        try:
            if counts[key] != 1:
                raise ValueError('出力名が重複。保留: ' + output.name)
            if convert(source, fields, output, True) == 'ok':
                success += 1
            else:
                skipped += 1
        except Exception as exc:
            failed += 1
            print(error_line(source, exc, 'MP3変換・タグ検証・保存'))
        print(f'[WAV_PROGRESS] {len(files)-len(plan)+index} {len(files)}')
    print(f'SUCCESS {success}  SKIPPED {skipped}  FAILED {failed}  TOTAL {len(files)}')
    return 1 if failed else 0

if __name__ == '__main__':
    try:
        sys.exit(main())
    except Exception as exc:
        print(error_line('入力・保存先設定', exc, '起動準備'))
        sys.exit(1)
