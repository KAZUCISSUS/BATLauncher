const own=document.getElementById('own'),start=document.getElementById('start'),status=document.getElementById('status');let active=false,busy=false;
function buttons(){start.disabled=busy||active||!own.checked;}
own.onchange=buttons;
async function send(kind){
 const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
 if(!tab?.url?.startsWith('https://suno.com/')){status.textContent='Sunoのタブを開いてください。';return;}
 busy=true;buttons();status.textContent='処理中…';
 try{const r=await chrome.runtime.sendMessage({kind,tab:tab.id,own:own.checked});status.textContent=r?.message||'状態を取得できません';}
 catch(e){status.textContent=e.message;}finally{busy=false;buttons();}
}
start.onclick=()=>send('start');document.getElementById('stop').onclick=()=>send('cancel');
async function poll(){if(busy)return;try{const r=await chrome.runtime.sendMessage({kind:'status'});active=!!r.active;status.textContent=r.message;buttons();}catch{}}
poll();setInterval(poll,800);
