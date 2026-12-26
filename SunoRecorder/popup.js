const own=document.getElementById('own'), start=document.getElementById('start'), status=document.getElementById('status');
own.onchange=()=>start.disabled=!own.checked;
async function send(kind){
  const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  if(!tab?.url?.startsWith('https://suno.com/')){status.textContent='Sunoのタブを開いてください。';return;}
  status.textContent='処理中…';
  try{const r=await chrome.runtime.sendMessage({kind,tab:tab.id,own:own.checked});status.textContent=r?.message||'状態を取得できません';}catch(e){status.textContent=e.message;}
}
start.onclick=()=>send('start');document.getElementById('stop').onclick=()=>send('cancel');
chrome.runtime.sendMessage({kind:'status'}).then(r=>status.textContent=r?.message||'待機中').catch(()=>{});
