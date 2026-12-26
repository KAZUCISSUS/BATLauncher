'use strict';
(() => {
const UUID=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const ignored='footer,aside,nav,[role=dialog],[hidden],[aria-hidden=true]';
let session=null;
function visible(n){const r=n.getBoundingClientRect();return r.width>0&&r.height>0&&!n.closest(ignored)&&getComputedStyle(n).visibility!=='hidden';}
function linkID(a){try{const u=new URL(a.href,location.href),id=u.pathname.match(/^\/song\/([^/]+)\/?$/)?.[1];return u.origin===location.origin&&UUID.test(id||'')?id.toLowerCase():'';}catch{return '';}}
function coverID(a){try{const u=new URL(a.currentSrc||a.src,location.href),id=u.pathname.match(/^\/image_(?:large_)?([0-9a-f-]+)\.(?:jpeg|jpg|png|webp)$/i)?.[1];return /^https:\/\/cdn[12]\.suno\.ai$/.test(u.origin)&&UUID.test(id||'')?id.toLowerCase():'';}catch{return '';}}
function counts(t){return [...new Set([...t.matchAll(/(?:^|[\s•·・])([0-9][0-9,]*)\s*(?:songs?\b|tracks?\b|曲)(?=$|[\s•·・])/giu)].map(m=>Number(m[1].replace(/,/g,''))))];}
function snapshot(){
 const playlist=location.pathname.match(/^\/playlist\/([0-9a-f-]+)\/?$/i)?.[1];
 if(!UUID.test(playlist||''))throw Error('録音対象のプレイリストを開いてください。');
 const root=document.querySelector('main,[role=main]')||document.body;
 const header=(root.innerText||'').split(/\r?\n/).slice(0,50);
 const cut=header.findIndex(t=>/search for a song or style|曲やスタイルを検索|^\d{4,8}\s/i.test(t.trim()));
 const ns=counts(header.slice(0,cut<0?20:cut).join(' '));
 if(ns.length!==1||!ns[0])throw Error('プレイリストの曲数が確認できません。');
 const found=new Map();let ambiguous=false;
 for(const a of root.querySelectorAll('a[href*="/song/"],img')){
  const id=a.tagName==='IMG'?coverID(a):linkID(a);if(!id||!visible(a))continue;
  for(let n=a;n&&n!==root;n=n.parentElement){
   if(!visible(n))continue;
   const other=[...n.querySelectorAll('a[href*="/song/"],img')].some(x=>{const k=x.tagName==='IMG'?coverID(x):linkID(x);return k&&k!==id&&visible(x);});if(other||counts(n.innerText||'').length)break;
   const lines=(n.innerText||'').split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
   const durations=[...new Set([...lines.join(' ').matchAll(/(?:^|\s)(\d{1,3}):([0-5]\d)(?=\s|$)/g)].map(m=>Number(m[1])*60+Number(m[2])))];
   if(durations.length!==1||durations[0]===0)continue;
   const link=[...n.querySelectorAll('a[href*="/song/"]')].find(x=>linkID(x)===id&&x.innerText.trim());
   const title=(link?.innerText.trim()||lines.find(x=>/^\d{4,8}\s+\S/.test(x))||lines.find(x=>!/^(?:\d{1,3}:\d{2}|play|remix|more)$/i.test(x))||'').replace(/\s+/g,' ');
   if(!title||title.length>180)continue;
   const y=n.getBoundingClientRect().top;
   const old=found.get(id);if(old&&Math.abs(old.y-y)>45)ambiguous=true;
   if(!old)found.set(id,{id,title,duration:durations[0],cover:'https://cdn1.suno.ai/image_large_'+id+'.jpeg',y});
   break;
  }
 }
 const rows=[...found.values()].sort((a,b)=>a.y-b.y).map(({y,...r})=>r);
 if(ambiguous||rows.length!==ns[0])throw Error('プレイリストの全曲を確認できません（'+rows.length+'/'+ns[0]+'）。絞り込みを解除してください。');
 return {playlist,rows};
}
const emit=(detail)=>window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify(detail)}));
chrome.runtime.onMessage.addListener((m,s,reply)=>{
 try{
  if(m.kind==='snapshot'){reply({ok:true,...snapshot()});return;}
  if(m.kind==='arm'){let ready=false;const ack=e=>{if(e.detail===m.token)ready=true;};window.addEventListener('suno-recorder-ready',ack);session=m.token;emit({kind:'arm',token:m.token,rows:m.rows});window.removeEventListener('suno-recorder-ready',ack);if(!ready){session=null;throw Error('Sunoページを再読み込みしてください。');}reply({ok:true});return;}
  if(m.kind==='release'){if(session===m.token){emit({kind:'release',token:m.token});session=null;}reply({ok:true});}
 }catch(e){reply({ok:false,message:e.message});}
});
window.addEventListener('suno-recorder-event',async e=>{
 let m;try{m=JSON.parse(e.detail);}catch{return;}
 if(!session||m.token!==session)return;
 if(m.kind==='advance'){
  // Fallback only when the normal playlist auto-next did not start.
  const root=document.querySelector('main,[role=main]')||document.body;
  const buttons=new Set();
  for(const img of root.querySelectorAll('img')){
   if(coverID(img)!==m.id||!visible(img))continue;
   const b=img.closest('button,[role=button]');
   if(b&&/^(?:play(?: song)?|再生)$/i.test((b.getAttribute('aria-label')||b.title||'').trim()))buttons.add(b);
   for(let n=img.parentElement,i=0;n&&n!==root&&i<6;n=n.parentElement,i++){
    if([...n.querySelectorAll('img')].some(x=>coverID(x)&&coverID(x)!==m.id))break;
    for(const x of n.querySelectorAll('button,[role=button]'))if(/^(?:play(?: song)?|再生)$/i.test((x.getAttribute('aria-label')||x.title||'').trim())&&visible(x))buttons.add(x);
   }
  }
  if(buttons.size===1)[...buttons][0].click();
  return;
 }
 if(!['prepare','end','abort'].includes(m.kind))return;
 try{
  const result=await chrome.runtime.sendMessage(m);
  emit({kind:'reply',token:m.token,request:m.request,result});
 }catch(e){emit({kind:'reply',token:m.token,request:m.request,result:{ok:false,message:e.message}});}
});
})();
