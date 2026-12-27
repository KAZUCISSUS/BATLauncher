"""Local Suno generation scheduler. Google Sheets REST only; never calls Suno API."""
import base64, concurrent.futures, datetime, hashlib, html, http.server, json, os, re, secrets, sys, threading, time, urllib.error, urllib.parse, urllib.request, webbrowser
from pathlib import Path
SCOPES="https://www.googleapis.com/auth/spreadsheets"
ACCOUNTS=("春","夏","秋","冬","補")
CATEGORY={"平日":"通常","休日":"休日","イベント":"イベント","補完":"補完"}
UUID=re.compile(r"^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$",re.I)
class Failure(Exception): pass
def read(p): return json.loads(p.read_text(encoding="utf-8-sig"))
def write(p,v):
    p.parent.mkdir(parents=True,exist_ok=True)
    t=p.with_name(p.name+"."+secrets.token_hex(8)+".tmp")
    t.write_text(json.dumps(v,ensure_ascii=False),encoding="utf-8")
    os.replace(t,p)
def req(url,data=None,token=None,form=False):
    headers={"Accept":"application/json"}
    if token: headers["Authorization"]="Bearer "+token
    if data is not None:
        headers["Content-Type"]="application/x-www-form-urlencoded" if form else "application/json"
        data=(urllib.parse.urlencode(data).encode() if form else json.dumps(data,ensure_ascii=False).encode())
    # HTTPS fixed Google endpoints only; no downloaded music or Suno endpoint.
    try:
        with urllib.request.urlopen(urllib.request.Request(url,data,headers),timeout=45) as r: return json.load(r)
    except urllib.error.HTTPError as exc:
        # Never expose authorization codes, access/refresh tokens or response bodies.
        try:
            value=json.loads(exc.read(16384)).get("error")
            status=value.get("status","") if isinstance(value,dict) else value
            status=status if isinstance(status,str) and re.fullmatch(r"[A-Za-z0-9_-]{1,80}",status) else ""
        except Exception: status=""
        raise Failure(f"Google HTTP {exc.code}"+(" / "+status if status else "")) from None
    except Exception as exc:
        raise Failure("Google 通信失敗: "+type(exc).__name__) from None
def client(root):
    c=read(Path(read(root/"config.json")["clientFile"])).get("installed")
    if not c or not c.get("client_id") or not c.get("client_secret"):raise Failure("デスクトップ OAuth クライアント JSON が必要")
    return c
def complete_authorization(root,c,code,verifier,redirect):
    try:
        token=req("https://oauth2.googleapis.com/token",{"client_id":c["client_id"],"client_secret":c["client_secret"],"code":code,"code_verifier":verifier,"redirect_uri":redirect,"grant_type":"authorization_code"},form=True)
    except Failure as exc:
        raise Failure("更新トークン取得失敗: "+str(exc)) from None
    refresh=token.get("refresh_token")
    if not isinstance(refresh,str) or not refresh:raise Failure("更新トークンが取得できません")
    try:
        write(root/"token.json",{"refresh_token":refresh})
        if read(root/"token.json").get("refresh_token")!=refresh:raise OSError("readback mismatch")
    except Exception as exc:
        raise Failure("token.json 保存・読み戻し失敗: "+type(exc).__name__) from None
    # Read only, and report distinguishable errors after successful token persistence.
    try:
        Sheet(root).get("'生成管理'!A1:A1")
    except Exception as exc:
        raise Failure("トークン保存成功 / 管理シート読み取り失敗: "+str(exc)) from None
