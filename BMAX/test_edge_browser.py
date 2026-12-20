"""Offline real Chromium extension: eight distinct existing BeatSage tabs."""
import asyncio
import base64
import hashlib
import io
from pathlib import Path
import tempfile
import zipfile
import agent

async def main():
    from playwright.async_api import async_playwright
    with tempfile.TemporaryDirectory() as tmp:
        root=Path(tmp)
        source=root/"sample.mp3";source.write_bytes(b"fixture audio")
        ext=Path(__file__).resolve().parent/"edge"
        controls="".join('<label><input type="checkbox" '+('checked' if not value else '')+'>'+label+'</label>'
                         for group in (agent.DIFFICULTIES,agent.MODES,agent.EVENTS) for label,value in group.items())
        async with async_playwright() as p:
            ctx=await p.chromium.launch_persistent_context(str(root/"profile"),channel="chromium",headless=True,
                        args=[f"--disable-extensions-except={ext}",f"--load-extension={ext}"])
            try:
                worker=ctx.service_workers[0] if ctx.service_workers else await ctx.wait_for_event("serviceworker",timeout=30000)
                pages=[]
                hashes={}
                for n in range(8):
                    mem=io.BytesIO()
                    with zipfile.ZipFile(mem,"w") as z:
                        z.writestr("Info.dat",'{"_songName":"sample"}')
                        z.writestr("ExpertPlus.dat",str(n));z.writestr("song.ogg","audio");z.writestr("cover.jpg","cover")
                    bytes_=mem.getvalue()
                    hashes[n]=hashlib.sha256(bytes_).hexdigest()
                    data=base64.b64encode(bytes_).decode()
                    html='''<html><body style="margin:20px">
                    <label class="upload control"><input id="song" type="file" accept=".mp3,.wav,.flac,audio/*">Or Upload Song</label>
                    <div id="details" hidden><p id="filename"></p><input aria-label="Song Title" value="sample"><input aria-label="Song Artist" value="artist"></div>'''+controls+'''
                    <select style="display:none"><option value="Other">Other</option><option value="Origins">Origins</option></select>
                    <select style="display:none"><option value="v2">V2</option><option value="v2-flow">V2-Flow</option></select>
                    <div style="margin:60px"><svg id="red" width="200" height="150"><rect id="outline" x="30" y="20" width="140" height="100" fill="orange"/></svg></div>
                    <div class="modal" hidden><p class="modal-card-title">Generating Level: sample.mp3</p><progress value="100" max="100"></progress><a download="sample.zip">Click here if the download didn't begin</a></div>
                    <script>
                      let start=null;
                      song.addEventListener("change",async()=>{if(await song.files[0].text()==="fixture audio"){
                        filename.textContent=song.files[0].name;details.hidden=false;
                      }});
                      document.addEventListener("mousedown",e=>{if(e.isTrusted)start=e.clientX;});
                      document.addEventListener("mouseup",e=>{
                        const r=document.querySelector("#outline").getBoundingClientRect();
                        if(!e.isTrusted||start===null||start>=r.left||e.clientX<=r.right||details.hidden)return;
                        const modal=document.querySelector(".modal");modal.hidden=false;modal.classList.add("is-active");
                        const a=modal.querySelector("a");a.href=URL.createObjectURL(new Blob([Uint8Array.from(atob("'''+data+'''"),c=>c.charCodeAt(0))],{type:"application/zip"}));
                      });
                    </script></body></html>'''
                    page=await ctx.new_page()
                    async def route_handler(route, body=html):
                        await route.fulfill(status=200,content_type="text/html",body=body)
                    # Avoid a 2-argument route signature.
                    def bind(body):
                        async def f(route): await route.fulfill(status=200,content_type="text/html",body=body)
                        return f
                    await page.route("https://beatsage.com/**",bind(html))
                    await page.goto(f"https://beatsage.com/?slot={n}")
                    pages.append(page)
                result=await worker.evaluate('''async (source)=>{
                  const tabs=await chrome.tabs.query({url:"https://beatsage.com/*"});
                  const result=[];
                  for(const t of tabs){
                    await page(t.id,configure);
                    await upload(t.id,source);
                    await waitPage(t.id,async()=>{const s=await page(t.id,inspect,["sample.mp3"]);return s.song?s:null;},15000);
                    await slash(t.id);
                    const s=await waitPage(t.id,async()=>{const s=await page(t.id,inspect,["sample.mp3"]);return s.download?s:null;},15000);
                    const b=await page(t.id,getBlob,[s.href,true]);
                    result.push({slot:Number(new URL(t.url).searchParams.get("slot")),sha:b.sha,body:b.base64});
                  }
                  return result;
                }''',str(source))
                assert len(result)==8
                assert {x["slot"]:x["sha"] for x in result}==hashes
                assert all(hashlib.sha256(base64.b64decode(x["body"])).hexdigest()==x["sha"] for x in result)
                assert all(not p.is_closed() for p in pages)
                print("Actual Chromium extension: 8 existing tabs, settings, local file upload, trusted slash, 8 ZIP blobs: PASS")
            finally: await ctx.close()
if __name__=="__main__":asyncio.run(main())
