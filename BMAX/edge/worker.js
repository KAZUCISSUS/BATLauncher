"use strict";
// All page actions are scoped to the eight already-open BeatSage tabs.
// No external CDP endpoint, new browser windows, or localhost server.
const HOST="com.kazucissus.bmax";
const nap=ms=>new Promise(r=>setTimeout(r,ms));
let port=null,seq=0,waiting=new Map(),running=false;
const watches=new Map();
function badge(text,title){
  chrome.action.setBadgeText({text});
  chrome.action.setTitle({title:"BMAX: "+title});
}
function connect(){
  if(port)return;
  const p=chrome.runtime.connectNative(HOST);
  port=p;
  p.onMessage.addListener(m=>{
    const w=waiting.get(m.id);
    if(!w)return;
    waiting.delete(m.id);clearTimeout(w.timer);
    m.error?w.reject(Error(m.error)):w.resolve(m.result);
  });
  p.onDisconnect.addListener(()=>{
    const error=chrome.runtime.lastError?.message||"Native host disconnected";
    if(port===p)port=null;
    for(const w of waiting.values()){clearTimeout(w.timer);w.reject(Error(error));}
    waiting.clear();
  });
}
function rpc(op,data={}){
  connect();
  return new Promise((resolve,reject)=>{
    const id=++seq;
    const timer=setTimeout(()=>{waiting.delete(id);reject(Error("共有キュー応答タイムアウト"));},240000);
    waiting.set(id,{resolve,reject,timer});
    try{port.postMessage({id,op,...data});}catch(e){clearTimeout(timer);waiting.delete(id);reject(e);}
  });
}
async function page(tab,func,args=[]){
  const t=await chrome.tabs.get(tab);
  if(!t.url||new URL(t.url).origin!=="https://beatsage.com")throw Error("BeatSage以外の画面");
  const r=await chrome.scripting.executeScript({target:{tabId:tab},func,args});
  if(r.length!==1||r[0].error)throw Error(r[0]?.error||"画面照会失敗");
  return r[0].result;
}
function inspect(filename){
  const norm=x=>(x||"").replace(/\s+/g," ").trim();
  const vis=e=>{for(let n=e;n;n=n.parentElement){
    if(n.hidden||n.getAttribute("aria-hidden")==="true")return false;
    const c=getComputedStyle(n);if(c.display==="none"||c.visibility==="hidden")return false;
  }return !!e;};
  const elements=[...document.querySelectorAll("body *")];
  const exact=t=>elements.some(e=>norm(e.textContent)===t&&vis(e));
  const fields=label=>[...document.querySelectorAll("input[type=text],input:not([type]),textarea")].filter(e=>
    e.placeholder===label||e.getAttribute("aria-label")===label||[...(e.labels||[])].some(l=>norm(l.textContent)===label));
  const title=fields("Song Title"),artist=fields("Song Artist");
  if(exact(filename)&&title.length===1&&artist.length===1&&vis(title[0])&&vis(artist[0])){
    for(const [el,value] of [[title[0],filename.replace(/\.mp3$/i,"")],[artist[0],"Unknown Artist"]]){
      if(!el.value.trim()){el.value=value;el.dispatchEvent(new Event("input",{bubbles:true}));el.dispatchEvent(new Event("change",{bubbles:true}));}
    }
  }
  const m=[...document.querySelectorAll(".modal.is-active")].filter(e=>vis(e)&&/Generating Level:/i.test(e.textContent));
  const modal=m.length===1?m[0]:null;
  const links=modal?[...modal.querySelectorAll("a[download]")].filter(e=>vis(e)&&/^Click here if the download didn.t begin$/i.test(norm(e.textContent))):[];
  const link=links.length===1?links[0]:null;
  const bar=modal?.querySelector("progress");
  const toast=elements.some(e=>vis(e)&&/Something weird happened\.\s*Try again\?/i.test(e.textContent||"")&&!([...e.children].some(c=>/Something weird happened\.\s*Try again\?/i.test(c.textContent||""))));
  const header=modal?norm(modal.querySelector(".modal-card-title")?.textContent||modal.textContent):"";
  const msg=bar?.nextElementSibling?.textContent||modal?.innerText||"";
  const progress=norm(msg).match(/should take around\s+\d+(?:\.\d+)?\s+minutes?\s*\.?\s*(.*)/i);
  return {song:exact(filename)&&title.length===1&&artist.length===1&&!!title[0].value.trim()&&!!artist[0].value.trim(),
    title:title.length===1?title[0].value.trim():"",modal:!!modal,header,
    percent:bar?.hasAttribute("value")?Math.floor(bar.value/(bar.max||100)*100):null,
    message:progress?progress[1]:norm(msg),toast,download:link?.download||"",href:link?.href||""};
}
function configure(){
  const norm=x=>(x||"").replace(/\s+/g," ").trim();
  const options={"Expert+":true,"Standard":true,"Normal":false,"Hard":false,"Expert":false,"No Arrows":false,"One Saber":false,"90 Degrees":false,"360 Degrees":false,"Bombs":false,"Dot Blocks":false,"Obstacles":false,"Dynamic Light Show":false};
  const all=[...document.querySelectorAll('input[type=checkbox]')];
  const get=name=>all.filter(e=>{
    const labels=[...(e.labels||[])].map(l=>norm(l.textContent));
    if(e.getAttribute("aria-label"))labels.push(norm(e.getAttribute("aria-label")));
    return labels.some(l=>l===name||l.startsWith(name+" ("));
  });
  for(const [name,wanted] of Object.entries(options)){
    const found=get(name);if(found.length!==1)throw Error("設定欄が一意ではありません: "+name+" ("+found.length+")");
    if(found[0].checked!==wanted){if(found[0].disabled)throw Error("設定無効: "+name);found[0].click();}
  }
  for(const [value,label] of [["Origins","Origins"],["v2-flow","V2-Flow"]]){
    const found=[...document.querySelectorAll("select option")].filter(o=>o.value===value&&(norm(o.textContent)===label||norm(o.textContent).startsWith(label+" (")));
    if(found.length!==1)throw Error("詳細設定が一意ではありません: "+label);
    const s=found[0].closest("select");
    if(s.value!==value){s.value=value;s.dispatchEvent(new Event("input",{bubbles:true}));s.dispatchEvent(new Event("change",{bubbles:true}));}
    if(s.value!==value)throw Error("詳細設定の確認失敗: "+label);
  }
  for(const [name,wanted] of Object.entries(options))if(get(name)[0].checked!==wanted)throw Error("設定確認失敗: "+name);
  return true;
}
async function waitPage(tab,fn,timeout=30000){
  const end=Date.now()+timeout;
  let error;
  while(Date.now()<end){
    try{const r=await fn();if(r)return r;}catch(e){error=e;}
    await nap(400);
  }
  throw error||Error("画面の準備タイムアウト");
}
async function debug(tab,fn){
  const target={tabId:tab};
  await chrome.debugger.attach(target,"1.3");
  try{return await fn((method,params={})=>chrome.debugger.sendCommand(target,method,params));}
  finally{try{await chrome.debugger.detach(target);}catch(e){}}
}
async function upload(tab,source){
  await debug(tab,async send=>{
    const {root}=await send("DOM.getDocument",{depth:0});
    let r=await send("DOM.querySelectorAll",{nodeId:root.nodeId,selector:"label.upload.control input[type=file]"});
    if(r.nodeIds.length!==1)r=await send("DOM.querySelectorAll",{nodeId:root.nodeId,selector:'input[type=file][accept*=".mp3" i][accept*=".wav" i][accept*=".flac" i][accept*="audio/" i]'});
    if(r.nodeIds.length!==1)throw Error("音源入力欄が一意ではありません");
    await send("DOM.setFileInputFiles",{nodeId:r.nodeIds[0],files:[source]});
  });
}
function slashRect(){
  const e=document.querySelector("#red #outline");
  if(!e)throw Error("スラッシュSVG外形がありません");
  e.scrollIntoView({block:"center",inline:"center"});
  const r=e.getBoundingClientRect();
  const x1=Math.max(4,r.left-35),x2=Math.min(innerWidth-4,r.right+25),y=(r.top+r.bottom)/2;
  if(!(x1<r.left&&x2>r.right&&y>0&&y<innerHeight))throw Error("スラッシュ座標が画面外です");
  return {x1,x2,y};
}
async function slash(tab){
  const {x1,x2,y}=await page(tab,slashRect);
  await debug(tab,async send=>{
    await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:x1,y,button:"none"});
    await send("Input.dispatchMouseEvent",{type:"mousePressed",x:x1,y,button:"left",buttons:1,clickCount:1});
    try{
      for(let n=1;n<=16;n++)await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:x1+(x2-x1)*n/16,y,button:"none",buttons:1});
    }finally{await send("Input.dispatchMouseEvent",{type:"mouseReleased",x:x2,y,button:"left",buttons:0,clickCount:1});}
  });
}
function closeError(){
  const txt=e=>(e.textContent||"").trim().toUpperCase();
  const p=[...document.querySelectorAll("button,a,[role=button]")].filter(e=>txt(e)==="I PROMISE"&&e.getClientRects().length);
  if(p.length===1)p[0].click();
  const m=[...document.querySelectorAll(".modal.is-active")].filter(e=>/Generating Level:/i.test(e.textContent)&&e.getClientRects().length);
  if(m.length===1){
    const c=[...m[0].querySelectorAll('button[aria-label="close" i],button.delete')].filter(e=>e.getClientRects().length);
    if(c.length===1)c[0].click();
    else throw Error("生成ダイアログを閉じられません");
  }
}
async function getBlob(href,bytes){
  if(!href.startsWith("blob:https://beatsage.com/"))throw Error("サイトのBlobリンクではありません");
  const b=await(await fetch(href)).arrayBuffer();
  if(b.byteLength>15*1024*1024&&bytes)throw Error("再取得サイズ上限");
  const h=await crypto.subtle.digest("SHA-256",b);
  const sha=[...new Uint8Array(h)].map(v=>v.toString(16).padStart(2,"0")).join("");
  if(!bytes)return {sha};
  let raw="";const array=new Uint8Array(b);
  for(let i=0;i<array.length;i+=8192)raw+=String.fromCharCode(...array.subarray(i,i+8192));
  return {sha,base64:btoa(raw)};
}
function linkRect(expected){
  const m=[...document.querySelectorAll(".modal.is-active")].filter(e=>e.getClientRects().length&&/Generating Level:/i.test(e.textContent));
  if(m.length!==1)throw Error("完了画面なし");
  const links=[...m[0].querySelectorAll("a[download]")].filter(e=>e.download===expected&&e.getClientRects().length);
  if(links.length!==1)throw Error("ZIPリンクが一意ではありません");
  links[0].scrollIntoView({block:"center"});
  const r=links[0].getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};
}
async function clickDownload(tab,name){
  const {x,y}=await page(tab,linkRect,[name]);
  await debug(tab,async send=>{
    await send("Input.dispatchMouseEvent",{type:"mousePressed",x,y,button:"left",buttons:1,clickCount:1});
    await send("Input.dispatchMouseEvent",{type:"mouseReleased",x,y,button:"left",buttons:0,clickCount:1});
  });
}
const key=(b,s)=>({job:b.job,group:b.group,tab:s.tab});
async function state(b,s,phase,x={}){await rpc("state",{...key(b,s),phase,...x});}
async function submit(b,s,source){
  const tab=s.tab;
  let snap=await page(tab,inspect,[b.filename]);
  if(s.attempts===0||s.fresh||!snap.song||snap.modal){
    await chrome.tabs.reload(tab);
    await waitPage(tab,async()=>{const t=await chrome.tabs.get(tab);return t.status==="complete"&&await page(tab,configure);});
    await upload(tab,source);
    snap=await waitPage(tab,async()=>{const t=await page(tab,inspect,[b.filename]);return t.song?t:null;},45000);
  }
  await page(tab,configure);
  // Persist intent before the irreversible gesture; restart observes instead of blindly retrying.
  await state(b,s,"submitted",{title:snap.title,note:"スラッシュ送信 "+(s.attempts+1)+"回目"});
  await slash(tab);
}
async function observe(b,s){
  const snap=await page(s.tab,inspect,[b.filename]);
  if(snap.download){
    if(!snap.header.toLowerCase().includes(b.filename.toLowerCase())&&(!s.title||!snap.header.toLowerCase().includes(s.title.toLowerCase())))throw Error("今回の曲名と一致しません");
    const data=await page(s.tab,getBlob,[snap.href,false]);
    await state(b,s,"complete",{name:snap.download,sha:data.sha,note:"今回の完了リンク・Blob照合値確認"});
    return;
  }
  const id=b.job+"/"+b.group+"/"+s.tab;
  let w=watches.get(id);
  if(!w||w.percent!==snap.percent){w={percent:snap.percent,last:"",counts:{},max:0};watches.set(id,w);}
  let retry=snap.toast;
  let fresh=false;
  if(snap.modal){
    if(snap.message&&snap.message!==w.last){
      w.last=snap.message;w.counts[w.last]=(w.counts[w.last]||0)+1;w.max=Math.max(w.max,w.counts[w.last]-1);
      if(w.max>=5){retry=true;fresh=true;}
    }
    if(!retry)await state(b,s,"note",{note:"生成中 "+(snap.percent??"?")+"% / メッセージ周回 "+w.max+"/5"});
  }else if(Date.now()/1000-s.submitted>=18)retry=true;
  if(retry){
    // Check again so a just-finished result is never overwritten.
    const now=await page(s.tab,inspect,[b.filename]);
    if(now.download)return;
    if(fresh&&now.percent!==snap.percent)return;
    await page(s.tab,closeError);
    await state(b,s,"new",{fresh,note:fresh?"進捗文字5周・曲選択から再開":"元の画面だけ再試行"});
    watches.delete(id);
  }
}
async function tick(){
  const tabs=await chrome.tabs.query({url:"https://beatsage.com/*"});
  const r=await rpc("poll",{tabs:tabs.map(t=>t.id)});
  badge(r.batch?"8":"ON",r.status);
  if(!r.batch)return;
  const b=r.batch;
  for(const s of b.slots){
    try{
      if(s.phase==="new"){await submit(b,s,r.source);continue;}
      if(s.phase==="submitted"){await observe(b,s);continue;}
      if(s.phase!=="complete"||!r.missing.includes(s.tab))continue;
      const age=Date.now()/1000-s.completed;
      const restored=await page(s.tab,inspect,[b.filename]);
      if(!restored.download&& !restored.modal && age>=60){
        await state(b,s,"lost",{note:"完了リンク消失・未確認分だけ再試行"});
        continue;
      }
      if(!s.clicked){
        // Native auto-save gets the first opportunity. One normal retry click.
        await state(b,s,"clicked",{note:"未保存ZIP・完了リンクをクリック"});
        await clickDownload(s.tab,s.name);
      }else if(age>=60&&Date.now()/1000-s.click_time>=30){
        const snap=await page(s.tab,inspect,[b.filename]);
        if(snap.download!==s.name)throw Error("完了リンクが変わりました");
        const data=await page(s.tab,getBlob,[snap.href,true]);
        if(data.sha!==s.sha)throw Error("今回のBlobが変わりました");
        await rpc("recover",{...key(b,s),base64:data.base64});
      }
    }catch(e){
      // A transport failure is not a generation failure.
      try{await state(b,s,"note",{note:"画面操作を再確認: "+e.message});}catch(_){}
    }
  }
}
async function loop(){
  if(running)return;running=true;
  try{
    while(true){
      try{await tick();}catch(e){badge("!","接続・処理確認: "+e.message);}
      await nap(3500);
    }
  }finally{running=false;}
}
chrome.runtime.onStartup.addListener(loop);
chrome.runtime.onInstalled.addListener(()=>{chrome.alarms.create("bmax",{periodInMinutes:1});loop();});
chrome.alarms.onAlarm.addListener(loop);
chrome.action.onClicked.addListener(loop);
loop();
