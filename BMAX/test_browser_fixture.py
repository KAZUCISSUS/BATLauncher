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
        pagefile.write_text('<style>select{display:none}label{display:inline-block;position:relative;margin:5px}label input{margin:0}label .check{position:absolute;left:0;top:0;width:18px;height:18px;background:purple;z-index:2}</style><input id="cover" type="file" accept="image/*"><input id="extension" type="file" accept="audio/*"><label class="upload control"><input id="song" type="file" accept=".mp3,.aiff,.aac,.ogg,.wav,.flac,audio/*"></label>'+controls+'<select><option value="DefaultEnvironment">Default</option><option value="Origins">Origins</option></select><select><option value="v2">V2</option><option value="v2-flow"> V2-Flow (Better flow, less creative) </option><option value="v1">V1 (More unpredictable, fewer modes)</option></select>'
                            +'<nav class="slash-level"><h2>Step 6. Slash to Download!</h2><svg id="red" width="120" height="120" onclick="document.getElementById(\'download\').click()"><rect width="120" height="120" fill="red"/></svg></nav><nav class="slash-level"><h2>Step 7. Give Feedback</h2><svg id="blue" width="120" height="120"><rect width="120" height="120" fill="blue"/></svg></nav>'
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
                    await agent.prepare(page)
                    control, is_slash = await agent.find_generate_control(page)
                    assert is_slash and await control.get_attribute("id") == "red"
                    assert await page.locator("select").nth(0).input_value() == "Origins"
                    assert await page.locator("select").nth(1).input_value() == "v2-flow"
                    assert await (await agent.find_audio_upload(page)).get_attribute("id") == "song"
                    await agent.generate(page,source,item,output,30)
                    assert await page.locator("#song").evaluate("(el) => el.files.length") == 1
                    assert await page.locator("#cover").evaluate("(el) => el.files.length") == 0
                    assert await page.locator("#extension").evaluate("(el) => el.files.length") == 0
                    assert (item/"result.txt").read_text(encoding="utf-8").startswith("OK")
                    assert (item/"sample.zip").exists()
                finally:
                    await context.close()
            await asyncio.gather(*(track(n) for n in range(2)))
            page=await browser.new_page()
            try:
                await page.set_content('<input type="file" accept=".mp3,.wav,.flac,audio/*" id="fallback"><input type="file" accept="image/*">')
                assert await (await agent.find_audio_upload(page, timeout=0)).get_attribute("id") == "fallback"
                for markup, count in [('<input type="file" accept="audio/*"><input type="file" accept=".mp3">', 2),
                                      ('<input type="file" accept="image/*">', 0), ('<input type="file" accept="audio/*">', 1)]:
                    await page.set_content(markup)
                    try:
                        await agent.find_audio_upload(page, timeout=0)
                    except RuntimeError as exc:
                        assert f"音源対応 {count} 件" in str(exc)
                    else:
                        raise AssertionError("Ambiguous/missing audio input accepted")
            finally:
                await page.close()
            await browser.close()
        assert len(list(output.glob("*/Info.dat")))==2
        print("Two concurrent offline browser fixture tracks: PASS")
if __name__=="__main__":
    asyncio.run(main())
