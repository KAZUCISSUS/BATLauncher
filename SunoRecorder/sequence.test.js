'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs');
const ids=['12345678-1234-1234-1234-123456789001','12345678-1234-1234-1234-123456789002','12345678-1234-1234-1234-123456789003'];
function harness(){
 const window=new EventTarget(),document=new EventTarget(),events=[];
 class Media extends EventTarget{
  constructor(id){super();this.src='https://cdn1.suno.ai/'+id+'.mp3';this.duration=120;this.currentTime=0;this.playbackRate=1;this.ended=false;this.paused=true;}
  play(){this.paused=false;events.push('play:'+this.src.slice(-7,-4));return Promise.resolve();}
  pause(){this.paused=true;}
  end(){this.currentTime=120;this.ended=true;this.dispatchEvent(new Event('ended'));}
 }
 const send=m=>window.dispatchEvent(new CustomEvent('suno-recorder-command',{detail:JSON.stringify(m)}));
 let hold=null,abort=null;
 window.addEventListener('suno-recorder-event',e=>{
  const m=JSON.parse(e.detail);events.push(m.kind+':'+(m.position||''));
  const reply=()=>send({kind:'reply',token:m.token,request:m.request,result:{ok:true}});
  if(m.kind==='end')hold=reply;else{if(m.kind==='abort')abort=m.message;reply();}
 });
 const timers=new Set();
 const context={window,document,HTMLMediaElement:Media,CustomEvent,AbortController,URL,location:{href:'https://suno.com/'},setTimeout:(fn,t)=>{const h=setTimeout(fn,t);h.unref();return h;},clearTimeout,setInterval:(fn,t)=>{const h=setInterval(fn,t);h.unref();timers.add(h);return h;},clearInterval};
 vm.runInNewContext(fs.readFileSync(__dirname+'/player.js','utf8'),context);
 send({kind:'arm',token:'test',rows:ids.map(id=>({id,duration:120}))});
 return {Media,events,finish:()=>hold(),abort:()=>abort,release:()=>{send({kind:'release',token:'test'});for(const t of timers)clearInterval(t);}};
}
test('three detached audio elements: save before next play and never start a fourth',async()=>{
 const h=harness(),a=new h.Media(ids[0]),b=new h.Media(ids[1]),c=new h.Media(ids[2]);
 try{
  await a.play();a.end();const bp=b.play();await Promise.resolve();assert.equal(b.paused,true);h.finish();await bp;
  b.end();const cp=c.play();await Promise.resolve();assert.equal(c.paused,true);h.finish();await cp;
  c.end();const d=new h.Media(ids[0]),dp=d.play();h.finish();await dp;assert.equal(d.paused,true);
  assert.deepEqual(h.events,['prepare:1','play:001','end:1','prepare:2','play:002','end:2','prepare:3','play:003','end:3']);
 }finally{h.release();}
});
test('wrong ID does not play or save',async()=>{const h=harness();try{const b=new h.Media(ids[1]);await assert.rejects(b.play(),/一致/);assert.equal(b.paused,true);assert.match(h.abort(),/一致/);}finally{h.release();}});
test('seeking aborts instead of mislabeling audio',async()=>{const h=harness();try{const a=new h.Media(ids[0]);await a.play();a.dispatchEvent(new Event('seeking'));assert.match(h.abort(),/シーク/);assert.equal(a.paused,true);assert.ok(!h.events.some(x=>x.startsWith('end')));}finally{h.release();}});
