"""Single-song Cinema timeline, using the user's existing project BAT's settings."""
import math
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path

WIDTH, HEIGHT, FPS = 2560, 1440, 60
LEAD, TAIL = 2 * FPS, 3 * FPS

def load_base(bat):
    source = bat.read_text(encoding="utf-8-sig")
    if not source.startswith("@echo off") or "def project_profile(" not in source or "def project_bytes(" not in source:
        raise ValueError("既存のMP3化/AviUtl2プロジェクト生成BATを設定してください")
    # Same user-configured executable BAT as the existing project preset;
    # load Python definitions without invoking its guarded main or render queue.
    ns = {"__name__": "cinema_settings", "__file__": str(bat)}
    exec(compile(source.split("\n", 1)[1], str(bat), "exec"), ns)
    return ns

def background(ns, track):
    fields = ns["project_profile"](track)
    if not fields:
        raise ValueError("既存プロジェクトと同じ命名規則で曲テーマを特定できません")
    album = fields["TALB"]
    scenes = ns["SCENE_NUMBERS"]
    layout = ns["layouts"]()[str(scenes.get(album.casefold(), scenes["date christmas"])[0])][1]
    if album == "FOUR SEASONS":
        season = fields["TCON"].split("-", 1)[1]
        index = int(fields["TCON"][:2]) - 1
        images = ns["scene_items"](layout, "画像ファイル")
        effects = ns["choose_backdrop"](images[index][4], track, season)
    else:
        if album.casefold() not in scenes and not ns["theme_image"](album):
            raise ValueError("対応するテーマ画像がありません: " + album)
        _, effects = ns["event_backdrop"](layout, album, track)
    image = Path(re.search(r"(?m)^ファイル=(.+)$", effects[0])[1])
    # Prefer the corresponding horizontal artwork when it is installed.
    wide = image.with_name(re.sub(r"^3440-", "1440-", image.name))
    if wide.is_file():
        image = wide
    if not image.is_file():
        raise ValueError("背景画像がありません: " + str(image))
    return image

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

def generate(ns, track):
    work, media = ns["WORK_DIR"], ns["MEDIA_DIR"]
    label = "[MOVIE] " + track.stem
    project, output = work / (label+".aup2"), media / (label+".mp4")
    if os.path.lexists(output):
        raise ValueError("既存の動画を保持します: " + str(output))
    if os.path.lexists(project):
        raw = project.read_text(encoding="utf-8-sig")
        if (re.findall(r"(?m)^ファイル=(.+\.mp3)$",raw,re.I)!=[str(track)]
                or "video.width=2560\n" not in raw or "video.height=1440\n" not in raw
                or "output.file="+str(output)+"\n" not in raw):
            raise ValueError("既存プロジェクトが異なるため上書きしません: "+str(project))
        return project
    work.mkdir(parents=True, exist_ok=True)
    before=track.stat()
    image=background(ns,track)
    print("背景画像:",image,flush=True)
    duration = ns["timing"](track)[2]
    info=ns["probe"](image)
    im=next(x for x in info["streams"] if x.get("codec_type")=="video")
    scale=min(WIDTH/int(im["width"]), HEIGHT/int(im["height"]))*100
    rows,end=timelines(ns,track,image,duration,scale)
    raw=ns["project_bytes"](project,output,"背景動画用",rows,end)
    raw=re.sub(rb"(?m)^video.width=\d+",b"video.width=2560",raw)
    raw=re.sub(rb"(?m)^video.height=\d+",b"video.height=1440",raw)
    ns["ensure_same"](track,before)
    # Publish atomically without overwriting another file.
    with tempfile.TemporaryDirectory(dir=work) as folder:
        staged=Path(folder)/"timeline.aup2"
        staged.write_bytes(raw)
        if os.path.lexists(output):raise ValueError("動画が既に存在します")
        if os.name=="nt":os.rename(staged,project) # Windows refuses an existing destination
        else:os.link(staged,project)
    return project

def main():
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
