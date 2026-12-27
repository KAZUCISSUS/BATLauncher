'use strict';
const HOST='com.kazucissus.sunogenerate';
let busy=false;
function native(account,op,data={}){return chrome.runtime.sendNativeMessage(HOST,{account,op,...data})}
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
async function execute(tab,action,...args){
  const r=await chrome.scripting.executeScript({target:{tabId:tab},func:async(action,args)=>{
    try{return {ok:true,value:await globalThis.BatSunoGenerate[action](...args)}}catch(e){return {ok:false,message:String(e.message||e)}}
  },args:[action,args]});
  if(!r[0]?.result?.ok)throw Error(r[0]?.result?.message||'Suno画面応答なし');
  return r[0].result.value;
}
async function poll(){
 if(busy)return;busy=true;
 let account,job;
 try{
  const s=await chrome.storage.local.get(['account','active','report']);account=s.account;if(!account)return;
  if(s.report){const r=await native(s.report.account,'report',s.report);if(!r.ok)throw Error(r.message);await chrome.storage.local.remove(['report','active']);}
  else if(s.active){
    // Worker or Chrome restarted after claim; never click Create a second time.
    const r=await native(s.active.account,'report',{id:s.active.id,status:'error',message:'Chrome再起動・接続断。生成結果を確認してから再開'});
    if(!r.ok)throw Error(r.message);await chrome.storage.local.remove('active');
  }
  const probe=await native(account,'probe');
  if(!probe.ok)throw Error(probe.message||'BMAX共有キュー接続失敗');
  if(probe.probe){
    const {id,handle}=probe.probe;
    try{
      const tabs=(await chrome.tabs.query({url:'https://suno.com/create*'})).filter(t=>!t.discarded);
      if(tabs.length!==1)throw Error('Suno Createタブを1つにしてください');
      const tab=tabs[0].id;
      await chrome.scripting.executeScript({target:{tabId:tab},files:['page.js']});
      const credits=await execute(tab,'points',handle);
      if(!Number.isSafeInteger(credits)||credits<0)throw Error('残ポイント未確認');
      await native(account,'points',{id,status:'ok',credits});
    }catch(e){await native(account,'points',{id,status:'error',message:String(e.message||e)})}
  }
  const next=await native(account,'poll');if(!next.ok)throw Error(next.message);job=next.job;
  if(!job){await chrome.storage.local.remove('lastError');await chrome.action.setBadgeText({text:'OK'});return}
  await chrome.storage.local.set({active:{account,id:job.id}});await chrome.action.setBadgeText({text:'RUN'});
  const tabs=(await chrome.tabs.query({url:'https://suno.com/create*'})).filter(t=>!t.discarded);
  if(tabs.length!==1)throw Error('このプロファイルのSuno Createタブを1つにしてください');
  const tab=tabs[0].id;
  await chrome.scripting.executeScript({target:{tabId:tab},files:['page.js']});
  const prep=await execute(tab,'prepare',job);
  const auth=await native(account,'validate',{id:job.id});
  if(!auth.ok)throw Error('生成開始前に停止');
  await execute(tab,'click',job); // only once, even if the subsequent observation fails
  const baseline=new Set(prep.baseline);let confirmed=null;
  for(let i=0;i<120;i++){
   await sleep(3000);
   const newRows=(await execute(tab,'songs',job.title)).filter(x=>x.matches&&!baseline.has(x.id));
   if(newRows.length>2)throw Error('新規曲IDが2件を超過。自動確定しません');
   if(newRows.length===2){
    const ids=newRows.map(x=>x.id).sort();
    if(confirmed&&confirmed.join()===ids.join()){
     const report={account,id:job.id,status:'done',ids};await chrome.storage.local.set({report});
     const r=await native(account,'report',report);if(!r.ok)throw Error(r.message);
     await chrome.storage.local.remove(['active','report']);await chrome.action.setBadgeText({text:'OK'});return;
    }
    confirmed=ids;
   }else confirmed=null;
  }
  throw Error('2曲のIDを確定できません。再生成は行いません');
 }catch(e){
   await chrome.action.setBadgeText({text:'!'});await chrome.storage.local.set({lastError:String(e.message||e)});
   if(job){
    const pending=(await chrome.storage.local.get('report')).report;
    const report=pending||{account,id:job.id,status:'error',message:String(e.message||e)};
    await chrome.storage.local.set({report});
    try{const r=await native(account,'report',report);if(r.ok)await chrome.storage.local.remove(['active','report']);}catch{}
   }
 }finally{busy=false}
}
chrome.alarms.create('poll',{periodInMinutes:0.5});
chrome.alarms.onAlarm.addListener(a=>{if(a.name==='poll')poll()});
chrome.runtime.onStartup.addListener(poll);
chrome.runtime.onMessage.addListener((m,s,r)=>{if(m?.op==='poll'){poll();r({ok:true})}});
poll();
