'use strict';
(() => {
const UUID=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const ignored='footer,aside,nav,[role=dialog],[hidden],[aria-hidden=true]';
let session=null;
function visible(n){const r=n.getBoundingClientRect();return r.width>0&&r.height>0&&!n.closest(ignored)&&getComputedStyle(n).visibility!=='hidden';}
function linkID(a){try{const u=new URL(a.href,location.href),id=u.pathname.match(/^\/song\/([^/]+)\/?$/)?.[1];return u.origin===location.origin&&UUID.test(id||'')?id.toLowerCase():'';}catch{return '';}}
function coverID(a){try{const u=new URL(a.currentSrc||a.src,location.href),id=u.pathname.match(/(?:^|\/)image_(?:large_)?([0-9a-f-]+)\.(?:jpeg|jpg|png|webp)$/i)?.[1];return /^https:\/\/cdn[12]\.suno\.ai$/.test(u.origin)&&UUID.test(id||'')?id.toLowerCase():'';}catch{return '';}}
function counts(t){return [...new Set([...t.matchAll(/(?:^|[\s•·・])([0-9][0-9,]*)\s*(?:songs?\b|tracks?\b|曲)(?=$|[\s•·・])/giu)].map(m=>Number(m[1].replace(/,/g,''))))];}
function inPlayer(n){const r=n.getBoundingClientRect();return r.top>=innerHeight-92&&r.height<=80&&!!n.closest('footer,[role=contentinfo],[class*=fixed],[class*=sticky]');}
function hasActiveFilter(root){
 const query=new URLSearchParams(location.search||'');
 if(['q','query','search','filter'].some(k=>(query.get(k)||'').trim()))return true;
 return [...root.querySelectorAll('input[type="search"],input[placeholder],input[aria-label],[role="searchbox"]')].some(n=>{
  const label=[n.getAttribute('type'),n.getAttribute('role'),n.getAttribute('placeholder'),n.getAttribute('aria-label')].filter(Boolean).join(' ');
  return /search|filter|検索|絞り込み/i.test(label)&&String(n.value??n.textContent??'').trim()!=='';
 });
}
function snapshot(){
 const playlist=location.pathname.match(/^\/playlist\/([0-9a-f-]+)\/?$/i)?.[1];
 if(!UUID.test(playlist||''))throw Error('録音対象のプレイリストを開いてください。');
 const root=document.querySelector('main,[role=main]')||document.body;
 const header=(root.innerText||'').split(/\r?\n/).slice(0,50);
 const cut=header.findIndex(t=>/search for a song or style|曲やスタイルを検索|^\d{4,8}\s/i.test(t.trim()));
 const ns=counts(header.slice(0,cut<0?20:cut).join(' '));
 const total=ns.length===1?ns[0]:0;
 const filtered=hasActiveFilter(root);
 const found=new Map();let ambiguous=false;
 for(const a of root.querySelectorAll('a[href*="/song/"],img')){
  const id=a.tagName==='IMG'?coverID(a):linkID(a);if(!id||!visible(a)||inPlayer(a))continue;
  for(let n=a;n&&n!==root;n=n.parentElement){
   if(!visible(n))continue;
   const other=[...n.querySelectorAll('a[href*="/song/"],img')].some(x=>{const k=x.tagName==='IMG'?coverID(x):linkID(x);return k&&k!==id&&visible(x);});if(other||counts(n.innerText||'').length)break;
   const lines=(n.innerText||'').split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
   const durations=[...new Set([...lines.join(' ').matchAll(/(?:^|\s)(\d{1,3}):([0-5]\d)(?=\s|$)/g)].map(m=>Number(m[1])*60+Number(m[2])))];
   if(durations.length!==1||durations[0]===0)continue;
   const link=[...n.querySelectorAll('a[href*="/song/"]')].find(x=>linkID(x)===id&&x.innerText.trim());
   const title=(link?.innerText.trim()||lines.find(x=>/^\d{4,8}\s+\S/.test(x))||lines.find(x=>!/^(?:\d{1,3}:\d{2}|play|remix|more)$/i.test(x))||'').replace(/\s+/g,' ').replace(/\s+V[0-9]+(?:[-.]\w+)*$/i,'');
   if(!title||title.length>180)continue;
   const y=n.getBoundingClientRect().top;
   const old=found.get(id);if(old&&Math.abs(old.y-y)>45)ambiguous=true;
   if(!old)found.set(id,{id,title,duration:durations[0],cover:'https://cdn1.suno.ai/image_large_'+id+'.jpeg',y});
   break;
  }
 }
 const rows=[...found.values()].sort((a,b)=>a.y-b.y).map(({y,...r})=>r);
 const complete=!ambiguous&&total>0&&rows.length===total;
 return {playlist,rows,total,filtered,complete,ordered:!filtered&&complete};
}
const emit=detail=>window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify(detail)}));
const tracks=new Map();let enabled=false;
async function configure(){const data=await chrome.storage.local.get('autoRecord');enabled=data.autoRecord===true;session??=crypto.randomUUID();emit({kind:'config',enabled,token:session,moduleURL:chrome.runtime.getURL('pcm-worklet.js')});if(enabled)chrome.runtime.sendMessage({kind:'ready'}).catch(()=>{});}
chrome.storage.onChanged.addListener((changes,area)=>{if(area==='local'&&changes.autoRecord)configure().catch(()=>{});});
configure().catch(()=>{});
window.addEventListener('DOMContentLoaded',()=>configure().catch(()=>{}),{once:true});
function idFromURL(url){
 try{const u=new URL(url,location.href);if(u.protocol!=='https:'||!/(^|\.)suno\.ai$/i.test(u.hostname))return '';
 const ids=[...new Set((decodeURIComponent(u.pathname).match(/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/ig)||[]).map(v=>v.toLowerCase()))];return ids.length===1?ids[0]:'';
 }catch{return '';}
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
 const mediaId=idFromURL(m.source);
 if(!mediaId)return {message:'個別曲の再生URLから曲IDを確認できません。楽曲ページを再読み込みして、中央のPlayを押してください。'};
 if(mediaId!==pageId)return {message:'現在の詳細ページとは別の曲が再生されようとしています。右側の別曲ではなく、中央のPlayを押してください。'};
 const title=songPageTitle(pageId,m),meta=resolveSongPageIdentity(pageId,mediaId,title,m.duration);
 return meta?{meta}:{message:'個別曲のタイトルを確認できません。対象曲ページを再読み込みしてください。'};
}
function identify(m,t){
 const song=location.pathname.match(/^\/song\/([0-9a-f-]+)\/?$/i)?.[1];
 if(UUID.test(song||''))return identifySongPage(m,t,song.toLowerCase());
 const live=snapshot();if('/playlist/'+live.playlist.replace(/\/$/,'')!==t.playlist.replace(/\/$/,'') )return null;
 // Current visible results, never a larger stale list from before a filter change.
 const snap=live;
 const id=idFromURL(m.source),arts=[...new Set((m.artwork||[]).map(idFromURL).filter(Boolean))];
 // The now-playing mini player can be outside main or not use a footer tag.
 // Require its image to be at the left of the bottom player and have a small size.
 const playerIDs=[...new Set([...document.querySelectorAll('img')].filter(img=>{
  const r=img.getBoundingClientRect();return r.width>0&&r.height>0&&getComputedStyle(img).visibility!=='hidden'&&r.top>=innerHeight-90&&r.left<Math.min(200,innerWidth*.20)&&r.width<=90&&r.height<=90;
 }).map(coverID).filter(Boolean))];
 if(!id)return {message:'再生URLから曲UUIDを取得できません。曲のプレイリストまたは曲の行から再生してください。'};
 let meta=resolvePreflightIdentity(snap,id,arts,playerIDs,m.duration,m.title);
 if(!meta){
  const link=[...document.querySelectorAll('main a[href*="/song/"],[role=main] a[href*="/song/"]')].find(a=>linkID(a)===id&&visible(a)&&!inPlayer(a)&&a.innerText.trim()&&a.innerText.trim().length<=180);
  if(link)meta={id,title:link.innerText.trim(),duration:m.duration||0,playlist:snap.playlist,position:0,total:0,cover:'https://cdn1.suno.ai/image_large_'+id+'.jpeg'};
 }
 if(meta&&snap.filtered&&snap.complete&&snap.rows.at(-1)?.id===id)meta.filteredLast=true;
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
   t={key:m.key,playlist:m.playlist,queue:Promise.resolve(),meta:null,ready:false,preparing:false};
   tracks.set(m.key,t);t.queue=request({kind:'checking',key:m.key}).catch(e=>{t.error=e.message;});
  }
  if(t.preparing||t.ready||t.error)return;
  let result;try{result=identify(m,t);}catch(e){result={message:e.message||'プレイリスト読み取り失敗'};}
  const meta=result?.meta;if(!meta){emit({kind:'preflightProgress',token:session,key:m.key,message:result?.message||'プレイリスト情報を確認中'});return;}
  t.preparing=true;emit({kind:'preflightProgress',token:session,key:m.key,message:'曲ID確認済み。ジャケット取得が完了しませんでした。通信を確認し、曲頭から再試行してください。'});
  const src=m.source;
  t.queue=t.queue.then(async()=>{
   if(tracks.get(m.key)!==t||t.error)return;
   await request({kind:'begin',key:m.key,meta});
   if(tracks.get(m.key)!==t)return;
   t.meta=meta;t.ready=true;
   emit({kind:'preflightResult',token:session,key:m.key,ok:true,source:src,playlist:t.playlist,position:meta.position,single:meta.sourceKind==='song',final:meta.sourceKind==='song'||!!meta.filteredLast||(meta.total>0&&meta.position===meta.total)});
  }).catch(e=>{
   t.error=e.message||String(e);
   if(tracks.get(m.key)===t)emit({kind:'preflightResult',token:session,key:m.key,ok:false,message:t.error+'。対象ページを再読み込みして曲頭から再試行してください。'});
  });
  return;
 }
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
   const r=await request({kind:'finish',key:m.key,meta,rate:m.rate,samples:m.samples,chunks:m.chunks});
   if(r.done)emit({kind:'playlistDone',token:session,playlist:t.playlist});
  });
 }
});
})();

