'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs');
const ids=['12345678-1234-1234-1234-123456789001','12345678-1234-1234-1234-123456789002','12345678-1234-1234-1234-123456789003'];
function harness(enabled=true,approval=true,path='/playlist/12345678-1234-1234-1234-123456789000'){
 const window=new EventTarget(),document=new EventTarget(),events=[],nodes=[],timers=new Set();
 const location={origin:'https://suno.com',pathname:path};
 window.postMessage=m=>{events.push(m);if(m.kind==='preflight'&&approval&&m.playing)queueMicrotask(()=>send({kind:'preflightResult',token:'test',key:m.key,ok:approval!== 'reject',source:m.source,playlist:m.playlist,id:m.source.match(/[0-9a-f-]{36}/)?.[0],repeat:m.completed.includes(m.source.match(/[0-9a-f-]{36}/)?.[0]),single:approval==='single',message:'曲ID未確認'}));};
 class Media extends EventTarget{
  constructor(id){super();this.src='https://cdn1.suno.ai/'+id+'.mp3';this.duration=1;this.currentTime=0;this.playbackRate=1;this.ended=false;this.paused=true;}
  captureStream(){return Object.assign(new EventTarget(),{getAudioTracks:()=>[{}],getTracks:()=>[{stop(){}}]});}
  play(){this.paused=false;this.dispatchEvent(new Event('playing'));return Promise.resolve();}
  pause(){this.paused=true;this.dispatchEvent(new Event('pause'));}
  end(){this.currentTime=1;this.ended=true;this.paused=true;this.dispatchEvent(new Event('ended'));}
 }
 const noop=()=>({connect(){},disconnect(){}});
 class AudioContext{
  constructor(){this.sampleRate=48000;this.destination={};this.audioWorklet={addModule:async()=>{}};}
  resume(){return Promise.resolve();}
  createMediaStreamSource(){return noop();}
  createGain(){return {...noop(),gain:{value:1}};}
 }
 class AudioWorkletNode{
  constructor(){Object.assign(this,noop());nodes.push(this);this.frames=0;this.seq=0;this.active=false;this.port={close(){},onmessage:null,postMessage:m=>{
   if(m.kind==='start')this.active=true;
   else if(m.kind==='stop'){this.active=false;queueMicrotask(()=>this.port.onmessage?.({data:{kind:'done',frames:this.frames,chunks:this.seq,gapFrames:this.gapFrames||0,gaps:this.gapFrames?[{at:128,length:this.gapFrames}]:[]}}));}
  }};}
  sample(){const frames=4096,bytes=new Int16Array(frames*2).fill(1000).buffer;if(!this.active)return;
   this.port.onmessage?.({data:{kind:'audio'}});
   this.port.onmessage?.({data:{kind:'pcm',seq:this.seq++,start:this.frames,frames,bytes}});this.frames+=frames;}
 }
 const send=m=>window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify(m)}));
 const context={window,document,HTMLMediaElement:Media,AudioContext,AudioWorkletNode,ArrayBuffer,CustomEvent,AbortController,URL,location,DOMException,setTimeout,clearTimeout,navigator:{mediaSession:null},crypto:require('node:crypto').webcrypto,setInterval:(fn,t)=>{const h=setInterval(fn,t);h.unref();timers.add(h);return h;},clearInterval};
 vm.runInNewContext(fs.readFileSync(__dirname+'/player.js','utf8'),context);
 send({kind:'config',token:'test',enabled,moduleURL:'https://suno.com/worklet.js'});
 function sample(){nodes.at(-1).sample();}
 return {Media,events,send,sample,nodes,location,close:()=>{for(const t of timers)clearInterval(t);}};
}
test('ordinary play starts each track automatically, independent of order',async()=>{
 const h=harness();try{for(const id of [ids[2],ids[0],ids[1]]){const a=new h.Media(id);await a.play();h.sample();a.end();await Promise.resolve();}
 assert.equal(h.events.filter(m=>m.kind==='start').length,3);assert.equal(h.events.filter(m=>m.kind==='finish').length,3);
 assert.deepEqual(h.events.filter(m=>m.kind==='finish').map(m=>m.source),[ids[2],ids[0],ids[1]].map(x=>'https://cdn1.suno.ai/'+x+'.mp3'));
 }finally{h.close();}
});
test('off does not record and native playback continues',async()=>{const h=harness(false);try{const a=new h.Media(ids[0]);await a.play();assert.equal(a.paused,false);assert.equal(h.events.length,0);}finally{h.close();}});
test('seek discards and leaves playback alone',async()=>{const h=harness();try{const a=new h.Media(ids[0]);await a.play();a.currentTime=.5;a.dispatchEvent(new Event('seeking'));assert.equal(a.paused,false);assert.ok(h.events.some(m=>m.kind==='discard'));assert.ok(!h.events.some(m=>m.kind==='finish'));}finally{h.close();}});
test('actual repeat stops without consulting playlist count',async()=>{const h=harness();try{const a=new h.Media(ids[0]);await a.play();h.sample();a.end();await Promise.resolve();const b=new h.Media(ids[0]);await b.play();assert.equal(b.paused,true);assert.equal(h.events.filter(m=>m.kind==='start').length,1);assert.ok(h.events.some(m=>m.kind==='repeatEnd'));}finally{h.close();}});
const {resolveRecordingIdentity}=require('./identity.js');
test('same-name songs resolved by UUID even when order differs',()=>{
 const snap={playlist:ids[0],ordered:true,total:3,rows:ids.map(id=>({id,title:'2704 Balkan Cabaret Rock',duration:172}))};
 assert.equal(resolveRecordingIdentity(snap,ids[2],[],[],172,'',1).position,0);
 assert.equal(resolveRecordingIdentity(snap,'',[ids[1]],[ids[1]],172,ids[0],1).id,ids[1]);
 assert.equal(resolveRecordingIdentity(snap,'',[ids[0]],[ids[0]],172,ids[0],4),null);
 assert.equal(resolveRecordingIdentity(snap,'',[],[],172,'',10),null);
});
test('explicit pause terminates capture, even without ended',async()=>{
 const h=harness();try{const a=new h.Media(ids[0]);await a.play();h.sample();a.currentTime=.4;a.pause();
 assert.equal(h.nodes.at(-1).port.onmessage,null);
 assert.ok(h.events.some(m=>m.kind==='ending'&&!m.complete));
 assert.ok(h.events.some(m=>m.kind==='discard'));assert.ok(!h.events.some(m=>m.kind==='finish'));
 }finally{h.close();}
});
test('same media element advances without ended: previous complete song is sealed',async()=>{
 const h=harness();try{const a=new h.Media(ids[0]);await a.play();h.sample();a.currentTime=.995;a.dispatchEvent(new Event('timeupdate'));
 a.src='https://cdn1.suno.ai/'+ids[1]+'.mp3';a.currentTime=0;a.dispatchEvent(new Event('emptied'));await a.play();h.sample();a.end();await Promise.resolve();
 assert.equal(h.events.filter(m=>m.kind==='finish').length,2);
 assert.deepEqual(h.events.filter(m=>m.kind==='finish').map(m=>m.source),ids.slice(0,2).map(id=>'https://cdn1.suno.ai/'+id+'.mp3'));
 }finally{h.close();}
});
test('pause event without calling pause() still tears down capture',async()=>{
 const h=harness();try{const a=new h.Media(ids[0]);await a.play();h.sample();a.currentTime=.4;a.paused=true;a.dispatchEvent(new Event('pause'));assert.equal(h.nodes.at(-1).port.onmessage,null);assert.ok(h.events.some(m=>m.kind==='discard'));}finally{h.close();}
});
test('real PCM bytes create tagged WAV; each song gets its own ID',()=>{
 const {wavParts}=require('./payload.js'),rate=48000,chunk=new Uint8Array(rate*4);chunk[0]=1;
 for(const id of ids){
  const out=Buffer.concat(wavParts([chunk],rate,{id,title:'same name',playlist:ids[0],position:1,duration:1},Uint8Array.of(255,216,255,217)).map(x=>Buffer.from(x)));
  assert.equal(out.toString('ascii',0,4),'RIFF');assert.equal(out.readUInt32LE(40),rate*4);assert.ok(out.includes(Buffer.from(id)));assert.ok(out.includes(Buffer.from('APIC')));
 }
});
test('verified media and now-playing cover can save even with virtualized rows',()=>{
 const snap={playlist:ids[0],ordered:false,total:10,rows:[]};
 const meta=resolveRecordingIdentity(snap,ids[1],[ids[1]],[ids[1]],163,'',1,'2704 Balkan Cabaret Rock');
 assert.equal(meta.id,ids[1]);assert.equal(meta.position,0);assert.equal(meta.title,'2704 Balkan Cabaret Rock');
 assert.equal(resolveRecordingIdentity(snap,ids[1],[],[],163,'',2,'title'),null);
});
test('worker and offscreen deliver two WAVs and stop REC immediately; saved history stays',async()=>{
 const listeners=[],ledger=new Map(),files=[],local={autoRecord:true};
 const session={get:async k=>({[k]:ledger.get(k)}),set:async x=>{for(const [k,v] of Object.entries(x))ledger.set(k,structuredClone(v));},remove:async k=>ledger.delete(k)};
 const events=()=>({addListener:fn=>listeners.push(fn)});
 let offListener,workerListener;const run=(fn,m,s)=>new Promise(resolve=>fn(m,s,resolve));
 let coverOK=true,coverRequests=0;const offChrome={runtime:{onMessage:{addListener:fn=>offListener=fn}}};
 const helpers=require('./payload.js');
 vm.runInNewContext(fs.readFileSync(__dirname+'/offscreen.js','utf8'),{chrome:offChrome,URL,Blob,Uint8Array,atob,crypto:require('node:crypto').webcrypto,AbortSignal,fetch:async()=>{coverRequests++;return {ok:coverOK,blob:async()=>new Blob([Uint8Array.of(255,216,255,217)])};},...helpers});
 const badges=[];
 const chrome={storage:{session,local:{get:async()=>local}},offscreen:{hasDocument:async()=>true},runtime:{onMessage:{addListener:fn=>workerListener=fn},sendMessage:m=>run(offListener,m,{})},tabs:{onRemoved:events()},action:{setBadgeText:async x=>badges.push(x.text),setBadgeBackgroundColor:async()=>{}},downloads:{download:async m=>{files.push(Buffer.from(await (await fetch(m.url)).arrayBuffer()));return files.length;},search:async ({id})=>[{state:'complete',filename:'E:/test'+id+'.wav'}]}};
 vm.runInNewContext(fs.readFileSync(__dirname+'/worker.js','utf8'),{chrome,setTimeout,structuredClone});
 const send=m=>run(workerListener,m,{tab:{id:7},url:'https://suno.com/playlist/test'});
 const data=Buffer.alloc(48000*4,1).toString('base64');
 for(let i=0;i<2;i++){
  const key='track'+i,meta={id:ids[i],title:'same name',playlist:ids[2],position:i+1,total:2,duration:5.63};
  assert.ok((await send({kind:'checking',key})).ok);assert.ok((await send({kind:'begin',key,meta})).ok);await send({kind:'audio',key});const before=coverRequests;assert.ok((await run(offListener,{target:'recorder',kind:'chunk',key,data,seq:0,start:0},{tab:{id:7},url:'https://suno.com/playlist/test'})).ok);await send({kind:'ending',key,complete:true});
  assert.equal(badges.at(-1),'SAVE');assert.ok((await send({kind:'finish',key,meta,rate:48000,samples:48000,chunks:1})).ok);assert.equal(badges.at(-1),'⚠');assert.equal(coverRequests,before,'cover must be fetched before recording, not at finish');
 }
 const solo={id:ids[2],title:'single',playlist:'',sourceKind:'song',position:0,total:0,duration:1};
 assert.ok((await send({kind:'checking',key:'single'})).ok);assert.ok((await send({kind:'begin',key:'single',meta:solo})).ok);
 await send({kind:'audio',key:'single'});assert.ok((await run(offListener,{target:'recorder',kind:'chunk',key:'single',data,seq:0,start:0},{tab:{id:7},url:'https://suno.com/song/'+ids[2]})).ok);
 await send({kind:'ending',key:'single',complete:true});assert.ok((await send({kind:'finish',key:'single',meta:solo,rate:48000,samples:48000,chunks:1})).ok);
 assert.equal(badges.at(-1),'OK');assert.match(files[2].toString('utf8'),/"sourceKind":"song"/);
 coverOK=false;await send({kind:'checking',key:'cover-failure'});const failed=await send({kind:'begin',key:'cover-failure',meta:{id:ids[0],title:'failed',playlist:ids[2]}});assert.equal(failed.ok,false);assert.match(failed.message,/ジャケット取得失敗/);assert.equal(badges.at(-1),'!');coverOK=true;
 await send({kind:'begin',key:'gap',meta:{id:ids[0],title:'gap',playlist:ids[2]}});const bad=await run(offListener,{target:'recorder',kind:'chunk',key:'gap',data,seq:1,start:0},{tab:{id:7},url:'https://suno.com/playlist/test'});assert.equal(bad.ok,false);await send({kind:'discard',key:'gap',message:bad.message});
 await send({kind:'begin',key:'pause',meta:{id:ids[0],title:'pause',playlist:ids[2]}});await send({kind:'audio',key:'pause'});assert.equal(badges.at(-1),'REC');await send({kind:'ending',key:'pause',complete:false});assert.notEqual(badges.at(-1),'REC');await send({kind:'discard',key:'pause',message:'途中停止'});
 const st=await send({kind:'status',tab:7});assert.equal(st.jobs.filter(j=>j.phase==='saved').length,3);assert.equal(st.jobs[0].phase,'stopped');assert.equal(files.length,3);assert.ok(files[0].includes(Buffer.from(ids[0])));assert.ok(files[1].includes(Buffer.from(ids[1])));assert.ok(st.jobs.filter(j=>j.phase==='saved'&&j.key!=='single').every(j=>j.message.includes('録音 1.00秒（元曲 5.63秒）')));
});
test('167.37s actually captured from 172s source is saved unchanged and bound to the exact ID',()=>{
 const {wavParts}=require('./payload.js'),rate=48000,samples=8033760;
 const pcm=new Uint8Array(samples*4);pcm[0]=91;pcm[pcm.length-1]=27;
 const meta={id:ids[0],title:'2704 Balkan Cabaret Rock',playlist:ids[2],position:1,duration:172};
 const parts=wavParts([pcm],rate,meta,Uint8Array.of(255,216,255,217));
 assert.equal(parts[1],pcm);assert.equal(parts[1].byteLength,samples*4);
 assert.equal(new DataView(parts[0].buffer).getUint32(40,true),samples*4);
 const tag=Buffer.from(parts[4]).toString('utf8');
 assert.ok(tag.includes('"duration":167.37'));assert.ok(tag.includes('"sourceDuration":172'));assert.ok(tag.includes(ids[0]));
 assert.throws(()=>wavParts([new Uint8Array(15)],rate,meta,Uint8Array.of(255,216,255,217)),/PCM/);
 const snap={playlist:ids[2],ordered:true,total:1,rows:[{id:ids[0],title:meta.title,duration:172}]};
 assert.equal(resolveRecordingIdentity(snap,ids[0],[],[],167.37,'',1).id,ids[0]);
});


