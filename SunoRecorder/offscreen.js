'use strict';
const tracks=new Map(),urls=new Map();
const keyFor=m=>m.tab+':'+m.key;
async function coverFor(meta){
 const id=meta.id;
 if(!/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(id))throw Error('曲ID不正');
 for(const url of ['https://cdn1.suno.ai/image_large_'+id+'.jpeg','https://cdn1.suno.ai/image_'+id+'.jpeg','https://cdn2.suno.ai/image_large_'+id+'.jpeg']){
  try{const response=await fetch(url,{credentials:'omit',signal:AbortSignal.timeout(1300)});if(!response.ok)continue;
   const blob=await response.blob();if(blob.size>12*1024*1024)continue;const data=new Uint8Array(await blob.arrayBuffer());
   if(data[0]===255&&data[1]===216&&data[2]===255)return data;
   const bmp=await createImageBitmap(blob);try{const c=new OffscreenCanvas(bmp.width,bmp.height);c.getContext('2d').drawImage(bmp,0,0);return new Uint8Array(await (await c.convertToBlob({type:'image/jpeg',quality:.95})).arrayBuffer());}finally{bmp.close();}
  }catch{}
 }
 throw Error('ジャケット取得失敗：'+meta.title);
}
chrome.runtime.onMessage.addListener((m,s,reply)=>{
 if(m.target!=='recorder')return;
 (async()=>{
  // Content scripts send only PCM directly; lifecycle messages come from the worker.
  if(s.tab){if(m.kind!=='chunk'||!s.url?.startsWith('https://suno.com/')||!Number.isInteger(s.tab.id))throw Error('対象タブではありません');m={...m,tab:s.tab.id};}
  const key=keyFor(m);
  if(m.kind==='begin'){if(!m.meta?.id||!m.meta?.title||!(m.meta.sourceKind==='song'?m.meta.playlist===''&&m.meta.position===0:!!m.meta.playlist))throw Error('録音前の曲ID・タイトルが未確認');const cover=await coverFor(m.meta);tracks.set(key,{chunks:[],bytes:0,meta:m.meta,cover});return {};}
  if(m.kind==='clearTab'){for(const k of tracks.keys())if(k.startsWith(m.tab+':'))tracks.delete(k);return {};}
  if(m.kind==='discard'){tracks.delete(key);return {};}
  if(m.kind==='revoke'){const u=urls.get(m.key);if(u){URL.revokeObjectURL(u);urls.delete(m.key);}return {};}
  const t=tracks.get(key);if(!t)throw Error('録音データなし');
  if(m.kind==='chunk'){
   if(m.seq!==t.chunks.length||m.start!==t.bytes/4)throw Error('録音PCMの順序または連続性エラー');
   let a;if(typeof Uint8Array.fromBase64==='function')a=Uint8Array.fromBase64(m.data);else{const raw=atob(m.data);a=new Uint8Array(raw.length);for(let i=0;i<raw.length;i++)a[i]=raw.charCodeAt(i);}
   if(!a.length||a.length%4)throw Error('録音PCMサイズ不正');t.bytes+=a.length;if(t.bytes>192*1024*1024){tracks.delete(key);throw Error('録音サイズ上限');}t.chunks.push(a);return {};
  }
  if(m.kind==='finish'){
   tracks.delete(key);
   if(t.chunks.length!==m.chunks||t.bytes!==m.samples*4||!t.bytes||![44100,48000,96000,88200,32000].includes(m.rate))throw Error('録音データが不完全：受信 '+t.bytes+' byte／期待 '+(m.samples*4)+' byte、'+m.rate+' Hz');
   if(t.meta.id!==m.meta.id||t.meta.playlist!==m.meta.playlist||t.meta.sourceKind!==m.meta.sourceKind||t.meta.title!==m.meta.title)throw Error('録音開始時と保存時の曲情報が一致しません');
   const blob=new Blob(wavParts(t.chunks,m.rate,{...t.meta,duration:m.meta.duration},t.cover),{type:'audio/wav'}),url=URL.createObjectURL(blob),k=crypto.randomUUID();
   urls.set(k,url);return {url,key:k,name:fileName(m.meta.title),recordedDuration:t.bytes/4/m.rate,sourceDuration:m.meta.duration};
  }
  throw Error('不明な処理');
 })().then(r=>reply({ok:true,...r}),e=>reply({ok:false,message:e.message}));return true;
});

