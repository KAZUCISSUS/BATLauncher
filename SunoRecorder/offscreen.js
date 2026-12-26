'use strict';
let rec=null,urls=new Map();
async function release(){
  const r=rec;rec=null;if(!r)return;
  r.stream?.getTracks().forEach(t=>t.stop());if(r.ctx)await r.ctx.close();
}
async function setup(m){
  if(rec)throw Error('既に録音中です');
  const r=rec={token:m.token,meta:m.meta,chunks:[],peak:0,bytes:0};
  try{
    const u=new URL(m.meta.cover);
    if(!['https://cdn1.suno.ai','https://cdn2.suno.ai'].includes(u.origin)||!u.pathname.toLowerCase().includes(m.meta.id))throw Error('表紙ID不一致');
    r.stream=await navigator.mediaDevices.getUserMedia({audio:{mandatory:{chromeMediaSource:'tab',chromeMediaSourceId:m.stream}},video:false});
    let cover=null;
    for(const url of [...new Set([u.href,'https://cdn1.suno.ai/image_large_'+m.meta.id+'.jpeg','https://cdn1.suno.ai/image_'+m.meta.id+'.jpeg'])]){
      try{const response=await fetch(url,{credentials:'omit'});if(!response.ok)continue;
        const data=new Uint8Array(await response.arrayBuffer());if(data.length<=12*1024*1024&&data[0]===255&&data[1]===216&&data[2]===255){cover=data;break;}
      }catch{}
    }
    if(!cover)throw Error('JPEG表紙取得失敗');
    if(rec!==r){r.stream?.getTracks().forEach(t=>t.stop());throw Error('録音中止');}
    r.cover=cover;
    r.ctx=new AudioContext();await r.ctx.audioWorklet.addModule('pcm-worklet.js');await r.ctx.resume();
    const src=r.ctx.createMediaStreamSource(r.stream), pcm=new AudioWorkletNode(r.ctx,'pcm');
    const silent=r.ctx.createGain();silent.gain.value=0;src.connect(r.ctx.destination);src.connect(pcm);pcm.connect(silent).connect(r.ctx.destination);
    r.pcm=pcm;pcm.port.onmessage=({data})=>{if(rec!==r)return;const chunk=new Uint8Array(data);r.bytes+=chunk.length;if(r.bytes>192*1024*1024){if(r.overflow)return;r.overflow=true;chrome.runtime.sendMessage({kind:'recordError',token:r.token,message:'録音サイズ上限'});return;}
      for(const v of new Int16Array(data))r.peak=Math.max(r.peak,Math.abs(v));r.chunks.push(chunk);};
    r.stream.getAudioTracks()[0].addEventListener('ended',()=>{if(rec===r)chrome.runtime.sendMessage({kind:'recordError',token:r.token,message:'録音ストリーム終了'});});
  }catch(e){if(rec===r)await release();else{r.stream?.getTracks().forEach(t=>t.stop());if(r.ctx&&r.ctx.state!=='closed')await r.ctx.close();}throw e;}
}
chrome.runtime.onMessage.addListener((m,s,respond)=>{
  if(m.target!=='recorder')return;
  (async()=>{
    if(m.kind==='setup'){await setup(m);return {};}
    if(m.kind==='revoke'){const u=urls.get(m.token);if(u){URL.revokeObjectURL(u);urls.delete(m.token);}return {};}
    if(!rec||rec.token!==m.token)throw Error('録音セッションがありません');
    if(m.kind==='begin'){rec.pcm.port.postMessage('record');return {};}
    if(m.kind==='cancel'){await release();return {};}
    if(m.kind==='finish'){
      const r=rec;r.pcm.port.postMessage('stop');await new Promise(resolve=>setTimeout(resolve,100));
      try{if(r.peak<16)throw Error('無音の録音は保存しません');const blob=new Blob(wavParts(r.chunks,r.ctx.sampleRate,r.meta,r.cover),{type:'audio/wav'});
        const url=URL.createObjectURL(blob);urls.set(r.token,url);return {url,name:fileName(r.meta.title)};
      }finally{await release();}
    }
    throw Error('Unsupported action');
  })().then(result=>respond({ok:true,...result}),e=>respond({ok:false,message:e.message}));return true;
});