test('recording flush waits for worklet acknowledgement and detects frame gaps',async()=>{
 const h=harness();try{
  const a=new h.Media(ids[0]);await a.play();h.sample();a.end();
  assert.equal(h.events.filter(m=>m.kind==='finish').length,0);
  await Promise.resolve();assert.equal(h.events.filter(m=>m.kind==='finish').length,1);
  const b=new h.Media(ids[1]);await b.play();h.sample();h.nodes.at(-1).gapFrames=4800;b.end();await Promise.resolve();
  assert.equal(h.events.filter(m=>m.kind==='finish').length,1);
  assert.ok(h.events.some(m=>m.kind==='discard'&&m.message.includes('0.100秒')));
 }finally{h.close();}
});
test('actual worklet preserves stereo, partial final block, and reports input-frame gaps',()=>{
 const messages=[];let PCM;
 const context={AudioWorkletProcessor:class{constructor(){this.port={postMessage:m=>messages.push(m)};}},registerProcessor:(_,klass)=>PCM=klass,Int16Array,Float32Array,currentFrame:0};
 vm.createContext(context);vm.runInContext(fs.readFileSync(__dirname+'/pcm-worklet.js','utf8'),context);
 const p=new PCM();p.port.onmessage({data:{kind:'start'}});
 const a=new Float32Array(128).fill(.25),b=new Float32Array(128).fill(-.5);
 p.process([[a,b]],[]);
 context.currentFrame=128;p.process([[]],[]);
 context.currentFrame=256;p.process([[a,b]],[]);
 p.port.onmessage({data:{kind:'stop'}});
 const chunk=messages.find(m=>m.kind==='pcm'),done=messages.find(m=>m.kind==='done');
 assert.equal(chunk.seq,0);assert.equal(chunk.start,0);assert.equal(chunk.frames,256);
 assert.deepEqual([...new Int16Array(chunk.bytes).slice(0,4)],[8192,-16384,8192,-16384]);
 assert.equal(done.frames,256);assert.equal(done.chunks,1);assert.equal(done.gapFrames,128);assert.equal(done.gaps[0].at,128);
});

