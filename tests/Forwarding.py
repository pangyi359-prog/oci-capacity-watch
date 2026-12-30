"""Synthetic opt-in delivery. Both protocols terminate in local memory."""
import sys
import os
import socket
import time
from pathlib import Path
import json
import importlib.util
import io
import ssl
import unittest
from contextlib import ExitStack, redirect_stderr, redirect_stdout
from unittest.mock import patch
from urllib.parse import parse_qs

attempts = []


def isolated(name, args):
    if (name.startswith("socket.") or name in ("os.system", "subprocess.Popen") or
            name == "open" and "/.oci/" in str(args[0]).replace("\\", "/").lower()):
        attempts.append(name)
        raise RuntimeError("offline")


sys.addaudithook(isolated)
mod = importlib.util.spec_from_file_location("outgoing", Path(__file__).resolve().parents[1]/'bridge'/'notify.py')
n = importlib.util.module_from_spec(mod)
mod.loader.exec_module(n)


class Reply:
    status = 200
    ok = True
    chat = 12345
    message = 101
    body = None

    def read(self, size):
        if self.body is not None:
            return self.body[:size]
        return json.dumps({"ok": self.ok, "result": {
            "message_id": self.message, "chat": {"id": self.chat}}}).encode()


class Delivery(unittest.TestCase):
    def setUp(self):
        context = ExitStack()
        self.addCleanup(context.close)
        self.q = dict(channel="telegram", destination="12345", secret="98765:"+"A"*36,
                      region="ap-osaka-1", shape="VM.Standard.A1.Flex", cpu=1,
                      memory=6, report=200, expires=260)
        self.https = context.enter_context(patch.object(n.http.client, "HTTPSConnection"))
        self.mail = context.enter_context(patch.object(n.smtplib, "SMTP_SSL"))
        self.clock = context.enter_context(patch.object(n.time, "time", return_value=207))
        self.bot = self.https.return_value
        self.smtp = self.mail.return_value
        self.reply = Reply()
        self.bot.getresponse.return_value = self.reply
        self.smtp.send_message.return_value = {}

    def invoke(self, expected, packet=None, **edits):
        data = json.dumps(dict(self.q, **edits)).encode() if packet is None else packet
        with redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
            result = n.deliver(data)
        self.assertEqual(result, expected)
        self.assertEqual(out.getvalue()+err.getvalue(), "")
        self.assertEqual(attempts, [])
        self.assertLessEqual(self.bot.request.call_count+self.smtp.send_message.call_count, 1)
        if expected == "blocked":
            self.https.assert_not_called()
            self.mail.assert_not_called()

    def choose_mail(self):
        self.q.update(channel="email", destination="sample@qq.com", secret="sample-session-only")

    def assert_tls(self, args):
        ctx = args["context"]
        self.assertTrue(ctx.check_hostname)
        self.assertEqual(ctx.verify_mode, ssl.CERT_REQUIRED)
        self.assertGreaterEqual(ctx.minimum_version, ssl.TLSVersion.TLSv1_2)
        self.assertTrue(0 < args["timeout"] <= 10)

    def test_telegram_payload(self):
        self.invoke("accepted")
        self.mail.assert_not_called()
        self.assertEqual(self.https.call_args.args, ("api.telegram.org", 443))
        self.assert_tls(self.https.call_args.kwargs)
        args = self.bot.request.call_args
        self.assertEqual(args.args, ("POST", "/bot"+self.q["secret"]+"/sendMessage"))
        payload = parse_qs(args.kwargs["body"].decode())
        self.assertEqual(set(payload), {"chat_id", "text"})
        self.assertEqual(payload["chat_id"], ["12345"])
        self.assertIn("ap-osaka-1", payload["text"][0])
        self.assertIn("1 OCPU / 6 GB", payload["text"][0])
        self.assertNotIn(self.q["secret"], payload["text"][0])
        self.bot.close.assert_called_once()

    def test_mail_sender_destination(self):
        self.choose_mail()
        self.invoke("accepted")
        self.https.assert_not_called()
        self.assertEqual(self.mail.call_args.args, ("smtp.qq.com", 465))
        self.assert_tls(self.mail.call_args.kwargs)
        self.smtp.login.assert_called_once_with(self.q["destination"], self.q["secret"])
        args = self.smtp.send_message.call_args
        self.assertEqual(args.kwargs["from_addr"], self.q["destination"])
        self.assertEqual(args.kwargs["to_addrs"], [self.q["destination"]])
        self.assertNotIn(self.q["secret"], str(args.args[0]))
        self.smtp.close.assert_called_once()

    def test_gmail_tls(self):
        self.choose_mail()
        self.invoke("accepted", destination="example@gmail.com")
        self.assertEqual(self.mail.call_args.args, ("smtp.gmail.com", 465))
        self.assert_tls(self.mail.call_args.kwargs)

    def test_163_tls(self):
        self.choose_mail()
        self.invoke("accepted", destination="example@163.com")
        self.assertEqual(self.mail.call_args.args, ("smtp.163.com", 465))

    def test_no_unknown_provider(self):
        self.invoke("blocked", channel="other")

    def test_no_extra_identifier(self):
        self.invoke("blocked", account="sample")

    def test_no_optional_webhook(self):
        self.invoke("blocked", endpoint="example.invalid")

    def test_no_inline_token_path(self):
        self.invoke("blocked", secret=self.q["secret"]+"/method")

    def test_numeric_chat(self):
        self.invoke("blocked", destination="other")

    def test_no_custom_host(self):
        self.choose_mail()
        self.invoke("blocked", destination="me@example.invalid")

    def test_no_additional_recipient(self):
        self.choose_mail()
        self.invoke("blocked", destination="sample@qq.com\r\nCc: example@gmail.com")

    def test_no_blank_secret(self):
        self.choose_mail()
        self.invoke("blocked", secret="")

    def test_no_private_resource_id(self):
        self.invoke("blocked", region="private-data")

    def test_shape_contract(self):
        self.invoke("blocked", shape="VM.Standard.A1.Flex\n")

    def test_not_bool(self):
        self.invoke("blocked", cpu=True)

    def test_memory_contract(self):
        self.invoke("blocked", memory=0)

    def test_raw_invalid(self):
        self.invoke("blocked", packet=b"\xff")

    def test_size_bound(self):
        self.invoke("blocked", packet=b"x"*4097)

    def test_expired(self):
        self.clock.return_value = 260
        self.invoke("blocked")

    def test_too_old(self):
        self.clock.return_value = 500
        self.invoke("blocked", expires=9000)

    def test_future_clock(self):
        self.clock.return_value = 150
        self.invoke("blocked")

    def test_expired_during_handshake(self):
        self.bot.connect.side_effect = lambda: setattr(self.clock, 'return_value', 261)
        self.invoke("unknown")
        self.bot.request.assert_not_called()

    def test_tls_failure(self):
        self.bot.connect.side_effect = ssl.SSLError("fixture")
        self.invoke("unknown")
        self.bot.request.assert_not_called()

    def test_expired_during_login(self):
        self.choose_mail()
        self.smtp.login.side_effect = lambda *a: setattr(self.clock, 'return_value', 261)
        self.invoke("unknown")
        self.smtp.send_message.assert_not_called()

    def test_no_resend_after_ack_loss(self):
        self.bot.getresponse.side_effect = TimeoutError(self.q["secret"])
        self.invoke("unknown")
        self.bot.request.assert_called_once()

    def test_telegram_redirect(self):
        self.reply.status = 307
        self.invoke("unknown")
        self.https.assert_called_once()

    def test_wrong_recipient(self):
        self.reply.chat = 789
        self.invoke("unknown")

    def test_missing_ack(self):
        self.reply.message = None
        self.invoke("unknown")

    def test_wrong_type(self):
        self.reply.ok = 1
        self.invoke("unknown")

    def test_reply_too_large(self):
        self.reply.body = b" " * 65537
        self.invoke("unknown")

    def test_mail_login_failed(self):
        self.choose_mail()
        self.smtp.login.side_effect = ValueError(self.q["secret"])
        self.invoke("unknown")
        self.smtp.send_message.assert_not_called()

    def test_mail_rejected(self):
        self.choose_mail()
        self.smtp.send_message.return_value = {"sample": (550, b"rejected")}
        self.invoke("unknown")

    def test_mail_no_repeat_after_timeout(self):
        self.choose_mail()
        self.smtp.send_message.side_effect = TimeoutError(self.q["secret"])
        self.invoke("unknown")
        self.smtp.send_message.assert_called_once()


if __name__ == "__main__":
    results = unittest.main(verbosity=2, exit=False).result
    print("FORWARD", results.testsRun, "skips", len(results.skipped), "guard", attempts)
    sys.exit(0 if results.testsRun == 33 and results.wasSuccessful() and not results.skipped and not attempts else 1)