def authorize(root):
    c=client(root);verifier=secrets.token_urlsafe(64);state=secrets.token_urlsafe(32);result={}
    challenge=base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            q=urllib.parse.parse_qs(urllib.parse.urlparse(self.path).query)
            if q.get("state",[""])[0]!=state:
                self.send_error(400);return
            if q.get("code"):
                try:
                    complete_authorization(root,c,q["code"][0],verifier,redirect)
                    result["ok"]=True
                    title="Google Sheets 認可完了"
                    message="トークン保存と管理シートの読み取りを確認しました。このタブを閉じてください。"
                except Exception as exc:
                    result["error"]=str(exc);title="Google認可エラー";message=str(exc)
            else:
                result["error"]="Google認可が拒否または中止されました";title="Google認可エラー";message=result["error"]
            body=("<!doctype html><html lang='ja'><meta charset='utf-8'><title>"+html.escape(title)+"</title><h1>"+html.escape(title)+"</h1><p>"+html.escape(message)+"</p></html>").encode("utf-8")
            self.send_response(200 if result.get("ok") else 400)
            self.send_header("Content-Type","text/html; charset=utf-8");self.send_header("Cache-Control","no-store");self.end_headers()
            try:self.wfile.write(body)
            except OSError:pass
        def log_message(self,*args):pass
    with http.server.HTTPServer(("127.0.0.1",0),Handler) as server:
        redirect="http://127.0.0.1:"+str(server.server_port);server.timeout=1
        query={"client_id":c["client_id"],"redirect_uri":redirect,"response_type":"code","scope":SCOPES,"access_type":"offline","prompt":"consent","state":state,"code_challenge":challenge,"code_challenge_method":"S256"}
        if not webbrowser.open("https://accounts.google.com/o/oauth2/v2/auth?"+urllib.parse.urlencode(query)):raise Failure("Google認可ブラウザを開けません")
        deadline=time.monotonic()+180
        while not result and time.monotonic()<deadline:server.handle_request()
    if not result:raise Failure("Google認可がタイムアウト")
    if not result.get("ok"):raise Failure(result["error"])
    print("Google Sheets 認可完了：トークン保存・管理シート読み取り成功",flush=True)
class Sheet:
    def __init__(self,root):
        c=client(root);config=read(root/"config.json");value=config["sheet"].strip()
        match=re.fullmatch(r"https://docs.google.com/spreadsheets/d/([\w-]+)(?:/.*)?",value)
        sid=match[1] if match else value
        if not re.fullmatch(r"[\w-]{10,150}",sid):raise Failure("スプレッドシートIDを確認")
        self.base="https://sheets.googleapis.com/v4/spreadsheets/"+sid+"/values"
        self.token=req("https://oauth2.googleapis.com/token",{"client_id":c["client_id"],"client_secret":c["client_secret"],"refresh_token":read(root/"token.json")["refresh_token"],"grant_type":"refresh_token"},form=True)["access_token"]
        self.lock=threading.Lock()
    def get(self,range_):
        return req(self.base+"/"+urllib.parse.quote(range_,safe=""),token=self.token).get("values",[])
    def set(self,range_,values):
        # batchUpdate writes raw text; leading zeroes and formula-like lyrics stay literal.
        req(self.base+":batchUpdate",{"valueInputOption":"RAW","data":[{"range":range_,"values":values}]},self.token)
    def reserve(self,item):
        if not item.get("row"):return
        with self.lock:
            row=self.get(f"'歌詞ストック'!A{item['row']}:K{item['row']}")[0]
            if len(row)<11 or row[0]!=item["lyricId"] or row[5]!="未使用" or row[10]!=item["lyrics"]:raise Failure("歌詞ストックが変更されました")
            self.set(f"'歌詞ストック'!F{item['row']}:G{item['row']}",[["使用中",item["serial"]]])
    def finish(self,item,status,ids=()):
        if not item.get("row"):return
        with self.lock:
            row=self.get(f"'歌詞ストック'!A{item['row']}:G{item['row']}")[0]
            if len(row)<7 or row[0]!=item["lyricId"] or row[5]!="使用中" or str(row[6])!=item["serial"]:raise Failure("歌詞予約が変更されました。結果はローカルに保持")
            stamp=datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=9))).strftime("%Y-%m-%d %H:%M:%S JST")
            self.set(f"'歌詞ストック'!F{item['row']}:J{item['row']}",[[status,item["serial"],*(list(ids)+["",""])[:2],stamp if ids else ""]])
