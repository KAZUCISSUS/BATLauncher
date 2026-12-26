'use strict';
const UUID=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
let active=null;
function mediaID(audio){
  try{const u=new URL(audio.currentSrc||audio.src);if(!['https://cdn1.suno.ai','https://cdn2.suno.ai'].includes(u.origin))return '';
    const stem=u.pathname.split('/').pop().replace(/\.(mp3|wav|m4a|ogg|aac|flac)$/i,'');return UUID.test(stem)?stem.toLowerCase():'';
  }catch{return '';}
}
function selection(){
  const loaded=[...document.querySelectorAll('audio')].filter(a=>mediaID(a)&&Number.isFinite(a.duration)&&a.duration>0);
  const playing=loaded.filter(a=>!a.paused&&!a.ended);
  const audio=playing.length===1?playing[0]:playing.length===0&&loaded.length===1?loaded[0]:null;
  if(!audio)throw new Error('曲を一意に特定できません。対象曲を再生してから開始してください。');
  const id=mediaID(audio), title=navigator.mediaSession?.metadata?.title?.trim();
  if(!title|| title.length>180)throw new Error('プレイヤーの曲名を確認できません。');
  const artwork=(navigator.mediaSession.metadata.artwork||[]).map(x=>x.src).filter(s=>{
    try{const u=new URL(s,location.href);return ['https://cdn1.suno.ai','https://cdn2.suno.ai'].includes(u.origin)&&u.pathname.toLowerCase().includes(id);}catch{return false;}
  });
  if(!artwork.length){
    const confirmed=[...document.querySelectorAll('a[href*="/song/"]')].some(a=>{
      try{const u=new URL(a.href);if(u.origin!==location.origin||u.pathname.replace(/\/$/,'')!=='/song/'+id)return false;
        return [a.innerText,a.title,a.getAttribute('aria-label')].some(v=>v?.trim()===title);
      }catch{return false;}
    });
    if(!confirmed)throw Error('曲名と再生曲IDを照合できません。ページを開き直して再試行してください。');
    // Match exactly the UUID of the *actual* media element, never the selected row alone.
    artwork.push('https://cdn1.suno.ai/image_large_'+id+'.jpeg');
  }
  const playlist=location.pathname.match(/^\/playlist\/([0-9a-f-]+)\/?$/i)?.[1]||'';
  let position=0;
  if(UUID.test(playlist)){
    const main=document.querySelector('main,[role=main]');
    if(main){
      const rows=[], seen=new Set();
      for(const a of main.querySelectorAll('a[href*="/song/"]')){
        if(a.closest('aside,footer,nav,[hidden],[aria-hidden=true],[role=dialog]')||!a.getClientRects().length)continue;
        const key=new URL(a.href).pathname.match(/^\/song\/([0-9a-f-]+)\/?$/i)?.[1]?.toLowerCase();
        if(UUID.test(key||'')&&!seen.has(key)){seen.add(key);rows.push(key);}
      }
      const counts=[...new Set((main.innerText||'').split('\n').slice(0,20).flatMap(t=>[...t.matchAll(/(?:^|\s)([0-9]+)\s*(?:songs?|tracks?|曲)(?:$|\s)/gi)].map(m=>Number(m[1]))))];
      if(counts.length===1&&counts[0]===rows.length&&rows.includes(id))position=rows.indexOf(id)+1;
    }
  }
  return {audio,id,title,cover:artwork[artwork.length-1],duration:audio.duration,playlist:UUID.test(playlist)?playlist:'',position};
}
function cleanup(){if(!active)return;active.controller.abort();clearInterval(active.timer);active=null;}
function abort(message){if(!active)return;const token=active.token;cleanup();chrome.runtime.sendMessage({kind:'pageAbort',token,message}).catch(()=>{});}
chrome.runtime.onMessage.addListener((m,s,respond)=>{
  if(m.kind==='prepare'){
    try{
      if(active)throw new Error('録音中です。');
      const v=selection();v.audio.pause();v.audio.currentTime=0;
      active={...v,token:m.token,controller:new AbortController(),timer:null};
      const until=Date.now()+6000;const wait=setInterval(()=>{
        if(!active||active.token!==m.token){clearInterval(wait);respond({ok:false,message:'中止'});}
        else if(!v.audio.seeking&&v.audio.readyState>=2&&v.audio.currentTime<.1){clearInterval(wait);respond({ok:true,id:v.id,title:v.title,cover:v.cover,duration:v.duration,playlist:v.playlist,position:v.position});}
        else if(Date.now()>until){clearInterval(wait);cleanup();respond({ok:false,message:'曲頭に移動できません'});}
      },50);return true;
    }catch(e){respond({ok:false,message:e.message});}
  }else if(m.kind==='play'){
    (async()=>{
      if(!active||active.token!==m.token)throw new Error('録音開始状態が失われました。');
      const a=active.audio, token=active.token;
      await new Promise((resolve,reject)=>{let until=Date.now()+6000;const t=setInterval(()=>{if(!active||active.token!==token){clearInterval(t);reject(new Error('中止'));}else if(!a.seeking&&a.readyState>=2&&a.currentTime<.1){clearInterval(t);resolve();}else if(Date.now()>until){clearInterval(t);reject(new Error('曲頭に移動できません'));}},50);});
      const opts={signal:active.controller.signal};
      const invalid=()=>abort('曲の切替・停止・シークを検出したため保存しません。');
      for(const ev of ['seeking','ratechange','emptied','error','stalled','waiting'])a.addEventListener(ev,invalid,opts);
      a.addEventListener('pause',()=>{if(!a.ended&&a.currentTime<a.duration-.1)invalid();},opts);
      a.addEventListener('ended',()=>{if(!active)return;const t=active.token;
        // Prevent an automatically queued next song contaminating the capture tail.
        const stopNext=e=>{if(e.target instanceof HTMLMediaElement)e.target.pause();};
        document.addEventListener('play',stopNext,true);setTimeout(()=>document.removeEventListener('play',stopNext,true),1000);
        cleanup();chrome.runtime.sendMessage({kind:'pageEnd',token:t}).catch(()=>{});},{...opts,capture:true});
      active.timer=setInterval(()=>{if(!active)return;const other=[...document.querySelectorAll('audio,video')].some(x=>x!==a&&!x.paused&&!x.ended);if(mediaID(a)!==active.id||navigator.mediaSession?.metadata?.title?.trim()!==active.title||!a.isConnected||a.playbackRate!==1||other)invalid();},100);
      if(mediaID(a)!==active.id||navigator.mediaSession?.metadata?.title?.trim()!==active.title)throw Error('曲IDまたは曲名が変化しました');
      await a.play();respond({ok:true});
    })().catch(e=>{cleanup();respond({ok:false,message:e.message});});return true;
  }else if(m.kind==='release'){if(active?.token===m.token){const a=active.audio;cleanup();a.pause();}respond({ok:true});}
});
