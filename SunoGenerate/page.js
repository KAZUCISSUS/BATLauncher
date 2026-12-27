/* DOM-only adapter. Fail closed if the expected accessible controls are absent. */
(()=> {
 const norm=s=>String(s||'').trim().replace(/\s+/g,' ');
 const shown=e=>e instanceof HTMLElement&&e.getBoundingClientRect().width>0&&e.getBoundingClientRect().height>0&&getComputedStyle(e).visibility!=='hidden';
 const label=e=>norm(e.getAttribute('aria-label')||e.innerText||e.textContent);
 const controls=()=>[...document.querySelectorAll('button,[role=button],[role=option],[role=radio],[role=switch],[role=checkbox],input[type=checkbox],input[type=radio]')].filter(shown);
 const exact=(name,scope=document)=>controls().filter(e=>scope.contains(e)&&label(e).toLowerCase()===name.toLowerCase());
 const only=(xs,what)=>{if(xs.length!==1)throw Error(what+' が一意に確認できません ('+xs.length+')');return xs[0]};
 const delay=ms=>new Promise(r=>setTimeout(r,ms));
 const pressed=e=>{for(const k of ['aria-pressed','aria-checked','aria-selected'])if(e.hasAttribute(k))return e.getAttribute(k)==='true';if(e instanceof HTMLInputElement&&['radio','checkbox'].includes(e.type))return e.checked;const s=e.getAttribute('data-state');if(s==='checked'||s==='active'||s==='on')return true;if(s==='unchecked'||s==='inactive'||s==='off')return false;return null};
 const ensureToggle=async(name,value)=>{let e=only(exact(name),name);let state=pressed(e);if(state===null)throw Error(name+' 選択状態を確認できません');if(state!==value){e.click();await delay(250)}e=only(exact(name),name);if(pressed(e)!==value)throw Error(name+' 設定未確認')};
 function formField(names,selector){
   const all=[...document.querySelectorAll(selector)].filter(shown);
   return only(all.filter(e=>{
     const associated=[...(e.labels||[])].map(x=>label(x)).concat([e.getAttribute('aria-label'),e.getAttribute('placeholder'),e.getAttribute('name')]).filter(Boolean).map(x=>norm(x).toLowerCase());
     const refs=(e.getAttribute('aria-labelledby')||'').split(/\s+/).map(x=>document.getElementById(x)).filter(Boolean);
     associated.push(...refs.map(label).map(x=>x.toLowerCase()));
     return associated.some(a=>names.some(n=>a===n.toLowerCase()||a.startsWith(n.toLowerCase()+' ')));
   }),names[0]);
 }
 function setField(e,value){
   const proto=e instanceof HTMLTextAreaElement?HTMLTextAreaElement.prototype:HTMLInputElement.prototype;
   Object.getOwnPropertyDescriptor(proto,'value').set.call(e,value);
   e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));
   if(e.value!==value)throw Error('入力値確認失敗');
 }
 const slider=(names,value)=>{
   const e=formField(names,'input[type=range]');
   const max=Number(e.max||100),min=Number(e.min||0);const v=max===1?value/100:value;
   if(v<min||v>max)throw Error('スライダー範囲不一致');
   setField(e,String(v));if(Number(e.value)!==v)throw Error('スライダー確認失敗');
 };
 const modelName=s=>norm(s).toLowerCase().replace(/[^a-z0-9]/g,'');
 function account(handle){
   const exactPath='/@'+handle.toLowerCase();
   return [...document.querySelectorAll('nav a[href],header a[href],[role=navigation] a[href],[role=menu] a[href]')].filter(shown).some(e=>new URL(e.href).hostname==='suno.com'&&new URL(e.href).pathname.toLowerCase().replace(/\/$/,'')===exactPath);
 }
 function credits(){
   const texts=[...document.querySelectorAll('nav,header,[role=navigation],[role=menu]')].filter(shown).map(e=>e.innerText);
   const matches=new Set(texts.flatMap(t=>[...t.matchAll(/(?:^|\s)(\d[\d,]*)\s*(?:credits?|クレジット)(?:\s|$)/gi)].map(m=>Number(m[1].replace(/,/g,'')))));
   if(matches.size!==1)throw Error('残ポイントを一意に確認できません');
   return [...matches][0];
 }
 const uuid=/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
 function songs(title){
   const all=new Map();
   for(const a of document.querySelectorAll('a[href*="/song/"]')){
     if(!shown(a))continue;let m=new URL(a.href).pathname.match(/^\/song\/([^/]+)\/?$/);if(!m||!uuid.test(m[1]))continue;
     const row=a.closest('[role=row],[data-testid*="clip"],[data-testid*="song"],li,article')||a;
     const exactTitle=[a,...row.querySelectorAll('a,span,p,h1,h2,h3')].some(e=>shown(e)&&norm(e.textContent)===title);
     all.set(m[1].toLowerCase(),exactTitle);
   }
   return [...all].map(([id,matches])=>({id,matches}));
 }
 async function prepare(job){
   if(location.hostname!=='suno.com'||!location.pathname.startsWith('/create'))throw Error('Suno Createタブではありません');
   if(!account(job.handle))throw Error('サインイン中のアカウントを確認できません。ナビゲーションのアカウント表示を確認');
   if(credits()<job.requiredCredits)throw Error('残ポイント不足');
   // Exact workspace selector must be visible and selected by the existing button.
   const work=controls().filter(e=>e.getAttribute('aria-haspopup')&&label(e)===job.workspace);
   if(work.length!==1)throw Error('Workspace '+job.workspace+' を選択してください（未確認のまま生成しません）');
   const custom=exact('Custom');if(custom.length!==1||pressed(custom[0])!==true)throw Error('Customモードを選択してください');
   const model=controls().filter(e=>e.getAttribute('aria-haspopup')&&modelName(label(e))===modelName(job.model));
   if(model.length!==1)throw Error('v6-miniモデルの選択を確認できません');
   await ensureToggle('Instrumental',!job.vocal);
   const more=exact('More options');if(more.length===1&&more[0].getAttribute('aria-expanded')==='false'){more[0].click();await delay(250)}
   if(job.vocal)await ensureToggle('Female',true);
   slider(['Weirdness'],job.weirdness);slider(['Style Influence'],job.influence);
   await ensureToggle('Max Mode',false);await ensureToggle('Personalize',false);
   const variety=only(exact(job.variety),'Variety Normal');if(pressed(variety)!==true)throw Error('Variety Normalを選択してください');
   if(job.vocal)setField(formField(['Lyrics','Enter your lyrics'],'textarea'),job.lyrics);
   setField(formField(['Styles','Style','Style of music'],'textarea,input[type=text]'),job.style);
   setField(formField(['Title','Song title'],'input[type=text],input:not([type])'),job.title);
   const create=only(exact('Create'),'Create');if(create.disabled||create.getAttribute('aria-disabled')==='true')throw Error('Createボタン無効');
   return {baseline:songs(job.title).map(x=>x.id)};
 }
 function click(job){
   if(!account(job.handle)||credits()<10)throw Error('生成直前にアカウント・残高が変化');
   if(formField(['Title','Song title'],'input[type=text],input:not([type])').value!==job.title||formField(['Styles','Style','Style of music'],'textarea,input[type=text]').value!==job.style||job.vocal&&formField(['Lyrics','Enter your lyrics'],'textarea').value!==job.lyrics)throw Error('生成直前に入力が変化');
   const create=only(exact('Create'),'Create');if(create.disabled||create.getAttribute('aria-disabled')==='true')throw Error('Createボタン無効');create.click();
 }
 function points(handle){
   if(location.hostname!=='suno.com'||!location.pathname.startsWith('/create'))throw Error('Suno Createタブではありません');
   if(!account(handle))throw Error('アカウント本人確認ができません');
   return credits();
 }
 globalThis.BatSunoGenerate={prepare,click,songs,points};
})();
