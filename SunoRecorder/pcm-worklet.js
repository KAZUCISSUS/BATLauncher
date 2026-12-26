class PCM extends AudioWorkletProcessor{
  constructor(){super();this.enabled=false;this.buffer=new Int16Array(8192);this.n=0;this.port.onmessage=({data})=>{if(data.kind==='start'){this.n=0;this.enabled=true;}else{this.enabled=false;this.flush();}this.port.postMessage({ack:data.seq});};}
  flush(){if(!this.n)return;const out=this.buffer.slice(0,this.n);this.port.postMessage(out.buffer,[out.buffer]);this.n=0;}
  process(inputs){
    if(!this.enabled)return true;
    const c=inputs[0];if(!c?.length)return true;
    const a=c[0],b=c[1]||a;
    for(let i=0;i<a.length;i++){this.buffer[this.n++]=Math.max(-32768,Math.min(32767,Math.round(a[i]*32768)));this.buffer[this.n++]=Math.max(-32768,Math.min(32767,Math.round(b[i]*32768)));if(this.n===this.buffer.length)this.flush();}
    return true;
  }
}
registerProcessor('pcm',PCM);
