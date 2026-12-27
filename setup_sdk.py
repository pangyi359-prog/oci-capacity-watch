"""Manual, Windows-only installer for a fresh user-scoped OCI Capacity Watch venv."""
import argparse
import compileall
import hashlib
import importlib.metadata
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import sysconfig

NAME = "sdk-0.3.0"
LOCK = "e43169cb354b6d3923b79730d4ae898f0dd9fa3148e6b046bcbfaa70f5d36103"
REQUIREMENTS = Path(__file__).resolve().parent / "bridge" / "requirements-win-py312.lock"


class Stop(Exception):
    pass


def require(ok, message):
    if not ok:
        raise Stop(message)


def safe(path):
    """Reject UNC, mapped drives, reparse parents and alternate data streams before use."""
    import ctypes
    path = Path(path)
    require(re.fullmatch(r"[A-Za-z]:", path.drive) and path.is_absolute() and
            ctypes.windll.kernel32.GetDriveTypeW(str(path.anchor)) == 3, "请选择本机固定磁盘路径。")
    for part in path.parts[1:]:
        require(part not in ("", ".", "..") and not part.endswith((" ", ".")) and ":" not in part,
                "目录格式无效。")
    for item in (*reversed(path.parents), path):
        try:
            attr = item.lstat().st_file_attributes
        except FileNotFoundError:
            continue
        require(not attr & stat.FILE_ATTRIBUTE_REPARSE_POINT, "请选择不含链接和重解析点的本机目录。")
    return path


def norm(name):
    return re.sub(r"[-_.]+", "-", name).lower()


def pinned():
    raw = safe(REQUIREMENTS).read_bytes()
    require(hashlib.sha256(raw).hexdigest() == LOCK, "依赖清单校验失败，请重新核对原始安装包。")
    items = {}
    for line in raw.decode("ascii").splitlines():
        if not line or line.startswith("#"):
            continue
        match = re.fullmatch(r"([A-Za-z0-9_.-]+)==([A-Za-z0-9_.-]+) --hash=sha256:([0-9a-f]{64})", line)
        require(match and norm(match[1]) not in items, "依赖清单格式错误。")
        items[norm(match[1])] = (match[2], match[3])
    require(len(items) == 25 and items["oci"][0] == "2.195.1", "依赖版本不匹配。")
    return items


def offline_files(directory, entries):
    directory = safe(directory)
    require(directory.is_dir(), "找不到离线依赖目录。")
    hashes = {sha for _, sha in entries.values()}
    for path in directory.iterdir():
        require(safe(path).is_file() and path.suffix == ".whl", "离线目录只可包含锁定的 wheel 文件。")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        require(digest in hashes, "离线依赖文件重复或哈希不匹配。")
        hashes.remove(digest)
    require(not hashes, "缺少锁定的离线依赖。")
    return str(directory)


def verify_packages(env, entries):
    lib = safe(env / "Lib" / "site-packages")
    require(lib.is_dir(), "找不到 SDK 目录。")
    found = {}
    for dist in importlib.metadata.distributions(path=[str(lib)]):
        name = norm(dist.metadata["Name"])
        require(name not in found, "已有环境存在重复的依赖。")
        found[name] = dist.version
    require(all(found.get(n) == item[0] for n, item in entries.items()), "已有依赖版本不匹配，请勿使用该环境。")


def installed(env, entries):
    # Do not run a pre-existing interpreter to check it.
    exe = safe(env / "Scripts" / "python.exe")
    marker = safe(env / ".ocw-setup-complete")
    require(exe.is_file() and marker.is_file() and marker.read_bytes() == LOCK.encode("ascii"),
            "未检测到完整的专用环境。请保留已有文件，核对目录后按说明选择可信环境。")
    verify_packages(env, entries)
    print("检测到全部 25 个锁定版本。请自行核对解释器来源。")
    print(exe)


