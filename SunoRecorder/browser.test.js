'use strict';
// Browser-level synthetic audio regression. No third-party music or network media.
const {spawn,spawnSync}=require('node:child_process'),{mkdtempSync,readFileSync,rmSync}=require('node:fs'),{tmpdir}=require('node:os'),{join}=require('node:path'),http=require('node:http'),assert=require('node:assert/strict');
const executable=process.env.CHROME_BIN||['google-chrome','chromium','chromium-browser'].find(s=>spawnSync('sh',['-c','command -v '+s],{stdio:'ignore'}).status===0);
if(!executable){console.log('SKIP: no Chromium executable in this environment');process.exit(process.env.CI?1:0);}
const wav=Buffer.alloc(44+48000*2*3);wav.write('RIFF');wav.writeUInt32LE(wav.length-8,4);wav.write('WAVEfmt ',8);wav.writeUInt32LE(16,16);wav.writeUInt16LE(1,20);wav.writeUInt16LE(1,22);wav.writeUInt32LE(48000,24);wav.writeUInt32LE(96000,28);wav.writeUInt16LE(2,32);wav.writeUInt16LE(16,34);wav.write('data',36);wav.writeUInt32LE(wav.length-44,40);for(let i=0;i<144000;i++)wav.writeInt16LE(Math.round(3000*Math.sin(2*Math.PI*440*i/48000)),44+i*2);
const js=readFileSync(join(__dirname,'player.js'),'utf8');
const html=`<!doctype html><body><script src="/player.js"></script><script>
const output=[],pcm=new Map();window.addEventListener('message',e=>{const m=e.data;if(m.sunoRecorder!=='fixture')return;if(m.kind==='preflight'){window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify({kind:'preflightResult',token:'fixture',key:m.key,ok:!m.source.includes('reject'),source:m.source,playlist:m.playlist,single:m.playlist.startsWith('/song/'),final:m.playlist.startsWith('/song/'),message:'ID not confirmed'})}));return;}if(m.kind==='pcm'){const a=new Int16Array(m.bytes),prev=pcm.get(m.key)||{bytes:0,seq:0,zeros:0,longestZero:0};if(m.seq!==prev.seq||m.start!==prev.bytes/4)throw Error('sequence mismatch');prev.seq++;prev.bytes+=m.bytes.byteLength;for(let i=0;i<a.length;i+=2){if(Math.abs(a[i])<4){prev.zeros++;prev.longestZero=Math.max(prev.longestZero,prev.zeros);}else prev.zeros=0;}pcm.set(m.key,prev);return;} output.push(m);});
window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify({kind:'config',token:'fixture',enabled:true,moduleURL:location.origin+'/pcm-worklet.js'})}));
const delay=ms=>new Promise(r=>setTimeout(r,ms));
async function finished(n){for(let i=0;i<100;i++){if(output.filter(m=>m.kind==='finish').length>=n)return;await delay(50);}throw Error('worklet flush timeout: '+JSON.stringify(output));}
async function run(){
 const a=new Audio('/a.wav');await a.play();await new Promise(r=>a.addEventListener('ended',r,{once:true}));await finished(1);
 const b=new Audio('/b.wav');await b.play();await delay(500);const until=performance.now()+850;while(performance.now()<until){};await new Promise(r=>b.addEventListener('ended',r,{once:true}));await finished(2);
 const c=new Audio('/c.wav');await c.play();await delay(700);c.pause();await delay(300);
 const d=new Audio('/reject.wav');let rejected=false;try{await d.play();}catch{rejected=true;}if(!rejected||!d.paused)throw Error('unidentified playback started');
 history.pushState({},'', '/song/00000000-0000-0000-0000-000000000002');const solo=new Audio('/solo.wav');await solo.play();await new Promise(r=>solo.addEventListener('ended',r,{once:true}));await finished(3);
 return {output,pcm:[...pcm]};
}
</script></body>`;
const server=http.createServer((req,res)=>{if(req.url.endsWith('.wav')){res.writeHead(200,{'Content-Type':'audio/wav','Content-Length':wav.length});res.end(wav);}else if(req.url==='/player.js'||req.url==='/pcm-worklet.js'){res.writeHead(200,{'Content-Type':'application/javascript'});res.end(req.url==='/player.js'?js:readFileSync(join(__dirname,'pcm-worklet.js'),'utf8'));}else{res.writeHead(200,{'Content-Type':'text/html'});res.end(html);}});
(async()=>{
 await new Promise(r=>server.listen(0,'127.0.0.1',r));const profile=mkdtempSync(join(tmpdir(),'recorder-browser-'));
 const chrome=spawn(executable,['--headless=new','--no-sandbox','--disable-dev-shm-usage','--autoplay-policy=no-user-gesture-required','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:['ignore','ignore','pipe']});
 let ws;
 try{
  const endpoint=await new Promise((resolve,reject)=>{const timer=setTimeout(()=>reject(Error('Chromium startup timeout')),15000);let all='';chrome.stderr.on('data',d=>{all+=d;const m=all.match(/DevTools listening on (ws:\/\/[^\s]+)/);if(m){clearTimeout(timer);resolve(m[1]);}});chrome.on('exit',code=>{clearTimeout(timer);reject(Error('Chromium exited '+code+' '+all));});});
  const port=new URL(endpoint).port,tabs=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  ws=new WebSocket(tabs.find(t=>t.type==='page').webSocketDebuggerUrl);await new Promise((r,j)=>{ws.addEventListener('open',r,{once:true});ws.addEventListener('error',j,{once:true});});
  let n=0;const reqs=new Map();ws.addEventListener('message',e=>{const x=JSON.parse(e.data),p=reqs.get(x.id);if(p){reqs.delete(x.id);x.error?p.reject(Error(x.error.message)):p.resolve(x.result);}});
  const cdp=(method,params={})=>new Promise((resolve,reject)=>{const id=++n;reqs.set(id,{resolve,reject});ws.send(JSON.stringify({id,method,params}));});
  await cdp('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/playlist/00000000-0000-0000-0000-000000000001'});
  for(let i=0;i<100;i++){const d=await cdp('Runtime.evaluate',{expression:'typeof run'});if(d.result.value==='function')break;await new Promise(r=>setTimeout(r,100));}
  const r=await cdp('Runtime.evaluate',{expression:'run()',awaitPromise:true,returnByValue:true});if(r.exceptionDetails)throw Error(JSON.stringify(r.exceptionDetails));
  const {output,pcm}=r.result.value,finished=output.filter(m=>m.kind==='finish'),discard=output.filter(m=>m.kind==='discard');
  assert.equal(finished.length,3,JSON.stringify(output));assert.equal(discard.length,1,JSON.stringify(output));assert.equal(output.filter(m=>m.kind==='audio').length,4);
  for(const f of finished){const captured=new Map(pcm).get(f.key);assert.equal(captured.bytes,f.samples*4);assert.ok(Math.abs(f.samples/f.rate-f.duration)<=.35,JSON.stringify(f));assert.ok(captured.longestZero/f.rate<.25,JSON.stringify(captured));}
  console.log('Chromium: three complete real PCM recordings (playlist, 850ms main-thread block, single song) and one stopped recording verified');
 }finally{ws?.close();chrome.kill();server.close();setTimeout(()=>rmSync(profile,{recursive:true,force:true}),1000).unref();}
})().catch(e=>{console.error(e);process.exitCode=1;});

