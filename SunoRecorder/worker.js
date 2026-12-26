'use strict';
let creation=null;
const state=new Map();
async function doc(){if(!await chrome.offscreen.hasDocument()){creation??=chrome.offscreen.createDocument({url:'offscreen.html',reasons:['BLOBS'],justification:'Assemble WAV from locally captured PCM and user-owned artwork'}).finally(()=>creation=null);await creation;}}
async function off(kind,data){await doc();const r=await chrome.runtime.sendMessage({target:'recorder',kind,...data});if(!r?.ok)throw Error(r?.message||'WAV処理失敗');return r;}
async function status(tab,message,badge,color='#087e73'){state.set(tab,message);await chrome.storage.session.set({['status'+tab]:message});await chrome.action.setBadgeText({tabId:tab,text:badge});await chrome.action.setBadgeBackgroundColor({tabId:tab,color});}
async function save(tab,key,meta,rate,samples){
 const r=await off('finish',{tab,key,meta,rate,samples});
 try{
  const id=await chrome.downloads.download({url:r.url,filename:r.name,saveAs:false,conflictAction:'uniquify'});
  for(let i=0;i<300;i++){
   const [d]=await chrome.downloads.search({id});if(d?.state==='complete'){const done=meta.total>0&&meta.position===meta.total;await status(tab,done?'最終曲保存完了：'+meta.title:'保存完了：'+meta.title,done?'OK':'WAV');return {done};}
   if(d?.state==='interrupted')throw Error('WAV保存中断');await new Promise(r=>setTimeout(r,100));
  }
  throw Error('WAV保存タイムアウト');
 }finally{await off('revoke',{key:r.key}).catch(()=>{});}
}
chrome.tabs.onRemoved.addListener(tab=>{state.delete(tab);chrome.storage.session.remove('status'+tab);chrome.offscreen.hasDocument().then(has=>{if(has)return off('clearTab',{tab});}).catch(()=>{});});
chrome.runtime.onMessage.addListener((m,s,reply)=>{
 if(m.target==='recorder')return;
 (async()=>{
  if(m.kind==='status'){const tab=m.tab;return {message:state.get(tab)||(await chrome.storage.session.get('status'+tab))['status'+tab]||'自動録音待機中'};}
  const tab=s.tab?.id;
  if(!Number.isInteger(tab)||!s.url?.startsWith('https://suno.com/'))throw Error('対象タブではありません');
  if(m.kind!=='discard'&&!(await chrome.storage.local.get('autoRecord')).autoRecord)throw Error('自動録音OFF');
  if(m.kind==='ready'){await status(tab,'自動録音待機中：通常のPlayで開始','ON');return {};}
  if(m.kind==='notice'){await status(tab,m.message,'!','#a32929');return {};}
  if(m.kind==='identified'){await status(tab,'録音中：'+m.meta.title,'REC','#a32929');return {};}
  if(m.kind==='begin'){await off('begin',{tab,key:m.key});await status(tab,'録音中：再生曲ID確認中','REC','#a32929');return {};}
  if(m.kind==='chunk'){await off('chunk',{tab,key:m.key,data:m.data});return {};}
  if(m.kind==='discard'){await off('discard',{tab,key:m.key});await status(tab,m.message,'!','#a32929');return {};}
  if(m.kind==='finish')return save(tab,m.key,m.meta,m.rate,m.samples);
  throw Error('不明な操作');
 })().then(r=>reply({ok:true,...r}),async e=>{if(s.tab?.id!==undefined)await status(s.tab.id,e.message,'!','#a32929').catch(()=>{});reply({ok:false,message:e.message});});return true;
});
