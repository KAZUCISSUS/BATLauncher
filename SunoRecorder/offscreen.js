'use strict';
let rec=null,urls=new Map();
async function release(){const r=rec;rec=null;if(!r)return;r.stream?.getTracks().forEach(t=>t.stop());if(r.ctx&&r.ctx.state!=='closed')await r.ctx.close();}
async function setup(m){
 if(rec)throw Error('既に録音中です');const r=rec={token:m.token,track:null,acks:new Map(),seq:0};
 try{
  r.stream=await navigator.mediaDevices.getUserMedia({audio:{mandatory:{chromeMediaSource:'tab',chromeMediaSourceId:m.stream}},video:false});
  r.ctx=new AudioContext();await r.ctx.audioWorklet.addModule('pcm-worklet.js');await r.ctx.resume();
  const src=r.ctx.createMediaStreamSource(r.stream),pcm=new AudioWorkletNode(r.ctx,'pcm'),silent=r.ctx.createGain();silent.gain.value=0;
  src.connect(r.ctx.destination);src.connect(pcm);pcm.connect(silent).connect(r.ctx.destination);r.pcm=pcm;
  pcm.port.onmessage=({data})=>{
   if(rec!==r)return;
   if(data?.ack){r.acks.get(data.ack)?.();return;}
   const t=r.track;if(!t||!(data instanceof ArrayBuffer))return;
   const chunk=new Uint8Array(data);t.bytes+=chunk.length;
   if(t.bytes>192*1024*1024){if(!t.overflow){t.overflow=true;chrome.runtime.sendMessage({kind:'recordError',token:r.token,message:'録音サイズ上限'});}return;}
   for(const v of new Int16Array(data))t.peak=Math.max(t.peak,Math.abs(v));t.chunks.push(chunk);
  };
  r.stream.getAudioTracks()[0].addEventListener('ended',()=>{if(rec===r)chrome.runtime.sendMessage({kind:'recordError',token:r.token,message:'録音ストリーム終了'});});
 }catch(e){await release();throw e;}
}
function command(r,kind){const seq=++r.seq;return new Promise((resolve,reject)=>{
 const timer=setTimeout(()=>{r.acks.delete(seq);reject(Error('PCM処理応答タイムアウト'));},3000);
 r.acks.set(seq,()=>{clearTimeout(timer);r.acks.delete(seq);resolve();});r.pcm.port.postMessage({kind,seq});
});}
async function coverFor(meta){
 const u=new URL(meta.cover);
 if(!/^https:\/\/cdn[12]\.suno\.ai$/.test(u.origin)||!u.pathname.toLowerCase().includes(meta.id))throw Error('表紙ID不一致');
 for(const url of new Set([u.href,'https://cdn1.suno.ai/image_large_'+meta.id+'.jpeg','https://cdn1.suno.ai/image_'+meta.id+'.jpeg'])){
  try{const response=await fetch(url,{credentials:'omit',signal:AbortSignal.timeout(7000)});if(!response.ok)continue;
   const data=new Uint8Array(await response.arrayBuffer());if(data.length<=12*1024*1024&&data[0]===255&&data[1]===216&&data[2]===255)return data;
  }catch{}
 }
 throw Error('JPEG表紙取得失敗：'+meta.title);
}
chrome.runtime.onMessage.addListener((m,s,respond)=>{
 if(m.target!=='recorder')return;
 (async()=>{
  if(m.kind==='setup'){await setup(m);return {};}
  if(m.kind==='revoke'){const u=urls.get(m.key);if(u){URL.revokeObjectURL(u);urls.delete(m.key);}return {};}
  const r=rec;if(!r||r.token!==m.token)throw Error('録音セッションがありません');
  if(m.kind==='cancel'){await release();return {};}
  if(m.kind==='begin'){
   if(r.track)throw Error('前の曲が終了していません');
   const cover=await coverFor(m.meta);if(rec!==r)throw Error('録音中止');
   r.track={meta:m.meta,cover,chunks:[],bytes:0,peak:0};await command(r,'start');return {};
  }
  if(m.kind==='finish'){
   const t=r.track;if(!t)throw Error('録音中の曲がありません');
   await command(r,'stop');r.track=null;
   if(t.overflow||t.peak<16)throw Error('無音または不完全な録音は保存しません');
   const blob=new Blob(wavParts(t.chunks,r.ctx.sampleRate,t.meta,t.cover),{type:'audio/wav'}),url=URL.createObjectURL(blob),key=crypto.randomUUID();
   urls.set(key,url);return {url,key,name:fileName(t.meta.title)};
  }
  throw Error('Unsupported action');
 })().then(result=>respond({ok:true,...result}),e=>respond({ok:false,message:e.message}));return true;
});
