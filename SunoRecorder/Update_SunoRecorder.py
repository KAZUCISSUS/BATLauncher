#!/usr/bin/env python3
"""Update this unpacked extension in place from its official GitHub release."""
import hashlib, io, json, os, pathlib, re, shutil, sys, tempfile, urllib.request, zipfile

ROOT = pathlib.Path(__file__).resolve().parent
RELEASES = "https://api.github.com/repos/KAZUCISSUS/BATLauncher/releases?per_page=100"
TAG = re.compile(r"^suno-recorder-v(\d+\.\d+\.\d+)$")
DOWNLOAD = "https://github.com/KAZUCISSUS/BATLauncher/releases/download/"
MAX_ZIP = 16 * 1024 * 1024
REQUIRED = {"manifest.json", "player.js", "page.js", "identity.js", "worker.js", "offscreen.js", "offscreen.html", "pcm-worklet.js", "payload.js", "popup.html", "popup.js"}

def version(s):
    return tuple(map(int,s.split(".")))

def fetch(url, limit):
    req=urllib.request.Request(url,headers={"User-Agent":"SunoRecorderUpdater","Accept":"application/vnd.github+json" if url.startswith("https://api.github.com/") else "application/octet-stream"})
    with urllib.request.urlopen(req, timeout=20) as r:
        data=r.read(limit+1)
    if len(data)>limit: raise ValueError("ダウンロードサイズ上限")
    return data

def choose(releases):
    matches=[]
    for r in releases:
        m=TAG.fullmatch(r.get("tag_name",""))
        if not m or r.get("draft") or r.get("prerelease"): continue
        for a in r.get("assets",[]):
            if a.get("name")=="SunoRecorder.zip" and a.get("browser_download_url")==DOWNLOAD+r["tag_name"]+"/SunoRecorder.zip":
                matches.append((m[1],a))
    if not matches: raise ValueError("録音拡張の公開リリースなし")
    return max(matches,key=lambda x:version(x[0]))

def validated(data, target):
    files={}
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        if sum(i.file_size for i in archive.infolist())>MAX_ZIP: raise ValueError("ZIP展開サイズ上限")
        for i in archive.infolist():
            if i.is_dir(): continue
            parts=pathlib.PurePosixPath(i.filename).parts
            if len(parts)!=2 or parts[0]!="SunoRecorder" or not re.fullmatch(r"[A-Za-z0-9_.-]+",parts[1]) or parts[1] in (".","..") or (i.external_attr>>16)&0o170000==0o120000:
                raise ValueError("不正なZIPパス")
            if parts[1] in files: raise ValueError("ZIP内の同名ファイル")
            files[parts[1]]=archive.read(i)
    if not REQUIRED<=files.keys(): raise ValueError("必要なファイル不足")
    m=json.loads(files["manifest.json"])
    if m.get("version")!=target or m.get("name")!="Suno 録音・曲ID紐付け" or m.get("manifest_version")!=3:
        raise ValueError("拡張機能の名称・バージョン不一致")
    return files

def install(root, files):
    # Stage all files, then replace in place; preserve extension path/ID and settings.
    files={name:data for name,data in files.items() if not (root/name).is_file() or (root/name).is_symlink() or (root/name).read_bytes()!=data}
    with tempfile.TemporaryDirectory(prefix=".suno-update-",dir=root.parent) as tmp:
        work=pathlib.Path(tmp); backup=work/"backup"; stage=work/"stage"; backup.mkdir();stage.mkdir()
        replaced=[]
        try:
            for name,data in files.items():
                dest=root/name
                if dest.is_symlink() or (dest.exists() and not dest.is_file()):
                    raise ValueError("更新先が通常ファイルではありません: "+name)
                if dest.exists(): shutil.copy2(dest,backup/name)
                (stage/name).write_bytes(data)
                if dest.exists(): shutil.copymode(dest,stage/name)
            # Manifest last, so browser never sees the new version before its code.
            for name in sorted(files,key=lambda n:n=="manifest.json"):
                os.replace(stage/name,root/name);replaced.append(name)
        except Exception:
            for name in reversed(replaced):
                if (backup/name).exists(): os.replace(backup/name,root/name)
                else: (root/name).unlink(missing_ok=True)
            raise

def main():
    current=json.loads((ROOT/"manifest.json").read_text(encoding="utf-8"))["version"]
    target,asset=choose(json.loads(fetch(RELEASES,8*1024*1024)))
    if version(target)<=version(current):
        print("最新版です: "+current);return
    print("更新: "+current+" → "+target,flush=True)
    data=fetch(asset["browser_download_url"],MAX_ZIP)
    if asset.get("size")!=len(data): raise ValueError("ZIPサイズ不一致")
    digest=asset.get("digest")
    if digest and digest!="sha256:"+hashlib.sha256(data).hexdigest(): raise ValueError("ZIPのSHA256不一致")
    files=validated(data,target)
    install(ROOT,files)
    print("更新完了。Chromeの拡張機能を再読み込みし、録音用Sunoページも再読み込みしてください。")

if __name__=="__main__":
    try: main()
    except Exception as e:
        print("更新失敗: "+str(e),file=sys.stderr);sys.exit(1)
