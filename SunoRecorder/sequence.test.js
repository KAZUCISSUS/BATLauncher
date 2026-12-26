'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs');
const ids=['12345678-1234-1234-1234-123456789001','12345678-1234-1234-1234-123456789002','12345678-1234-1234-1234-123456789003'];
function harness(enabled=true){
 const window=new EventTarget(),document=new EventTarget(),events=[],nodes=[],timers=new Set();
 const location={origin:'https://suno.com',pathname:'/playlist/12345678-1234-1234-1234-123456789000'};
 window.postMessage=m=>events.push(m);
 class Media extends EventTarget{
  constructor(id){super();this.src='https://cdn1.suno.ai/'+id+'.mp3';this.duration=1;this.currentTime=0;this.playbackRate=1;this.ended=false;this.paused=true;}
  captureStream(){return Object.assign(new EventTarget(),{getAudioTracks:()=>[{}],getTracks:()=>[{stop(){}}]});}
  play(){this.paused=false;this.dispatchEvent(new Event('playing'));return Promise.resolve();}
  end(){this.currentTime=1;this.ended=true;this.dispatchEvent(new Event('ended'));}
 }
 const noop=()=>({connect(){},disconnect(){}});
 class AudioContext{
  constructor(){this.sampleRate=48000;this.destination={};}
  resume(){return Promise.resolve();}
  createMediaStreamSource(){return noop();}
  createScriptProcessor(){const node=noop();nodes.push(node);return node;}
  createGain(){return {...noop(),gain:{value:1}};}
 }
 const send=m=>window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify(m)}));
 const context={window,document,HTMLMediaElement:Media,AudioContext,CustomEvent,AbortController,URL,location,navigator:{mediaSession:null},crypto:require('node:crypto').webcrypto,setInterval:(fn,t)=>{const h=setInterval(fn,t);h.unref();timers.add(h);return h;},clearInterval};
 vm.runInNewContext(fs.readFileSync(__dirname+'/player.js','utf8'),context);
 send({kind:'config',token:'test',enabled});
 function sample(){const data=Float32Array.from({length:4096},()=>.2);nodes.at(-1).onaudioprocess({inputBuffer:{numberOfChannels:2,getChannelData:()=>data}});}
 return {Media,events,send,sample,close:()=>{for(const t of timers)clearInterval(t);}};
}
test('ordinary play starts each track automatically, independent of order',async()=>{
 const h=harness();try{for(const id of [ids[2],ids[0],ids[1]]){const a=new h.Media(id);await a.play();h.sample();a.end();}
 assert.equal(h.events.filter(m=>m.kind==='start').length,3);assert.equal(h.events.filter(m=>m.kind==='finish').length,3);
 assert.deepEqual(h.events.filter(m=>m.kind==='finish').map(m=>m.source),[ids[2],ids[0],ids[1]].map(x=>'https://cdn1.suno.ai/'+x+'.mp3'));
 }finally{h.close();}
});
test('off does not record and native playback continues',async()=>{const h=harness(false);try{const a=new h.Media(ids[0]);await a.play();assert.equal(a.paused,false);assert.equal(h.events.length,0);}finally{h.close();}});
test('seek discards and leaves playback alone',async()=>{const h=harness();try{const a=new h.Media(ids[0]);await a.play();a.currentTime=.5;a.dispatchEvent(new Event('seeking'));assert.equal(a.paused,false);assert.ok(h.events.some(m=>m.kind==='discard'));assert.ok(!h.events.some(m=>m.kind==='finish'));}finally{h.close();}});
test('last track stops recording repeat, not the player',async()=>{const h=harness();try{const a=new h.Media(ids[0]);await a.play();h.sample();const key=h.events.find(m=>m.kind==='start').key;h.send({kind:'identified',token:'test',key,position:10,final:true});a.end();const b=new h.Media(ids[1]);await b.play();assert.equal(b.paused,false);assert.equal(h.events.filter(m=>m.kind==='start').length,1);}finally{h.close();}});
const {resolveRecordingIdentity}=require('./identity.js');
test('same-name songs resolved by UUID even when order differs',()=>{
 const snap={playlist:ids[0],ordered:true,total:3,rows:ids.map(id=>({id,title:'2704 Balkan Cabaret Rock',duration:172}))};
 assert.equal(resolveRecordingIdentity(snap,ids[2],[],[],172,'',1).position,3);
 assert.equal(resolveRecordingIdentity(snap,'',[ids[1]],[ids[1]],172,ids[0],1).id,ids[1]);
 assert.equal(resolveRecordingIdentity(snap,'',[ids[0]],[ids[0]],172,ids[0],4),null);
 assert.equal(resolveRecordingIdentity(snap,'',[],[],172,'',10),null);
});
