'use strict';
(() => {
const nativePlay=HTMLMediaElement.prototype.play,nativePause=HTMLMediaElement.prototype.pause;
let enabled=false,token='',current=null,ctx=null,modulePromise=null,moduleReady=false,moduleURL='',finishedPlaylist='',lastGesture=0;
const pending=new WeakMap();
const watched=new WeakSet();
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
 if(complete&&t.node&&!t.invalid){
  send('ending',{key:t.key,complete:true});
  if(t.final)finishedPlaylist=t.playlist;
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
 // Identify the active song independently of playlist order. The isolated
 // world resolves exact source UUID or the active player artwork.
 if(!t.identified&&t.duration>0&&t.playing){send('identify',{key:t.key,source:t.source,duration:t.duration,artwork:(navigator.mediaSession?.metadata?.artwork||[]).map(x=>x.src),title:navigator.mediaSession?.metadata?.title||'',playlist:t.playlist});}
 if(t.playing&&a.currentTime>12&&!t.audioConfirmed){stop(t,'再生音声を取得できません（無音）。録音を中止しました。');}
}
function start(a){
 if(!enabled||!/^\/playlist\//.test(location.pathname)||a.playbackRate!==1)return;
 if(current?.audio===a&&!current.closed&&(!current.source||!source(a)||current.source===source(a)))return;
 if(current)stop(current,'別の曲に切替',nearEnd(current));
 if(finishedPlaylist===location.pathname&&Date.now()-lastGesture>1500)return;
 if(Date.now()-lastGesture<=1500)finishedPlaylist='';
 if(a.currentTime>.35&&!a.ended){send('notice',{message:'途中再生は保存しません。曲頭から再生してください。'});return;}
 if(!moduleReady){send('notice',{message:'録音モジュール未準備：曲頭から再生してください。'});return;}
 if(typeof a.captureStream!=='function'){send('notice',{message:'このブラウザではプレイヤーの音声取得に対応していません。'});return;}
 let t;
 try{
  ctx.resume().catch(()=>{});
  const stream=a.captureStream(),c=new AbortController();
  t=current={key:crypto.randomUUID(),audio:a,ctx,stream,controller:c,source:source(a),duration:Number.isFinite(a.duration)?a.duration:0,lastTime:0,lastProgress:Date.now(),started:false,rate:ctx.sampleRate,frames:0,chunks:0,audioConfirmed:false,playlist:location.pathname,playing:false,closed:false};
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
 }catch(e){if(t)stop(t,e.message);else send('notice',{message:'音声取得準備に失敗：'+e.message});}
}
window.addEventListener('suno-recorder-command',e=>{
 let m;try{m=JSON.parse(e.detail);}catch{return;}
 if(m.kind==='config'){if(current&&(!m.enabled||token!==m.token))stop(current,'録音停止');enabled=!!m.enabled;token=m.token;moduleURL=m.moduleURL||moduleURL;if(enabled)prepare().catch(()=>{});return;}
 if(m.token!==token)return;
 if(m.kind==='identified'&&current?.key===m.key){current.identified=true;current.positionHint=m.position;current.final=!!m.final;}
 if(m.kind==='playlistDone'){finishedPlaylist=m.playlist;}
});
document.addEventListener('click',e=>{if(e.isTrusted)lastGesture=Date.now();},true);
document.addEventListener('keydown',e=>{if(e.isTrusted){lastGesture=Date.now();}},true);
HTMLMediaElement.prototype.play=function(...args){
 const a=this;
 if(!watched.has(a)){watched.add(a);a.addEventListener('playing',()=>start(a));}
 if(!enabled||!/^\/playlist\//.test(location.pathname))return nativePlay.apply(a,args);
 if(moduleReady){start(a);return nativePlay.apply(a,args);}
 // Preload on enable; if the first Play beats module loading, wait for it
 // before invoking native play so the song head cannot be lost.
 const old=pending.get(a);if(old)return old.promise;
 const ticket={cancelled:false};
 const promise=(async()=>{
  try{
   const ready=prepare();ctx?.resume().catch(()=>{});
   let timeout;try{await Promise.race([ready,new Promise((_,reject)=>{timeout=setTimeout(()=>reject(Error('準備タイムアウト')),3000);})]);}finally{clearTimeout(timeout);}
  }catch(e){send('notice',{message:'録音モジュール準備失敗：'+e.message});}
  if(ticket.cancelled)throw new DOMException('Playback interrupted','AbortError');
  if(moduleReady)start(a);
  return nativePlay.apply(a,args);
 })().finally(()=>{if(pending.get(a)===ticket)pending.delete(a);});
 ticket.promise=promise;pending.set(a,ticket);return promise;
};
HTMLMediaElement.prototype.pause=function(...args){const ticket=pending.get(this);if(ticket)ticket.cancelled=true;const t=current;if(t?.audio===this&&t.started&&!this.paused)stop(t,'再生停止：途中の曲は保存しません。',atEnd(t));return nativePause.apply(this,args);};
document.addEventListener('play',e=>{if(e.target instanceof HTMLMediaElement)start(e.target);},true);
})();

