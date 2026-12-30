"""Build the Windows x64 application-local interpreter entirely from pinned files.

No installer, pip invocation or network access. Run outside the final package.
Each destination is new. The compiled catalog root is reviewed in source.
"""
import argparse
import hashlib
import io
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
import tarfile
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
PYTHON = 'cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only_stripped.tar.gz'
PYTHON_HASH = '51ce1061f62891598a63d3adefd55d4e6381ac82f2d2dbc7fe352511789831da'
# Windows supplies the VC runtime via Microsoft's supported x64 installation.
# Do not redistribute the standalone Visual C++ runtime DLLs.
FILES = {'python.exe', 'python3.dll', 'python312.dll', 'LICENSE.txt'}
PATHS = b'python312.zip\r\n.\r\nDLLs\r\nLib\r\npackages.zip\r\nsdk.zip\r\n'


def digest(data):
    return hashlib.sha256(data).hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


def pin(path, expected):
    require(path.is_file() and not path.is_symlink(), 'input missing ' + path.name)
    data = path.read_bytes()
    require(digest(data) == expected, 'input digest mismatch ' + path.name)
    return data


def check_name(name):
    path = PurePosixPath(name)
    require(not path.is_absolute() and path.as_posix() == name and
            name.isascii() and not any(x in name for x in '\\:\r\n') and
            all(s not in ('', '.', '..') and s[-1] not in '. ' for s in path.parts),
            'unsafe package entry')


def add(files, name, data):
    check_name(name)
    require(name not in files, 'duplicate file ' + name)
    files[name] = data


def std_archive(std):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, 'w') as out:
        for name, data in sorted(std.items()):
            info = zipfile.ZipInfo(name)
            info.create_system = 0
            info.external_attr = 0o644 << 16
            out.writestr(info, data)
    return buf.getvalue()


def interpreter(archive):
    files, std = {}, {}
    with tarfile.open(fileobj=io.BytesIO(archive), mode='r:gz') as tf:
        for member in tf:
            if member.isdir():
                continue
            require(member.isfile() and member.name.startswith('python/'), 'invalid runtime archive')
            name = member.name[len('python/'):]
            if name in FILES or (name.startswith('DLLs/') and not name.startswith(
                    ('DLLs/_test', 'DLLs/_ctypes_test', 'DLLs/_tkinter', 'DLLs/tk86', 'DLLs/tcl86'))):
                add(files, name, tf.extractfile(member).read())
            elif name.startswith('Lib/') and name.endswith('.py') and not name.startswith(
                    ('Lib/site-packages/', 'Lib/ensurepip/', 'Lib/idlelib/', 'Lib/tkinter/',
                     'Lib/test/', 'Lib/turtledemo/', 'Lib/venv/')):
                add(std, name[4:], tf.extractfile(member).read())
    require(FILES <= files.keys() and 'encodings/__init__.py' in std, 'runtime incomplete')
    add(files, 'python312.zip', std_archive(std))
    add(files, 'python312._pth', PATHS)
    return files


def wheels(folder, files):
    packages = {}
    lines = (ROOT / 'bridge/requirements-win-py312.lock').read_text('utf-8').splitlines()
    expected = {s.split('--hash=sha256:')[1] for s in lines if s.strip() and not s.startswith('#')}
    require(len(expected) == 25, 'unexpected lock')
    for path in sorted(folder.glob('*.whl')):
        data = path.read_bytes()
        require(digest(data) in expected, 'unlocked wheel ' + path.name)
        expected.remove(digest(data))
        if path.name == 'oci-2.195.1-py3-none-any.whl':
            # Over 18,000 files. Preserve the original contents in one archive.
            add(files, 'sdk.zip', data)
            continue
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            # Native extension packages and certifi need real paths, the rest
            # use standard zipimport and importlib.resources. Preserve metadata.
            disk = {p.split('/')[0] for p in z.namelist() if p.endswith('.pyd')}
            disk.add('certifi')
            for item in z.infolist():
                if item.is_dir():
                    continue
                require(not item.filename.endswith(('.pth', '.exe', '.pyc')) and
                        '.data/' not in item.filename, 'unsupported wheel layout')
                if item.filename.split('/')[0] in disk and item.filename.endswith(('.py', '.pyd', '.pem', '.dll')):
                    add(files, 'Lib/' + item.filename, z.read(item))
                else:
                    add(packages, item.filename, z.read(item))
    require(not expected and 'sdk.zip' in files, 'wheels incomplete')
    add(files, 'packages.zip', std_archive(packages))


def payload(files):
    require(len({s.casefold() for s in files}) == len(files), 'case collision')
    return ''.join('%s  %s\n' % (digest(data), name) for name, data in sorted(files.items())).encode('ascii')


def prepared(archive, wheel_dir):
    files = interpreter(pin(archive, PYTHON_HASH))
    wheels(wheel_dir, files)
    with tempfile.TemporaryDirectory(prefix='ocw-compile-') as tmp:
        root = Path(tmp)
        for key, data in files.items():
            if key.startswith('Lib/'):
                continue
            dest = root / key
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(data)
        subprocess.run([root / 'python.exe', '-I', '-B', '-X', 'utf8', ROOT / 'tools/cache_sdk.py'],
                       cwd=root, timeout=360, check=True)
        for name in ('sdk', 'python312', 'packages'):
            files[name+'.zip'] = (root / (name+'.cached')).read_bytes()
    return files


def build(archive, wheel_dir, dest):
    files = prepared(archive, wheel_dir)
    catalog = payload(files)
    print('Runtime catalog', len(files), 'files', digest(catalog), flush=True)
    root = (ROOT / 'src/runtime.sha256').read_text('ascii').strip()
    require(root == digest(catalog), 'unreviewed runtime catalog')
    dest.mkdir(parents=True, exist_ok=False)
    for path, data in sorted(files.items()):
        out = dest / path
        out.parent.mkdir(parents=True, exist_ok=True)
        with out.open('xb') as f:
            f.write(data)
    with (dest / 'index.sha256').open('xb') as f:
        f.write(catalog)


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('archive', type=Path)
    ap.add_argument('wheels', type=Path)
    ap.add_argument('destination', type=Path)
    args = ap.parse_args()
    require(sys.version_info[:2] == (3, 12), 'use Python 3.12 for packaging')
    build(args.archive, args.wheels, args.destination)


if __name__ == '__main__':
    main()