def prepare_sdk_cache(env):
    # The full OCI wheel includes many unrelated services. The client selects explicit
    # service imports. Cache only those packages, without importing them or using OCI.
    sdk = safe(env / "Lib" / "site-packages" / "oci")
    folders = ("auth", "_vendor", "identity", "core", "limits", "usage_api",
               "work_requests", "tenant_manager_control_plane")
    print("正在准备常用 SDK 模块缓存，无需连接 OCI。", flush=True)
    for folder in folders:
        target = safe(sdk / folder)
        require(target.is_dir() and compileall.compile_dir(str(target), quiet=2, workers=1),
                "SDK 模块不完整或无法写入缓存。")
    for source in sdk.glob("*.py"):
        require(compileall.compile_file(str(safe(source)), quiet=2), "无法完成 SDK 缓存。")


def child(program, *args):
    env = {k: os.environ[k] for k in ("SystemRoot","WINDIR","TEMP","TMP","LOCALAPPDATA","PROGRAMFILES",
                                     "PROGRAMDATA","USERPROFILE","APPDATA") if k in os.environ}
    env.update(PATH=str(Path(env["SystemRoot"]) / "System32"), PIP_CONFIG_FILE=os.devnull)
    command = [str(program), "-I", "-B", "-X", "utf8", *args]
    result = subprocess.run(command, env=env, cwd=Path(program).parent, stdin=subprocess.DEVNULL, check=False)
    require(result.returncode == 0, "安装步骤未通过。已保留现场，不会覆盖或自动重试。")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="check the dedicated environment offline")
    mode.add_argument("--wheelhouse", type=Path, help="absolute path to the 25 locked wheels, without an index")
    options = parser.parse_args()
    require(os.name == "nt" and sys.version_info[:2] == (3,12) and sys.implementation.name == "cpython"
            and sysconfig.get_platform() == "win-amd64" and sys.flags.isolated,
            "请用可信的 CPython 3.12 x64 运行 py -3.12 -I -B -X utf8 setup_sdk.py")
    entries = pinned()
    local = safe(Path(os.environ["LOCALAPPDATA"]))
    require(local.is_dir(), "找不到本机应用数据目录。")
    env = safe(local / "OCI Capacity Watch" / NAME)
    if options.check or env.exists():
        installed(env, entries)
        return
    args = ["--index-url", "https://pypi.org/simple"]
    if options.wheelhouse:
        args = ["--no-index", "--find-links", offline_files(options.wheelhouse, entries)]
    print("OCI Capacity Watch    •    可选的 SDK 环境")
    print("解释器", sys.executable)
    print("新目录", env)
    print("仅安装 25 个带哈希的二进制依赖。不会使用 OCI 账户，不会启动监控或创建实例。")
    print("使用本机 wheel 文件，不访问索引。" if options.wheelhouse else "需要联网从 PyPI 下载依赖。")
    if input("确认解释器和文件来源后，输入 INSTALL 继续，直接回车取消。 ").strip() != "INSTALL":
        print("已取消。")
        return
    print("正在准备独立环境，SDK 包含大量文件，安装可能需要数分钟。请保留窗口。", flush=True)
    safe(env).mkdir(parents=True, exist_ok=False)
    child(Path(sys.executable), "-m", "venv", "--without-pip", str(env))
    exe = safe(env / "Scripts" / "python.exe")
    child(exe, "-m", "ensurepip", "--default-pip")
    child(exe, "-m", "pip", "--isolated", "--disable-pip-version-check", "--no-input", "--no-cache-dir",
          "install", "--no-compile", "--only-binary=:all:", "--require-hashes", *args, "-r", str(safe(REQUIREMENTS)))
    child(exe, "-m", "pip", "--isolated", "--disable-pip-version-check", "check")
    verify_packages(env, entries)
    prepare_sdk_cache(env)
    with safe(env / ".ocw-setup-complete").open("xb") as stream:
        stream.write(LOCK.encode("ascii"))
    installed(env, entries)
    print("下一步请打开「连接设置 → OCI 直连 → 查找专用环境」。")


if __name__ == "__main__":
    try:
        main()
    except Stop as exc:
        print(exc, file=sys.stderr)
        sys.exit(1)
    except (EOFError, KeyboardInterrupt):
        print("操作已中止。")
        sys.exit(2)
    except Exception as exc:
        print("安装未能完成。请保留现场并查看 docs/CONNECT.md。", type(exc).__name__, file=sys.stderr)
        sys.exit(1)
