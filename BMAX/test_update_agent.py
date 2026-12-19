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
