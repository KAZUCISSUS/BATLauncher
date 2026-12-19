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
        pw.chromium.connect_over_cdp.assert_awaited_once_with(agent.EDGE_CHANNEL, no_defaults=True, is_local=True, timeout=15000)
        pw.chromium.launch.assert_not_awaited()

    async def test_legacy_404_channel_fallback(self):
        pw, browser = self.mock_browser()
        pw.chromium.connect_over_cdp.side_effect = [RuntimeError("Unexpected status 404"), browser]
        await agent.browser_pages(pw, {"slots":8,"cdp_endpoint":"http://127.0.0.1:9222"})
        self.assertEqual(pw.chromium.connect_over_cdp.await_count,2)
        self.assertEqual(pw.chromium.connect_over_cdp.await_args.args,(agent.EDGE_CHANNEL,))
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
