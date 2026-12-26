'use strict';
// Resolve exact UUIDs, never title or expected playlist index.
function resolveRecordingIdentity(snap,id,arts,playerIDs,duration,previous,observations){
 let key=snap.rows.some(r=>r.id===id)?id:'';
 if(!key){
  const candidates=playerIDs.filter(k=>arts.includes(k)||arts.length===0);
  if(candidates.length!==1)return null;
  key=candidates[0];
  if(key===previous)return null;
  if(!arts.includes(key)&&observations<3)return null;
 }
 const row=snap.rows.find(x=>x.id===key);
 if(!row||!Number.isFinite(duration)||Math.abs(row.duration-duration)>1.5)return null;
 const pos=snap.ordered?snap.rows.indexOf(row)+1:0;
 return {...row,duration,playlist:snap.playlist,position:pos,total:snap.ordered?snap.total:0};
}
if(typeof module!=='undefined')module.exports={resolveRecordingIdentity};
