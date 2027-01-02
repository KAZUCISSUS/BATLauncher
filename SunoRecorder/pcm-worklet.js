'use strict';
// Audio rendering thread: batch stereo PCM and preserve its frame sequence.
class PCM extends AudioWorkletProcessor {
 constructor(){
  super();this.active=false;this.buffer=new Int16Array(524288);this.used=0;
  this.frames=0;this.seq=0;this.peak=0;this.confirmed=false;this.expected=null;
  this.gaps=[];this.gapFrames=0;
  this.port.onmessage=({data})=>{
   if(data.kind==='start')this.active=true;
   if(data.kind==='stop'){
    this.active=false;this.flush();
    this.port.postMessage({kind:'done',frames:this.frames,chunks:this.seq,gapFrames:this.gapFrames,gaps:this.gaps});
   }
  };
 }
 gap(at,length){
  if(length<=0)return;
  this.gapFrames+=length;
  this.port.postMessage({kind:'gap',at,length});
  if(this.gaps.length<16)this.gaps.push({at,length});
 }
 flush(){
  if(!this.used)return;
  const frames=this.used/2,bytes=this.buffer.slice(0,this.used).buffer;
  this.port.postMessage({kind:'pcm',seq:this.seq++,start:this.frames-frames,frames,bytes},[bytes]);
  this.used=0;
 }
 process(inputs,outputs){
  if(!this.active)return true;
  const c=inputs[0],a=c?.[0],b=c?.[1]||a;
  // Empty input at either edge is normal for captureStream. An empty span
  // BETWEEN valid blocks is a real missing-input interval.
  if(!a?.length)return true;
  if(this.expected!==null&&currentFrame>this.expected)this.gap(this.frames,currentFrame-this.expected);
  this.expected=currentFrame+a.length;
  for(let i=0;i<a.length;i++){
   const l=Math.max(-32768,Math.min(32767,Math.round(a[i]*32768)));
   const r=Math.max(-32768,Math.min(32767,Math.round(b[i]*32768)));
   this.buffer[this.used++]=l;this.buffer[this.used++]=r;this.frames++;
   this.peak=Math.max(this.peak,Math.abs(l),Math.abs(r));
   if(this.used===this.buffer.length)this.flush();
  }
  if(!this.confirmed&&this.peak>=16){this.confirmed=true;this.port.postMessage({kind:'audio'});}
  return true;
 }
}
registerProcessor('pcm',PCM);
