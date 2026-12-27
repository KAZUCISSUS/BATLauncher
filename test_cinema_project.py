import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import CinemaProject as c

def project_bytes(project, output, title, rows, end):
    # Same section structure and CRLF format as the existing AviUtl2 BAT.
    content=f"[project]\nfile={project}\n[scene.0]\nname={title}\nvideo.width=2292\nvideo.height=3440\nvideo.rate=60\nvideo.scale=1\noutput.file={output}\n"
    for i,(layer,first,last,effects) in enumerate(rows):
        content+=f"[{i}]\nlayer={layer}\nframe={first},{last}\n"
        for j,effect in enumerate(effects):
            content+=f"[{i}.{j}]\n"+effect
    return content.replace("\n","\r\n").encode("utf-8")

def audio_effects(track):
    return [f"effect.name=音声ファイル\nファイル={track}\n再生位置=0.000\n"]

class SeriesCompatibility(unittest.TestCase):
    def test_exact_widths(self):
        for code in ("2701","27001","20270101"):
            self.assertEqual(c.normalize_theme("Dark Tango ["+code+"] 01"),"Dark Tango")
            self.assertEqual(c.normalize_theme("Dark Tango ["+code+"]"),"Dark Tango")
        self.assertEqual(c.normalize_theme("Dark Tango [270] 01"),"Dark Tango [270] 01")
    def test_legacy_source_is_not_modified(self):
        import re,sys,subprocess
        with tempfile.TemporaryDirectory() as tmp:
            bat=Path(tmp)/"MP3化.bat"
            source='@echo off\nrem = r"""\nexit /b\n"""\nimport re,sys\nNUMBER = r"(?:[0-9]{8}|[0-9]{5})"\ndef project_profile(p): return re.fullmatch(NUMBER,p)\ndef project_bytes(*args): pass\nif __name__=="__main__":\n    assert sys.argv[1]=="2701" and project_profile(sys.argv[1])\n    print(__file__)\n'
            bat.write_text(source,encoding="utf-8")
            ns=c.load_base(bat)
            for code in ("2701","27001","20270101"):
                self.assertTrue(ns["project_profile"](code))
            self.assertFalse(ns["project_profile"]("270"))
            self.assertFalse(ns["project_profile"]("27'00"))
            output=subprocess.check_output([sys.executable,str(Path(c.__file__).absolute()),"--run-legacy",str(bat),"2701"],encoding="utf-8")
            self.assertIn(str(bat),output)
            self.assertEqual(bat.read_text(encoding="utf-8"),source)
            self.assertEqual(c.series_compat(c.series_compat(source)),c.series_compat(source))

    def test_numbered_wav_guard_and_legacy_number_assignment(self):
        import re
        for literal in (r'NUMBER = r"[0-9]{5}"',r"NUMBER = r'\d{5,8}'",r'NUMBER = r"(?:[0-9]{8}|[0-9]{5})"'):
            ns={};exec(c.series_compat(literal),ns)
            for code in ("2708","27008","20270108"):
                self.assertTrue(re.fullmatch(ns["NUMBER"],code))
            for code in ("270","270008","27'08"):
                self.assertFalse(re.fullmatch(ns["NUMBER"],code))
        source="import re\ndef profile(path):\n    return None\n"
        patched=c.numbered_wav_guard(source)
        self.assertEqual(c.numbered_wav_guard(patched),patched)
        ns={};exec(patched,ns)
        with self.assertRaisesRegex(ValueError,"タグなし変換を禁止"):
            ns["profile"](Path("2708 Dark Gothic TANGO (9).wav"))
        self.assertIsNone(ns["profile"](Path("ordinary.wav")))
        self.assertIsNone(ns["profile"](Path("2708 Dark Gothic TANGO (9).mp3")))

    def test_batch_source_encodings(self):
        source='@echo off\nrem = r"""\nexit /b\n"""\n# 日本語\ndef project_profile(p): return p\ndef project_bytes(*args): pass\n'
        with tempfile.TemporaryDirectory() as tmp:
            bat=Path(tmp)/"MP3化.bat"
            for encoding in ("utf-8-sig","cp932","utf-16"):
                original=source.replace("\n","\r\n").encode(encoding)
                bat.write_bytes(original)
                self.assertEqual(c.read_batch_source(bat),source)
                self.assertEqual(c.load_base(bat)["project_profile"]("2703"),"2703")
                self.assertEqual(bat.read_bytes(),original)

