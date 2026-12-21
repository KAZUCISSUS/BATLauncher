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

if __name__=="__main__":unittest.main()
