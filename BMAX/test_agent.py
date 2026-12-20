import tempfile
from pathlib import Path
import unittest
import zipfile
import agent


class AgentTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.output = self.root / "out"
        self.output.mkdir()
        self.archive = self.root / "test.zip"

    def tearDown(self):
        self.temp.cleanup()

    def archive_with(self, files):
        with zipfile.ZipFile(self.archive, "w") as z:
            for name, content in files.items():
                z.writestr(name, content)

    def test_archive_and_collision(self):
        self.archive_with({"nested/Info.dat": "{}", "nested/ExpertPlusStandard.dat": "{}"})
        a = Path(agent.extract_archive(self.archive, self.output, "日本語 曲.zip"))
        b = Path(agent.extract_archive(self.archive, self.output, "日本語 曲.zip"))
        self.assertEqual(a.name, "日本語 曲")
        self.assertEqual(b.name, "日本語 曲 (2)")
        self.assertTrue((a / "Info.dat").is_file())
        self.assertTrue((b / "Info.dat").is_file())

    def test_winrar_local_extraction_and_fallback(self):
        from unittest.mock import patch
        import subprocess
        self.archive_with({"nested/Info.dat": "{}", "nested/audio.ogg": "sample"})
        notices = []
        def fake_winrar(args, **kwargs):
            self.assertEqual(args[1], "x")
            self.assertIn("-o-", args)
            self.assertTrue(Path(args[-2]).samefile(self.archive))
            self.assertFalse(Path(args[-1]).resolve().is_relative_to(self.output.resolve()))
            with zipfile.ZipFile(args[-2]) as z:
                z.extractall(args[-1])
        with patch.object(agent, "find_winrar", return_value=Path("WinRAR.exe")), patch.object(agent.subprocess, "run", side_effect=fake_winrar) as run:
            final=Path(agent.extract_archive(self.archive, self.output, "test.zip", notices.append))
            run.assert_called_once()
        self.assertEqual((final/"audio.ogg").read_text(), "sample")
        self.assertTrue(any("WinRARローカル" in n for n in notices))
        with patch.object(agent, "find_winrar", return_value=Path("WinRAR.exe")), patch.object(agent.subprocess, "run", side_effect=subprocess.CalledProcessError(2, "WinRAR")):
            final=Path(agent.extract_archive(self.archive, self.output, "test.zip", notices.append))
        self.assertEqual(final.name,"test (2)")
        self.assertTrue(any("Pythonへ切替" in n for n in notices))

    def test_parallel_extract_and_unique_publish(self):
        from concurrent.futures import ThreadPoolExecutor
        from unittest.mock import patch
        import threading
        self.archive_with({"Info.dat": "{}", "audio.ogg": "audio"})
        barrier = threading.Barrier(4)
        original = agent.python_extract
        def simultaneous(*args):
            barrier.wait(timeout=10)
            original(*args)
        with patch.object(agent, "find_winrar", return_value=None), patch.object(agent, "python_extract", side_effect=simultaneous):
            with ThreadPoolExecutor(max_workers=4) as pool:
                results=list(pool.map(lambda n: agent.extract_archive(self.archive,self.output,"same.zip"), range(4)))
        self.assertEqual(len(set(results)), 4)
        self.assertEqual({p.name for p in self.output.iterdir()}, {"same","same (2)","same (3)","same (4)"})
        self.assertTrue(all((Path(r)/"Info.dat").is_file() for r in results))

    def test_bad_zip_is_rejected_before_calling_winrar(self):
        from unittest.mock import patch
        self.archive_with({"Info.dat":"{}", "../escape.txt":"bad"})
        with patch.object(agent,"find_winrar",return_value=Path("WinRAR.exe")), patch.object(agent.subprocess,"run") as run:
            with self.assertRaises(ValueError):
                agent.extract_archive(self.archive,self.output,"bad.zip")
            run.assert_not_called()

    def test_traversal(self):
        self.archive_with({"Info.dat": "{}", "../escape.txt": "bad"})
        with self.assertRaises(ValueError):
            agent.extract_archive(self.archive, self.output, "evil.zip")
        self.assertFalse((self.root / "escape.txt").exists())
        self.assertEqual(list(self.output.iterdir()), [])

    def test_windows_bad_path(self):
        self.archive_with({"Info.dat": "{}", "folder/CON.txt": "bad"})
        with self.assertRaises(ValueError):
            agent.extract_archive(self.archive, self.output, "evil.zip")

    def test_missing_info(self):
        self.archive_with({"other.txt": "bad"})
        with self.assertRaises(ValueError):
            agent.extract_archive(self.archive, self.output, "bad.zip")

    def test_pending_claim_cancel_and_restart(self):
        queue = self.root / "queue"
        job = queue / "job-001"
        item = job / "000001"
        item.mkdir(parents=True)
        self.assertEqual(list(agent.pending_items(queue)), [])
        (job / "ready").write_text("ready")
        self.assertEqual(list(agent.pending_items(queue)), [(job, item)])
        self.assertTrue(agent.claim_item(job, item))
        self.assertFalse(agent.claim_item(job, item))
        self.assertTrue((item / "result.txt").read_text(encoding="utf-8").startswith("ERROR"))
        self.assertEqual(list(agent.pending_items(queue)), [])
        second = job / "000002"
        second.mkdir()
        (job / "cancel").write_text("")
        self.assertFalse(agent.claim_item(job, second))
        self.assertTrue((second / "result.txt").read_text(encoding="utf-8").startswith("CANCELED"))

    def test_grouped_queue_waits_for_all_eight_before_next_song(self):
        queue = self.root / "queue"
        job = queue / "job-001"
        job.mkdir(parents=True)
        (job / "ready").write_text(agent.GROUPED_QUEUE)
        items = [job / f"{n:06d}" for n in range(1, 17)]
        for item in items:
            item.mkdir()
        for n in (1, 2):
            folder = job / "sources" / f"{n:06d}"
            folder.mkdir(parents=True)
            (folder / f"song{n}.mp3").write_bytes(b"test source")
        later = queue / "job-002"
        later_item = later / "000001"
        later_item.mkdir(parents=True)
        (later / "ready").write_text("BATLauncher/1")
        self.assertEqual([i for _, i in agent.pending_items(queue)], items[:8])
        for item in items[:8]:
            self.assertEqual(agent.audio_source(job, item).name, "song1.mp3")
            self.assertTrue(agent.claim_item(job, item))
        # Seven finished, one still running: no second song or other job.
        for item in items[:7]:
            (item / agent.TERMINAL).write_text("OK")
        self.assertEqual(list(agent.pending_items(queue)), [(job, items[7])])
        (items[7] / agent.TERMINAL).write_text("OK")
        self.assertEqual([i for _, i in agent.pending_items(queue)], items[8:])
        for item in items[8:]:
            self.assertEqual(agent.audio_source(job, item).name, "song2.mp3")
            (item / agent.TERMINAL).write_text("OK")
        self.assertEqual(list(agent.pending_items(queue)), [(later, later_item)])

    def test_grouped_cancel_exposes_all_pending_without_starting(self):
        queue = self.root / "queue"
        job = queue / "job-001"
        job.mkdir(parents=True)
        (job / "ready").write_text(agent.GROUPED_QUEUE)
        items = [job / f"{n:06d}" for n in range(1, 17)]
        for item in items:
            item.mkdir()
        (job / "cancel").write_text("")
        self.assertEqual([i for _, i in agent.pending_items(queue)], items)
        for item in items:
            self.assertFalse(agent.claim_item(job, item))
        self.assertEqual(list(agent.pending_items(queue)), [])

    def test_exact_settings(self):
        self.assertEqual([x for x,y in agent.DIFFICULTIES.items() if y], ["Expert+"])
        self.assertEqual([x for x,y in agent.MODES.items() if y], ["Standard"])
        self.assertFalse(any(agent.EVENTS.values()))