class EmbeddedTags(unittest.TestCase):
    def test_boundary_keeps_grouping_and_new_tags(self):
        source = r"""
import re
def profile(genre):
    title = " ".join(["FOUR SEASONS", "[2702]", "01"] + ([genre] if genre else []))
    return dict(TALB="FOUR SEASONS",TPE2="[2702]",TCOM="春夏秋冬",TPE1="春夏秋冬 BAND [春]",TRCK="01",TIT2=title,TCON=genre)
def frame(key, data, version):
    return key.encode("ascii") + bytes(6) + data
def make_text(value, ascii_only=False):
    return b'\x03' + value.encode('utf-8')
def decode_text(data, enc):
    return data.decode(('latin1','utf-16','utf-16be','utf-8')[enc]).rstrip('\0')
def take_string(data, enc):
    first, value = data.split(b'\0',1)
    return decode_text(first,enc), value
def split_id3(tag):
    return 4, [(raw[:4].decode("ascii"),raw) for raw in tag]
def update_tag(old, fields, source, output, item=None):
    version, original = split_id3(old)
    kept = []
    for key, raw in original:
        if key in fields or key == "APIC":
            continue
        kept.append(raw)
    new = [frame(k, make_text(v, k == 'TRCK'), version) for k, v in fields.items()]
    return new + kept
def verify_id3(tag, fields, picture):
    _, frames = split_id3(tag)
    seen = {key:decode_text(raw[11:],raw[10]) for key,raw in frames if key in fields}
    covers = []
    if seen != fields or covers != ([] if picture is None else [picture]):
        raise ValueError("bad tag")
def trailing_tags(tag, fields, picture):
    entries = dict(fields)
    items = []
    for key, value in entries.items():
        items.append((key,value))
    return dict(items)
"""
        ns={}
        patched=c.tag_compat(source)
        self.assertEqual(c.tag_compat(patched),patched)
        exec(patched,ns)
        other=ns["frame"]("TXXX",b"\0OTHER\0keep",4)
        obsolete=ns["frame"]("TXXX",b"\0number\0[2700]",4)
        for i,season in enumerate(("SPRING","SUMMER","AUTUMN","WINTER"),1):
            f=ns["profile"](f"0{i}-{season}")
            self.assertEqual(f["TIT2"],f"FOUR SEASONS [2702] 01 {i}-{season}")
            expected=dict(f,TALB="FOUR SEASONS",TPE2="春夏秋冬",TCON=f"{i}-{season}")
            tag=ns["update_tag"]([other,obsolete],f,None,None)
            self.assertEqual(ns["_launcher_embedded_fields"](f),expected)
            ns["verify_id3"](tag,f,None)
            self.assertIn(other,tag)
            self.assertNotIn(obsolete,tag)
            self.assertEqual([n for n in map(ns["_launcher_number_frame"],tag) if n is not None],["[2702]"])
            self.assertEqual(ns["trailing_tags"](tag,f,None),dict(expected,NUMBER="[2702]"))
            with self.assertRaises(ValueError):
                ns["verify_id3"]([raw for raw in tag if ns["_launcher_number_frame"](raw) is None],f,None)
            self.assertEqual(f["TPE2"],"[2702]")
            self.assertEqual(f["TALB"],"FOUR SEASONS")
            self.assertEqual(f["TCON"],f"0{i}-{season}")
        for code in ("2702","27002","20270102"):
            f=dict(TALB="Lo-Fi JAZZ",TPE2=f"[{code}]",TCOM="春夏秋冬",TIT2=f"Lo-Fi JAZZ [{code}] 01",TRCK="01",COMM="⚠️")
            tag=ns["update_tag"]([],f,None,None)
            ns["verify_id3"](tag,f,None)
            self.assertEqual(ns["trailing_tags"](tag,f,None),dict(f,TPE2="春夏秋冬",NUMBER=f"[{code}]"))