def table(rows,required):
    for i,row in enumerate(rows):
        if all(h in row for h in required):
            return [(n+1,{h:r[j] if j<len(r) else "" for j,h in enumerate(row) if h}) for n,r in enumerate(rows[i+1:],i+1)]
    raise Failure("管理シートの列名が変更されました: "+",".join(required))
def plan(settings,plans,styles,stock,config):
    selected=settings["accounts"];category=CATEGORY[settings["category"]];count=settings["count"]
    if count not in (1,5) or not selected or len(set(selected))!=len(selected) or not all(a in ACCOUNTS for a in selected):raise Failure("生成範囲が不正")
    styles=table(styles,["スタイル名","スタイルプロンプト原文","Exclude 原文"])
    plans=table(plans,["対象","アカウント","区分","スタイル名","Workspace","曲名（全パターン共通）","歌詞","回数"])
    stock=table(stock,["歌詞ID","区分","アカウント","曲名","状態","歌詞本文"])
    out={}
    seen=set()
    for account in selected:
        serial=str(settings["serials"][account]);handle=config.get("handles",{}).get(account,"").lstrip("@")
        if not re.fullmatch(r"[0-9]{4}",serial) or not re.fullmatch(r"[\w.-]{1,80}",handle):raise Failure(account+"：4桁連番／Sunoアカウント名を設定")
        rows=[p for _,p in plans if p["対象"]=="ON" and p["アカウント"]==account and p["区分"]==category and p.get("入力チェック")=="準備完了"]
        event=settings.get("event","").strip()
        if category=="イベント" and event:
            names={x.strip().casefold() for x in event.split(",") if x.strip()}
            exact=[p for p in rows if p["曲名（全パターン共通）"].casefold() in names]
            rows=exact or [p for p in rows if p["スタイル名"].casefold() in names]
        if len(rows)!=1:raise Failure(account+"：生成管理の該当するON行を1件に絞ってください（イベントは曲名を指定）")
        p=rows[0];title=p["曲名（全パターン共通）"].strip()
        # Accept plain title or the exact requested serial already in the sheet.
        if re.match(r"^[0-9]{4,8}\s",title):
            if not title.startswith(serial+" "):raise Failure(account+"：管理シートの連番と指定連番が不一致")
            title=title[len(serial)+1:]
        if not title or int(p["回数"])<count or p["歌詞"] not in ("あり","なし"):raise Failure(account+"：生成設定を確認")
        matches=[s for _,s in styles if s["スタイル名"]==p["スタイル名"]]
        if len(matches)!=1:raise Failure(account+"：スタイルが一意でありません")
        st=matches[0];style=st["スタイルプロンプト原文"].strip();exclude=st["Exclude 原文"].strip()
        if st.get("除外の扱い")!="末尾追記" or not style or not exclude.startswith("[Exclude]") or "[Exclude]" in style:raise Failure(account+"：スタイル／除外の形式を確認")
        style+="\n\n"+exclude
        if len(style)>1000:raise Failure(account+"：スタイルが1000文字超過")
        influence=str(st.get("Style Influence","") or "50").rstrip("%")
        if not influence.isdecimal() or not 0<=int(influence)<=100:raise Failure(account+"：Style Influence不正")
        vocal=p["歌詞"]=="あり";lyrics=[(n,x) for n,x in stock if x["状態"]=="未使用" and x["アカウント"]==account and x["区分"]==category and x["曲名"]==title and x["歌詞本文"].strip()] if vocal else [(0,{})]*count
        if len(lyrics)<count:raise Failure(account+"："+title+" 未使用歌詞不足 "+str(len(lyrics))+"/"+str(count))
        out[account]=[]
        for n,x in lyrics[:count]:
            key=x.get("歌詞ID","")
            if vocal and (not key or key in seen or not x["歌詞本文"].lstrip().startswith("[Intro]")):raise Failure("歌詞ID／本文不正")
            if vocal:seen.add(key)
            out[account].append({"id":secrets.token_hex(16),"account":account,"handle":handle,"workspace":p["Workspace"],"title":serial+" "+title,"serial":serial,"style":style,"lyrics":x.get("歌詞本文",""),"lyricId":key,"row":n,"vocal":vocal,"model":"v6-mini","weirdness":50,"influence":int(influence),"variety":"Normal","maxMode":False,"personalize":False,"requiredCredits":count*10})
    if len({items[0]["handle"].casefold() for items in out.values()})!=len(out):raise Failure("同一Sunoアカウント重複")
    return out
