'use strict';
let session=null, last='待機中', downloadTokens=new Map();
const restored=chrome.storage.session.get(['session','last','downloads']).then(data=>{
  session=data.session||null;last=data.last||last;downloadTokens=new Map(data.downloads||[]);
});
const persist=()=>chrome.storage.session.set({session,last,downloads:[...downloadTokens]});
async function message(tab,msg){const r=await chrome.tabs.sendMessage(tab,msg);if(!r?.ok)throw Error(r?.message||'Sunoプレイヤーを確認できません');return r;}
async function off(kind,data){const r=await chrome.runtime.sendMessage({target:'recorder',kind,...data});if(!r?.ok)throw Error(r?.message||'録音処理に失敗');return r;}
async function badge(text,color='#087e73'){await chrome.action.setBadgeText({text});await chrome.action.setBadgeBackgroundColor({color});}
async function clear(reason){const s=session;session=null;last=reason;
  if(s){await Promise.allSettled([message(s.tab,{kind:'release',token:s.token}),off('cancel',{token:s.token})]);}
  await persist();await badge('!','#9c352d');}
async function start(m){
  if(!m.own)throw Error('録音権限を確認してください');if(session)throw Error('同一プロファイルで録音中です');
  const tab=await chrome.tabs.get(m.tab);if(!tab.url?.startsWith('https://suno.com/'))throw Error('Sunoのタブを選択してください');
  const s=session={tab:m.tab,token:crypto.randomUUID()};last='録音準備中';await persist();
  try{
    // Acquire capture permission while the extension action is invoked.
    if(!await chrome.offscreen.hasDocument())await chrome.offscreen.createDocument({url:'offscreen.html',reasons:['USER_MEDIA','BLOBS'],justification:'User-authorized Suno tab audio recording with embedded metadata'});
    const meta=await message(s.tab,{kind:'prepare',token:s.token});
    if(session!==s)throw Error('録音中止');
    const stream=await chrome.tabCapture.getMediaStreamId({targetTabId:s.tab});
    await off('setup',{token:s.token,stream,meta});if(session!==s){await off('cancel',{token:s.token}).catch(()=>{});throw Error('録音中止');}await off('begin',{token:s.token});
    await message(s.tab,{kind:'play',token:s.token});last='録音中：'+meta.title;await persist();await badge('REC','#a32929');return {message:last};
  }catch(e){if(session===s)await clear(e.message);throw e;}
}
async function finish(s){try{
  const result=await off('finish',{token:s.token});
  const id=await chrome.downloads.download({url:result.url,filename:result.name,conflictAction:'uniquify',saveAs:false});
  downloadTokens.set(id,s.token);session=null;last='録音完了、WAV保存中';await persist();await badge('WAV');
  const [d]=await chrome.downloads.search({id});if(d?.state==='complete'||d?.state==='interrupted')await downloadDone(id,d.state);
}catch(e){await clear(e.message);}}
async function downloadDone(id,state){const token=downloadTokens.get(id);if(!token)return;downloadTokens.delete(id);await off('revoke',{token}).catch(()=>{});last=state==='complete'?'WAV保存完了（曲ID・表紙込み）':'WAV保存失敗';await persist();await badge(state==='complete'?'OK':'!',state==='complete'?'#087e73':'#9c352d');}
chrome.downloads.onChanged.addListener(d=>{if(['complete','interrupted'].includes(d.state?.current))restored.then(()=>downloadDone(d.id,d.state.current)).catch(()=>{});});
chrome.tabs.onRemoved.addListener(id=>{restored.then(()=>{if(session?.tab===id)return clear('タブが閉じたため中止');}).catch(()=>{});});
chrome.runtime.onMessage.addListener((m,s,respond)=>{
  if(m.target==='recorder')return;
  (async()=>{
    await restored;
    if(m.kind==='status')return {message:last};
    if(m.kind==='start')return await start(m);
    if(m.kind==='cancel'){await clear('録音中止（保存なし）');return {message:last};}
    if(!session||session.token!==m.token)return {message:'対象外'};
    if((m.kind==='pageEnd'||m.kind==='pageAbort')&&s.tab?.id!==session.tab)return {message:'対象外'};
    if(m.kind==='pageEnd'){if(session.finishing)return {message:last};session.finishing=true;await persist();await finish(session);return {message:last};}
    if(m.kind==='pageAbort'||m.kind==='recordError'){await clear(m.message);return {message:last};}
    return {message:'対象外'};
  })().then(respond,e=>respond({message:e.message}));return true;
});
