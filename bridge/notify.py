"""One opt-in capacity notification. Only the portable interpreter may run this."""
import contextlib
import datetime as dt
from email.message import EmailMessage
import http.client
import json
import re
import smtplib
import ssl
import sys
import time
from urllib.parse import urlencode

SMTP = {"gmail.com": "smtp.gmail.com", "qq.com": "smtp.qq.com", "163.com": "smtp.163.com"}
TELEGRAM = "api.telegram.org"


def check(ok):
    if not ok:
        raise ValueError("invalid")


def validate(q):
    check(type(q) is dict and set(q) == {
        "channel", "destination", "secret", "region", "shape", "cpu", "memory", "report", "expires"
    })
    for key in ("channel", "destination", "secret", "region", "shape"):
        check(type(q[key]) is str and 0 < len(q[key]) <= 240)
    check(re.fullmatch(r"[a-z]{2}-[a-z0-9-]{2,30}-[1-9][0-9]?", q["region"]))
    check(re.fullmatch(r"VM\.Standard[0-9]*\.(?:[A-Za-z0-9-]+\.)?Flex", q["shape"]) and len(q["shape"]) <= 55)
    check(type(q["cpu"]) is int and 1 <= q["cpu"] <= 128)
    check(type(q["memory"]) is int and 1 <= q["memory"] <= 2048)
    check(type(q["report"]) is int and type(q["expires"]) is int and q["report"] < q["expires"])
    fresh(q)
    dst, secret = q["destination"], q["secret"]
    if q["channel"] == "telegram":
        check(re.fullmatch(r"-?[1-9][0-9]{0,18}", dst))
        check(re.fullmatch(r"[0-9]{5,16}:[A-Za-z0-9_-]{30,120}", secret))
    else:
        check(q["channel"] == "email")
        check(re.fullmatch(r"[a-zA-Z0-9_+-][a-zA-Z0-9_.+-]{0,63}@(gmail\.com|qq\.com|163\.com)", dst))
        check(".." not in dst and ".@" not in dst and re.fullmatch(r"[!-~]{8,128}", secret))


def fresh(q):
    now = int(time.time())
    check(q["report"] <= now + 30 and now < min(q["expires"], q["report"]+300))


def text(q):
    when = dt.datetime.fromtimestamp(q["report"], dt.timezone.utc).strftime("%Y-%m-%d %H:%M:%S UTC")
    return ("OCI Capacity Watch\n{region} | {shape}\n{cpu} OCPU / {memory} GB\n".format(**q)
            + when + "\nCapacity reported. Recheck availability and pricing in OCI.")


def telegram(q, tls):
    target = q["destination"]
    payload = urlencode({"chat_id": target, "text": text(q)}).encode("ascii")
    with contextlib.closing(http.client.HTTPSConnection(TELEGRAM, 443, context=tls, timeout=8)) as conn:
        conn.connect()
        fresh(q)
        conn.request("POST", "/bot"+q["secret"]+"/sendMessage", body=payload,
                     headers={"Content-Type": "application/x-www-form-urlencoded"})
        reply = conn.getresponse()
        check(reply.status == 200)
        raw = reply.read(65537)
        check(len(raw) <= 65536)
        obj = json.loads(raw)
        check(obj.get("ok") is True)
        result = obj["result"]
        check(type(result.get("message_id")) is int and result["message_id"] > 0)
        chat = result["chat"]["id"]
        check(type(chat) is int and str(chat) == target)


def email(q, tls):
    target = q["destination"]
    host = SMTP[target.split("@")[1]]
    msg = EmailMessage()
    msg["Subject"] = "OCI Capacity Watch | " + q["region"]
    msg["From"] = msg["To"] = target
    msg.set_content(text(q))
    # Fixed hosts and implicit TLS. Never retry a message or follow redirects.
    with contextlib.closing(smtplib.SMTP_SSL(host, 465, timeout=8, context=tls,
                                             local_hostname="localhost")) as client:
        fresh(q)
        client.login(target, q["secret"])
        fresh(q)
        check(client.send_message(msg, from_addr=target, to_addrs=[target]) == {})


def deliver(data):
    try:
        check(0 < len(data) <= 4096)
        q = json.loads(data.decode("utf-8"))
        validate(q)
        import certifi
        tls = ssl.create_default_context(cafile=certifi.where())
        tls.minimum_version = ssl.TLSVersion.TLSv1_2
        check(tls.check_hostname and tls.verify_mode == ssl.CERT_REQUIRED)
    except Exception:
        return "blocked"
    try:
        (telegram if q["channel"] == "telegram" else email)(q, tls)
        return "accepted"
    except Exception:
        return "unknown"


if __name__ == "__main__":
    print(deliver(sys.stdin.buffer.read(4097)))
