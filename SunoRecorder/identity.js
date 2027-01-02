'use strict';
// Resolve exact UUIDs, never title or expected playlist index.
function resolveRecordingIdentity(snap,id,arts,playerIDs,duration,previous,observations,title=''){
 let key=snap.rows.some(r=>r.id===id)||id&&(arts.includes(id)||playerIDs.includes(id))?id:'';
 if(!key){
  const candidates=playerIDs.filter(k=>arts.includes(k)||arts.length===0);
  if(candidates.length!==1)return null;
  key=candidates[0];
  if(key===previous)return null;
  if(!arts.includes(key)&&observations<3)return null;
 }
 let row=snap.rows.find(x=>x.id===key);
 if(!Number.isFinite(duration)||duration<=0)return null;
 if(!row){
  // A virtualized playlist may not expose the active row. Accept an exact
  // media/cover ID agreement, not a guessed next position or similar title.
  const confirmed=(id===key&&(arts.includes(key)||playerIDs.includes(key)))||(arts.includes(key)&&playerIDs.includes(key));
  if(!confirmed||typeof title!=='string'||!title.trim()||title.length>180)return null;
  row={id:key,title:title.trim(),duration,cover:'https://cdn1.suno.ai/image_large_'+key+'.jpeg'};
  return {...row,playlist:snap.playlist,position:0,total:0};
 }
 // Exact ID or corroborated artwork is authoritative; duration is descriptive only.
 const pos=snap.ordered?snap.rows.indexOf(row)+1:0;
 return {...row,duration,playlist:snap.playlist,position:pos,total:snap.ordered?snap.total:0};
}
if(typeof module!=='undefined')module.exports={resolveRecordingIdentity};


// Before playback, a stale mini-player alone must never determine the next ID.
function resolvePreflightIdentity(snap,id,arts,playerIDs,duration,title=''){
 if(!id)return null;
 const row=snap.rows.find(r=>r.id===id);
 if(row){
  return {...row,duration:Number.isFinite(duration)&&duration>0?duration:row.duration,
   playlist:snap.playlist,position:snap.ordered?snap.rows.indexOf(row)+1:0,total:snap.ordered?snap.total:0};
 }
 // Virtualized row: the exact media UUID and corresponding artwork must agree.
 if(!arts.includes(id)||typeof title!=='string'||!title.trim()||title.length>180)return null;
 return {id,title:title.trim(),duration:Number.isFinite(duration)&&duration>0?duration:0,
  playlist:snap.playlist,position:0,total:0,cover:'https://cdn1.suno.ai/image_large_'+id+'.jpeg'};
}
if(typeof module!=='undefined')module.exports.resolvePreflightIdentity=resolvePreflightIdentity;

// Song detail pages have an exact URL UUID. Never bind the sidebar track to it.
function resolveSongPageIdentity(pageId,mediaId,title,duration){
 const uuid=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
 if(!uuid.test(pageId||'')||mediaId!==pageId||typeof title!=='string')return null;
 title=title.trim().replace(/\s+/g,' ');
 if(!title||title.length>180||/^(?:suno|song|歌曲|楽曲|play)$/i.test(title)||/(?:\.\.\.|…)$/.test(title))return null;
 return {id:pageId,title,duration:Number.isFinite(duration)&&duration>0?duration:0,
  sourceKind:'song',playlist:'',position:0,total:0,cover:'https://cdn1.suno.ai/image_large_'+pageId+'.jpeg'};
}
if(typeof module!=='undefined')module.exports.resolveSongPageIdentity=resolveSongPageIdentity;
