'use strict';
let session=null,last='待機中',downloads=new Map();
const restored=chrome.storage.session.get(['session','last','downloads']).then(d=>{session=d.session||null;last=d.last||last;downloads=new Map(d.downloads||[]);});
const persist=()=>chrome.storage.session.set({session,last,downloads:[...downloads]});
async function page(tab,msg){const r=await chrome.tabs.sendMessage(tab,msg);if(!r?.ok)throw Error(r?.message||'Sunoを再読み込みしてください');return r;}
async function off(kind,data){const r=await chrome.runtime.sendMessage({target:'recorder',kind,...data});if(!r?.ok)throw Error(r?.message||'録音処理に失敗');return r;}
async function badge(text,color='#087e73'){await chrome.action.setBadgeText({text});await chrome.action.setBadgeBackgroundColor({color});}
async function status(message,text,color){last=message;await persist();await badge(text,color);}
async function clear(reason){const s=session;session=null;if(s)await Promise.allSettled([page(s.tab,{kind:'release',token:s.token}),off('cancel',{token:s.token})]);await status(reason,'!','#9c352d');}
async function start(m){
 if(!m.own)throw Error('録音権限を確認してください');if(session)throw Error('同一プロファイルで録音中です');
 const tab=await chrome.tabs.get(m.tab);if(!tab.url?.startsWith('https://suno.com/playlist/'))throw Error('Sunoのプレイリストを開いてください');
 const s=session={tab:m.tab,token:crypto.randomUUID(),index:0,phase:'setup'};
 try{
  await status('録音準備中','…');
  if(!await chrome.offscreen.hasDocument())await chrome.offscreen.createDocument({url:'offscreen.html',reasons:['USER_MEDIA','BLOBS'],justification:'User-authorized playlist audio recording'});
  const snap=await page(s.tab,{kind:'snapshot'});s.rows=snap.rows;s.playlist=snap.playlist;
  if(!s.rows?.length||s.rows.length>1000||new Set(s.rows.map(r=>r.id)).size!==s.rows.length)throw Error('プレイリストの曲IDが不正です');
  const stream=await chrome.tabCapture.getMediaStreamId({targetTabId:s.tab});
  await off('setup',{token:s.token,stream});
  s.phase='waiting';await page(s.tab,{kind:'arm',token:s.token,rows:s.rows});
  await status('録音待機中：プレイリストの Play を押してください（0/'+s.rows.length+'）','0/'+s.rows.length);
  return {ok:true,message:last};
 }catch(e){await clear(e.message);throw e;}
}
async function prepare(s,m){
 const row=s.rows[s.index];
 if(s.phase!=='waiting'||!row||row.id!==m.id||m.position!==s.index+1||!Number.isFinite(m.duration)||Math.abs(row.duration-m.duration)>1.5)throw Error('曲ID・順番・曲長が一致しません');
 const meta={...row,duration:m.duration,playlist:s.playlist,position:m.position};
 await off('begin',{token:s.token,meta});
 s.phase='recording';await status('録音中 '+m.position+'/'+s.rows.length+'：'+row.title,'REC','#a32929');
 return {ok:true};
}
async function finish(s,m){
 const row=s.rows[s.index];
 if(s.phase!=='recording'||row?.id!==m.id||m.position!==s.index+1)throw Error('録音終了の曲IDが一致しません');
 const result=await off('finish',{token:s.token});
 let id;try{id=await chrome.downloads.download({url:result.url,filename:result.name,conflictAction:'uniquify',saveAs:false});}
 catch(e){await off('revoke',{key:result.key}).catch(()=>{});throw e;}
 downloads.set(id,{key:result.key,token:s.token,position:m.position});
 // Do not advance until this download actually completes. The next play is gated.
 await persist();
 let complete=false;
 for(let i=0;i<200;i++){
  const [d]=await chrome.downloads.search({id});
  if(d?.state==='complete'){complete=true;break;}
  if(d?.state==='interrupted')break;
  await new Promise(r=>setTimeout(r,100));
 }
 downloads.delete(id);await off('revoke',{key:result.key}).catch(()=>{});
 if(!complete)throw Error('WAV保存が完了しませんでした（'+m.position+'曲目）');
 s.index++;s.phase='waiting';
 if(s.index===s.rows.length){
  await off('cancel',{token:s.token});session=null;await status('全'+s.index+'曲の録音・タグ・表紙保存完了','OK');
 }else await status(s.index+'/'+s.rows.length+'曲保存済み：次の曲を待機中',s.index+'/'+s.rows.length);
 return {ok:true};
}
let queue=Promise.resolve();
function enqueue(fn){const p=queue.then(()=>restored).then(fn);queue=p.catch(()=>{});return p;}
chrome.tabs.onRemoved.addListener(id=>enqueue(()=>{if(session?.tab===id)return clear('タブが閉じたため中止');}));
chrome.tabs.onUpdated.addListener((id,c)=>{if(c.status==='loading')enqueue(()=>{if(session?.tab===id)return clear('ページが再読み込みされたため中止');});});
chrome.runtime.onMessage.addListener((m,s,respond)=>{
 if(m.target==='recorder')return;
 if(m.kind==='status'){restored.then(()=>respond({ok:true,message:last,active:!!session}));return true;}
 enqueue(async()=>{
  if(m.kind==='start')return start(m);
  if(m.kind==='cancel'){await clear('録音中止（保存済みの曲は保持）');return {ok:true,message:last};}
  const current=session;if(!current||current.token!==m.token)return {ok:false,message:'録音セッションがありません'};
  if(m.kind!=='recordError'&&s.tab?.id!==current.tab)return {ok:false,message:'対象タブではありません'};
  try{
   if(m.kind==='prepare')return await prepare(current,m);
   if(m.kind==='end')return await finish(current,m);
   if(m.kind==='abort'||m.kind==='recordError'){await clear(m.message);return {ok:true,message:last};}
   return {ok:false,message:'対象外'};
  }catch(e){await clear(e.message);throw e;}
 }).then(respond,e=>respond({ok:false,message:e.message}));
 return true;
});
