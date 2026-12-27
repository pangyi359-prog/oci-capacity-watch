"""Package only user-facing files after a clean-tree build. Run with Python 3.12."""
import hashlib
from pathlib import Path
import subprocess
from zipfile import ZipFile, ZIP_DEFLATED
import re

ROOT = Path(__file__).resolve().parents[1]
ALLOWED = (
    "README.md", "README.en.md", "LICENSE", "SECURITY.md", "CONTRIBUTING.md",
    "docs/QUICKSTART.md", "docs/RELEASE.md", "docs/RELEASE-CHECKLIST.md", "docs/guide.png",
    "setup_sdk.py", "setup-sdk.cmd", "bridge/diagnose.py",
    "docs/REPORT.md", "docs/CONNECT.md", "docs/overview.png",
    "docs/INSPECT.md", "docs/inspector.png", "examples/watch.example.json", "examples/watch.example.jsonl",
    "docs/AUTO.md", "docs/automatic.png", "examples/plan.example.json",
    "examples/status.example.json", "bridge/probe.py", "bridge/requirements-win-py312.lock",
    "bridge/grant.py", "bridge/readiness.py", "bridge/one_shot.py", "bridge/review.py",
)


def git(*args):
    return subprocess.check_output(["git", "--no-optional-locks", *args], cwd=ROOT).decode().strip()


def ensure_clean():
    if git("status", "--porcelain", "--untracked-files=all"):
        raise SystemExit("Package from a clean worktree only.")


def main():
    ensure_clean()
    commit = git("rev-parse", "HEAD")
    tree = git("rev-parse", "HEAD^{tree}")
    version_text = (ROOT / "src" / "App.cs").read_text(encoding="utf-8")
    version = re.search(r'AssemblyVersion\("(\d+\.\d+\.\d+)\.0"\)', version_text).group(1)
    base = "OCI-Capacity-Watch-" + version + "-windows-x64-" + commit[:10]
    dest = ROOT / "dist" / (base + ".zip")
    if dest.exists():
        raise SystemExit("An archive for this commit already exists.")
    # Always rebuild executable and embedded resources from this checkout.
    subprocess.run(["cmd.exe", "/d", "/c", "build.cmd"], cwd=ROOT, check=True)
    ensure_clean()
    if git("rev-parse","HEAD") != commit:
        raise SystemExit("The commit changed during build.")
    # Package exact tracked bytes. A clean status may hide line-ending differences.
    files = {name:subprocess.check_output(["git", "show", f"{commit}:{name}"], cwd=ROOT)
             for name in ALLOWED}
    for name, blob in files.items():
        if name.startswith("bridge/") and blob != (ROOT / "build" / name).read_bytes():
            raise SystemExit(f"Bridge differs from tracked bytes: {name}.")
    # Git stores LF. The Windows command interpreter expects CRLF in the launcher.
    files["setup-sdk.cmd"] = files["setup-sdk.cmd"].replace(b"\r\n", b"\n").replace(b"\n", b"\r\n")
    files["CapacityWatch.exe"] = (ROOT / "build" / "CapacityWatch.exe").read_bytes()
    files["BUILD.txt"] = f"Version {version}\nCommit {commit}\nTree {tree}\nPlatform windows-x64\n".encode("ascii")
    manifest = "".join(f"{hashlib.sha256(files[name]).hexdigest()}  {name}\n" for name in sorted(files))
    files["SHA256SUMS.txt"] = manifest.encode("utf-8")
    dest.parent.mkdir(exist_ok=True)
    with ZipFile(dest, "x", compression=ZIP_DEFLATED) as z:
        for name, binary in sorted(files.items()):
            z.writestr(name, binary)
    with ZipFile(dest) as z:
        if sorted(files) != sorted(z.namelist()) or any(z.read(k) != files[k] for k in files):
            raise SystemExit("Archive verification failed.")
    print(f"{hashlib.sha256(dest.read_bytes()).hexdigest()}  {dest.name}")


if __name__ == "__main__":
    main()
