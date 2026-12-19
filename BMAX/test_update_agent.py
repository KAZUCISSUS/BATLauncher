import io
from pathlib import Path
import tempfile
import unittest
import zipfile
import update_agent


class UpdateTests(unittest.TestCase):
    def test_manifest(self):
        h = "a"*64
        self.assertEqual(update_agent.parse_manifest(f"version=1.4.1\nlauncher={h}\nagent={h}"), ("1.4.1", h))
        with self.assertRaises(ValueError):
            update_agent.parse_manifest("invalid")

    def test_zip_allowlist(self):
        def payload(name="agent.py"):
            out=io.BytesIO()
            with zipfile.ZipFile(out,"w") as z:
                z.writestr(name,"agent")
                z.writestr("update_agent.py","updater")
                z.writestr("version.txt","1.4.1")
            return out.getvalue()
        with tempfile.TemporaryDirectory() as d:
            update_agent.unpack(payload(), Path(d), "1.4.1")
            self.assertEqual((Path(d)/"agent.py").read_text(encoding="utf-8"),"agent")
            with self.assertRaises(ValueError):
                update_agent.unpack(payload("../agent.py"),Path(d),"1.4.1")
            with self.assertRaises(ValueError):
                update_agent.unpack(payload(),Path(d),"1.4.2")


    def test_waits_for_agent_lock_without_terminating_process(self):
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as d:
            marker = Path(d) / "update.request"
            with (Path(d) / "agent.lock").open("a+b") as handle:
                with patch.object(update_agent, "try_lock", side_effect=[False, False, True]), patch.object(update_agent.time, "sleep"):
                    self.assertTrue(update_agent.acquire_agent_lock(handle, marker))
                self.assertTrue(marker.exists())

    def test_automatic_agent_launch(self):
        from unittest.mock import patch
        with patch.object(update_agent.subprocess, "Popen") as start:
            update_agent.start_agent()
            args, kwargs = start.call_args
            self.assertEqual(args[0][-3:], ["/d", "/c", "StartAgent.bat"])
            self.assertEqual(kwargs["cwd"], str(update_agent.HERE))

    @unittest.skipUnless(__import__("os").name == "nt", "Windows lock integration")
    def test_active_update_marker_requires_live_windows_lock(self):
        import agent
        import subprocess
        import sys
        from unittest.mock import patch
        code = (
            "import msvcrt,sys,pathlib;"
            "p=pathlib.Path(sys.argv[1]);"
            "f=(p/'update.lock').open('a+b');"
            "f.write(b'0');f.flush();f.seek(0);"
            "msvcrt.locking(f.fileno(),msvcrt.LK_NBLCK,1);"
            "(p/'update.request').write_text('drain');"
            "print('locked',flush=True);sys.stdin.readline();f.close()"
        )
        with tempfile.TemporaryDirectory() as d, patch.object(agent, "LOCAL", Path(d)):
            proc = subprocess.Popen([sys.executable, "-c", code, d], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
            try:
                self.assertEqual(proc.stdout.readline().strip(), "locked")
                self.assertTrue(agent.update_requested())
                proc.communicate("\n", timeout=10)
                self.assertFalse(agent.update_requested())
            finally:
                if proc.poll() is None:
                    proc.kill()
                    proc.wait()
