"""Windows native executable binary pipe integration (no registry changes)."""
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile

def main():
    exe=Path(sys.argv[1]).resolve()
    here=Path(__file__).resolve().parent
    with tempfile.TemporaryDirectory() as td:
        root=Path(td);local=root/"BATLauncher"/"BMAX";edge=local/"edge";edge.mkdir(parents=True)
        subprocess.run([sys.executable,"-m","venv","--without-pip",str(local/"venv")],check=True)
        for f in ("agent.py","edge_host.py","version.txt"):
            shutil.copyfile(here/f,edge/f)
        q=root/"queue";q.mkdir();o=root/"output";o.mkdir()
        (local/"config.json").write_text(json.dumps({"queue":str(q),"output":str(o),"slots":8,"timeout_seconds":1800}))
        env=dict(os.environ,LOCALAPPDATA=str(root))
        data=json.dumps({"id":1,"op":"poll","tabs":[]}).encode()
        proc=subprocess.Popen([str(exe),"chrome-extension://gbmgkcnijgpgildmpbfmicgddnifaffn/"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,env=env)
        # Read a reply while keeping the input pipe open, as Edge does.
        import concurrent.futures
        try:
            proc.stdin.write(struct.pack("<I",len(data))+data);proc.stdin.flush()
            with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
                def receive():
                    n=struct.unpack("<I",proc.stdout.read(4))[0]
                    return json.loads(proc.stdout.read(n))
                future=pool.submit(receive)
                try: reply=future.result(timeout=20)
                except Exception:
                    proc.kill();raise
            assert reply["id"]==1 and "8画面待ち" in reply["result"]["status"],reply
            proc.stdin.close();assert proc.wait(timeout=20)==0
            print("Native messaging executable: framed live pipe + Python queue reply: PASS")
        finally:
            if proc.poll() is None:proc.kill();proc.wait()
if __name__=="__main__":main()
