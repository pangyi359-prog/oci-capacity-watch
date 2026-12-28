"""Offline workstation tool for the trusted cost reviewer. Does not use the OCI SDK."""
import argparse
import base64
import datetime as dt
import getpass
import os
from pathlib import Path
import secrets
import sys
import time
import warnings

if __name__ == "__main__":
    from types import ModuleType
    _src = Path(__file__).resolve().with_name("grant.py")
    _grant = ModuleType("grant")
    _grant.__file__ = str(_src)
    sys.modules["grant"] = _grant
    exec(compile(_src.read_bytes(), str(_src), "exec"), _grant.__dict__)
import grant
from cryptography.hazmat.primitives import serialization as ser
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey

PROMPTS = [
    "我已核实唯一主区域和账户、未升级 Free Tier、无付费超额、无试用抵扣、当月及持续用量与区域免费资格，证据当前有效。",
    "我已核对 1 核 6 GB 的指定平台镜像、50 GB 平衡卷、网络与 IP 等全部费用，无需抵扣且总额为零。",
    "我已核对同一方案的 1 核 2 GB 配置也符合 Always Free，全部费用为零且无需抵扣。",
    "我已对清历史请求与残余资源，确认没有待定结果、其他创建程序或并发购买者，并获准仅创建一台。",
]


def passphrase(prompt):
    warnings.simplefilter("error", getpass.GetPassWarning)
    return getpass.getpass(prompt).encode("utf-8")


def public(key):
    return key.public_key().public_bytes(ser.Encoding.Raw, ser.PublicFormat.Raw)


def save(path, raw):
    path = path.absolute()
    grant.require(path.is_absolute() and not str(path).startswith(("\\\\", "//")) and
                  not any(d.is_symlink() or d.is_junction() for d in [path, *path.parents]), "file")
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0), 0o600)
    with os.fdopen(fd,"wb") as file:
        file.write(raw)
        file.flush()
        os.fsync(file.fileno())


def sign(key, spec, evidence, start, until):
    statement = dict(id=secrets.token_hex(16), reviewed=start, expires=until, spec=spec,
                     evidence=evidence, policy=grant.policy(spec))
    grant.check_statement(statement, start)
    signed = key.sign(grant.VERSION + grant.canonical(statement))
    raw = grant.canonical(dict(statement=statement, issuer=base64.b64encode(public(key)).decode(),
                               signature=base64.b64encode(signed).decode()))
    grant.verify(raw, grant.digest(public(key)), start)
    return raw


def local_file(p, size):
    p = p.absolute()
    grant.require(p.is_absolute() and not str(p).startswith(("\\\\", "//")) and
                  not any(d.is_symlink() or d.is_junction() for d in [p, *p.parents]), "file")
    grant.require(p.is_file() and 0 < p.stat().st_size <= size, "file")
    return p.read_bytes()


def main():
    parser = argparse.ArgumentParser(description="独立复核者的离线核价单工具。不会访问云端。")
    sub = parser.add_subparsers(dest="action",required=True)
    init = sub.add_parser("init", help="建立独立的加密复核签名密钥，不使用 OCI 密钥")
    init.add_argument("key",type=Path)
    issue = sub.add_parser("sign",help="在人工核对原始文件后签发一次性核价单")
    for field in ("key", "plan", *grant.EVIDENCE, "output"):
        issue.add_argument("--"+field,required=True,type=Path)
    issue.add_argument("--hours",type=int,default=4,choices=range(1,25))
    a = parser.parse_args()
    grant.require(sys.stdin.isatty() and a.key.suffix == ".ocwkey", "private")
    if a.action == "init":
        pwd = passphrase("设置独立复核口令（至少 12 字节）  ")
        grant.require(len(pwd) >= 12 and pwd == passphrase("请重复口令  "), "private")
        key = Ed25519PrivateKey.generate()
        save(a.key, key.private_bytes(ser.Encoding.PEM,ser.PrivateFormat.PKCS8,ser.BestAvailableEncryption(pwd)))
    else:
        grant.require(a.output.suffix == ".ocw" and not a.output.exists(), "file")
        spec = grant.parse(local_file(a.plan,32768))
        grant.check_spec(spec)
        materials = {}
        print("只对已核实的真实资料签发。付费、过期、不确定、仅靠试用金或用量预估均应退出。")
        print("核对本地计划原文及以下摘要。不要公开此终端或核价单。")
        print("计划 SHA-256", grant.digest(grant.canonical(spec)))
        print("区域", spec["region"],"可用域", spec["domain"],"实例名",spec["name"],"临时公网 IPv4",spec["public_ip"])
        print("主区域键", grant.region_entry(spec["region"])[0], "故障域", spec["fd"] or "不指定",
              "要求两档均零费用，含网络流量、性能、备份、临时地址、持续与一次性费用。")
        print("账户摘要", grant.digest(spec["tenancy"].encode())[:12], "子网摘要",grant.digest(spec["subnet"].encode())[:12])
        for name in ("image", "nsg", "ssh_public_key"):
            print(name, grant.digest(spec[name].encode())[:12] if spec[name] else "无")
        for i, label in enumerate(grant.EVIDENCE):
            f = getattr(a,label)
            contents = local_file(f,16*1024*1024)
            grant.require(len(contents)>=256 and contents.startswith((b"%PDF-",b"\x89PNG\r\n\x1a\n",b"\xff\xd8\xff")), "evidence")
            materials[label] = grant.digest(contents)
            print(label, materials[label])
            grant.require(input(PROMPTS[i] + " 确认无误才输入 YES  ").strip()=="YES", "declined")
        grant.require(len(set(materials.values())) == 4, "evidence")
        key = ser.load_pem_private_key(local_file(a.key,4096), passphrase("复核口令  "))
        grant.require(isinstance(key,Ed25519PrivateKey), "private")
        start = int(time.time())
        month = dt.datetime.fromtimestamp(start, grant.UTC).replace(day=1,hour=0,minute=0,second=0)
        month_end = int((month+dt.timedelta(days=32)).replace(day=1).timestamp())
        end = min(month_end, start + a.hours*3600)
        save(a.output, sign(key,spec,materials,start,end))
        print("已签发。有效至 UTC",dt.datetime.fromtimestamp(end,grant.UTC).isoformat())
    print("复核指纹（通过另一可信渠道核对）",grant.digest(public(key)))


if __name__=="__main__":
    try:
        main()
    except (KeyboardInterrupt,EOFError):
        raise SystemExit("已取消。")
    except Exception:
        raise SystemExit("未完成。请核对文件、计划、凭据和口令。工具不覆盖已有文件。")