if __name__ == "__main__":
    unittest.main()


class ExistingEdgeTests(unittest.IsolatedAsyncioTestCase):
    def mock_browser(self, number=8):
        from types import SimpleNamespace
        from unittest.mock import AsyncMock
        pages = [SimpleNamespace(url="https://beatsage.com/") for _ in range(number)]
        pages += [SimpleNamespace(url="https://example.com/")]
        browser = SimpleNamespace(contexts=[SimpleNamespace(pages=pages)])
        chromium = SimpleNamespace(connect_over_cdp=AsyncMock(return_value=browser), launch=AsyncMock())
        return SimpleNamespace(chromium=chromium), browser

    async def test_default_existing_only(self):
        pw, browser = self.mock_browser()
        b, pages, owned = await agent.browser_pages(pw, {"slots":8,"cdp_endpoint":""})
        self.assertIs(b,browser)
        self.assertEqual(len(pages),8)
        self.assertFalse(owned)
        pw.chromium.connect_over_cdp.assert_awaited_once_with(agent.EDGE_CHANNEL, no_defaults=False, is_local=True, timeout=30000)
        pw.chromium.launch.assert_not_awaited()

    async def test_legacy_404_channel_fallback(self):
        pw, browser = self.mock_browser()
        pw.chromium.connect_over_cdp.side_effect = [RuntimeError("Unexpected status 404"), browser]
        await agent.browser_pages(pw, {"slots":8,"cdp_endpoint":"http://127.0.0.1:9222"})
        self.assertEqual(pw.chromium.connect_over_cdp.await_count,2)
        self.assertEqual(pw.chromium.connect_over_cdp.await_args.args,(agent.EDGE_CHANNEL,))
        pw.chromium.launch.assert_not_awaited()

    async def test_channel_timeout_retries_existing_only(self):
        from unittest.mock import patch
        from playwright.async_api import TimeoutError
        pw, browser = self.mock_browser()
        pw.chromium.connect_over_cdp.side_effect = [RuntimeError("Unexpected status 404"), TimeoutError("ws://localhost:9222/devtools/browser/test ws connected, handshake timed out")]
        with patch.object(agent,"diagnose_edge",return_value=True), patch.object(agent,"connect_selected_targets",return_value=browser) as relay:
            b, pages, owned = await agent.browser_pages(pw, {"slots":8,"cdp_endpoint":"http://127.0.0.1:9222"})
        self.assertIs(b,browser)
        self.assertEqual(len(pages),8)
        self.assertFalse(owned)
        self.assertEqual([c.args[0] for c in pw.chromium.connect_over_cdp.await_args_list],
                         ["http://127.0.0.1:9222",agent.EDGE_CHANNEL])
        self.assertEqual([c.kwargs["timeout"] for c in pw.chromium.connect_over_cdp.await_args_list],[15000,30000])
        relay.assert_awaited_once()
        pw.chromium.launch.assert_not_awaited()

    async def test_channel_timeout_exhausted(self):
        from unittest.mock import patch
        from playwright.async_api import TimeoutError
        pw, _ = self.mock_browser()
        pw.chromium.connect_over_cdp.side_effect = TimeoutError("ws connected, handshake timed out")
        with patch.object(agent,"diagnose_edge",return_value=False) as diagnostic:
            with self.assertRaises(agent.EdgeConnectionError):
                await agent.browser_pages(pw, {"slots":8}, probe=True)
        self.assertEqual(pw.chromium.connect_over_cdp.await_count,1)
        diagnostic.assert_awaited_once()
        self.assertTrue(all(c.kwargs["no_defaults"] for c in pw.chromium.connect_over_cdp.await_args_list))
        pw.chromium.launch.assert_not_awaited()

    def test_diagnostic_endpoint_local_only(self):
        self.assertEqual(agent.diagnostic_ws_endpoint("ws://localhost:9222/devtools/browser/test-123"),
                         "ws://127.0.0.1:9222/devtools/browser/test-123")
        for url in ["ws://example.com:9222/devtools/browser/test","ws://localhost:99999/devtools/browser/test",
                    "ws://localhost:9222/devtools/page/test","http://localhost:9222"]:
            self.assertIsNone(agent.diagnostic_ws_endpoint(url))

    async def test_channel_permission_denied_is_not_retried(self):
        pw, _ = self.mock_browser()
        pw.chromium.connect_over_cdp.side_effect = RuntimeError("Permission denied")
        with self.assertRaises(agent.EdgeConnectionError):
            await agent.browser_pages(pw, {"slots":8})
        self.assertEqual(pw.chromium.connect_over_cdp.await_count,1)
        pw.chromium.launch.assert_not_awaited()

    async def test_no_new_window_on_failed_connection(self):
        pw, _ = self.mock_browser()
        pw.chromium.connect_over_cdp.side_effect = RuntimeError("Permission denied")
        with self.assertRaises(RuntimeError):
            await agent.browser_pages(pw, {"slots":8,"cdp_endpoint":"http://127.0.0.1:9222"})
        pw.chromium.launch.assert_not_awaited()
        self.assertEqual(pw.chromium.connect_over_cdp.await_count,1)

    async def test_fail_on_missing_or_extra_pages(self):
        for count in (7,9):
            pw, _ = self.mock_browser(count)
            with self.assertRaises(RuntimeError):
                await agent.browser_pages(pw, {"slots":8})
            pw.chromium.launch.assert_not_awaited()

    async def test_reject_external_endpoint(self):
        pw, _ = self.mock_browser()
        with self.assertRaises(ValueError):
            await agent.browser_pages(pw, {"slots":8,"cdp_endpoint":"http://example.com:9222"})
        pw.chromium.connect_over_cdp.assert_not_awaited()
        pw.chromium.launch.assert_not_awaited()