test('actual worklet batches full 1MiB plus partial final block in order',()=>{
 const out=[];let PCM;
 const context={AudioWorkletProcessor:class{constructor(){this.port={postMessage:m=>out.push(m)};}},registerProcessor:(_,klass)=>PCM=klass,Int16Array,Float32Array,currentFrame:0};
 vm.createContext(context);vm.runInContext(fs.readFileSync(__dirname+'/pcm-worklet.js','utf8'),context);
 const p=new PCM();p.port.onmessage({data:{kind:'start'}});
 const a=new Float32Array(128).fill(.1);
 for(let i=0;i<2049;i++){context.currentFrame=i*128;p.process([[a]],[]);}
 context.currentFrame+=128;p.process([[]],[]); // trailing empty input is not an interior gap
 p.port.onmessage({data:{kind:'stop'}});
 const chunks=out.filter(m=>m.kind==='pcm'),done=out.find(m=>m.kind==='done');
 assert.deepEqual(chunks.map(c=>[c.seq,c.start,c.bytes.byteLength]),[[0,0,1048576],[1,262144,512]]);
 assert.equal(done.frames,262272);assert.equal(done.gapFrames,0);
});

test('failed ID confirmation stops playback without approved PCM or recording',async()=>{
 const h=harness(true,'reject');try{
  const a=new h.Media(ids[0]);await a.play();await Promise.resolve();
  assert.equal(a.paused,true);assert.equal(h.nodes.length,1);
  assert.ok(!h.events.some(m=>m.kind==='start'||m.kind==='audio'||m.kind==='pcm'));
  assert.ok(h.events.some(m=>m.kind==='preflightCancel'));
 }finally{h.close();}
});
test('preflight requires exact media UUID and accepts row duration before playback',()=>{
 const {resolvePreflightIdentity}=require('./identity.js');
 const snap={playlist:ids[0],ordered:true,total:2,rows:[{id:ids[0],title:'same',duration:100},{id:ids[1],title:'same',duration:110}]};
 assert.equal(resolvePreflightIdentity(snap,ids[1],[ids[0]],[ids[0]],0,'same').id,ids[1]);
 assert.equal(resolvePreflightIdentity(snap,ids[1],[],[],0,'').duration,110);
 assert.equal(resolvePreflightIdentity(snap,'',[ids[0]],[ids[0]],0,'same'),null);
});
test('confirmed gap halts playback immediately instead of waiting for song end',async()=>{
 const h=harness();try{const a=new h.Media(ids[0]);await a.play();h.sample();
 h.nodes.at(-1).port.onmessage({data:{kind:'gap',at:4800,length:256}});
 assert.equal(a.paused,true);assert.ok(h.events.some(m=>m.kind==='discard'&&m.message.includes('0.005秒')));
 assert.ok(!h.events.some(m=>m.kind==='finish'));
 }finally{h.close();}
});

