import hashlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile
import agent
import edge_host

def archive(title,variant):
    buf=io.BytesIO()
    with zipfile.ZipFile(buf,"w") as z:
        z.writestr("Info.dat",json.dumps({"_songName":title}))
        z.writestr("ExpertPlus.dat",str(variant))
        z.writestr("cover.jpg","cover")
        z.writestr("song.ogg","audio")
    return buf.getvalue()

class EdgeHostTests(unittest.TestCase):
    def test_native_protocol(self):
        buf=io.BytesIO()
        edge_host.write_message(buf,{"id":3,"result":"日本語"})
        buf.seek(0)
        self.assertEqual(edge_host.read_message(buf),{"id":3,"result":"日本語"})
        self.assertIsNone(edge_host.read_message(buf))
    def test_full_eight_with_restart_and_existing_archive(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);queue=root/"queue";queue.mkdir();out=root/"out";out.mkdir()
            local=root/"local";local.mkdir()
            job=queue/"job-1";job.mkdir();(job/"ready").write_text("BATLauncher/2")
            sources=job/"sources"/"000001";sources.mkdir(parents=True);(sources/"sample.mp3").write_bytes(b"audio")
            for n in range(1,9):(job/f"{n:06d}").mkdir()
            old=archive("sample",-1);(out/"sample.zip").write_bytes(old)
            tabs=list(range(10,18))
            cfg={"download_dir":str(out)}
            with patch.object(agent,"LOCAL",local):
                h=edge_host.Host(cfg,queue,out)
                self.assertNotIn("batch",h.poll(tabs[:7]))
                b=h.poll(tabs)["batch"]
                for n,t in enumerate(tabs):
                    data=archive("sample",n)
                    h.state({"job":job.name,"group":1,"tab":t,"phase":"submitted","title":"sample"})
                    h.state({"job":job.name,"group":1,"tab":t,"phase":"complete","name":"sample.zip","sha":hashlib.sha256(data).hexdigest()})
                    if n!=7:(out/f"sample ({n+1}).zip").write_bytes(data)
                self.assertIn("batch",h.poll(tabs))
                self.assertFalse(any(out.glob("*/Info.dat")))
                # A host restart retains exact tab IDs, baseline and slot states.
                h=edge_host.Host(cfg,queue,out);h.poll(tabs)
                h.state({"job":job.name,"group":1,"tab":tabs[0],"phase":"lost"})
                self.assertEqual(h.batch["slots"][0]["phase"],"complete")
                data=archive("sample",7)
                import base64
                h.recover({"job":job.name,"group":1,"tab":tabs[-1],"base64":base64.b64encode(data).decode()})
                self.assertIn("32",h.poll(tabs)["status"])
                self.assertEqual(len(list(out.glob("*/Info.dat"))),8)
                self.assertEqual(len(list(out.glob("*.zip"))),9)
                self.assertEqual((out/"sample.zip").read_bytes(),old)
                self.assertTrue(all((job/f"{n:06d}"/agent.TERMINAL).read_text().startswith("OK") for n in range(1,9)))
    def test_new_tab_ids_resume_only_unverified_and_stop_without_tabs(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);queue=root/"queue";queue.mkdir();out=root/"out";out.mkdir()
            local=root/"local";local.mkdir()
            job=queue/"job-1";job.mkdir();(job/"ready").write_text("BATLauncher/2")
            sources=job/"sources"/"000001";sources.mkdir(parents=True);(sources/"sample.mp3").write_bytes(b"audio")
            for n in range(1,9):(job/f"{n:06d}").mkdir()
            old=archive("sample",-1);(out/"sample.zip").write_bytes(old)
            tabs=list(range(10,18));new=list(range(30,38))
            cfg={"download_dir":str(out)}
            with patch.object(agent,"LOCAL",local):
                h=edge_host.Host(cfg,queue,out);h.poll(tabs)
                for n,t in enumerate(tabs[:3]):
                    data=archive("sample",n)
                    h.state({"job":job.name,"group":1,"tab":t,"phase":"submitted","title":"sample"})
                    if n<2:
                        h.state({"job":job.name,"group":1,"tab":t,"phase":"complete","name":"sample.zip","sha":hashlib.sha256(data).hexdigest()})
                    if n==0:(out/"sample (1).zip").write_bytes(data)
                # Browser restarts with entirely different IDs and temporarily missing tabs.
                h=edge_host.Host(cfg,queue,out)
                self.assertNotIn("batch",h.poll(new[:3]))
                b=h.poll(new)["batch"]
                self.assertEqual([s["tab"] for s in b["slots"]],new)
                self.assertEqual(b["slots"][0]["phase"],"complete")
                self.assertTrue(all(s["phase"]=="new" and s["fresh"] for s in b["slots"][1:]))
                self.assertEqual(h.poll(new)["batch"]["slots"][0]["phase"],"complete")
                # Retry remaining slots, then verify all distinct ZIPs and extracted results.
                for n,t in enumerate(new[1:],1):
                    data=archive("sample",n)
                    h.state({"job":job.name,"group":1,"tab":t,"phase":"submitted","title":"sample"})
                    h.state({"job":job.name,"group":1,"tab":t,"phase":"complete","name":"sample.zip","sha":hashlib.sha256(data).hexdigest()})
                    (out/f"sample ({n+1}).zip").write_bytes(data)
                self.assertIn("32",h.poll(new)["status"])
                self.assertEqual(len(list(out.glob("*/Info.dat"))),8)
                self.assertEqual((out/"sample.zip").read_bytes(),old)
                # Cancel a queued successor while no browser tabs exist.
                job2=queue/"job-2";job2.mkdir();(job2/"ready").write_text("BATLauncher/2")
                for n in range(1,9):(job2/f"{n:06d}").mkdir()
                (job2/"cancel").touch()
                h.poll([])
                self.assertTrue(all((job2/f"{n:06d}"/agent.TERMINAL).read_text().startswith("CANCELED") for n in range(1,9)))

if __name__=="__main__":unittest.main()
