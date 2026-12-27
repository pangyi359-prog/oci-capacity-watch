"""Add CPython bytecode to pinned archives without importing the SDK."""
import importlib.util
import io
import marshal
import struct
import sys
import zipfile
from pathlib import Path

# Retain the entire original SDK, including source for all service clients.
SERVICES = set("""auth core config dns identity limits object_storage pagination retry
    tenant_manager_control_plane usage_api work_requests _vendor""".split())


def cached(data, sdk):
    buffer = io.BytesIO(data)
    with zipfile.ZipFile(buffer, 'a') as z:
        for name in sorted(z.namelist()):
            bits = name.split('/')
            if not name.endswith('.py') or (sdk and (len(bits) < 2 or bits[0] != 'oci'
                    or (len(bits) > 2 and bits[1] not in SERVICES))):
                continue
            raw = z.read(name)
            code = compile(raw, name, 'exec', dont_inherit=True, optimize=0)
            # PEP 552. The executable verifies the entire archive before use.
            prefix = importlib.util.MAGIC_NUMBER + struct.pack('<I', 1) + importlib.util.source_hash(raw)
            item = zipfile.ZipInfo(name+'c')
            item.create_system = 0
            item.external_attr = 0o644 << 16
            z.writestr(item, prefix + marshal.dumps(code), compress_type=zipfile.ZIP_DEFLATED, compresslevel=4)
    return buffer.getvalue()


if __name__ == '__main__':
    if sys.version_info[:3] != (3, 12, 16) or not sys.flags.isolated:
        sys.exit('Require pinned isolated CPython 3.12.16')
    for key in ('python312', 'packages', 'sdk'):
        data = Path(key+'.zip').read_bytes()
        with Path(key+'.cached').open('xb') as handle:
            handle.write(cached(data, key == 'sdk'))
