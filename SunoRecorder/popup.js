const auto=document.getElementById('auto'),status=document.getElementById('status');
chrome.storage.local.get('autoRecord').then(d=>auto.checked=d.autoRecord===true);
auto.onchange=async()=>{await chrome.storage.local.set({autoRecord:auto.checked});status.textContent=auto.checked?'自動録音ON：通常のPlayで開始':'自動録音OFF';};
async function poll(){try{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!auto.checked){status.textContent='自動録音OFF';return;}const r=await chrome.runtime.sendMessage({kind:'status',tab:tab.id});status.textContent=r.message;const jobs=document.getElementById('jobs');jobs.replaceChildren(...(r.jobs||[]).map(j=>{const p=document.createElement('p');const names={checking:'録音前確認',starting:'準備',recording:'録音中',saving:'保存中',saved:'保存完了',stopped:'停止',error:'失敗'};p.textContent=(names[j.phase]||j.phase)+'：'+(j.title||'')+(j.message?' '+j.message:'');return p;}));}catch{}}
poll();setInterval(poll,800);


const version=chrome.runtime.getManifest().version;document.getElementById('version').textContent='v'+version;
const update=document.getElementById('update'),updateResult=document.getElementById('updateResult');
const compare=(a,b)=>{const x=a.split('.').map(Number),y=b.split('.').map(Number);for(let i=0;i<3;i++){if(x[i]!==y[i])return x[i]-y[i];}return 0;};
update.onclick=async()=>{
 update.disabled=true;updateResult.textContent='GitHubに確認中…';
 try{
  const r=await fetch('https://api.github.com/repos/KAZUCISSUS/BATLauncher/releases?per_page=100',{signal:AbortSignal.timeout(8000)});
  if(!r.ok)throw Error('HTTP '+r.status);
  const list=(await r.json()).filter(x=>!x.draft&&!x.prerelease&&/^suno-recorder-v\d+\.\d+\.\d+$/.test(x.tag_name)&&x.assets?.some(a=>a.name==='SunoRecorder.zip')).sort((a,b)=>compare(b.tag_name.slice('suno-recorder-v'.length),a.tag_name.slice('suno-recorder-v'.length)));
  const newest=list[0];if(!newest)throw Error('公開リリースなし');
  const v=newest.tag_name.slice('suno-recorder-v'.length);if(compare(v,version)<=0){updateResult.textContent='最新版 v'+version;return;}
  const link=document.createElement('a');link.href='https://github.com/KAZUCISSUS/BATLauncher/releases/download/'+newest.tag_name+'/SunoRecorder.zip';link.target='_blank';link.textContent='ZIP（手動更新用）';
  updateResult.replaceChildren('新バージョン v'+v+'。更新スクリプトを実行してください。 ',link);
 }catch(e){updateResult.textContent='更新確認失敗：'+e.message+'。通信を確認し再試行してください。';}finally{update.disabled=false;}
};