class GroupedWorkerTests(unittest.IsolatedAsyncioTestCase):
    async def test_eight_workers_keep_song_barrier(self):
        import asyncio
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as td:
            queue = Path(td) / "queue"
            job = queue / "job-001"
            job.mkdir(parents=True)
            (job / "ready").write_text(agent.GROUPED_QUEUE)
            for n in range(1, 17):
                (job / f"{n:06d}").mkdir()
            for n in (1, 2):
                folder = job / "sources" / f"{n:06d}"
                folder.mkdir(parents=True)
                (folder / f"song{n}.mp3").write_bytes(b"fixture")
            gates = [asyncio.Event() for _ in range(16)]
            first_started, second_started = asyncio.Event(), asyncio.Event()
            starts = []

            async def fake_generate(page, source, item, output, timeout):
                index = int(item.name) - 1
                starts.append((index, page, source.name))
                if sum(i < 8 for i, _, _ in starts) == 8:
                    first_started.set()
                if sum(i >= 8 for i, _, _ in starts) == 8:
                    second_started.set()
                await gates[index].wait()
                agent.atomic_text(item / agent.TERMINAL, "OK")

            lock, occupied = asyncio.Lock(), set()
            with patch.object(agent, "generate", fake_generate):
                tasks = [asyncio.create_task(agent.worker(p, queue, Path(td), {"timeout_seconds": 60}, lock, occupied)) for p in range(8)]
                try:
                    await asyncio.wait_for(first_started.wait(), 10)
                    self.assertEqual({p for i,p,s in starts}, set(range(8)))
                    self.assertEqual({s for i,p,s in starts}, {"song1.mp3"})
                    for gate in gates[:7]:
                        gate.set()
                    await asyncio.sleep(2.2)
                    self.assertEqual(len(starts), 8)
                    gates[7].set()
                    await asyncio.wait_for(second_started.wait(), 10)
                    self.assertEqual({p for i,p,s in starts if i >= 8}, set(range(8)))
                    self.assertEqual({s for i,p,s in starts if i >= 8}, {"song2.mp3"})
                finally:
                    for task in tasks:
                        task.cancel()
                    await asyncio.gather(*tasks, return_exceptions=True)


    async def test_update_drains_active_workers_without_claiming_next_song(self):
        import asyncio
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as td:
            queue = Path(td) / "queue"
            job = queue / "job-001"
            job.mkdir(parents=True)
            (job / "ready").write_text(agent.GROUPED_QUEUE)
            for n in range(1, 17):
                (job / f"{n:06d}").mkdir()
            for n in (1,2):
                folder = job / "sources" / f"{n:06d}"
                folder.mkdir(parents=True)
                (folder / "song.mp3").write_bytes(b"fixture")
            release, started, drained = asyncio.Event(), asyncio.Event(), asyncio.Event()
            active = []
            requested = False

            async def fake_generate(page, source, item, output, timeout):
                active.append(int(item.name))
                if len(active) == 8:
                    started.set()
                await release.wait()
                agent.atomic_text(item / agent.TERMINAL, "OK")

            lock, occupied = asyncio.Lock(), set()
            with patch.object(agent, "generate", fake_generate), patch.object(agent, "update_requested", lambda: requested):
                workers = [asyncio.create_task(agent.worker(p, queue, Path(td), {"timeout_seconds": 60}, lock, occupied, drained)) for p in range(8)]
                try:
                    await asyncio.wait_for(started.wait(), 10)
                    requested = True
                    release.set()
                    await asyncio.wait_for(asyncio.gather(*workers), 10)
                    self.assertTrue(drained.is_set())
                    self.assertEqual(sorted(active), list(range(1,9)))
                    self.assertTrue(all((job / f"{i:06d}" / agent.TERMINAL).exists() for i in range(1,9)))
                    self.assertTrue(all(not (job / f"{i:06d}" / "claim").exists() for i in range(9,17)))
                finally:
                    for task in workers:
                        task.cancel()
                    await asyncio.gather(*workers, return_exceptions=True)


