"""Validate a pinned portable runtime and collect redistribution notices."""
import hashlib
import io
from pathlib import Path
import re
import zipfile

ROOT = Path(__file__).resolve().parents[1]
PYTHON_ARCHIVE = 'cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only_stripped.tar.gz'
PYTHON_SHA = '51ce1061f62891598a63d3adefd55d4e6381ac82f2d2dbc7fe352511789831da'
SOURCE_HASHES = {
    'crc32c-2.8.tar.gz': '578728964e59c47c356aeeedee6220e021e124b9d3e8631d95d9a5e5f06e261c',
    'certifi-2026.11.20.tar.gz': 'af1cb240a8133f105aa52684a3a3258339d7f2fd0bd4e2812698ff5cf5588c4e',
}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def ordinary(path):
    require(not path.is_symlink() and not path.is_junction(), 'unexpected link')


def read_runtime(root):
    ordinary(root)
    index = root / 'index.sha256'
    ordinary(index)
    require(index.stat().st_size <= 262144, 'catalog too large')
    catalog = index.read_bytes()
    require(digest(catalog) == (ROOT/'src/runtime.sha256').read_text('ascii').strip(),
            'catalog not bound to source')
    entries = {}
    folders = set()
    for line in catalog.decode('ascii').splitlines():
        checksum, key = line.split('  ', 1)
        entries[key] = checksum
        folders.update(p.as_posix() for p in Path(key).parents if p.as_posix() != '.')
    out = {'ocw-runtime/index.sha256': catalog}
    pending = [root]
    while pending:
        for path in pending.pop().iterdir():
            ordinary(path)
            key = path.relative_to(root).as_posix()
            if path == index:
                continue
            if path.is_dir():
                require(key in folders, 'unexpected runtime folder')
                folders.remove(key)
                pending.append(path)
            else:
                require(key in entries and path.is_file() and path.stat().st_size < 65000000,
                        'unexpected runtime file')
                data = path.read_bytes()
                require(digest(data) == entries.pop(key), 'runtime file mismatch')
                out['ocw-runtime/' + key] = data
    require(not folders and not entries, 'incomplete runtime')
    return out


def notices(directory, runtime):
    ordinary(directory)
    files = {}
    lock = (ROOT/'tools/notices.lock').read_text('ascii')
    for line in lock.splitlines():
        checksum, name, url = line.split('  ', 2)
        require(re.fullmatch(r'(?:astral-sh|oracle)-[A-Za-z0-9_.-]+', name) and
                url.startswith('https://raw.githubusercontent.com/'), 'invalid attribution')
        src = directory / name
        ordinary(src)
        require(src.is_file() and src.stat().st_size < 4000000, 'missing attribution')
        raw = src.read_bytes()
        require(digest(raw) == checksum, 'notice digest mismatch')
        files['licenses/' + name] = raw
    require(len(files) == 14, 'attributions incomplete')
    # Keep complete upstream source distributions, including packaging scripts,
    # outside the interpreter path. Never extract or execute them in the app.
    for name, checksum in SOURCE_HASHES.items():
        path = directory / name
        ordinary(path)
        require(path.is_file() and path.stat().st_size < 2000000, 'missing source archive')
        data = path.read_bytes()
        require(digest(data) == checksum, 'source archive digest mismatch')
        files['licenses/sources/' + name] = data
    # certifi, cryptography, and all remaining third-party wheels keep their
    # original license files. Also provide a browsable copy outside packages.zip.
    declared = set()
    with zipfile.ZipFile(io.BytesIO(runtime['ocw-runtime/packages.zip'])) as archive:
        for path in archive.namelist():
            pieces = path.split('/')
            if not pieces[0].endswith('.dist-info'):
                continue
            if 'licenses' in pieces or pieces[-1].upper().startswith(('LICENSE', 'NOTICE', 'COPYING')):
                key = 'licenses/wheels/' + path
                files[key] = archive.read(path)
                declared.add(pieces[0])
    require(len(declared) == 24, 'missing dependency notice')
    files['licenses/DEPENDENCIES.txt'] = (ROOT/'bridge/requirements-win-py312.lock').read_bytes()
    files['licenses/SOURCES.txt'] = (
        'CPython Windows x64 distribution, runtime subset and cached Python modules\n'
        'https://github.com/astral-sh/python-build-standalone/releases/tag/20261215\n'
        + PYTHON_SHA + '  ' + PYTHON_ARCHIVE + '\n\n'
        + 'OCI SDK 2.195.1 with original modules and selected CPython caches, Oracle UPL 1.0 or Apache 2.0\n'
        + 'https://github.com/oracle/oci-python-sdk/tree/v2.195.1\n'
        + 'Python wheels and corresponding source releases at https://pypi.org/ (see DEPENDENCIES.txt)\n'
        + 'Bundled components retain their individual terms. See ocw-runtime/LICENSE.txt and licenses/.\n\n'
        + 'See docs/THIRD-PARTY.md for source, relinking and replacement. No standalone VC runtime DLLs.\n'
        + ''.join(checksum+'  licenses/sources/'+name+'\n' for name,checksum in SOURCE_HASHES.items())
        + lock
    ).encode('ascii')
    return files
