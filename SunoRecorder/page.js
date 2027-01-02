'use strict';
(() => {
const UUID=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const ignored='footer,aside,nav,[role=dialog],[hidden],[aria-hidden=true]';
let session=null;
function visible(n){const r=n.getBoundingClientRect();return r.width>0&&r.height>0&&!n.closest(ignored)&&getComputedStyle(n).visibility!=='hidden';}
function linkID(a){try{const u=new URL(a.href,location.href),id=u.pathname.match(/^\/song\/([^/]+)\/?$/)?.[1];return u.origin===location.origin&&UUID.test(id||'')?id.toLowerCase():'';}catch{return '';}}
function coverID(a){try{let u=new URL(a.currentSrc||a.src,location.href);if(u.origin===location.origin&&u.pathname==='/_next/image')u=new URL(u.searchParams.get('url')||'',location.href);const id=u.pathname.match(/(?:^|\/)image_(?:large_)?([0-9a-f-]+)\.(?:jpeg|jpg|png|webp)$/i)?.[1];return /^https:\/\/cdn[12]\.suno\.ai$/.test(u.origin)&&UUID.test(id||'')?id.toLowerCase():'';}catch{return '';}}
function inPlayer(n){const r=n.getBoundingClientRect();return r.top>=innerHeight-92&&r.height<=80&&!!n.closest('footer,[role=contentinfo],[class*=fixed],[class*=sticky]');}
function snapshot(targetId){
 const playlist=location.pathname.match(/^\/playlist\/([0-9a-f-]+)\/?$/i)?.[1];
 if(!UUID.test(playlist||''))throw Error('録音対象のプレイリストを開いてください。');
 const root=document.querySelector('main,[role=main]')||document.body;
 const found=new Map();
 for(const a of root.querySelectorAll('a[href*="/song/"],img')){
  const id=a.tagName==='IMG'?coverID(a):linkID(a);if(id!==targetId||!visible(a)||inPlayer(a))continue;
  for(let n=a;n&&n!==root;n=n.parentElement){
   if(!visible(n))continue;
   const other=[...n.querySelectorAll('a[href*="/song/"],img')].some(x=>{const k=x.tagName==='IMG'?coverID(x):linkID(x);return k&&k!==id&&visible(x);});if(other)break;
   const lines=(n.innerText||'').split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
   const durations=[...new Set([...lines.join(' ').matchAll(/(?:^|\s)(\d{1,3}):([0-5]\d)(?=\s|$)/g)].map(m=>Number(m[1])*60+Number(m[2])))];
   if(durations.length!==1||durations[0]===0)continue;
   const link=[...n.querySelectorAll('a[href*="/song/"]')].find(x=>linkID(x)===id&&x.innerText.trim());
   const title=(link?.innerText.trim()||lines.find(x=>/^\d{4,8}\s+\S/.test(x))||lines.find(x=>!/^(?:\d{1,3}:\d{2}|play|remix|more)$/i.test(x))||'').replace(/\s+/g,' ').replace(/\s+V[0-9]+(?:[-.]\w+)*$/i,'');
   if(!title||title.length>180)continue;
   if(!found.has(id))found.set(id,{id,title,duration:durations[0],cover:'https://cdn1.suno.ai/image_large_'+id+'.jpeg'});
   break;
  }
 }
 return {playlist,rows:[...found.values()]};
}
const emit=detail=>window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify(detail)}));
const tracks=new Map();let enabled=false;
async function configure(){const data=await chrome.storage.local.get('autoRecord');enabled=data.autoRecord===true;session??=crypto.randomUUID();emit({kind:'config',enabled,token:session,moduleURL:chrome.runtime.getURL('pcm-worklet.js')});if(enabled)chrome.runtime.sendMessage({kind:'ready'}).catch(()=>{});}
chrome.storage.onChanged.addListener((changes,area)=>{if(area==='local'&&changes.autoRecord)configure().catch(()=>{});});
configure().catch(()=>{});
window.addEventListener('DOMContentLoaded',()=>configure().catch(()=>{}),{once:true});
function idFromURL(url){
 try{const u=new URL(url,location.href);
  if(u.protocol!=='https:')return '';
  if(u.origin===location.origin&&u.pathname==='/_next/image')return idFromURL(u.searchParams.get('url')||'');
  if(!/(^|\.)suno\.ai$/i.test(u.hostname))return '';
  const ids=[...new Set((decodeURIComponent(u.pathname).match(/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/ig)||[]).map(v=>v.toLowerCase()))];return ids.length===1?ids[0]:'';
 }catch{return '';}
}
let selected=null,previousId='';
document.addEventListener('click',e=>{
 if(!e.isTrusted)return;
 const root=document.querySelector('main,[role=main]')||document.body;
 const target=e.target,button=target?.closest?.('button,[role=button]');
 const label=[button?.getAttribute('aria-label'),button?.getAttribute('title'),button?.textContent].filter(Boolean).join(' ');
 // Only a play control or its cover, never a like/menu button.
 if(button&&!/play|再生/i.test(label)&&label.trim())return;
 for(let n=target;n&&n!==root&&n!==document.body;n=n.parentElement){
  const ids=[...new Set([...n.querySelectorAll?.('a[href*="/song/"],img')||[]].map(x=>x.tagName==='IMG'?coverID(x):linkID(x)).filter(Boolean))];
  if(ids.length>1)break;
  if(ids.length===1){selected={id:ids[0],path:location.pathname,at:Date.now()};return;}
 }
 const pageId=location.pathname.match(/^\/song\/([0-9a-f-]+)\/?$/i)?.[1];
 if(UUID.test(pageId||'')&&button&&/play|再生/i.test(label)&&root.contains(button)&&!button.closest('aside,footer,[role=dialog]'))selected={id:pageId.toLowerCase(),path:location.pathname,at:Date.now()};
},true);
function activeIds(){
 return [...new Set([...(document.querySelectorAll?.('img')||[])].filter(img=>{
  const r=img.getBoundingClientRect();return r.width>0&&r.height>0&&getComputedStyle(img).visibility!=='hidden'&&r.top>=innerHeight-100&&r.left<Math.min(240,innerWidth*.25)&&r.width<=110&&r.height<=110;
 }).map(coverID).filter(Boolean))];
}
function activeId(m,t,expected=''){
 if(!m.playing)return '';
 const media=idFromURL(m.source);
 if(media)return t.selected?.id&&t.selected.id!==media?'':media;
 const arts=[...new Set((m.artwork||[]).map(idFromURL).filter(Boolean))],player=activeIds();
 const click=t.selected?.id||'';
 // Explicit selection can identify the song if actual playback begins and
 // any available now-playing artwork agrees, not the previously playing one.
 if(click&&(!expected||click===expected)){
  if((arts.length===0||arts.includes(click))&&(player.length===0||player.includes(click)))return click;
 }
 const common=arts.filter(x=>player.includes(x));
 if(common.length===1&&(!previousId||common[0]!==previousId||common[0]===click))return common[0];
 // A new MediaSession artwork (or the newly changed main player cover) is
 // authoritative only when it switched from the prior confirmed song.
 if(arts.length===1&&(!player.length||player.includes(arts[0]))&&arts[0]!==previousId&&
    (previousId||!t.initialArts.includes(arts[0])||expected===arts[0]))return arts[0];
 if(player.length===1&&!arts.length&&player[0]!==previousId&&
    (previousId||!t.initialPlayer.includes(player[0])||expected===player[0]))return player[0];
 return '';
}
function songPageTitle(pageId,m){
 const root=document.querySelector('main,[role=main]')||document.body;
 const good=t=>typeof t==='string'&&t.trim()&&t.trim().length<=180&&!/(?:\.\.\.|…)$/.test(t.trim())&&!/^(?:suno|song|歌曲|楽曲|play|lyrics|comments|styles)$/i.test(t.trim());
 const text=n=>[n.textContent,n.getAttribute('title'),n.getAttribute('aria-label')].find(good)?.trim()||'';
 const headings=[...root.querySelectorAll('h1,[role=heading][aria-level="1"]')].filter(n=>visible(n)&&!inPlayer(n)).map(text).filter(Boolean);
 if(new Set(headings).size===1)return headings[0];
 // A heading near the exact page cover can be used even if the layout has no h1.
 for(const img of root.querySelectorAll('img')){
  if(coverID(img)!==pageId||!visible(img)||inPlayer(img))continue;
  for(let n=img.parentElement;n&&n!==root;n=n.parentElement){
   if([...n.querySelectorAll('img')].some(x=>{const id=coverID(x);return id&&id!==pageId&&visible(x);}))break;
   const titles=[...n.querySelectorAll('h1,h2,[role=heading],[data-testid*="title"]')].filter(x=>visible(x)&&!inPlayer(x)).map(text).filter(Boolean);
   if(new Set(titles).size===1)return titles[0];
  }
 }
 // MediaSession title is usable only if its artwork identifies this exact song.
 if((m.artwork||[]).map(idFromURL).includes(pageId)&&good(m.title))return m.title.trim();
 const tabTitle=(document.title||'').replace(/\s*[|–—-]\s*Suno\s*$/i,'').trim();
 if(good(tabTitle)&&tabTitle!==document.title)return tabTitle;
 return '';
}
function identifySongPage(m,t,pageId){
 if(location.pathname.replace(/\/$/,'')!==t.playlist.replace(/\/$/,''))return {message:'曲ページが切り替わりました。対象曲のPlayを押し直してください。'};
 const mediaId=activeId(m,t,pageId);
 if(!mediaId)return {message:'再生中の曲のジャケットを確認できません。中央のPlayから曲頭で再試行してください。'};
 if(mediaId!==pageId)return {message:'現在の詳細ページとは別の曲が再生されようとしています。右側の別曲ではなく、中央のPlayを押してください。'};
 const title=songPageTitle(pageId,m),meta=resolveSongPageIdentity(pageId,mediaId,title,m.duration);
 return meta?{meta}:{message:'個別曲のタイトルを確認できません。対象曲ページを再読み込みしてください。'};
}
function identify(m,t){
 const song=location.pathname.match(/^\/song\/([0-9a-f-]+)\/?$/i)?.[1];
 if(UUID.test(song||''))return identifySongPage(m,t,song.toLowerCase());
 const id=activeId(m,t),arts=[...new Set((m.artwork||[]).map(idFromURL).filter(Boolean))];
 // The now-playing mini player can be outside main or not use a footer tag.
 // Require its image to be at the left of the bottom player and have a small size.
 const playerIDs=activeIds();
 if(!id)return {message:'再生中の曲のジャケット・曲IDを確認しています。曲の行から再試行してください。'};
 const snap=snapshot(id);if('/playlist/'+snap.playlist!==t.playlist.replace(/\/$/,''))return null;
 let meta=resolvePreflightIdentity(snap,id,arts,playerIDs,m.duration,m.title);
 if(!meta){
  const link=[...document.querySelectorAll('main a[href*="/song/"],[role=main] a[href*="/song/"]')].find(a=>linkID(a)===id&&visible(a)&&!inPlayer(a)&&a.innerText.trim()&&a.innerText.trim().length<=180);
  if(link)meta={id,title:link.innerText.trim(),duration:m.duration||0,playlist:snap.playlist,position:0,total:0,cover:'https://cdn1.suno.ai/image_large_'+id+'.jpeg'};
 }
 
 return meta?{meta}:{message:'曲UUIDは取得済みですが、同じIDのタイトル・プレイリスト行を確認できません。対象曲が表示される位置までスクロールし、再生してください。'};
}
function enqueue(t,fn){t.queue=t.queue.then(fn).catch(e=>{t.error=e.message||String(e);emit({kind:'abortRecording',token:session,key:t.key,message:t.error+'。曲頭から再試行してください。'});chrome.runtime.sendMessage({kind:'error',key:t.key,message:t.error}).catch(()=>{});});}
async function request(m){const r=await chrome.runtime.sendMessage(m);if(!r?.ok)throw Error(r?.message||'録音処理失敗');return r;}
function base64(bytes){const a=new Uint8Array(bytes);if(typeof a.toBase64==='function')return a.toBase64();let s='';for(let i=0;i<a.length;i+=8192)s+=String.fromCharCode(...a.subarray(i,i+8192));return btoa(s);}
window.addEventListener('message',e=>{
 if(e.source!==window||e.origin!==location.origin)return;
 const m=e.data;if(!m||m.sunoRecorder!==session)return;
 if(m.kind==='notice'){chrome.runtime.sendMessage({kind:'notice',message:m.message}).catch(()=>{});return;}
 if(m.kind==='preflight'){
  if(!enabled||!/^\/(?:playlist|song)\/[0-9a-f-]+\/?$/i.test(m.playlist)||!UUID.test(m.key))return;
  let t=tracks.get(m.key);
  if(!t){
   t={key:m.key,playlist:m.playlist,queue:Promise.resolve(),meta:null,ready:false,preparing:false,initialArts:(m.artwork||[]).map(idFromURL).filter(Boolean),initialPlayer:activeIds(),selected:selected&&selected.path===m.playlist&&Date.now()-selected.at<1500?selected:null};selected=null;
   tracks.set(m.key,t);t.queue=request({kind:'checking',key:m.key}).catch(e=>{t.error=e.message;});
  }
  if(t.preparing||t.ready||t.error)return;
  let result;try{result=identify(m,t);}catch(e){result={message:e.message||'プレイリスト読み取り失敗'};}
  const meta=result?.meta;if(!meta){emit({kind:'preflightProgress',token:session,key:m.key,message:result?.message||'プレイリスト情報を確認中'});return;}
  if((m.completed||[]).includes(meta.id)){t.preparing=true;emit({kind:'preflightResult',token:session,key:m.key,ok:true,repeat:true,id:meta.id,source:m.source,playlist:t.playlist});return;}
  t.preparing=true;emit({kind:'preflightProgress',token:session,key:m.key,message:'曲ID確認済み。ジャケット取得が完了しませんでした。通信を確認し、曲頭から再試行してください。'});
  const src=m.source;
  t.queue=t.queue.then(async()=>{
   if(tracks.get(m.key)!==t||t.error)return;
   await request({kind:'begin',key:m.key,meta});
   if(tracks.get(m.key)!==t)return;
   t.meta=meta;t.ready=true;previousId=meta.id;
   emit({kind:'preflightResult',token:session,key:m.key,ok:true,source:src,playlist:t.playlist,position:meta.position,single:meta.sourceKind==='song',id:meta.id});
  }).catch(e=>{
   t.error=e.message||String(e);
   if(tracks.get(m.key)===t)emit({kind:'preflightResult',token:session,key:m.key,ok:false,message:t.error+'。対象ページを再読み込みして曲頭から再試行してください。'});
  });
  return;
 }
 if(m.kind==='repeatEnd'){tracks.delete(m.key);request({kind:'stopped',key:m.key,message:'録音済みの曲に戻ったため終了'}).catch(()=>{});return;}
 if(m.kind==='preflightCancel'){
  const t=tracks.get(m.key);if(t){tracks.delete(m.key);request({kind:'error',key:m.key,message:m.message||'録音前確認を中止しました。'}).catch(()=>{});t.queue.finally(()=>request({kind:'discard',key:m.key,message:m.message||'録音前確認を中止しました。'})).catch(()=>{});}
  else request({kind:'error',key:m.key,message:m.message||'録音前確認失敗'}).catch(()=>{});
  return;
 }
 const t=tracks.get(m.key);if(!t||!t.ready)return;
 if(m.kind==='start')return;
 if(m.kind==='audio'){enqueue(t,()=>request({kind:'audio',key:m.key}));return;}
 if(m.kind==='ending'){chrome.runtime.sendMessage({kind:'ending',key:m.key,complete:m.complete}).catch(()=>{});return;}
 if(m.kind==='pcm'){
  if(!(m.bytes instanceof ArrayBuffer)||!m.bytes.byteLength||m.bytes.byteLength>1048576){t.error='録音PCM転送サイズ不正';emit({kind:'abortRecording',token:session,key:t.key,message:t.error});return;}
  // begin has already prepared the offscreen document; send PCM directly.
  enqueue(t,()=>request({target:'recorder',kind:'chunk',key:m.key,data:base64(m.bytes),seq:m.seq,start:m.start}));return;
 }
 if(m.kind==='finish'||m.kind==='discard'){
  tracks.delete(m.key);
  enqueue(t,async()=>{
   if(m.kind==='discard'||t.error||!t.meta){await request({kind:'discard',key:m.key,message:t.error||m.message||'再生曲IDとジャケットを特定できなかったため保存しません。'});return;}
   const meta={...t.meta,duration:m.duration};
   await request({kind:'finish',key:m.key,meta,rate:m.rate,samples:m.samples,chunks:m.chunks});
  });
 }
});
})();