class RetryGenerationTests(unittest.IsolatedAsyncioTestCase):
    async def test_retry_until_success_and_then_stop(self):
        from unittest.mock import AsyncMock, patch
        from types import SimpleNamespace
        with tempfile.TemporaryDirectory() as td:
            item = Path(td) / "000001"
            item.mkdir()
            page = SimpleNamespace(on=lambda *a: None, remove_listener=lambda *a: None)
            attempts = []
            download = object()
            async def attempt(p,s,i,t,event,state):
                attempts.append(1)
                if len(attempts)<3:
                    raise agent.RetryableSiteError("site reset")
                event.set_result(download)
            with patch.object(agent,"generate_once",attempt), patch.object(agent,"retry_delay",lambda n:0), patch.object(agent,"store_download",AsyncMock()) as save:
                await agent.generate(page,Path("song.mp3"),item,Path(td),60)
                self.assertEqual(len(attempts),3)
                save.assert_awaited_once_with(download,item,Path(td))

    async def test_stalled_slash_monitor_retries_existing_song(self):
        import asyncio
        from unittest.mock import patch
        event=asyncio.get_running_loop().create_future()
        state={"submitted":True}
        async def stuck(p,s,i,t,e,st):
            agent.attempt_stage(st,"生成状態監視",0)
            await asyncio.Event().wait()
        with patch.object(agent,"generate_once",stuck):
            with self.assertRaises(agent.RetryableSiteError) as err:
                await agent.watched_attempt(None,Path("song.mp3"),None,60,event,state)
        self.assertTrue(err.exception.reuse_track)
        self.assertFalse(event.done())

    async def test_failed_attempt_releases_claim_for_update(self):
        from unittest.mock import AsyncMock, patch
        from types import SimpleNamespace
        with tempfile.TemporaryDirectory() as td:
            item=Path(td)/"000001"
            item.mkdir()
            (item/"claim").mkdir()
            page=SimpleNamespace(on=lambda *a: None,remove_listener=lambda *a: None)
            with patch.object(agent,"generate_once",AsyncMock(side_effect=agent.RetryableSiteError("site reset"))), patch.object(agent,"update_requested",lambda:True):
                await agent.generate(page,Path("song.mp3"),item,Path(td),60)
            self.assertFalse((item/"claim").exists())
            self.assertFalse((item/agent.TERMINAL).exists())

    async def test_stop_during_retry_does_not_resubmit(self):
        from unittest.mock import AsyncMock, patch
        from types import SimpleNamespace
        with tempfile.TemporaryDirectory() as td:
            item=Path(td)/"000001"
            item.mkdir()
            page=SimpleNamespace(on=lambda *a: None,remove_listener=lambda *a: None)
            async def failed(*a):
                (item.parent/"cancel").touch()
                raise agent.RetryableSiteError("reset")
            with patch.object(agent,"generate_once",AsyncMock(side_effect=failed)) as attempt:
                await agent.generate(page,Path("song.mp3"),item,Path(td),60)
            attempt.assert_awaited_once()
            self.assertTrue((item/agent.TERMINAL).read_text(encoding="utf-8").startswith("CANCELED"))