class CinemaExistingMovie(unittest.TestCase):
    def test_preserves_video_and_reuses_project(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            track=root/"Track [01].mp3"
            track.write_bytes(b"input")
            output=root/("[MOVIE] "+track.stem+".mp4")
            output.write_bytes(b"existing movie")
            image=root/"image.jpg"
            image.write_bytes(b"test image")
            work=root/"projects"
            ns={"WORK_DIR":work,"MEDIA_DIR":root,"timing":lambda _: (0,0,1), "probe":lambda _: {"streams":[{"codec_type":"video","width":2560,"height":1440}]}, "project_bytes":project_bytes,"ensure_same":lambda *_:None,"audio_effects":audio_effects}
            with patch.object(c,"background",return_value=image):
                project=c.generate(ns,track)
                self.assertTrue(project.is_file())
                self.assertEqual(output.read_bytes(),b"existing movie")
                original=project.read_bytes()
                self.assertEqual(c.generate(ns,track),project)
                self.assertEqual(project.read_bytes(),original)
                self.assertEqual(output.read_bytes(),b"existing movie")
                project.write_bytes(b"custom edited/unrecognized")
                with self.assertRaises(ValueError): c.generate(ns,track)
                self.assertEqual(project.read_bytes(),b"custom edited/unrecognized")
                self.assertEqual(output.read_bytes(),b"existing movie")

class ArtworkTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.addCleanup(self.tmp.cleanup)
        self.root=Path(self.tmp.name)
        self.work=self.root/"work"
        def probe(p):
            w,h=map(int,p.read_text().split(":"))
            return {"streams":[{"codec_type":"video","width":w,"height":h}]}
        self.ns={"WORK_DIR":self.work,"MEDIA_DIR":self.root,
                 "probe":probe,"check_picture":lambda data: None,
                 "project_profile":lambda p:{"TALB":"FOUR SEASONS","TCON":"01-SPRING"} if p.name.startswith("Spring") else {"TALB":"Dark Tango"},
                 "SCENE_NUMBERS":{},"theme_image":lambda key:c.registered_image(self.ns,self.work/"動画テーマ",key)}
    def image(self,folder,name,size):
        p=self.root/folder/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(size);return p
    def test_separate_registries_and_updates(self):
        portrait=self.image("portrait","Dark Tango.png","800:1200")
        wide=self.image("wide","Dark Tango.png","1600:900")
        track=self.root/"Dark Tango [12345] 01.mp3";track.touch()
        a,=c.update_artwork(self.ns,"portrait",[portrait])
        b,=c.update_artwork(self.ns,"wide",[wide])
        self.assertNotEqual(a,b)
        self.assertEqual(c.background(self.ns,track),b)
        portrait.write_text("900:1600");c.update_artwork(self.ns,"portrait",[portrait])
        self.assertEqual(a.read_text(),"900:1600");self.assertEqual(b.read_text(),"1600:900")
        wide.write_text("2100:900");c.update_artwork(self.ns,"wide",[wide])
        self.assertEqual(b.read_text(),"2100:900");self.assertEqual(a.read_text(),"900:1600")
        with self.assertRaises(ValueError):c.update_artwork(self.ns,"wide",[portrait])
        with self.assertRaises(ValueError):c.update_artwork(self.ns,"portrait",[wide])
        self.assertEqual(a.read_text(),"900:1600");self.assertEqual(b.read_text(),"2100:900")
    def test_batch_validation_and_legacy_migration(self):
        old=self.image("work/動画テーマ","Dark Tango.png","1600:900")
        portrait=self.image("new","Dark Tango.png","600:900")
        other=self.image("new","Other.png","1600:900")
        with self.assertRaises(ValueError):c.update_artwork(self.ns,"portrait",[portrait,other])
        self.assertEqual(old.read_text(),"1600:900")
        c.update_artwork(self.ns,"portrait",[portrait])
        self.assertEqual(old.read_text(),"600:900")
        track=self.root/"Dark Tango [12345] 01.mp3";track.touch()
        self.assertEqual(c.background(self.ns,track).read_text(),"1600:900")
    def test_seasons_and_mp3_theme(self):
        track=self.root/"Spring [12345] 01.mp3";track.touch()
        portrait=self.image("new","arbitrary.png","600:900")
        a,=c.update_artwork(self.ns,"portrait",[portrait,track])
        self.assertEqual(a,self.root/"SPRING.png")
        wide=self.image("new","FOUR SEASONS SPRING.png","1600:900")
        b,=c.update_artwork(self.ns,"wide",[wide])
        self.assertEqual(b.name,"SPRING.png");self.assertEqual(c.background(self.ns,track),b)
    def test_legacy_bat_without_new_helpers(self):
        del self.ns["theme_image"]
        pic=self.image("new","Chant with JK.png","1600:900")
        wide,=c.update_artwork(self.ns,"wide",[pic])
        self.assertEqual(wide,self.work/"Cinema背景テーマ"/"Chant with JK.png")
        self.ns["project_profile"]=lambda p:{"TALB":"Chant with JK"}
        track=self.root/"Chant with JK [27001] 01.mp3";track.touch()
        self.assertEqual(c.background(self.ns,track),wide)
        portrait=self.image("p","Chant with JK [27001] 01.png","900:1600")
        target,=c.update_artwork(self.ns,"portrait",[portrait])
        self.assertEqual(target,self.root/"Chant with JK.png")
        self.assertEqual(target.read_text(),"900:1600")
        self.assertEqual(wide.read_text(),"1600:900")
        self.assertEqual(c.artwork_key(self.ns," Ｃｈａｎｔ  with JK［２７００１］ ０１ "),"Chant with JK")
    def test_legacy_fallback_without_theme_image(self):
        del self.ns["theme_image"]
        old=self.image("","Dark Tango.png","1600:900")
        track=self.root/"Dark Tango [27001] 01.mp3";track.touch()
        self.assertEqual(c.background(self.ns,track),old)
    def test_missing_image_helpers(self):
        del self.ns["check_picture"];del self.ns["probe"]
        with patch.object(c.subprocess,"check_output",return_value=b'{"streams":[{"codec_type":"video","width":1600,"height":900}]}'):
            self.assertEqual(c.image_dimensions(self.ns,self.root/"image.png"),(1600,900))
        with patch.object(c.subprocess,"run") as run:
            run.return_value.stdout=b"abc"
            c.check_image(self.ns,b"\x89PNG\r\n\x1a\n")
            run.assert_called_once()
        with self.assertRaises(ValueError):c.check_image(self.ns,b"not an image")

    def legacy_project(self,track,old,scale=120):
        self.work.mkdir(exist_ok=True)
        project=self.work/("[MOVIE] "+track.stem+".aup2")
        output=self.root/(project.stem+".mp4")
        output.write_bytes(b"existing video")
        ns=dict(self.ns,audio_effects=audio_effects)
        rows,end=c.timelines(ns,track,old,4,scale)
        raw=project_bytes(project,output,"背景動画用",rows,end)
        raw=raw.replace(b"video.width=2292",b"video.width=2560").replace(b"video.height=3440",b"video.height=1440")
        project.write_bytes(b"\xef\xbb\xbf"+raw)
        return project,output

    def test_wide_update_repairs_existing_projects_only_for_matching_theme(self):
        old=self.image("","Dark Tango.png","800:1200")
        track=self.root/"Dark Tango [27001] 01.mp3";track.touch()
        project,output=self.legacy_project(track,old)
        other=self.root/"Spring [27001] 01.mp3";other.touch()
        unrelated,_=self.legacy_project(other,old)
        before=project.read_bytes();untouched=unrelated.read_bytes()
        wide=self.image("new","Dark Tango.png","1600:900")
        target,=c.update_artwork(self.ns,"wide",[wide])
        expected=before.replace(str(old).encode(),str(target).encode()).replace("拡大率=120.000".encode(),"拡大率=160.000".encode())
        self.assertEqual(project.read_bytes(),expected)
        self.assertEqual(unrelated.read_bytes(),untouched)
        self.assertEqual(output.read_bytes(),b"existing video")
        self.assertEqual(old.read_text(),"800:1200")
        backups=list(self.work.glob("*.backup"))
        self.assertEqual(len(backups),1);self.assertEqual(backups[0].read_bytes(),before)
        self.assertEqual(c.generate(self.ns,track),project)
        self.assertEqual(len(list(self.work.glob("*.backup"))),1)
        wide.write_text("3200:1800")
        c.update_artwork(self.ns,"wide",[wide])
        self.assertEqual(project.read_bytes(),expected.replace("拡大率=160.000".encode(),"拡大率=80.000".encode()))

    def test_existing_project_repaired_when_reopened_after_previous_registration(self):
        old=self.image("","Dark Tango.png","800:1200")
        wide=self.image("work/Cinema背景テーマ","Dark Tango.png","1600:900")
        track=self.root/"Dark Tango [27001] 01.mp3";track.touch()
        project,output=self.legacy_project(track,old)
        original=project.read_bytes()
        self.assertEqual(c.generate(self.ns,track),project)
        self.assertIn(str(wide).encode(),project.read_bytes())
        self.assertNotIn(str(old).encode(),project.read_bytes())
        self.assertEqual(output.read_bytes(),b"existing video")
        self.assertEqual(next(self.work.glob("*.backup")).read_bytes(),original)

    def test_ambiguous_image_refuses_to_modify(self):
        old=self.image("","Dark Tango.png","800:1200")
        track=self.root/"Dark Tango [27001] 01.mp3";track.touch()
        project,output=self.legacy_project(track,old)
        original=project.read_bytes()+("[9]\r\nlayer=0\r\nframe=0,5\r\n[9.0]\r\neffect.name=画像ファイル\r\nファイル="+str(old)+"\r\n").encode()
        project.write_bytes(original)
        wide=self.image("new","Dark Tango.png","1600:900")
        with self.assertRaises(ValueError):c.update_artwork(self.ns,"wide",[wide])
        self.assertEqual(project.read_bytes(),original)
        self.assertEqual(output.read_bytes(),b"existing video")

    def test_reject_portrait_background(self):
        self.image("work/動画テーマ","Dark Tango.png","600:900")
        track=self.root/"Dark Tango [12345] 01.mp3";track.touch()
        with self.assertRaises(ValueError):c.background(self.ns,track)

class SeasonFirstCompatibility(unittest.TestCase):
    def test_season_first_legacy_project_adapter(self):
        ns={"Path":Path,"re":__import__("re")}
        source="def project_profile(path):\n    return path.stem\n"
        exec(c.compatible_source(source),ns)
        for code in ("2601","27002","20270008"):
            new=Path(f"FOUR SEASONS [{code}] 3-AUTUMN 01.mp3")
            self.assertEqual(ns["project_profile"](new),f"FOUR SEASONS [{code}] 01 3-AUTUMN")
            self.assertEqual(c.normalize_theme(new.stem),"FOUR SEASONS 3-AUTUMN")

if __name__=="__main__":unittest.main()
