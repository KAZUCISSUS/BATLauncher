'use strict';
(() => {
const nativePlay=HTMLMediaElement.prototype.play;
let session=null,current=null,boundary=Promise.resolve(),pending=null,seq=0;
const requests=new Map();
const UUID='[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}';
function mediaID(a){
 try{const u=new URL(a.src||a.currentSrc,location.href);if(!/^https:\/\/cdn[12]\.suno\.ai$/.test(u.origin))return '';
 return u.pathname.match(new RegExp('^/(?:audio_)?('+UUID+')\\.(?:mp3|wav|m4a|ogg|aac|flac)$','i'))?.[1].toLowerCase()||'';}catch{return '';}
}
function call(s,kind,data={}){
 const request=++seq;
 return new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>{requests.delete(request);reject(Error('録音処理応答タイムアウト'));},45000);
  requests.set(request,r=>{clearTimeout(timer);if(r?.ok)resolve(r);else reject(Error(r?.message||'録音処理失敗'));});
  window.dispatchEvent(new CustomEvent('suno-recorder-event',{detail:JSON.stringify({kind,token:s.token,request,...data})}));
 });
}
function clearCurrent(){if(current){clearInterval(current.timer);current.controller.abort();current=null;}}
function fail(s,error){if(session!==s||s.failed)return;s.failed=true;const a=current?.audio||pending?.audio;clearCurrent();a?.pause();call(s,'abort',{message:String(error?.message||error)}).catch(()=>{});}
window.addEventListener('suno-recorder-command',e=>{
 let m;try{m=JSON.parse(e.detail);}catch{return;}
 if(m.kind==='arm'){clearCurrent();session={token:m.token,rows:m.rows,index:0,failed:false};pending=null;boundary=Promise.resolve();window.dispatchEvent(new CustomEvent('suno-recorder-ready',{detail:m.token}));}
 if(m.token!==session?.token)return;
 if(m.kind==='reply'){const fn=requests.get(m.request);if(fn){requests.delete(m.request);fn(m.result);}}
 if(m.kind==='release'){clearCurrent();session=null;}
});
async function metadata(a){
 if(Number.isFinite(a.duration)&&a.duration>0)return;
 await new Promise((resolve,reject)=>{
  const c=new AbortController(),done=(err)=>{clearTimeout(t);c.abort();err?reject(err):resolve();};
  const t=setTimeout(()=>done(Error('曲長を取得できません')),12000);
  a.addEventListener('loadedmetadata',()=>done(),{signal:c.signal,once:true});
  a.addEventListener('error',()=>done(Error('音源の読み込みに失敗')), {signal:c.signal,once:true});
  if(a.preload==='none')a.preload='metadata';
 });
}
async function gate(s,a){
 await boundary;if(session!==s||s.failed)throw Error('録音は終了しました');
 if(s.index>=s.rows.length){a.pause();return;}
 const row=s.rows[s.index];
 await metadata(a);
 const id=mediaID(a);
 if(id!==row.id)throw Error('再生曲IDがプレイリスト順と一致しません（'+(s.index+1)+'曲目）。先頭から順に再生してください。');
 if(Math.abs(a.duration-row.duration)>1.5||a.currentTime>.1||a.playbackRate!==1)throw Error('曲長・再生位置・速度が一致しません。曲頭から再生してください。');
 await call(s,'prepare',{id,duration:a.duration,position:s.index+1});
 if(session!==s||s.failed||mediaID(a)!==id)throw Error('録音開始前に曲が変わりました');
 const c=new AbortController(), opts={signal:c.signal},track={audio:a,id,controller:c};current=track;
 const bad=()=>{if(current===track)fail(s,Error('曲の途中で停止・シーク・音源変更が発生しました。途中の曲は保存しません。'));};
 const end=()=>{
  if(current!==track)return;
  clearCurrent();
  // Set the boundary synchronously before native auto-next can start.
  boundary=call(s,'end',{id,position:s.index+1}).then(()=>{
   s.index++;
   if(s.index>=s.rows.length){s.ended=true;setTimeout(()=>{if(session===s)session=null;},5000);}
   else setTimeout(()=>{
    if(session!==s||s.failed||current||pending)return;
    window.dispatchEvent(new CustomEvent('suno-recorder-event',{detail:JSON.stringify({kind:'advance',token:s.token,id:s.rows[s.index].id})}));
    setTimeout(()=>{if(session===s&&!s.failed&&!current&&!pending)fail(s,Error('次の曲が自動再生されませんでした。保存済みの曲は保持します。'));},8000);
   },2500);
  }).catch(e=>{fail(s,e);throw e;});boundary.catch(()=>{});
 };
 a.addEventListener('ended',end,{...opts,capture:true});
 a.addEventListener('pause',()=>{if(!a.ended&&a.currentTime<a.duration-.15)bad();},opts);
 for(const ev of ['seeking','ratechange','emptied','error'])a.addEventListener(ev,bad,opts);
 track.timer=setInterval(()=>{if(mediaID(a)!==id||a.playbackRate!==1)bad();},100);
 return nativePlay.call(a);
}
document.addEventListener('playing',e=>{
 const s=session,a=e.target;if(!s||s.failed||s.ended||!(a instanceof HTMLMediaElement))return;
 if(current?.audio!==a){a.pause();fail(s,Error('録音開始前の再生を検出しました。ページを再読み込みしてください。'));}
},true);
HTMLMediaElement.prototype.play=function(...args){
 const s=session;
 if(!s)return nativePlay.apply(this,args);
 if(s.failed||s.ended)return Promise.resolve();
 if(current?.audio===this&&!this.ended&&mediaID(this)===current.id)return nativePlay.apply(this,args);
 if(pending?.audio===this)return pending.promise;
 if(current){fail(s,Error('前の曲が終了する前に別の曲が再生されました。'));return Promise.reject(Error('録音中止'));}
 const a=this,work={audio:a};
 pending=work;
 work.promise=gate(s,a).catch(e=>{fail(s,e);throw e;}).finally(()=>{if(pending===work)pending=null;});
 return work.promise;
};
})();
