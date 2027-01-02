'use strict';
(() => {
const nativePlay=HTMLMediaElement.prototype.play,nativePause=HTMLMediaElement.prototype.pause;
let enabled=false,token='',current=null,ctx=null,modulePromise=null,moduleReady=false,moduleURL='',finishedPlaylist='',lastGesture=0,singleFinished=false;
const pending=new WeakMap(),checks=new Map();
const CHECK_MS=6000;
function source(a){return a.src||a.currentSrc||'';}
function send(kind,data={}){window.postMessage({sunoRecorder:token,kind,...data},location.origin);}
function nearEnd(t){return t.duration>0&&(t.lastTime>=t.duration-Math.min(.9,t.duration*.02)||(!t.audio.seeking&&source(t.audio)===t.source&&t.audio.currentTime>=t.duration-Math.min(.9,t.duration*.02)));}
function atEnd(t){return t.audio.ended||(t.duration>0&&source(t.audio)===t.source&&t.audio.currentTime>=t.duration-.12&&t.lastTime>=t.duration-.9);}
function prepare(){
 if(!moduleURL)return Promise.reject(Error('録音モジュールのURLなし'));
 if(!ctx)ctx=new AudioContext();
 if(!modulePromise)modulePromise=ctx.audioWorklet.addModule(moduleURL).then(()=>{moduleReady=true;}).catch(e=>{modulePromise=null;throw e;});
 return modulePromise;
}
function dispose(t){
 clearTimeout(t.flushTimer);
 if(t.node){t.node.port.onmessage=null;t.node.onprocessorerror=null;try{t.input?.disconnect();t.node.disconnect();t.silent.disconnect();t.node.port.close();}catch{}}
 // Only stop capture tracks, never the original player.
 for(const x of t.stream?.getTracks()||[])try{x.stop();}catch{}
}
function fail(t,message){
 if(t.finalized)return;t.finalized=true;dispose(t);
 send('discard',{key:t.key,message});
}
function stop(t,reason,complete=false,technical=false){
 if(t.closed)return;t.closed=true;t.playing=false;clearInterval(t.timer);t.controller.abort();
 if(current===t)current=null;
 if(technical&&!t.audio.paused)try{nativePause.call(t.audio);}catch{}
 if(complete&&t.node&&!t.invalid){
  send('ending',{key:t.key,complete:true});
  if(t.final)finishedPlaylist=t.playlist;
  if(t.single)singleFinished=true;
  t.flushTimer=setTimeout(()=>fail(t,'録音最終バッファ応答なし'),5000);
  // Port ordering guarantees all preceding PCM is delivered before done.
  t.node.port.postMessage({kind:'stop'});
 }else{
  send('ending',{key:t.key,complete:technical});
  fail(t,reason||'音声を取得できませんでした。');
 }
}
function connect(t){
 if(t.closed||t.node||!t.stream.getAudioTracks().length)return;
 try{
  t.input=t.ctx.createMediaStreamSource(t.stream);
  t.node=new AudioWorkletNode(t.ctx,'pcm',{numberOfInputs:1,numberOfOutputs:1,outputChannelCount:[2]});
  t.silent=t.ctx.createGain();t.silent.gain.value=0;
  t.node.onprocessorerror=()=>{if(!t.closed)stop(t,'AudioWorklet処理エラー',false,true);else fail(t,'AudioWorklet処理エラー');};
  t.node.port.onmessage=({data:m})=>{
   if(t.finalized)return;
   if(m.kind==='gap'){const msg='録音フレーム欠落 '+(m.length/t.rate).toFixed(3)+'秒（'+(m.at/t.rate).toFixed(3)+'秒地点）。曲頭から再試行してください。';if(!t.closed)stop(t,msg,false,true);else fail(t,msg);return;}
   if(m.kind==='audio'){t.audioConfirmed=true;send('audio',{key:t.key});return;}
   if(m.kind==='pcm'){
    if(!(m.bytes instanceof ArrayBuffer)||!Number.isSafeInteger(m.frames)||m.frames<=0||m.frames*4!==m.bytes.byteLength||m.seq!==t.chunks||m.start!==t.frames){
     if(!t.closed)stop(t,'録音PCMの連続性エラー',false,true);else fail(t,'録音PCMの連続性エラー');return;
    }
    t.frames+=m.frames;t.chunks++;
    if(t.frames*4>192*1024*1024){if(!t.closed)stop(t,'録音サイズ上限',false,true);else fail(t,'録音サイズ上限');return;}
    window.postMessage({sunoRecorder:token,kind:'pcm',key:t.key,bytes:m.bytes,seq:m.seq,start:m.start},location.origin,[m.bytes]);return;
   }
   if(m.kind==='done'&&t.closed){
    if(m.frames!==t.frames||m.chunks!==t.chunks||!t.frames||!t.audioConfirmed){fail(t,'録音PCMの欠落または無音');return;}
    if(m.gapFrames>0){const first=m.gaps?.[0];fail(t,'録音フレーム欠落 '+(m.gapFrames/t.rate).toFixed(3)+'秒'+(first?'（最初：'+(first.at/t.rate).toFixed(3)+'秒地点）':''));return;}
    t.finalized=true;dispose(t);
    send('finish',{key:t.key,source:t.source,duration:t.duration,rate:t.rate,samples:t.frames,chunks:t.chunks,playlist:t.playlist,positionHint:t.positionHint});
   }
  };
  t.input.connect(t.node);t.node.connect(t.silent);t.silent.connect(t.ctx.destination);
  if(t.playing)t.node.port.postMessage({kind:'start'});
 }catch(e){stop(t,'音声キャプチャに失敗：'+e.message,false,true);}
}
function observe(t){
 const a=t.audio;
 if(t.closed)return;
 if(a.ended){stop(t,'',true);return;}
 if(t.started&&a.paused){stop(t,'再生停止：途中の曲は保存しません。',atEnd(t));return;}
 const src=source(a);
 if(t.source&&src&&src!==t.source){stop(t,'曲切替',nearEnd(t));return;}
 if(!t.source&&src)t.source=src;
 if(Number.isFinite(a.duration)&&a.duration>0)t.duration=a.duration;
 const pos=a.currentTime||0;
 if(t.started&&t.lastTime>1&&pos<t.lastTime-.8){stop(t,'再生位置が戻りました。',nearEnd(t));return;}
 if(pos>t.lastTime+.01){t.lastProgress=Date.now();t.lastTime=pos;}
 if(t.started&&Date.now()-t.lastProgress>12000){stop(t,'再生位置が進まないため録音停止。');return;}
 if(t.playing&&a.currentTime>12&&!t.audioConfirmed){stop(t,'再生音声を取得できません（無音）。曲頭から再試行してください。',false,true);}
}
function start(a,approval){
 if(!approval||!enabled||location.pathname!==approval.playlist||source(a)!==approval.source||a.playbackRate!==1)return false;
 if(!moduleReady||typeof a.captureStream!=='function')return false;
 let t;
 try{
  ctx.resume().catch(()=>{});
  const stream=a.captureStream(),c=new AbortController();
  t=current={key:approval.key,audio:a,ctx,stream,controller:c,source:source(a),duration:Number.isFinite(a.duration)?a.duration:0,lastTime:0,lastProgress:Date.now(),started:false,rate:ctx.sampleRate,frames:0,chunks:0,audioConfirmed:false,playlist:location.pathname,playing:false,closed:false,positionHint:approval.position,final:!!approval.final,single:!!approval.single};
  const opts={signal:c.signal};
  send('start',{key:t.key,playlist:t.playlist,source:t.source});
  stream.addEventListener('addtrack',()=>connect(t),opts);connect(t);
  a.addEventListener('playing',()=>{t.started=true;const already=!!t.node;t.playing=true;t.lastProgress=Date.now();connect(t);if(already)t.node.port.postMessage({kind:'start'});observe(t);},opts);
  a.addEventListener('waiting',()=>{t.playing=false;},opts);
  a.addEventListener('pause',()=>{if(t.started)stop(t,'再生停止：途中の曲は保存しません。',atEnd(t));},opts);
  a.addEventListener('ended',()=>stop(t,'',true),{...opts,capture:true});
  a.addEventListener('seeking',()=>{if(t.started){const natural=nearEnd(t)&&a.currentTime<.25;t.invalid=!natural;stop(t,'シークした曲は保存しません。',natural);}},opts);
  a.addEventListener('ratechange',()=>{if(a.playbackRate!==1)stop(t,'再生速度変更のため保存しません。');},opts);
  for(const event of ['emptied','loadstart'])a.addEventListener(event,()=>{if(t.started&&(t.lastTime>0||source(a)!==t.source))stop(t,'曲切替',nearEnd(t));},opts);
  a.addEventListener('timeupdate',()=>observe(t),opts);
  a.addEventListener('error',()=>stop(t,'音源再生エラー'),opts);
  t.timer=setInterval(()=>observe(t),200);if(!a.paused&&!a.ended){t.started=true;t.playing=true;t.node?.port.postMessage({kind:'start'});observe(t);}
  return !t.closed;
 }catch(e){if(t)stop(t,e.message,false,true);return false;}
}
window.addEventListener('suno-recorder-command',e=>{
 let m;try{m=JSON.parse(e.detail);}catch{return;}
 if(m.kind==='config'){if(current&&(!m.enabled||token!==m.token))stop(current,'録音停止');if(!m.enabled||token!==m.token)for(const t of checks.values())t.reject(Error('自動録音OFF'));enabled=!!m.enabled;token=m.token;moduleURL=m.moduleURL||moduleURL;if(enabled)prepare().catch(()=>{});return;}
 if(m.token!==token)return;
 if(m.kind==='preflightProgress'){const t=checks.get(m.key);if(t)t.message=m.message;return;}
 if(m.kind==='preflightResult'){const t=checks.get(m.key);if(t){if(m.ok)t.resolve(m);else t.reject(Error(m.message||'曲ID確認失敗'));}return;}
 if(m.kind==='abortRecording'&&current?.key===m.key){stop(current,m.message||'録音データ転送失敗',false,true);return;}
 if(m.kind==='playlistDone'){finishedPlaylist=m.playlist;}
});
document.addEventListener('click',e=>{if(e.isTrusted){lastGesture=Date.now();singleFinished=false;}},true);
document.addEventListener('keydown',e=>{if(e.isTrusted){lastGesture=Date.now();singleFinished=false;}},true);
function requiresRecording(a){
 return enabled&&!singleFinished&&/^\/(?:playlist|song)\/[0-9a-f-]+\/?$/i.test(location.pathname)&&!(finishedPlaylist===location.pathname&&Date.now()-lastGesture>1500);
}
function requestCheck(a,ticket){
 const key=ticket.key,playlist=location.pathname;
 return new Promise((resolve,reject)=>{
  let interval,timeout,done=false;
  const finish=(fn,value)=>{if(done)return;done=true;clearInterval(interval);clearTimeout(timeout);checks.delete(key);fn(value);};
  checks.set(key,{resolve:m=>finish(resolve,m),reject:e=>finish(reject,e)});
  ticket.cancel=()=>finish(reject,Error('確認を中止しました'));
  const tick=()=>send('preflight',{key,playlist,source:source(a),duration:Number.isFinite(a.duration)?a.duration:0,artwork:(navigator.mediaSession?.metadata?.artwork||[]).map(x=>x.src),title:navigator.mediaSession?.metadata?.title||''});
  interval=setInterval(tick,200);
  timeout=setTimeout(()=>finish(reject,Error(checks.get(key)?.message||'曲ID・ジャケット確認が6秒以内に完了しませんでした。対象ページを再読み込みし、曲頭から再試行してください。')),CHECK_MS);
  tick();
 });
}
HTMLMediaElement.prototype.play=function(...args){
 const a=this;
 if(!requiresRecording(a))return nativePlay.apply(a,args);
 if(Date.now()-lastGesture<=1500)finishedPlaylist='';
 if(current?.audio===a&&!current.closed&&current.source===source(a))return nativePlay.apply(a,args);
 const old=pending.get(a);if(old)return old.promise;
 if(current)stop(current,'別の曲に切替',nearEnd(current));
 const ticket={key:crypto.randomUUID(),cancelled:false};
 const promise=(async()=>{
  try{
   if(a.playbackRate!==1||typeof a.captureStream!=='function')throw Error('等速再生・音声取得対応のChromeで再試行してください。');
   if(a.currentTime>.35&&!a.ended)throw Error('途中再生です。再生位置を曲頭に戻してから再試行してください。');
   if(!a.paused)nativePause.call(a);
   let timer;
   const ready=prepare();ctx?.resume().catch(()=>{});
   const approval=await Promise.race([Promise.all([ready,requestCheck(a,ticket)]).then(([,m])=>m),new Promise((_,reject)=>{timer=setTimeout(()=>reject(Error('録音準備が6秒以内に完了しませんでした。Sunoを再読み込みして再試行してください。')),CHECK_MS+100);})]).finally(()=>clearTimeout(timer));
   if(ticket.cancelled||!enabled)throw Error('確認を中止しました。');
   if(!start(a,approval))throw Error('確認後に再生曲が変化したか録音準備に失敗しました。曲頭から再試行してください。');
   await nativePlay.apply(a,args);
  }catch(e){
   ticket.cancel?.();
   if(current?.key===ticket.key)stop(current,e.message,false,true);
   if(!a.paused)try{nativePause.call(a);}catch{}
   send('preflightCancel',{key:ticket.key,message:e.message||String(e)});
   throw new DOMException(e.message||'録音準備失敗','AbortError');
  }
 })().finally(()=>{if(pending.get(a)===ticket)pending.delete(a);});
 ticket.promise=promise;pending.set(a,ticket);return promise;
};
HTMLMediaElement.prototype.pause=function(...args){const ticket=pending.get(this);if(ticket){ticket.cancelled=true;ticket.cancel?.();}const t=current;if(t?.audio===this&&t.started&&!this.paused)stop(t,'再生停止：途中の曲は保存しません。',atEnd(t));return nativePause.apply(this,args);};
// Native autoplay that bypasses play() is never allowed to start a recording.
document.addEventListener('play',e=>{const a=e.target;if(a instanceof HTMLMediaElement&&requiresRecording(a)&&current?.audio!==a&&!pending.has(a)){nativePause.call(a);send('notice',{message:'ID未確認の自動再生を停止しました。対象曲またはプレイリストのPlayから再試行してください。'});}},true);
})();