test('song page records one track and does not start a second recording on autoplay',async()=>{
 const h=harness(true,'single','/song/'+ids[0]);try{
  const a=new h.Media(ids[0]);await a.play();h.sample();a.end();await Promise.resolve();
  assert.equal(h.events.filter(m=>m.kind==='finish').length,1);
  h.location.pathname='/song/'+ids[1];const b=new h.Media(ids[1]);await b.play();
  assert.equal(h.events.filter(m=>m.kind==='start').length,1);
 }finally{h.close();}
});
test('song detail page preflight binds actual media UUID to main title, not other sidebar title',async()=>{
 const window=new EventTarget(),document=new EventTarget(),commands=[],messages=[];
 const path='/song/'+ids[0],location={origin:'https://suno.com',pathname:path,href:'https://suno.com'+path};
 const heading={getAttribute:()=>null,textContent:'2708 FULL SONG TITLE',getBoundingClientRect:()=>({width:200,height:35,top:40}),closest:()=>null};
 const root={querySelectorAll:s=>s.startsWith('h1')?[heading]:[]};
 document.querySelector=()=>root;document.title='2708 FULL SONG TITLE | Suno';document.body=root;
 window.addEventListener('suno-recorder-command',e=>commands.push(JSON.parse(e.detail)));
 const chrome={storage:{local:{get:async()=>({autoRecord:true})},onChanged:{addListener(){}}},runtime:{getURL:n=>n,sendMessage:async m=>{messages.push(m);return {ok:true};}}};
 const context={window,document,location,URL,CustomEvent,chrome,crypto:require('node:crypto').webcrypto,getComputedStyle:()=>({visibility:'visible'}),innerHeight:1000};
 vm.createContext(context);
 vm.runInContext(fs.readFileSync(__dirname+'/identity.js','utf8'),context);
 vm.runInContext(fs.readFileSync(__dirname+'/page.js','utf8'),context);
 await new Promise(r=>setImmediate(r));
 const config=commands.find(m=>m.kind==='config');
 function send(id,key){const e=new Event('message');Object.defineProperties(e,{source:{value:window},origin:{value:location.origin},data:{value:{sunoRecorder:config.token,kind:'preflight',key,playlist:path,playing:true,source:'https://cdn1.suno.ai/'+id+'.mp3',duration:0,title:'WRONG SIDEBAR',artwork:['https://cdn1.suno.ai/image_'+ids[1]+'.jpeg']}}});window.dispatchEvent(e);}
 send(ids[1],ids[1]);await new Promise(r=>setImmediate(r));assert.ok(!messages.some(m=>m.kind==='begin'));assert.match(commands.find(m=>m.kind==='preflightProgress').message,/別の曲/);
 send(ids[0],ids[2]);await new Promise(r=>setImmediate(r));
 const begin=messages.find(m=>m.kind==='begin');assert.equal(begin.meta.id,ids[0]);assert.equal(begin.meta.title,'2708 FULL SONG TITLE');assert.equal(begin.meta.playlist,'');assert.equal(begin.meta.sourceKind,'song');
 const approved=commands.find(m=>m.kind==='preflightResult');assert.equal(approved.single,true);assert.equal(approved.final,undefined);
});

