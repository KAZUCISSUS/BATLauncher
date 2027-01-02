'use strict';
let creation=null;
const states=new Map(),queues=new Map();
async function doc(){if(!await chrome.offscreen.hasDocument()){creation??=chrome.offscreen.createDocument({url:'offscreen.html',reasons:['BLOBS'],justification:'Assemble recorded PCM and artwork as WAV'}).finally(()=>creation=null);await creation;}}
async function off(kind,data){await doc();const r=await chrome.runtime.sendMessage({target:'recorder',kind,...data});if(!r?.ok)throw Error(r?.message||'WAV処理失敗');return r;}
async function get(tab){if(!states.has(tab)){const k='recorderStatus'+tab;states.set(tab,(await chrome.storage.session.get(k))[k]||{active:null,jobs:[],message:'自動録音待機中'});}return states.get(tab);}
const terminal=new Set(['saved','stopped','error']);
function display(s){
 const j=s.jobs.find(x=>x.key===s.active);
 if(j&&!terminal.has(j.phase)){
  if(j.phase==='checking')return ['…','曲ID・ジャケット確認中（最大6秒）','#805a12'];
  if(j.phase==='recording')return ['REC','録音中：'+j.title,'#a32929'];
  if(j.phase==='starting')return ['…','音声取得待ち：'+(j.title||'曲ID確認中'),'#805a12'];
 }
 if(s.jobs.some(x=>x.phase==='saving'))return ['SAVE','WAV保存中','#256aa0'];
 const last=s.jobs[0];
 if(last?.phase==='error')return ['!','失敗：'+last.message,'#a32929'];
 if(last?.phase==='saved')return [last.message.includes('⚠')?'⚠':'OK','保存完了：'+last.message,last.message.includes('⚠')?'#805a12':'#087e73'];
 if(last?.phase==='stopped')return ['ON','録音停止：'+last.message,'#087e73'];
 return ['ON',s.message||'自動録音待機中','#087e73'];
}
function change(tab,fn){
 const old=queues.get(tab)||Promise.resolve();
 const next=old.catch(()=>{}).then(async()=>{
  const s=await get(tab);fn(s);s.jobs=s.jobs.filter((j,i)=>i<12||!terminal.has(j.phase));
  const [badge,message,color]=display(s);s.display=message;
  await chrome.storage.session.set({['recorderStatus'+tab]:s});await chrome.action.setBadgeText({tabId:tab,text:badge});await chrome.action.setBadgeBackgroundColor({tabId:tab,color});
  return s;
 });queues.set(tab,next);return next;
}
function job(s,key){return s.jobs.find(x=>x.key===key);}
function transition(s,key,phase,message=''){
 let j=job(s,key);
 if(!j){j={key,phase,title:'',message:''};s.jobs.unshift(j);}
 if(terminal.has(j.phase)&&j.phase!==phase)return;
 // A late PCM/identity notification can never turn a stopped job back to REC.
 if(j.phase==='saving'&&['checking','starting','recording'].includes(phase))return;
 j.phase=phase;j.message=message;
 if(phase==='checking'||phase==='starting'||phase==='recording')s.active=key;else if(s.active===key)s.active=null;
}
async function save(tab,key,meta,rate,samples,chunks){
 await change(tab,s=>transition(s,key,'saving'));
 const r=await off('finish',{tab,key,meta,rate,samples,chunks});
 try{
  const id=await chrome.downloads.download({url:r.url,filename:r.name,saveAs:false,conflictAction:'uniquify'});
  for(let i=0;i<300;i++){
   const [d]=await chrome.downloads.search({id});
   if(d?.state==='complete'){await change(tab,s=>transition(s,key,'saved',(d.filename||r.name)+' ／ 録音 '+r.recordedDuration.toFixed(2)+'秒'+(Number.isFinite(r.sourceDuration)?'（元曲 '+r.sourceDuration.toFixed(2)+'秒）':'')+(Number.isFinite(r.sourceDuration)&&Math.abs(r.recordedDuration-r.sourceDuration)>.5?' ⚠ 元曲との時間差 '+Math.abs(r.recordedDuration-r.sourceDuration).toFixed(2)+'秒（要確認）':'')));return {};}
   if(d?.state==='interrupted')throw Error('WAV保存中断：'+(d.error||'原因不明'));await new Promise(r=>setTimeout(r,100));
  }
  throw Error('WAV保存タイムアウト');
 }finally{await off('revoke',{key:r.key}).catch(()=>{});}
}
chrome.tabs.onRemoved.addListener(tab=>{states.delete(tab);queues.delete(tab);chrome.storage.session.remove('recorderStatus'+tab);chrome.offscreen.hasDocument().then(has=>{if(has)return off('clearTab',{tab});}).catch(()=>{});});
chrome.runtime.onMessage.addListener((m,s,reply)=>{
 if(m.target==='recorder')return;
 (async()=>{
  if(m.kind==='status'){const st=await get(m.tab);return {message:display(st)[1],jobs:st.jobs};}
  const tab=s.tab?.id;
  if(!Number.isInteger(tab)||!s.url?.startsWith('https://suno.com/'))throw Error('対象タブではありません');
  if(!['discard','ending','error'].includes(m.kind)&&!(await chrome.storage.local.get('autoRecord')).autoRecord)throw Error('自動録音OFF');
  if(m.kind==='ready'){await change(tab,st=>{st.message='自動録音待機中';});return {};}
  if(m.kind==='notice'){await change(tab,st=>{st.message=m.message;if(m.key&&job(st,m.key))transition(st,m.key,'error',m.message);});return {};}
  if(m.kind==='stopped'){await change(tab,st=>transition(st,m.key,'stopped',m.message));return {};}
  if(m.kind==='checking'){await change(tab,st=>transition(st,m.key,'checking'));return {};}
  if(m.kind==='begin'){
   if(!m.meta?.id||!m.meta?.title)throw Error('曲ID・タイトル未確認');
   await change(tab,st=>{transition(st,m.key,'checking');const j=job(st,m.key);if(j)j.title=m.meta.title;});
   await off('begin',{tab,key:m.key,meta:m.meta});
   await change(tab,st=>transition(st,m.key,'starting'));return {};
  }
  if(m.kind==='audio'){await change(tab,st=>{const j=job(st,m.key);if(j?.title&&['starting','recording'].includes(j.phase))transition(st,m.key,'recording');else if(!j||!j.title)throw Error('曲ID未確認のため録音不可');});return {};}
  if(m.kind==='identified'){await change(tab,st=>{const j=job(st,m.key);if(j)j.title=m.meta.title;});return {};}
  if(m.kind==='ending'){await change(tab,st=>transition(st,m.key,m.complete?'saving':'stopped',m.complete?'':'再生停止'));return {};}
  if(m.kind==='chunk'){await off('chunk',{tab,key:m.key,data:m.data,seq:m.seq,start:m.start});return {};}
  if(m.kind==='discard'){await off('discard',{tab,key:m.key});await change(tab,st=>{const j=job(st,m.key);if(j?.phase==='stopped'){j.message=m.message;return;}transition(st,m.key,'error',m.message);});return {};}
  if(m.kind==='error'){await change(tab,st=>transition(st,m.key,'error',m.message));return {};}
  if(m.kind==='finish')return save(tab,m.key,m.meta,m.rate,m.samples,m.chunks);
  throw Error('不明な操作');
 })().then(r=>reply({ok:true,...r}),async e=>{if(s.tab?.id!==undefined)await change(s.tab.id,st=>{if(m.key)transition(st,m.key,'error',e.message);else st.message=e.message;}).catch(()=>{});reply({ok:false,message:e.message});});return true;
});