class ExistingJobHttpTests(unittest.IsolatedAsyncioTestCase):
    async def test_identifiers_are_scoped_and_http_recovery_survives_cdp_stall(self):
        import asyncio
        from unittest.mock import patch
        from types import SimpleNamespace
        event = asyncio.get_running_loop().create_future()
        state = {"submitted":True}
        recovery = agent.ExistingJobRecovery(None,Path("song.mp3"),None,event,state)
        url = "https://beatsage.com/beatsaber_custom_level_heartbeat/job_123"
        recovery.observe(SimpleNamespace(method="GET",url=url))
        recovery.observe(SimpleNamespace(method="GET",url=url.replace("job_123","other")))
        self.assertEqual(recovery.job_id,"job_123")
        self.assertIsNone(agent.existing_job_url("https://evil.example/beatsaber_custom_level_heartbeat/job_123"))
        self.assertIsNone(agent.existing_job_url("https://beatsage.com/beatsaber_custom_level_download/../other"))
        download = object()
        with patch.object(agent,"direct_get",return_value=(b'{"status":"done"}',{})), patch.object(agent,"direct_zip",return_value=download) as get:
            self.assertTrue(await recovery.recover())
            get.assert_called_once_with("https://beatsage.com/beatsaber_custom_level_download/job_123",Path("song.mp3"))
        self.assertIs(event.result(),download)

    async def test_matching_download_intercept_does_not_enter_native_download_manager(self):
        import asyncio
        from unittest.mock import AsyncMock, patch
        from types import SimpleNamespace
        event=asyncio.get_running_loop().create_future()
        recovery=agent.ExistingJobRecovery(None,Path("song.mp3"),None,event,{"submitted":True})
        url="https://beatsage.com/beatsaber_custom_level_download/slot1"
        req=SimpleNamespace(method="GET",url=url)
        route=SimpleNamespace(request=req,continue_=AsyncMock(),fulfill=AsyncMock())
        download=object()
        with patch.object(agent,"direct_zip",return_value=download):
            await recovery.intercept(route)
        route.fulfill.assert_awaited_once_with(status=204)
        route.continue_.assert_not_awaited()
        self.assertIs(event.result(),download)

