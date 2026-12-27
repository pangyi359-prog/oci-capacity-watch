"""Manual SDK installer contracts, all subprocesses replaced with in-memory records."""
import hashlib
import io
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
from contextlib import ExitStack, redirect_stdout
from types import SimpleNamespace as NS

events=[]


def offline(name,args):
    if name.startswith("socket.") or name in ("subprocess.Popen","os.system") or (
        name=="open" and "/.oci/" in str(args[0]).lower().replace("\\","/")):
        events.append(name)
        raise RuntimeError("setup guard")


sys.addaudithook(offline)
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import setup_sdk as s


class Installer(unittest.TestCase):
    def setUp(self):
        ctx=ExitStack()
        self.addCleanup(ctx.close)
        self.temp=Path(ctx.enter_context(tempfile.TemporaryDirectory(prefix="ocw sdk ")))
        self.env=self.temp/"OCI Capacity Watch"/s.NAME
        self.exe=self.env/"Scripts"/"python.exe"
        self.marker=self.env/".ocw-setup-complete"
        self.wheels=self.temp/"wheels"
        self.wheels.mkdir()
        self.receipts=[]
        self.packages=s.pinned()
        ctx.enter_context(patch.dict(os.environ,{"LOCALAPPDATA":str(self.temp),"PIP_INDEX_URL":"invalid"}))
        ctx.enter_context(patch.object(s.subprocess,"run",side_effect=self.run_local))
        ctx.enter_context(patch.object(s.importlib.metadata,"distributions",return_value=[
            NS(metadata={"Name":k},version=v[0]) for k,v in self.packages.items()]))
        self.output=ctx.enter_context(redirect_stdout(io.StringIO()))

    def tearDown(self):
        self.assertFalse(events)

    def run_local(self,cmd,**kw):
        self.receipts.append((cmd,kw))
        if "venv" in cmd:
            self.exe.parent.mkdir()
            self.exe.write_text("not executable")
            sdk=self.env/"Lib"/"site-packages"/"oci"
            sdk.mkdir(parents=True)
            (sdk/"__init__.py").write_text("raise RuntimeError('must never execute')")
            for part in ("auth","_vendor","identity","core","limits","usage_api","work_requests",
                         "tenant_manager_control_plane","unused"):
                (sdk/part).mkdir()
                (sdk/part/"__init__.py").write_text("raise RuntimeError('never import services here')")
        return NS(returncode=0)

    def main(self,*args,answer="INSTALL"):
        with patch.object(sys,"argv",["setup_sdk.py",*args]), patch("builtins.input",return_value=answer):
            s.main()

    def test_no_install_when_declined(self):
        self.main(answer="")
        self.assertFalse(self.env.exists() or self.receipts)

    def test_lock_pin(self):
        self.assertEqual(len(self.packages),25)
        self.assertEqual(self.packages["oci"][0],"2.195.1")
        self.assertEqual(hashlib.sha256(s.REQUIREMENTS.read_bytes()).hexdigest(),s.LOCK)

    def test_modified_requirements_before_changes(self):
        new=self.temp/"req"
        new.write_bytes(s.REQUIREMENTS.read_bytes()+b"\n")
        with patch.object(s,"REQUIREMENTS",new),self.assertRaises(s.Stop):
            self.main()
        self.assertFalse(self.env.exists() or self.receipts)

    def test_offline_missing_wheels(self):
        with self.assertRaises(s.Stop):
            self.main("--wheelhouse",str(self.wheels))
        self.assertFalse(self.env.exists() or self.receipts)

    def test_offline_wrong_digest(self):
        (self.wheels/"extra.whl").write_bytes(b"untrusted")
        with self.assertRaises(s.Stop):
            self.main("--wheelhouse",str(self.wheels))
        self.assertFalse(self.env.exists() or self.receipts)

    def test_no_reuse_unfinished_install(self):
        self.env.mkdir(parents=True)
        old=self.env/"unrelated"
        old.write_text("keep")
        with self.assertRaises(s.Stop):
            self.main()
        self.assertEqual(old.read_text(),"keep")
        self.assertFalse(self.receipts)

    def test_stale_directory_is_not_upgraded(self):
        self.main()
        self.marker.write_text("old")
        with self.assertRaises(s.Stop):
            self.main()
        self.assertEqual(len(self.receipts),4)
        self.assertEqual(self.marker.read_text(),"old")

    def test_existing_install_not_executed(self):
        self.main()
        sealed=self.marker.stat().st_mtime_ns
        self.main()
        self.main("--check")
        self.assertEqual(len(self.receipts),4)
        self.assertEqual(self.marker.stat().st_mtime_ns,sealed)

    def test_no_real_file_on_check(self):
        with self.assertRaises(s.Stop):
            self.main("--check")
        self.assertFalse(self.env.exists() or self.receipts)

    def test_pinned_binary_install(self):
        self.main()
        self.assertEqual(self.marker.read_text(),s.LOCK)
        for cmd,kw in self.receipts:
            self.assertEqual(cmd[1:5],["-I","-B","-X","utf8"])
            self.assertNotIn("PIP_INDEX_URL",kw["env"])
            self.assertEqual(kw["env"]["PIP_CONFIG_FILE"],os.devnull)
            self.assertEqual(kw["stdin"],s.subprocess.DEVNULL)
        command=self.receipts[2][0]
        self.assertIn("--require-hashes",command)
        self.assertIn("--no-compile",command)
        self.assertIn("--only-binary=:all:",command)
        self.assertIn("--isolated",command)
        self.assertIn("https://pypi.org/simple",command)
        self.assertEqual(self.receipts[-1][0][-1],"check")

    def test_pip_error_leaves_no_completion(self):
        def fail(cmd,**kw):
            r=self.run_local(cmd,**kw)
            if "install" in cmd:
                r.returncode=1
            return r
        with patch.object(s.subprocess,"run",side_effect=fail),self.assertRaises(s.Stop):
            self.main()
        self.assertTrue(self.env.is_dir())
        self.assertFalse(self.marker.exists())
        with self.assertRaises(s.Stop):
            self.main()
        self.assertEqual(len(self.receipts),3)

    def test_cache_does_not_load_service_code(self):
        self.main()
        sdk=self.env/"Lib"/"site-packages"/"oci"
        self.assertTrue(list((sdk/"identity"/"__pycache__").glob("*.pyc")))
        self.assertFalse((sdk/"unused"/"__pycache__").exists())

    def test_cache_failure_no_completion(self):
        with patch.object(s.compileall,"compile_dir",return_value=False),self.assertRaises(s.Stop):
            self.main()
        self.assertFalse(self.marker.exists())

    def test_incomplete_environment_has_no_marker(self):
        with patch.object(s.importlib.metadata,"distributions",return_value=[]),self.assertRaises(s.Stop):
            self.main()
        self.assertFalse(self.marker.exists())

    def test_metadata_mismatch_detected(self):
        self.main()
        with patch.object(s.importlib.metadata,"distributions",return_value=[]),self.assertRaises(s.Stop):
            self.main("--check")
        self.assertEqual(len(self.receipts),4)

    def test_cannot_use_network_wheelhouse(self):
        for path in (r"\\server\share\files","relative",r"\\?\C:\files"):
            with self.assertRaises(s.Stop):
                self.main("--wheelhouse",path)
        self.assertFalse(self.env.exists() or self.receipts)


if __name__=="__main__":
    suite=unittest.defaultTestLoader.loadTestsFromTestCase(Installer)
    if suite.countTestCases()!=16:
        raise SystemExit("unexpected installer test count")
    result=unittest.TextTestRunner(verbosity=2).run(suite)
    print("SETUP",result.testsRun,"skips",len(result.skipped),"guard",events)
    if not result.wasSuccessful() or result.skipped or events:
        raise SystemExit(1)
