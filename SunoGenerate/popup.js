(async()=>{
const a=document.getElementById('account'),status=document.getElementById('status');
const s=await chrome.storage.local.get(['account','active','lastError']);a.value=s.account||'';status.textContent=s.active?'生成処理中':s.lastError||'待機';
document.getElementById('save').onclick=async()=>{
 if((await chrome.storage.local.get('active')).active){status.textContent='実行中は変更できません';return}
 await chrome.storage.local.set({account:a.value});await chrome.runtime.sendMessage({op:'poll'});status.textContent='保存しました。接続状態はバッジを確認';
};
})();
