'use strict';
// A single RIFF file contains PCM and an ID3v2.4 tag, avoiding sidecar filename matching.
const enc=new TextEncoder();
const join=(parts)=>{const n=parts.reduce((a,b)=>a+b.length,0),out=new Uint8Array(n);let at=0;for(const p of parts){out.set(p,at);at+=p.length;}return out;};
const syncsafe=n=>Uint8Array.of((n>>>21)&127,(n>>>14)&127,(n>>>7)&127,n&127);
const le=(n,width=4)=>{const a=new Uint8Array(width);new DataView(a.buffer)[width===2?'setUint16':'setUint32'](0,n,true);return a;};
const ascii=s=>enc.encode(s),zero=Uint8Array.of(0);
function frame(id,data){return join([ascii(id),syncsafe(data.length),Uint8Array.of(0,0),data]);}
function wavParts(chunks,rate,meta,cover){
  const bytes=chunks.reduce((n,c)=>n+c.byteLength,0), samples=bytes/4;
  // Song identity was established during playback, not inferred from duration.
  // The WAV and its binding must describe the captured PCM, not the advertised length.
  if(!Number.isSafeInteger(samples)||samples<=0||!Number.isSafeInteger(rate)||rate<=0)throw Error('録音PCMデータが不正です。');
  if(cover[0]!==255||cover[1]!==216||cover[2]!==255)throw Error('JPEG表紙が不正です。');
  const info={schema:1,id:meta.id,title:meta.title,playlist:meta.playlist,...(meta.sourceKind==='song'?{sourceKind:'song'}:{}),position:meta.position||0,duration:samples/rate,samples,rate,...(Number.isFinite(meta.duration)&&meta.duration>0?{sourceDuration:meta.duration}:{})};
  const body=join([
    frame('TIT2',join([Uint8Array.of(3),ascii(meta.title)])),
    frame('WOAF',ascii('https://suno.com/song/'+meta.id)),
    frame('TXXX',join([Uint8Array.of(3),ascii('SUNO_RECORDING'),zero,ascii(JSON.stringify(info))])),
    frame('APIC',join([zero,ascii('image/jpeg'),zero,Uint8Array.of(3),ascii('Cover'),zero,cover]))
  ]);
  const tag=join([ascii('ID3'),Uint8Array.of(4,0,0),syncsafe(body.length),body]);
  const header=join([ascii('RIFF'),le(36+bytes+8+tag.length+(tag.length%2)),ascii('WAVEfmt '),le(16),le(1,2),le(2,2),le(rate),le(rate*4),le(4,2),le(16,2),ascii('data'),le(bytes)]);
  return [header,...chunks,ascii('id3 '),le(tag.length),tag,new Uint8Array(tag.length%2)];
}
function fileName(s){return s.replace(/[<>:"/\\|?*\x00-\x1f]/g,'_').replace(/[. ]+$/g,'').slice(0,160)+'.wav';}
if(typeof module!=='undefined')module.exports={wavParts,fileName};

