"""Build a local unsigned review archive from a clean Windows checkout."""
import argparse
import hashlib
import io
from pathlib import Path
import subprocess
import sys
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import re

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT/'tools'))
import portable_files
ALLOWED = (
    "README.md", "README.en.md", "LICENSE", "SECURITY.md", "CONTRIBUTING.md",
    "docs/QUICKSTART.md", "docs/RELEASE.md", "docs/RELEASE-CHECKLIST.md", "docs/guide.png",
    "bridge/diagnose.py", "bridge/notify.py", "bridge/home_regions.tsv",
    "docs/welcome.png", "docs/welcome.en.png", "docs/regions.png", "docs/trends.png",
    "docs/FORWARDING.md", "docs/PORTABLE.md", "docs/START-HERE.txt", "docs/THIRD-PARTY.md",
    "docs/REPORT.md", "docs/CONNECT.md", "docs/overview.png",
    "docs/STABILITY.md", "docs/quality.png", "docs/inventory.png",
    "docs/INSPECT.md", "docs/inspector.png", "docs/follow.png", "examples/watch.example.json", "examples/watch.example.jsonl",
    "docs/LOCAL-GUIDE.html", "docs/diagnostics.png", "docs/planner.png", "docs/practice.png", "docs/choose-region.png",
    "docs/AUTO.md", "docs/HOME-REGIONS.md", "docs/automatic.png", "examples/plan.example.json",
    "examples/status.example.json", "bridge/probe.py", "bridge/requirements-win-py312.lock",
    "bridge/grant.py", "bridge/readiness.py", "bridge/one_shot.py", "bridge/review.py",
)


def git(*args):
    return subprocess.check_output(["git", "--no-optional-locks", *args], cwd=ROOT).decode().strip()


def ensure_clean():
    if git("status", "--porcelain", "--untracked-files=all"):
        raise SystemExit("Package from a clean worktree only.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--portable', type=Path, metavar='NOTICES',
                        help='include verified build/ocw-runtime, pinned notices and two source archives from this folder')
    args = parser.parse_args()
    if sys.version_info[:2] != (3, 12) or sys.platform != 'win32':
        raise SystemExit('Use CPython 3.12 on Windows.')
    ensure_clean()
    commit = git("rev-parse", "HEAD")
    tree = git("rev-parse", "HEAD^{tree}")
    version_text = (ROOT / "src" / "App.cs").read_text(encoding="utf-8")
    identity = re.findall(r'^\[assembly:AssemblyInformationalVersion\("(\d+\.\d+\.\d+)"\)\]$', version_text, re.M)
    if identity != ["0.8.0"] or 'AssemblyFileVersion("0.8.0.8")' not in version_text:
        raise SystemExit("Unexpected release identity.")
    version = identity[0]
    edition = 'portable' if args.portable else 'viewer'
    base = "OCI-Capacity-Watch-" + version + "-windows-x64-" + edition + "-unsigned-review-" + commit[:10]
    dest = ROOT / "dist" / (base + ".zip")
    if dest.exists():
        raise SystemExit("An archive for this commit already exists.")
    # Always rebuild executable and embedded resources from this checkout.
    subprocess.run(["cmd.exe", "/d", "/c", "build.cmd"], cwd=ROOT, check=True)
    ensure_clean()
    if git("rev-parse","HEAD") != commit:
        raise SystemExit("The commit changed during build.")
    # Never collect an entire checkout, ignored paths or arbitrary local files.
    allowed = ALLOWED if args.portable else ALLOWED + ('setup-sdk.cmd', 'setup_sdk.py')
    archive = subprocess.check_output(['git', 'archive', '--format=zip', commit, '--', *allowed], cwd=ROOT)
    with ZipFile(io.BytesIO(archive)) as source:
        files = {name:source.read(name) for name in allowed}
    for name, blob in files.items():
        if name.startswith("bridge/") and blob != (ROOT / "build" / name).read_bytes():
            raise SystemExit(f"Bridge differs from tracked bytes: {name}.")
    files['START-HERE.txt'] = b'\xef\xbb\xbf' + files.pop('docs/START-HERE.txt').replace(b'\r\n', b'\n').replace(b'\n', b'\r\n')
    if args.portable:
        runtime = portable_files.read_runtime(ROOT/'build/ocw-runtime')
        files.update(runtime)
        files.update(portable_files.notices(args.portable, runtime))
    else:
        files["setup-sdk.cmd"] = files["setup-sdk.cmd"].replace(b"\r\n", b"\n").replace(b"\n", b"\r\n")
    files["CapacityWatch.exe"] = (ROOT / "build" / "CapacityWatch.exe").read_bytes()
    files["BUILD.txt"] = (f"Version {version}\nCommit {commit}\nTree {tree}\nPlatform windows-x64\n"
                          f"Edition {edition}\nStage unsigned review\nPublication ON_HOLD\n"
                          "Authenticode NOT_SIGNED\nClean Windows NOT_TESTED\n"
                          "For local evaluation only. No public distribution. Respect Windows warnings.\n").encode("ascii")
    manifest = "".join(f"{hashlib.sha256(files[name]).hexdigest()}  {name}\n" for name in sorted(files))
    files["SHA256SUMS.txt"] = manifest.encode("utf-8")
    dest.parent.mkdir(exist_ok=True)
    ensure_clean()
    if git("rev-parse","HEAD") != commit:
        raise SystemExit("Checkout changed during packaging.")
    with ZipFile(dest, "x") as z:
        for name, binary in sorted(files.items()):
            info=ZipInfo(name)
            info.create_system=0
            z.writestr(info, binary, compress_type=ZIP_DEFLATED, compresslevel=6)
    with ZipFile(dest) as z:
        if sorted(files) != sorted(z.namelist()) or any(z.read(k) != files[k] for k in files):
            raise SystemExit("Archive verification failed.")
    print(f"{hashlib.sha256(dest.read_bytes()).hexdigest()}  {dest.name}")


if __name__ == "__main__":
    main()
