'use strict';
(() => {
const nativePlay=HTMLMediaElement.prototype.play,nativePause=HTMLMediaElement.prototype.pause;
let enabled=false,token='',current=null,ctx=null,finishedPlaylist='',lastGesture=0;
const watched=new WeakSet();
function source(a){return a.src||a.currentSrc||'';}
function send(kind,data={}){window.postMessage({sunoRecorder:token,kind,...data},location.origin);}
function nearEnd(t){return t.duration>0&&(t.lastTime>=t.duration-Math.min(.9,t.duration*.02)||(!t.audio.seeking&&source(t.audio)===t.source&&t.audio.currentTime>=t.duration-Math.min(.9,t.duration*.02)));}
function atEnd(t){return t.audio.ended||(t.duration>0&&source(t.audio)===t.source&&t.audio.currentTime>=t.duration-.12&&t.lastTime>=t.duration-.9);}
function stop(t,reason,complete=false){
 if(t.closed)return;t.closed=true;t.playing=false;clearInterval(t.timer);t.controller.abort();
 if(t.node){t.node.onaudioprocess=null;try{t.input?.disconnect();t.node.disconnect();t.silent.disconnect();}catch{}}
 // Only stop capture tracks, never the original player.
 for(const x of t.stream?.getTracks()||[])try{x.stop();}catch{}
 if(current===t)current=null;
 if(complete&&t.count&&t.peak>=16&&!t.invalid){
  send('ending',{key:t.key,complete:true});
  if(t.final)finishedPlaylist=t.playlist;flush(t);send('finish',{key:t.key,source:t.source,duration:t.duration,rate:t.rate,samples:t.count/2,playlist:t.playlist,positionHint:t.positionHint});
 }else{send('ending',{key:t.key,complete:false});send('discard',{key:t.key,message:reason||(t.peak<16?'ブラウザから音声取得できませんでした（無音）。':'未完了のため保存しません。')});}
}
function flush(t){
 if(!t.used)return;
 const bytes=t.buffer.slice(0,t.used).buffer;t.used=0;
 window.postMessage({sunoRecorder:token,kind:'pcm',key:t.key,bytes},location.origin,[bytes]);
}
function connect(t){
 if(t.closed||t.node||!t.stream.getAudioTracks().length)return;
 try{
  t.input=t.ctx.createMediaStreamSource(t.stream);
  t.node=t.ctx.createScriptProcessor(4096,2,2);
  t.silent=t.ctx.createGain();t.silent.gain.value=0;
  t.node.onaudioprocess=e=>{
   if(t.closed||!t.playing||t.audio.paused||t.audio.ended)return;
   const a=e.inputBuffer.getChannelData(0),b=e.inputBuffer.numberOfChannels>1?e.inputBuffer.getChannelData(1):a;
   for(let i=0;i<a.length;i++){
    const l=Math.max(-32768,Math.min(32767,Math.round(a[i]*32768))),r=Math.max(-32768,Math.min(32767,Math.round(b[i]*32768)));
    t.buffer[t.used++]=l;t.buffer[t.used++]=r;t.peak=Math.max(t.peak,Math.abs(l),Math.abs(r));t.count+=2;
    if(t.used===t.buffer.length)flush(t);
   }
   if(!t.audioConfirmed&&t.peak>=16){t.audioConfirmed=true;send('audio',{key:t.key});}
   if(t.count*2>192*1024*1024)stop(t,'録音サイズ上限');
  };
  t.input.connect(t.node);t.node.connect(t.silent);t.silent.connect(t.ctx.destination);
 }catch(e){stop(t,'音声キャプチャに失敗：'+e.message);}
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
 if(t.playing&&a.currentTime>12&&t.peak<16){stop(t,'再生音声を取得できません（無音）。録音を中止しました。');}
}
function start(a){
 if(!enabled||!/^\/playlist\//.test(location.pathname)||a.playbackRate!==1)return;
 if(current?.audio===a&&!current.closed&&(!current.source||!source(a)||current.source===source(a)))return;
 if(current)stop(current,'別の曲に切替',nearEnd(current));
 if(finishedPlaylist===location.pathname&&Date.now()-lastGesture>1500)return;
 if(Date.now()-lastGesture<=1500)finishedPlaylist='';
 if(a.currentTime>.35&&!a.ended){send('notice',{message:'途中再生は保存しません。曲頭から再生してください。'});return;}
 if(typeof a.captureStream!=='function'){send('notice',{message:'このブラウザではプレイヤーの音声取得に対応していません。'});return;}
 let t;
 try{
  ctx??=new AudioContext();ctx.resume().catch(()=>{});
  const stream=a.captureStream(),c=new AbortController();
  t=current={key:crypto.randomUUID(),audio:a,ctx,stream,controller:c,source:source(a),duration:Number.isFinite(a.duration)?a.duration:0,lastTime:0,lastProgress:Date.now(),started:false,rate:ctx.sampleRate,count:0,peak:0,used:0,buffer:new Int16Array(262144),playlist:location.pathname,playing:false,closed:false};
  const opts={signal:c.signal};
  send('start',{key:t.key,playlist:t.playlist,source:t.source});
  stream.addEventListener('addtrack',()=>connect(t),opts);connect(t);
  a.addEventListener('playing',()=>{t.started=true;t.playing=true;t.lastProgress=Date.now();connect(t);observe(t);},opts);
  a.addEventListener('waiting',()=>{t.playing=false;},opts);
  a.addEventListener('pause',()=>{if(t.started)stop(t,'再生停止：途中の曲は保存しません。',atEnd(t));},opts);
  a.addEventListener('ended',()=>stop(t,'',true),{...opts,capture:true});
  a.addEventListener('seeking',()=>{if(t.started){const natural=nearEnd(t)&&a.currentTime<.25;t.invalid=!natural;stop(t,'シークした曲は保存しません。',natural);}},opts);
  a.addEventListener('ratechange',()=>{if(a.playbackRate!==1)stop(t,'再生速度変更のため保存しません。');},opts);
  for(const event of ['emptied','loadstart'])a.addEventListener(event,()=>{if(t.started&&(t.lastTime>0||source(a)!==t.source))stop(t,'曲切替',nearEnd(t));},opts);
  a.addEventListener('timeupdate',()=>observe(t),opts);
  a.addEventListener('error',()=>stop(t,'音源再生エラー'),opts);
  t.timer=setInterval(()=>observe(t),200);if(!a.paused&&!a.ended){t.started=true;t.playing=true;observe(t);}
 }catch(e){if(t)stop(t,e.message);else send('notice',{message:'音声取得準備に失敗：'+e.message});}
}
window.addEventListener('suno-recorder-command',e=>{
 let m;try{m=JSON.parse(e.detail);}catch{return;}
 if(m.kind==='config'){if(current&&(!m.enabled||token!==m.token))stop(current,'録音停止');enabled=!!m.enabled;token=m.token;return;}
 if(m.token!==token)return;
 if(m.kind==='identified'&&current?.key===m.key){current.identified=true;current.positionHint=m.position;current.final=!!m.final;}
 if(m.kind==='playlistDone'){finishedPlaylist=m.playlist;}
});
document.addEventListener('click',e=>{if(e.isTrusted)lastGesture=Date.now();},true);
document.addEventListener('keydown',e=>{if(e.isTrusted){lastGesture=Date.now();}},true);
HTMLMediaElement.prototype.play=function(...args){try{if(!watched.has(this)){watched.add(this);this.addEventListener('playing',()=>start(this));}start(this);}catch(e){send('notice',{message:e.message});}return nativePlay.apply(this,args);};
HTMLMediaElement.prototype.pause=function(...args){const t=current;if(t?.audio===this&&t.started&&!this.paused)stop(t,'再生停止：途中の曲は保存しません。',atEnd(t));return nativePause.apply(this,args);};
document.addEventListener('play',e=>{if(e.target instanceof HTMLMediaElement)start(e.target);},true);
})();