def run(root,manifest):
    settings=read(manifest);queue=Path(settings["queue"])
    if not queue.is_dir():raise Failure("Suno BMAX共有キューにアクセスできません")
    sheet=Sheet(root);config=read(root/"config.json")
    # Always retrieve current spreadsheet values; no browser or local stale export.
    if not sheet.get("'歌詞ルール'!A1:E30"):raise Failure("歌詞ルールを確認できません")
    jobs=plan(settings,sheet.get("'生成管理'!A1:Z1000"),sheet.get("'スタイル管理'!A1:Z1000"),sheet.get("'歌詞ストック'!A1:K1000"),config)
    stop=Path(settings["stop"]);total=sum(map(len,jobs.values()));done=0;lock=threading.Lock();failed=threading.Event()
    for account in jobs:
        if (queue/account/"request.json").exists():raise Failure(account+"：未解決の前回ジョブがあります。曲ID・歌詞状態を確認してください")
        heartbeat=queue/account/"heartbeat.json"
        if not heartbeat.is_file() or time.time()-heartbeat.stat().st_mtime>100:raise Failure(account+"：Chrome拡張未接続")
    print(f"[S_PROGRESS] 0 {total}",flush=True)
    def account_run(account,items):
        nonlocal done
        folder=queue/account;folder.mkdir(exist_ok=True)
        for i,item in enumerate(items):
            if stop.exists() or failed.is_set():return
            item["requiredCredits"]=(len(items)-i)*10
            sheet.reserve(item)
            try:
                write(folder/"request.json",item)
                deadline=time.monotonic()+600
                while time.monotonic()<deadline:
                    if stop.exists() or failed.is_set():write(folder/"cancel.json",{"id":item["id"]})
                    if (folder/"result.json").exists():break
                    time.sleep(1)
                else:raise Failure(account+"：生成結果未確定。自動再試行しません")
                report=read(folder/"result.json")
                ids=report.get("ids",[])
                if report.get("id")!=item["id"] or report.get("status")!="done" or len(ids)!=2 or len(set(ids))!=2 or not all(UUID.fullmatch(x) for x in ids):raise Failure(account+"："+str(report.get("message","曲ID未確定")))
                # Keep local audit record before advancing the sheet or queue.
                write(root/"history"/(item["id"]+".json"),{"request":item,"result":report})
                sheet.finish(item,"使用済み",ids)
                for p in ("request.json","claim.json","result.json","cancel.json"):
                    (folder/p).unlink(missing_ok=True)
                with lock:
                    done+=1;print(f"[S_PROGRESS] {done} {total}",flush=True);print(account+"："+item["title"]+" 2曲確認",flush=True)
            except Exception:
                failed.set()
                try:sheet.finish(item,"要確認")
                except Exception:pass
                raise
    with concurrent.futures.ThreadPoolExecutor(max_workers=len(jobs)) as pool:
        futures=[pool.submit(account_run,a,items) for a,items in jobs.items()]
        for f in concurrent.futures.as_completed(futures):
            try:f.result()
            except Exception as exc:failed.set();print("[ERROR] "+str(exc),flush=True)
    return 1 if failed.is_set() else 130 if stop.exists() else 0
if __name__=="__main__":
    try:
        root=Path(sys.argv[2]);root.mkdir(parents=True,exist_ok=True)
        if sys.argv[1]=="--authorize":authorize(root)
        elif sys.argv[1]=="--run":sys.exit(run(root,Path(sys.argv[3])))
        else:raise Failure("invalid mode")
    except Exception as exc:print("[ERROR] "+str(exc),flush=True);sys.exit(1)
