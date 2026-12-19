"""Offline browser smoke test; not a live BeatSage test."""
import asyncio
import base64
import io
import os
from pathlib import Path
import tempfile
import zipfile
import agent

async def main():
    from playwright.async_api import async_playwright
    with tempfile.TemporaryDirectory() as td:
        root=Path(td)
        memory=io.BytesIO()
        with zipfile.ZipFile(memory, "w") as z:
            z.writestr("Info.dat","{}")
            z.writestr("ExpertPlusStandard.dat","{}")
        data=base64.b64encode(memory.getvalue()).decode()
        controls="".join('<label><input type="checkbox" '+('checked' if not wanted else '')+'><span class="check"></span>'+label+'</label>'
                         for group in (agent.DIFFICULTIES,agent.MODES,agent.EVENTS) for label,wanted in group.items())
        pagefile=root/"fixture.html"
        pagefile.write_text('<style>select{display:none}label{display:inline-block;position:relative;margin:5px}label input{margin:0}label .check{position:absolute;left:0;top:0;width:18px;height:18px;background:purple;z-index:2}</style><input type="file">'+controls+'<select><option>Other</option><option>Origins</option></select><select><option>V1</option><option>V2-Flow</option></select>'
                            +'<button onclick="document.getElementById(\'download\').click()">Generate Level</button>'
                            +'<a id="download" download="sample.zip" href="data:application/zip;base64,'+data+'">ZIP</a>',encoding="utf-8")
        agent.URL=pagefile.as_uri()
        output=root/"out";output.mkdir()
        source=root/"sample.mp3";source.write_bytes(b"fake fixture")
        async with async_playwright() as p:
            executable=os.environ.get("CHROMIUM_PATH")
            browser=await p.chromium.launch(headless=True, **({"executable_path":executable} if executable else {}))
            async def track(n):
                item=root/str(n);item.mkdir()
                context=await browser.new_context(accept_downloads=True)
                try:
                    page=await context.new_page()
                    await agent.generate(page,source,item,output,30)
                    assert (item/"result.txt").read_text(encoding="utf-8").startswith("OK")
                    assert (item/"sample.zip").exists()
                finally:
                    await context.close()
            await asyncio.gather(*(track(n) for n in range(2)))
            await browser.close()
        assert len(list(output.glob("*/Info.dat")))==2
        print("Two concurrent offline browser fixture tracks: PASS")
if __name__=="__main__":
    asyncio.run(main())
