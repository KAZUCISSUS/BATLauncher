import json, pathlib, shutil, struct, subprocess, sys, tempfile, unittest, wave, zlib
import WavMp3 as wav
class WavTests(unittest.TestCase):
    def test_profiles(self):
        for code in ('2708','27008','20270008'):
            f=wav.profile(pathlib.Path(code+' Dark Gothic TANGO (9).wav'))
            self.assertEqual(f['TIT2'],f'Dark Gothic TANGO [{code}] 10')
            self.assertEqual(wav._launcher_number(f),f'[{code}]')
            self.assertEqual(wav._launcher_embedded_fields(f)['TPE2'],'春夏秋冬')
        f=wav.profile(pathlib.Path('2702 SPRING.wav'))
        self.assertEqual(f['TIT2'],'FOUR SEASONS [2702] 01 1-SPRING')
    @unittest.skipUnless(shutil.which('ffmpeg') and shutil.which('ffprobe'),'FFmpeg required')
    def test_native_conversion_and_missing_cover(self):
        with tempfile.TemporaryDirectory() as temp:
            p=pathlib.Path(temp)
            src=p/'2708 Dark Gothic TANGO (9).wav'
            with wave.open(str(src),'wb') as f:
                f.setparams((2,2,44100,0,'NONE','not compressed'))
                f.writeframes(bytes(44100*4))
            manifest=p/'request.json'
            manifest.write_text(json.dumps(dict(inputs=[str(src)],stop=str(p/'stop'),media=temp)))
            command=[sys.executable,'-X','utf8',str(pathlib.Path(wav.__file__).resolve()),str(manifest)]
            out=p/'Dark Gothic TANGO [2708] 10.mp3'
            fail=subprocess.run(command,capture_output=True)
            self.assertNotEqual(fail.returncode,0)
            self.assertFalse(out.exists())
            self.assertTrue(src.exists())
            def chunk(kind,data):
                return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data))
            png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',2,2,8,2,0,0,0))+chunk(b'IDAT',zlib.compress((b'\0'+b'\xff\0\0'*2)*2))+chunk(b'IEND',b'')
            src.with_suffix('.png').write_bytes(png)
            done=subprocess.run(command,capture_output=True)
            self.assertEqual(done.returncode,0,done.stdout.decode('utf8','replace')+done.stderr.decode('utf8','replace'))
            self.assertTrue(src.exists())
            with out.open('rb') as f:
                tag=wav.take_encoder_tag(f)
            wav.verify_id3(tag,wav.profile(src),png)
            self.assertEqual(wav.get_audio_info(out)['bitrate'],'320000')
            before=out.read_bytes()
            self.assertEqual(subprocess.run(command,capture_output=True).returncode,0)
            self.assertEqual(out.read_bytes(),before)
if __name__=='__main__': unittest.main()