test('filtered playlist permits starting in the middle without assigning original playlist positions',async()=>{
 const window=new EventTarget(),document=new EventTarget(),commands=[],messages=[];
 const playlist=ids[2],path='/playlist/'+playlist;
 const location={origin:'https://suno.com',pathname:path,href:'https://suno.com'+path,search:''};
 const filter={value:'2708',getAttribute:k=>k==='placeholder'?'Search for a song or style':null};
 const geometry=()=>({width:200,height:35,top:40,left:100});
 const link={tagName:'A',href:'https://suno.com/song/'+ids[1],innerText:'2708 Filtered Song',getBoundingClientRect:geometry,closest:()=>null,querySelectorAll:()=>[]};
 const row={innerText:'2708 Filtered Song\n3:14',getBoundingClientRect:geometry,closest:()=>null,querySelectorAll:s=>s.includes('a[href')?[link]:[]};
 const root={innerText:'1 song\nSearch for a song or style\n2708 Filtered Song\n3:14',querySelectorAll:s=>s.startsWith('input')?[filter]:s.includes('a[href')?[link]:[]};
 link.parentElement=row;row.parentElement=root;
 document.querySelector=()=>root;const playerImage={src:'https://cdn1.suno.ai/image_'+ids[1]+'.jpeg',getBoundingClientRect:()=>({width:56,height:56,top:950,left:15})};
 document.querySelectorAll=s=>s==='img'?[playerImage]:[link];document.body=root;
 window.addEventListener('suno-recorder-command',e=>commands.push(JSON.parse(e.detail)));
 const chrome={storage:{local:{get:async()=>({autoRecord:true})},onChanged:{addListener(){}}},runtime:{getURL:n=>n,sendMessage:async m=>{messages.push(m);return {ok:true};}}};
 const context={window,document,location,URL,URLSearchParams,CustomEvent,chrome,crypto:require('node:crypto').webcrypto,getComputedStyle:()=>({visibility:'visible'}),innerHeight:1000,innerWidth:1200};
 vm.createContext(context);
 vm.runInContext(fs.readFileSync(__dirname+'/identity.js','utf8'),context);
 vm.runInContext(fs.readFileSync(__dirname+'/page.js','utf8'),context);
 await new Promise(r=>setImmediate(r));
 const config=commands.find(m=>m.kind==='config');
 const send=(key,opaque=false)=>{const e=new Event('message');Object.defineProperties(e,{source:{value:window},origin:{value:location.origin},data:{value:{sunoRecorder:config.token,kind:'preflight',key,playlist:path,playing:true,source:opaque?'blob:https://suno.com/opaque':'https://cdn1.suno.ai/'+ids[1]+'.mp3',duration:0,title:'2708 Filtered Song',artwork:opaque?['https://cdn1.suno.ai/image_'+ids[1]+'.jpeg']:[]}}});window.dispatchEvent(e);};
 send(ids[0],true);await new Promise(r=>setImmediate(r));
 let begin=messages.find(m=>m.kind==='begin');assert.equal(begin.meta.id,ids[1]);assert.equal(begin.meta.title,'2708 Filtered Song');assert.equal(begin.meta.position,0);assert.equal(begin.meta.total,0);
 assert.equal(commands.find(m=>m.kind==='preflightResult').final,undefined);
 root.innerText='10 songs\nSearch for a song or style\n2708 Filtered Song\n3:14';send(ids[2]);await new Promise(r=>setImmediate(r));assert.equal(commands.filter(m=>m.kind==='preflightResult').at(-1).final,undefined,'partial view must not guess the final track');
 root.innerText='1 song\nSearch for a song or style\n2708 Filtered Song\n3:14';
 filter.value='';send(ids[1]);await new Promise(r=>setImmediate(r));
 begin=messages.filter(m=>m.kind==='begin').at(-1);
 assert.equal(begin.meta.id,ids[1]);assert.equal(begin.meta.position,0);assert.equal(begin.meta.total,0);
 assert.equal(commands.filter(m=>m.kind==='preflightResult').at(-1).final,undefined);
});

test('unidentified prefix stays in memory, then transfers from frame zero after confirmation',async()=>{
 const h=harness(true,false);try{
  const a=new h.Media(ids[0]);await a.play();h.sample();h.sample();
  assert.ok(!h.events.some(m=>m.kind==='start'||m.kind==='audio'||m.kind==='pcm'));
  const m=h.events.filter(m=>m.kind==='preflight').at(-1);
  h.send({kind:'preflightResult',token:'test',key:m.key,ok:true,source:m.source,playlist:m.playlist,id:ids[0]});
  await Promise.resolve();
  h.sample();a.end();await Promise.resolve();
  assert.deepEqual(h.events.filter(m=>m.kind==='pcm').map(m=>m.start),[0,4096,8192]);
  assert.equal(h.events.find(m=>m.kind==='finish').samples,12288);
 }finally{h.close();}
});
