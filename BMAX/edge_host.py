"""Native messaging host. No CDP server, HTTP listener or arbitrary path commands."""
import asyncio
import base64
import contextlib
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import sys
import tempfile
import time
import agent

MAX_MESSAGE=24*1024*1024
VERSION="1.5.0"

def read_message(stream):
    header=stream.read(4)
    if not header:
        return None
    if len(header)!=4:
        raise EOFError("header")
    n=struct.unpack("<I",header)[0]
    if not 0<n<=MAX_MESSAGE:
        raise ValueError("message size")
    data=stream.read(n)
    if len(data)!=n:
        raise EOFError("message")
    return json.loads(data)

def write_message(stream,msg):
    b=json.dumps(msg,ensure_ascii=False).encode("utf-8")
    if len(b)>1024*1024:
        raise ValueError("reply too large")
    stream.write(struct.pack("<I",len(b))+b)
    stream.flush()

class Host:
    def __init__(self,config,queue,output):
        self.config,self.queue,self.output=config,queue,output
        self.directory=Path(config.get("download_dir") or output)
        if not self.directory.is_dir():
            raise ValueError("Edge ZIP保存先が存在しません: "+str(self.directory))
        self.cache={}
        self.batch=None
        self.journal=None
        self.items=[]
        self.path=None
        self.last_beat=0

    def beat(self):
        if time.monotonic()-self.last_beat>=8:
            agent.atomic_text(self.queue/"agent-heartbeat.txt",time.strftime("%Y-%m-%d %H:%M:%S"))
            self.last_beat=time.monotonic()

    def save(self):
        agent.atomic_text(self.journal,json.dumps(self.batch,ensure_ascii=False))

    def reset(self):
        self.batch=None
        self.journal=None
        self.items=[]
        self.path=None
        self.cache={}

    def pending(self,tabs):
        for job,item in agent.pending_items(self.queue):
            if (job/"cancel").exists():
                for j,i in list(agent.pending_items(self.queue)):
                    if j==job:
                        agent.atomic_text(i/agent.TERMINAL,"CANCELED\nユーザー停止・書庫保持")
                return None
            if not agent.grouped_job(job):
                raise ValueError("旧形式キューです。ランチャーから再登録してください")
            group=agent.song_number(item)
            items=[job/f"{(group-1)*8+n:06d}" for n in range(1,9)]
            if not all(i.is_dir() for i in items):
                raise ValueError("1曲8件の共有キューがありません")
            journal=job/f"edge-{group:06d}.json"
            if journal.exists():
                batch=json.loads(journal.read_text(encoding="utf-8"))
                if batch["version"]!=VERSION:
                    raise ValueError("旧版拡張機能の処理記録。中断結果を確認してください")
            else:
                if len(tabs)!=8:
                    return None
                if any((i/"claim").exists() or (i/agent.TERMINAL).exists() for i in items):
                    raise ValueError("旧Agentの未確定ジョブがあります。停止要求後、新規ジョブを登録してください")
                original=agent.audio_source(job,item)
                batch={"version":VERSION,"job":job.name,"group":group,"filename":original.name,
                       "before":sorted(agent.native_baseline(self.directory)),
                       "slots":[{"tab":tab,"item":i.name,"phase":"new","attempts":0,
                                 "name":"","sha":"","title":"","clicked":0} for tab,i in zip(tabs,items)]}
                agent.atomic_text(journal,json.dumps(batch,ensure_ascii=False))
            self.batch,self.journal,self.items=batch,journal,items
            original=agent.audio_source(job,item)
            folder=agent.LOCAL/"edge-audio"/job.name/f"{group:06d}"
            folder.mkdir(parents=True,exist_ok=True)
            source=folder/original.name
            if not source.is_file() or source.stat().st_size!=original.stat().st_size:
                temporary=source.with_suffix(".part")
                shutil.copyfile(original,temporary)
                os.replace(temporary,source)
            self.path=source
            for i in items:
                if not (i/agent.TERMINAL).exists():
                    (i/"claim").mkdir(exist_ok=True)
            return batch
        return None

    def match(self):
        titles={self.path.stem.casefold()}
        slots=[]
        for s,i in zip(self.batch["slots"],self.items):
            if s["title"]:
                titles.add(s["title"].casefold())
            slots.append(dict(s,item=i,complete=s["phase"]=="complete"))
        archives=agent.scan_native_archives(self.directory,set(self.batch["before"]),titles,self.cache)
        return agent.match_native_archives(slots,archives),titles

    def rebind(self,tabs,matches):
        # Browser tab IDs are session-local. Keep surviving tabs, and never
        # discard a completed ZIP whose recorded Blob digest still matches.
        old={s["tab"] for s in self.batch["slots"]}
        new=iter(sorted(set(tabs)-old))
        if any(s["tab"] not in tabs and i not in matches and (i/agent.TERMINAL).exists()
               for s,i in zip(self.batch["slots"],self.items)):
            raise ValueError("確定済み結果のZIPが見つかりません。既存書庫を確認してください")
        changes=[]
        for s,i in zip(self.batch["slots"],self.items):
            if s["tab"] in tabs:
                continue
            tab=next(new)
            if i not in matches:
                attempts=s["attempts"]
                item=s["item"]
                s.clear()
                s.update(tab=tab,item=item,phase="new",attempts=attempts,fresh=True,
                         name="",sha="",title="",clicked=0)
                changes.append((i,"Edge再接続: 未確認分だけ再試行（既存ZIP保持）"))
            else:
                s["tab"]=tab
                changes.append((i,"Edge再接続: 検証済みZIP保持"))
        self.save()
        for i,note in changes:
            agent.report(i,note)

    def poll(self,tabs):
        tabs=sorted(set(t for t in tabs if isinstance(t,int) and not isinstance(t,bool) and t>=0))
        if self.batch is None:
            # Even zero tabs must be able to process a pending cancellation.
            if self.pending(tabs) is None:
                return {"status":"既存BeatSage 8画面待ち: "+str(len(tabs)) if len(tabs)!=8 else "待機中"}
        job=self.items[0].parent
        if (job/"cancel").exists():
            for i in self.items:
                if not (i/agent.TERMINAL).exists():
                    agent.atomic_text(i/agent.TERMINAL,"CANCELED\nユーザー停止・書庫保持")
            self.reset()
            return {"status":"停止済み"}
        matches,_=self.match()
        # Verify all slots first; retain the journal during interrupted extraction.
        if len(matches)==8:
            for i in self.items:
                if (i/agent.TERMINAL).exists():
                    if not (i/agent.TERMINAL).read_text(encoding="utf-8").startswith("OK\n"):
                        raise RuntimeError("完了結果に競合があります")
                    continue
                asyncio.run(agent.store_download(agent.NativeDownload(matches[i]),i,self.output))
            self.batch["verified"]=True;self.save()
            shutil.rmtree(self.path.parent,ignore_errors=True)
            self.reset()
            return {"status":"8 ZIP・8フォルダ・32ファイル 検証完了"}
        if len(tabs)!=8:
            return {"status":"既存BeatSage 8画面待ち: "+str(len(tabs))}
        if set(tabs)!=set(s["tab"] for s in self.batch["slots"]):
            self.rebind(tabs,matches)
        now=time.time()
        missing=[]
        for s,i in zip(self.batch["slots"],self.items):
            if s["phase"]=="complete" and i not in matches and now-s.get("completed",now)>20:
                missing.append(s["tab"])
        return {"status":f"完成ZIP照合 {len(matches)}/8","batch":self.batch,
                "source":str(self.path),"missing":missing}

    def slot(self,msg):
        if not self.batch or msg.get("job")!=self.batch["job"] or msg.get("group")!=self.batch["group"]:
            raise ValueError("別の処理です")
        for s,i in zip(self.batch["slots"],self.items):
            if s["tab"]==msg.get("tab"):
                return s,i
        raise ValueError("対象外画面")

    def state(self,msg):
        s,i=self.slot(msg)
        phase=msg.get("phase")
        if phase not in ("new","submitted","complete","note","clicked","lost"):
            raise ValueError("invalid phase")
        if s["phase"]=="complete" and phase in ("new","submitted"):
            raise ValueError("完成画面の再生成を拒否")
        if phase=="submitted":
            s.update(phase=phase,fresh=False,attempts=s["attempts"]+1,submitted=time.time(),title=str(msg.get("title",""))[:500])
        elif phase=="new":
            s.update(phase=phase,fresh=bool(msg.get("fresh")))
        elif phase=="complete":
            name=str(msg.get("name",""))
            sha=str(msg.get("sha",""))
            if not name.lower().endswith(".zip") or len(name)>300 or not re.fullmatch(r"[0-9a-f]{64}",sha):
                raise ValueError("ZIP名またはBlob照合値が不正")
            if s["phase"]!="complete":
                s.update(phase=phase,name=name,sha=sha,completed=time.time())
        elif phase=="clicked":
            s.update(clicked=s["clicked"]+1,click_time=time.time())
        elif phase=="lost":
            if s["phase"]!="complete":
                raise ValueError("完了リンク消失の対象外")
            matches,_=self.match()
            if i in matches:
                return {}
            if (i/agent.TERMINAL).exists():
                raise ValueError("確定済み結果のZIPを確認してください")
            # The browser restored a fresh document, but the original Blob
            # has vanished. Retry only this unverified slot.
            s.update(phase="new",fresh=True,name="",sha="",title="",clicked=0)
            s.pop("completed",None);s.pop("click_time",None)
        self.save()
        agent.report(i,str(msg.get("note",phase))[:800])
        return {}

    def recover(self,msg):
        # Only the bytes of the actual observed, completed tab link are accepted.
        s,i=self.slot(msg)
        if s["phase"]!="complete":
            raise ValueError("未完了")
        matches,titles=self.match()
        if i in matches:
            return {}
        data=base64.b64decode(msg["base64"],validate=True)
        if len(data)>15*1024*1024 or hashlib.sha256(data).hexdigest()!=s["sha"]:
            raise ValueError("Blob内容が一致しません")
        with tempfile.TemporaryDirectory(dir=self.directory,prefix=".bmax-blob-") as td:
            temp=Path(td)/"map.zip"
            temp.write_bytes(data)
            if agent.inspect_native_archive(temp,titles) is None:
                raise ValueError("ZIP内の4ファイル・曲名を確認できません")
            # Recheck native save before publishing the recovery copy.
            matches,_=self.match()
            if i in matches:
                return {}
            stem=agent.archive_name(s["name"])
            for n in range(1000):
                dest=self.directory/(stem+(" ("+str(n)+")" if n else "")+".zip")
                if dest.exists():
                    continue
                try:
                    # Windows rename will not overwrite an existing file.
                    # Test platforms use hard-link publication for same guarantee.
                    if os.name=="nt": os.rename(temp,dest)
                    else: os.link(temp,dest)
                    break
                except FileExistsError:
                    continue
            else:
                raise ValueError("別名の保存先を確保できません")
        agent.report(i,"完了リンクのBlobを検証してZIP保存")
        return {}

    def handle(self,msg):
        self.beat()
        op=msg.get("op")
        if op=="poll":
            result=self.poll(msg.get("tabs",[]))
            agent.atomic_text(self.queue/"edge-status.txt",result["status"])
            return result
        if op=="state": return self.state(msg)
        if op=="recover": return self.recover(msg)
        raise ValueError("未対応コマンド")

def main():
    inp,out=sys.stdin.buffer,sys.stdout.buffer
    with contextlib.redirect_stdout(sys.stderr):
        agent.LOCAL.mkdir(parents=True,exist_ok=True)
        config,queue,output=agent.load_config()
        with (agent.LOCAL/"agent.lock").open("a+b") as lock:
            if os.name=="nt":
                import msvcrt
                lock.write(b"0");lock.flush();lock.seek(0)
                try: msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
                except OSError:
                    msg=read_message(inp)
                    if msg: write_message(out,{"id":msg.get("id"),"error":"旧BMAX Agentが起動中。停止してください"})
                    return
            host=Host(config,queue,output)
            while True:
                msg=read_message(inp)
                if msg is None: return
                try:
                    result=host.handle(msg)
                    write_message(out,{"id":msg.get("id"),"result":result})
                except Exception as exc:
                    try: agent.atomic_text(queue/"edge-status.txt","要確認: "+str(exc)[:500])
                    except OSError: pass
                    write_message(out,{"id":msg.get("id"),"error":str(exc)[:1000]})

if __name__=="__main__": main()