class ProgressWatchTests(unittest.TestCase):
    def test_five_loops_counted_once_each(self):
        watch=agent.ProgressMessageWatch()
        self.assertFalse(watch.observe("Initializing bit-banging jam session..."))
        for i in range(5):
            for value in ("Analyzing audio...", "Generating patterns..."):
                watch.observe(value)
                self.assertFalse(watch.observe(value))
            self.assertTrue(watch.observe("Initializing bit-banging jam session..."))
            self.assertEqual(watch.loops,i+1)
            self.assertFalse(watch.observe("Initializing bit-banging jam session..."))
        self.assertEqual(watch.loops,agent.MAX_PROGRESS_LOOPS)

    def test_message_after_eta_not_bar(self):
        self.assertEqual(agent.progress_message("Generating Level: sample.mp3\nBased on your track length, your map should take around 0.9\nminutes.\n95%\nInitializing bit-banging jam session..."), "Initializing bit-banging jam session...")
        self.assertEqual(agent.progress_message("should take around 1 minute.\n100%\nClick here if the download didn't begin"), "")

    def test_estimate_time_fallback(self):
        self.assertEqual(agent.estimated_loop_limit("Based on your track length and selected options, your map should take around 0.9 minutes."),270)
        self.assertEqual(agent.estimated_loop_limit("should take around 2 minutes"),600)
        self.assertIsNone(agent.estimated_loop_limit("Generating Level"))
        self.assertIsNone(agent.estimated_loop_limit("should take around 0 minutes"))
