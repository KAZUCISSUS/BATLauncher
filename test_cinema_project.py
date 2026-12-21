import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import CinemaProject as c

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
            def project_bytes(project, output, title, rows, end):
                return ("video.width=100\nvideo.height=100\noutput.file="+str(output)+"\nファイル="+str(track)+"\n").encode()
            ns={"WORK_DIR":work,"MEDIA_DIR":root,"timing":lambda _: (0,0,1), "probe":lambda _: {"streams":[{"codec_type":"video","width":2560,"height":1440}]}, "project_bytes":project_bytes,"ensure_same":lambda *_:None}
            with patch.object(c,"background",return_value=image),patch.object(c,"timelines",return_value=([],0)):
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

    def test_reject_portrait_background(self):
        self.image("work/動画テーマ","Dark Tango.png","600:900")
        track=self.root/"Dark Tango [12345] 01.mp3";track.touch()
        with self.assertRaises(ValueError):c.background(self.ns,track)

if __name__=="__main__":unittest.main()
