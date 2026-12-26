const auto=document.getElementById('auto'),status=document.getElementById('status');
chrome.storage.local.get('autoRecord').then(d=>auto.checked=d.autoRecord===true);
auto.onchange=async()=>{await chrome.storage.local.set({autoRecord:auto.checked});status.textContent=auto.checked?'自動録音ON：通常のPlayで開始':'自動録音OFF';};
async function poll(){try{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!auto.checked){status.textContent='自動録音OFF';return;}const r=await chrome.runtime.sendMessage({kind:'status',tab:tab.id});status.textContent=r.message;const jobs=document.getElementById('jobs');jobs.replaceChildren(...(r.jobs||[]).map(j=>{const p=document.createElement('p');const names={starting:'準備',recording:'録音中',saving:'保存中',saved:'保存完了',stopped:'停止',error:'失敗'};p.textContent=(names[j.phase]||j.phase)+'：'+(j.title||'')+(j.message?' '+j.message:'');return p;}));}catch{}}
poll();setInterval(poll,800);
