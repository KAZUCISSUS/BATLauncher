"""Offline browser smoke test; not a live BeatSage test."""
import asyncio
import base64
import io
import os
from pathlib import Path
import tempfile
import zipfile
import agent

async def test_existing_browser_download(p, root, data, output):
    # Launch only a disposable test browser, then attach just as production
    # attaches to an already running Edge. No new browser in production.
    profile = root / "cdp-profile"
    profile.mkdir()
    native_dir=root/"native-downloads"
    native_dir.mkdir()
    import json
    (profile/"Default").mkdir()
    (profile/"Default"/"Preferences").write_text(json.dumps({"download":{"default_directory":str(native_dir),"prompt_for_download":False,"directory_upgrade":True}}),encoding="utf-8")
    executable = os.environ.get("CHROMIUM_PATH") or p.chromium.executable_path
    process = await asyncio.create_subprocess_exec(
        executable, "--headless=new", "--no-sandbox",
        "--remote-debugging-port=0", "--no-first-run",
        f"--user-data-dir={profile}", "about:blank",
        stdout=asyncio.subprocess.DEVNULL, stderr=asyncio.subprocess.DEVNULL,
    )
    try:
        port_file = profile / "DevToolsActivePort"
        for _ in range(200):
            if process.returncode is not None:
                raise RuntimeError("CDP fixture browser exited")
            try:
                lines=port_file.read_text().splitlines()
                if len(lines)>=2 and lines[0].isdigit() and lines[1].startswith("/"):
                    port,token=lines[:2]
                    break
            except (FileNotFoundError, PermissionError):
                # Chromium can create the file before releasing its Windows write lock.
                pass
            await asyncio.sleep(.1)
        else:
            raise RuntimeError("CDP fixture browser did not publish a readable endpoint")
        b = await p.chromium.connect_over_cdp(
            f"http://127.0.0.1:{port}", no_defaults=True, is_local=True
        )
        try:
            original=b.contexts[0].pages[0]
            def payload(n):
                memory=io.BytesIO()
                with zipfile.ZipFile(memory,"w") as z:
                    z.writestr("Info.dat",'{"_songName":"sample"}')
                    z.writestr("ExpertPlus.dat",str(n))
                    z.writestr("song.ogg","audio")
                    z.writestr("cover.jpg","cover")
                return memory.getvalue()
            (native_dir/"sample.zip").write_bytes(payload(-1))
            baseline=agent.native_baseline(native_dir)
            pages=[await b.contexts[0].new_page() for _ in range(8)]
            for n,page in enumerate(pages):
                encoded=base64.b64encode(payload(n)).decode()
                html=('<div class="modal is-active"><p>Generating Level: sample.mp3</p>'
                      '<progress value="100" max="100"></progress><a download="sample (' +str(n+1)+').zip">'
                      'Click here if the download didn&#39;t begin</a></div>'
                      '<script>document.querySelector("a").href=URL.createObjectURL(new Blob([Uint8Array.from(atob("'
                      +encoded+'"),c=>c.charCodeAt(0))],{type:"application/zip"}))</script>')
                def handler(body):
                    async def fulfill(route):
                        await route.fulfill(status=200,content_type="text/html",body=body)
                    return fulfill
                await page.route("https://beatsage.com/",handler(html))
                await page.goto("https://beatsage.com/")
            relay=await agent.connect_selected_targets(p,f"ws://127.0.0.1:{port}{token}",False,8)
            try:
                targets=await agent.native_target_ids(relay.contexts[0].pages)
                assert len(targets)==8
                session=await b.new_browser_cdp_session()
                await session.send("Browser.setDownloadBehavior", {"behavior":"allow","downloadPath":str(native_dir)})
                slots=[]
                for n,page in enumerate(targets.values()):
                    item=root/("native-"+str(n))
                    item.mkdir()
                    slot={"item":item,"page":page,"complete":False,"sha":"","title":"sample"}
                    assert await agent.native_observe(slot,Path("sample.mp3"))=="complete"
                    assert slot["sha"]
                    slots.append(slot)
                    assert await agent.native_click_download(page,Path("sample.mp3"),slot["name"])
                for _ in range(100):
                    archives=agent.scan_native_archives(native_dir,baseline,{"sample"},{})
                    matches=agent.match_native_archives(slots,archives)
                    if len(matches)==8: break
                    await asyncio.sleep(.2)
                assert len(matches)==8, (len(archives),len(matches),[p.name for p in native_dir.iterdir()])
                assert len(list(native_dir.glob("*.zip")))==9
                for slot in slots:
                    item=slot["item"]
                    await agent.store_download(agent.NativeDownload(matches[item]),item,output)
                    final=Path((item/"result.txt").read_text(encoding="utf-8").splitlines()[1])
                    assert {f.name for f in final.iterdir()}=={"Info.dat","ExpertPlus.dat","song.ogg","cover.jpg"}
                print("Native browser downloads: 8 completed tabs, 8 new archives, 32 files, old archive preserved: PASS")
            finally:
                await agent.stop_target_relay(relay._bmax_relay)
            assert not original.is_closed() and all(not x.is_closed() for x in pages)
        finally:
            await agent.restore_download_behavior(b)
            # Close only this disposable subprocess cleanly; the production
            # agent never closes the user's browser.
            try:
                session = await b.new_browser_cdp_session()
                await session.send("Browser.close")
            except Exception:
                pass
            await b.close()
            try:
                await asyncio.wait_for(process.wait(), 10)
            except asyncio.TimeoutError:
                pass
    finally:
        if process.returncode is None:
            process.terminate()
            await process.wait()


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
        # Mimic real asynchronous metadata and a gesture-only SVG. One parallel
        # job auto-downloads; the other needs the completed-modal fallback.
        tracks = '<div id="details" hidden><p>Your track details:</p><p id="filename"></p><input aria-label="Song Title"><input aria-label="Song Artist"></div>'
        script = """<script>
        let start = null;
        const song = document.getElementById('song');
        let changes=0;
        let originalDocument=window.name!=='failed-once';
        let downloadClicks=0;
        document.getElementById('download').addEventListener('click', e=>{
          if(location.hash==='#fallback-retry' && ++downloadClicks===1) e.preventDefault();
        });
        song.addEventListener('change', async () => {
          changes++;
          if(location.hash==='#chooser' && changes===1) return;
          const bytes=await song.files[0].text();
          if(bytes!=='fake fixture' || song.files[0].type!=='audio/mpeg') return;
          setTimeout(() => {
            document.getElementById('filename').textContent=song.files[0].name;
            document.getElementById('details').hidden=false;
          }, 200);
        });
        const red=document.getElementById('red');
        red.addEventListener('mousedown', e=>{start=e.clientX;});
        red.addEventListener('mouseup', e=>{
          if(start===null || e.clientX-start<50 || !document.querySelector('[aria-label="Song Title"]').value || !document.querySelector('[aria-label="Song Artist"]').value) return;
          if(location.hash==='#no-modal' && window.name!=='failed-once'){
            window.name='failed-once';
            return;
          }
          document.getElementById('modal').classList.add('is-active');
          document.getElementById('modal').hidden=false;
          if(['#message-loop','#estimate-loop'].includes(location.hash) && window.name!=='failed-once'){
            window.name='failed-once';
            if(location.hash==='#message-loop'){
              document.getElementById('estimate').textContent='Based on your track length, your map should take around 10 minutes.';
              document.querySelector('progress').value=95;
              let step=0;
              const messages=['Initializing bit-banging jam session...','Analyzing audio...','Generating patterns...'];
              document.getElementById('status').textContent=messages[0];
              setInterval(()=>{document.getElementById('status').textContent=messages[++step%3];},400);
            }else{
              document.getElementById('estimate').textContent='Based on your track length, your map should take around 0.01 minutes.';
              document.querySelector('progress').value=95;
            }
            return;
          }
          if(['#retry-toast','#reset-song'].includes(location.hash) && window.name!=='failed-once'){
            window.name='failed-once';
            setTimeout(()=>{
              document.getElementById('modal').classList.remove('is-active');
              document.getElementById('modal').hidden=true;
              if(location.hash==='#retry-toast') document.getElementById('error-toast').hidden=false;
              else {
                document.getElementById('details').hidden=true;
                song.value='';
              }
            },1500);
            return;
          }
          if(location.hash==='#stale-toast') {
            if(window.name) throw new Error('Unexpected regeneration');
            window.name='submitted';
            document.getElementById('error-toast').hidden=false;
          }else document.getElementById('error-toast').hidden=true;
          if(location.hash==='#transient-toast'){
            if(window.name) throw new Error('Unexpected regeneration');
            window.name='submitted';
            document.getElementById('modal').hidden=true;
            document.getElementById('error-toast').hidden=false;
            setTimeout(()=>{
              document.getElementById('modal').hidden=false;
              document.getElementById('error-toast').hidden=true;
            },300);
          }
          setTimeout(()=>{
            document.querySelector('progress').value=100;
            document.getElementById('download').hidden=false;
            if(!['#fallback','#fallback-retry','#stale-toast'].includes(location.hash)) document.getElementById('download').click();
          },400);
        });
        </script>"""
        modal = '<div id="error-toast" hidden>Something weird happened. Try again? <button>I PROMISE</button></div><div class="modal" id="modal" hidden><p>Generating Level: sample.mp3</p><p id="estimate"></p><progress max="100" value="15"></progress><p id="status"></p><a id="download" hidden download="sample.zip" href="data:application/zip;base64,'+data+'">Click here if the download didn&#39;t begin</a></div>' 
        pagefile.write_text('<style>select{display:none}label{display:inline-block;position:relative;margin:5px}label input{margin:0}label .check{position:absolute;left:0;top:0;width:18px;height:18px;background:purple;z-index:2}</style><input id="cover" type="file" accept="image/*"><input id="extension" type="file" accept="audio/*"><label class="upload control"><span>Or Upload Song</span><input id="song" type="file" accept=".mp3,.aiff,.aac,.ogg,.wav,.flac,audio/*"></label>'+tracks+controls+'<select><option value="DefaultEnvironment">Default</option><option value="Origins">Origins</option></select><select><option value="v2">V2</option><option value="v2-flow"> V2-Flow (Better flow, less creative) </option><option value="v1">V1 (More unpredictable, fewer modes)</option></select>'
                            +'<nav class="slash-level"><h2>Step 6. Slash to Download!</h2><svg id="red" width="160" height="160"><rect width="160" height="160" fill="orange"/></svg></nav><nav class="slash-level"><h2>Step 7. Give Feedback</h2><svg id="blue" width="120" height="120"><rect width="120" height="120" fill="blue"/></svg></nav>'
                            +modal+script,encoding="utf-8")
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
                    # Use same fixture for simultaneous tracks; auto-download checks
                    # gesture, file choice, and required metadata.
                    await asyncio.wait_for(agent.generate(page,source,item,output,30),timeout=90)
                    assert await page.get_by_role("textbox",name="Song Title").input_value() == "sample"
                    assert await page.get_by_role("textbox",name="Song Artist").input_value() == "Unknown Artist"
                    assert await page.locator("#song").evaluate("(el) => el.files.length") == 1
                    assert await page.locator("#cover").evaluate("(el) => el.files.length") == 0
                    assert await page.locator("#extension").evaluate("(el) => el.files.length") == 0
                    assert (item/"result.txt").read_text(encoding="utf-8").startswith("OK")
                    assert (item/"sample.zip").exists()
                    if n in (2,4,8,9,11) or n>=12:
                        assert await page.evaluate("() => originalDocument && changes === 1"), "Existing selected track must be reslashed without reloading/uploading"
                finally:
                    await context.close()
            await asyncio.gather(*(track(n) for n in range(2)))
            agent.DOWNLOAD_RETRY_INTERVAL=.3
            agent.DOWNLOAD_FINAL_GRACE=.5
            agent.URL=pagefile.as_uri()+"#fallback"
            await track(2)
            agent.URL=pagefile.as_uri()+"#chooser"
            await track(3)
            agent.RETRY_RESET_GRACE=1
            agent.RETRY_TOAST_GRACE=1
            agent.retry_delay=lambda failures: .1
            agent.URL=pagefile.as_uri()+"#retry-toast"
            await track(4)
            agent.URL=pagefile.as_uri()+"#reset-song"
            await track(5)
            agent.GENERATION_POLL_SECONDS=.05
            agent.MIN_LOOP_WATCH_SECONDS=1
            agent.URL=pagefile.as_uri()+"#message-loop"
            await track(6)
            agent.URL=pagefile.as_uri()+"#estimate-loop"
            await track(7)
            agent.URL=pagefile.as_uri()+"#fallback-retry"
            await track(8)
            agent.URL=pagefile.as_uri()+"#stale-toast"
            await track(9)
            agent.URL=pagefile.as_uri()+"#transient-toast"
            await track(10)
            agent.RETRY_START_GRACE=1
            agent.URL=pagefile.as_uri()+"#no-modal"
            await track(11)
            # Eight completed but not automatically downloaded maps must all
            # be recovered using the DOM download control without reloading.
            agent.URL=pagefile.as_uri()+"#fallback"
            await asyncio.gather(*(track(n) for n in range(12,20)))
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
            await test_existing_browser_download(p, root, data, output)
        assert len(list(output.glob("*/Info.dat")))==28
        print("Offline browser fixture: concurrent tracks, ZIP fallback, upload retry, reset recovery, five loops, stale/transient toasts, repeated ZIP retrieval and estimated timeout: PASS")
if __name__=="__main__":
    asyncio.run(main())
