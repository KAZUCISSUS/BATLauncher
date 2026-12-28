import math, json, pathlib, shutil, struct, subprocess, sys, tempfile, unittest, wave, zlib, os
from unittest.mock import patch
import WavMp3 as wav
class WavTests(unittest.TestCase):
    def test_media_handles_and_actionable_error(self):
        with patch.object(wav.subprocess, "run", return_value=subprocess.CompletedProcess([],0,b"ok",b"")) as mock:
            self.assertEqual(wav.media_run("音声情報取得",["ffprobe"]).stdout,b"ok")
            self.assertEqual(mock.call_args.kwargs["stdin"],subprocess.DEVNULL)
            self.assertEqual(mock.call_args.kwargs["stderr"],subprocess.PIPE)
            self.assertEqual(mock.call_args.kwargs["stdout"],subprocess.PIPE)
            wav.media_run("画像",["ffmpeg"],input=b"data")
            self.assertNotIn("stdin",mock.call_args.kwargs)
            self.assertEqual(mock.call_args.kwargs["input"],b"data")
        err=OSError("invalid handle");err.winerror=6
        with patch.object(wav.subprocess,"run",side_effect=err):
            with self.assertRaises(wav.ConversionIssue) as cm:
                wav.media_run("音声情報取得",["ffprobe"])
        line=wav.error_line("fixture.wav",cm.exception,"unknown")
        for text in ("工程: 音声情報取得","ffprobe","WinError 6","対処: Launcher","fixture.wav","元WAV保持"):
            self.assertIn(text,line)
        with patch.object(wav.subprocess,"run",return_value=subprocess.CompletedProcess([],1,b"",b"Unknown encoder libmp3lame")):
            with self.assertRaises(wav.ConversionIssue) as cm:
                wav.media_run("MP3変換",["ffmpeg"])
        line=wav.error_line("fixture.wav",cm.exception,"unknown")
        self.assertIn("終了コード 1",line);self.assertIn("Unknown encoder",line);self.assertIn("libmp3lameとloudnorm対応",line)
    @unittest.skipUnless(os.name=="nt","Windows invalid standard handle regression")
    def test_windows_invalid_parent_stdin(self):
        # Replicate GUI launches with invalid STD_INPUT_HANDLE.
        script = """
import ctypes,sys,subprocess
from pathlib import Path
sys.path.insert(0,sys.argv[1])
import WavMp3 as wav
kernel=ctypes.WinDLL("kernel32",use_last_error=True)
kernel.SetStdHandle.argtypes=[ctypes.c_ulong,ctypes.c_void_p]
kernel.SetStdHandle.restype=ctypes.c_int
assert kernel.SetStdHandle(0xfffffff6,ctypes.c_void_p(-1))
r=wav.media_run("test",[sys.executable,"-c","print('explicit handles ok')"])
assert r.stdout.strip()==b"explicit handles ok"
"""
        result=subprocess.run([sys.executable,"-c",script,str(pathlib.Path(wav.__file__).parent)],capture_output=True)
        self.assertEqual(result.returncode,0,result.stderr.decode("utf-8","replace"))
    def test_profiles(self):
        for code in ('2708','27008','20270008'):
            f=wav.profile(pathlib.Path(code+' Dark Gothic TANGO (9).wav'))
            self.assertEqual(f['TIT2'],f'Dark Gothic TANGO [{code}] 10')
            self.assertEqual(wav._launcher_number(f),f'[{code}]')
            self.assertEqual(wav._launcher_embedded_fields(f)['TPE2'],'春夏秋冬')
        with self.assertRaises(ValueError): wav.profile(pathlib.Path("2026_09_11 夏 (9).wav"))
        f=wav.profile(pathlib.Path('2702 SPRING.wav'))
        self.assertEqual(f['TIT2'],'FOUR SEASONS [2702] 1-SPRING 01')
    def test_season_tags(self):
        for i, (season, (ja, _)) in enumerate(wav.SEASONS.items(), 1):
            for code, year in [('2601','2026'),('27002','2027'),('20270008','2027')]:
                expected=f'FOUR SEASONS [{code}] {i}-{season} 10'
                f=wav.profile(pathlib.Path(f'{code} {season} (9).wav'))
                self.assertEqual(f['TIT2'],expected)
                self.assertEqual(wav.profile(pathlib.Path(expected+'.mp3')),f)
                self.assertEqual(wav.profile(pathlib.Path(f'FOUR SEASONS [{code}] 10 {i}-{season}.mp3')),f)
                embedded=wav._launcher_embedded_fields(f)
                self.assertEqual(embedded['TALB'],f'FOUR SEASONS {year} <{season}>')
                self.assertEqual(embedded['TCON'],f'{i}-{season}')
                self.assertEqual(embedded['TPE1'],f'春夏秋冬 BAND [{ja}]')
                self.assertEqual(embedded['TRCK'],'10')
                self.assertEqual(wav._launcher_custom_fields(f),{'NUMBER':f'[{code}]','ALBUM_KZ':'FOUR SEASONS'})
        with tempfile.TemporaryDirectory() as tmp:
            src=pathlib.Path(tmp)/'2601 AUTUMN.wav'
            def chunk(kind,data):
                return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data))
            picture=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',2,2,8,2,0,0,0))+chunk(b'IDAT',zlib.compress((b'\0'+b'\xff\0\0'*2)*2))+chunk(b'IEND',b'')
            src.with_suffix('.png').write_bytes(picture)
            f=wav.profile(src)
            tag,cover=wav.update_tag(b"",f,src,src.with_suffix('.mp3'))
            wav.verify_id3(tag,f,picture)
            custom=dict(v for v in (wav._launcher_custom_frame(raw) for _,raw in wav.split_id3(tag)[1]) if v)
            self.assertEqual(custom['ALBUM_KZ'],'FOUR SEASONS')
            tail=wav.trailing_tags(tag,f,cover)
            self.assertIn(b'ALBUM_KZ\0FOUR SEASONS',tail)
            self.assertIn(b'ALBUM\0FOUR SEASONS 2026 <AUTUMN>',tail)
        f=wav.profile(pathlib.Path('2709 Dark Gothic TANGO.wav'))
        self.assertEqual(wav._launcher_embedded_fields(f)['TALB'],'Dark Gothic TANGO')
        self.assertEqual(wav._launcher_custom_fields(f),{'NUMBER':'[2709]'})
    @unittest.skipUnless(shutil.which('node') and shutil.which('ffmpeg') and shutil.which('ffprobe'),'Node and FFmpeg required')
    def test_recorder_binding(self):
        with tempfile.TemporaryDirectory() as temp:
            p=pathlib.Path(temp)
            cover=p/'cover.jpg'
            subprocess.run(['ffmpeg','-v','error','-f','lavfi','-i','color=c=red:s=32x32','-frames:v','1','-threads','1',str(cover)],check=True)
            title='2708 Dark Gothic TANGO'
            src=p/(title+' (9).wav')
            # Deliberately different file suffix and recorded playlist position.
            js="""const fs=require('fs'),w=require(process.argv[1]);const rate=48000,N=rate*4,pcm=new Int16Array(N*2);
for(let i=0;i<N;i++)pcm[2*i]=pcm[2*i+1]=Math.round(1800*Math.sin(i*2*Math.PI*440/rate));
const meta={id:'00000000-0000-4000-8000-000000000001',title:'2708 Dark Gothic TANGO',playlist:'',position:2,duration:8.63};
const parts=w.wavParts([new Uint8Array(pcm.buffer)],rate,meta,fs.readFileSync(process.argv[2]));
fs.writeFileSync(process.argv[3],Buffer.concat(parts.map(x=>Buffer.from(x))));
try{w.wavParts([new Uint8Array(15)],rate,meta,fs.readFileSync(process.argv[2]));process.exit(2)}catch(e){}
"""
            subprocess.run(['node','-e',js,str(pathlib.Path(wav.__file__).parent/'SunoRecorder'/'payload.js'),str(cover),str(src)],check=True)
            binding=wav.recording_binding(src)
            self.assertEqual(binding['position'],2)
            self.assertEqual(binding['duration'],4.0)
            self.assertEqual(binding['sourceDuration'],8.63)
            self.assertEqual(wav.profile(src)['TIT2'],'Dark Gothic TANGO [2708] 02')
            self.assertEqual(wav.verified_front(wav.read_id3(src)),cover.read_bytes())
            # Conflicting legacy material should not participate in direct ID binding.
            (p/'SunoOrder_2708 Dark Gothic TANGO_bad.json').write_text('{}')
            manifest=p/'request.json';manifest.write_text(json.dumps(dict(inputs=[str(src)],stop=str(p/'stop'),media=temp)))
            cmd=[sys.executable,'-X','utf8',str(pathlib.Path(wav.__file__).resolve()),str(manifest)]
            run=subprocess.run(cmd,capture_output=True)
            self.assertEqual(run.returncode,0,run.stdout.decode('utf8','replace')+run.stderr.decode('utf8','replace'))
            out=p/'Dark Gothic TANGO [2708] 02.mp3'
            with out.open('rb') as stream: tag=wav.take_encoder_tag(stream)
            self.assertEqual(wav.verified_front(tag),cover.read_bytes())
            self.assertEqual([raw[10:] for k,raw in wav.split_id3(tag)[1] if k=='WOAF'],[b'https://suno.com/song/00000000-0000-4000-8000-000000000001'])
            # Corrupt the RIFF PCM length, retaining its ID3; do not accept forged sizes.
            b=bytearray(src.read_bytes());b[40:44]=struct.pack('<I',4);bad=p/'bad.wav';bad.write_bytes(b)
            with self.assertRaises(Exception):wav.recording_binding(bad)
    @unittest.skipUnless(shutil.which('ffmpeg') and shutil.which('ffprobe'),'FFmpeg required')
    def test_native_conversion_and_missing_cover(self):
        with tempfile.TemporaryDirectory() as temp:
            p=pathlib.Path(temp)
            src=p/'2708 Dark Gothic TANGO (9).wav'
            with wave.open(str(src),'wb') as f:
                f.setparams((2,2,44100,0,'NONE','not compressed'))
                f.writeframes(b"".join(struct.pack("<hh", v, v) for v in (int(1200*math.sin(2*math.pi*440*i/44100)) for i in range(44100*4))))
            manifest=p/'request.json'
            manifest.write_text(json.dumps(dict(inputs=[str(src)],stop=str(p/'stop'),media=temp)))
            command=[sys.executable,'-X','utf8',str(pathlib.Path(wav.__file__).resolve()),str(manifest)]
            out=p/'Dark Gothic TANGO [2708] 10.mp3'
            fail=subprocess.run(command,capture_output=True)
            self.assertNotEqual(fail.returncode,0)
            diagnostic=fail.stdout.decode("utf-8","replace")
            self.assertIn("工程:",diagnostic);self.assertIn("対処:",diagnostic);self.assertIn("ジャケット",diagnostic)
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
            self.assertLessEqual(abs(float(wav.normalize_measure(out)['input_i'])+13),1.0)
            before=out.read_bytes()
            self.assertEqual(subprocess.run(command,capture_output=True).returncode,0)
            self.assertEqual(out.read_bytes(),before)
            generic=p/'untagged.wav'
            shutil.copyfile(src,generic)
            manifest.write_text(json.dumps(dict(inputs=[str(generic)],stop=str(p/'stop'),media=temp)))
            self.assertNotEqual(subprocess.run(command,capture_output=True).returncode,0)
            self.assertFalse(generic.with_suffix('.mp3').exists())
            generic.with_suffix('.png').write_bytes(png)
            done=subprocess.run(command,capture_output=True)
            self.assertEqual(done.returncode,0,done.stdout.decode('utf8','replace'))
            with generic.with_suffix('.mp3').open('rb') as f:
                self.assertEqual(wav.verified_front(wav.take_encoder_tag(f)),png)
if __name__=='__main__': unittest.main()
