# 转发库存提醒 · Optional forwarding

默认关闭。仅适用于完整便携版的**单区域 OCI 直连持续监控**。演示、本地文件、多区域看板、历史记录和「立即检查」不触发外部转发。Windows 提醒和转发是两条独立的投递路径。

## 开启本次会话

1. 在「连接设置」使用内置环境，启用到货提醒，保存直连来源。转发时依赖原始便携包中的文件。
2. 打开「库存提醒 → 设置转发」。每次只选一种渠道。选中允许发送，核对显示的区域和收件目标，再确认启用。
3. 在概览点击「开始监控」并确认 OCI 查询。已有历史记录不会补发。同一个仍可用的选择也不会因为刚启用转发而重复提醒。
4. 查看「库存提醒」中的状态。对端接受仅说明取得协议回执，无法保证用户收件、阅读或即时推送。超时与结果不明会停用，不自动重发。
5. 如要退出，点「停止转发」。暂停主监控、认证失败等原因导致的自动暂停、创建流程停止监控、保存连接设置或关闭程序都会清除会话授权。已发出的请求不能撤回。持续监控期间不能点击「立即检查」。如需手动检查，请先暂停，恢复转发时重新授权。

| 方式 | 需用户填写 | 目标与限制 |
|---|---|---|
| Telegram | 自有 Bot Token、数字 Chat ID | 使用 [Telegram Bot API](https://core.telegram.org/bots/api#sendmessage) 的 sendMessage。先给自己的机器人发消息。只发送到确认过的目标，需确认是否为群聊 |
| 邮件 | 本人邮箱与服务商签发的专用口令 | 只向同一邮箱投递。当前配置为 smtp.gmail.com、smtp.qq.com 或 smtp.163.com 的 465 端口，使用隐式 TLS。各服务政策、支持范围和账号权限以服务商为准 |

## 隐私和异常

- 使用专用凭据。不要填写账户登录密码、OCI 密钥或任何一次性验证码。不得在仓库、问题单或截图中分享凭据。
- 收件目标和口令只在本窗口及短期子进程内使用。消息正文包括区域、规格、核心数、内存和 UTC 报告时间。传输本身还需目标、认证信息和服务商可见的网络元数据。未附加账户标识、原始响应、配置名、路径或日志。
- Telegram 按其协议将令牌带入固定服务请求路径。请确保本机环境可信，不要在收集网络请求明细的诊断环境中使用。邮件只接受表内域名和本人地址。两条通道验证主机名和 TLS 证书，最低 TLS 1.2。
- 不提供自动试发。配置错误、无服务权限、证书问题或接口变动都可能阻断投递。可在暂停后重新配置。已发送的消息由对端服务保管。
- 本版的离线自动测试使用内存传输替身。真实邮件、Telegram 可达性和最终收件均需另行验证。

## English

Enable alerts on a saved OCI source with the bundled runtime, then open **Alerts → Set up**. Choose one provider, enter your numeric Telegram chat ID and bot token or your own supported email and app password, then verify the recipient. Start a continuous single-source watch. No test message is sent.

Only new eligible availability alerts are forwarded. The message contains region, shape and UTC report time. The provider sees the destination, connection and authentication data. Use a trusted computer. Never paste your OCI keys into this form. The app does not persist these credentials. Stopping the main watch, including an automatic pause, saving a source or closing ends consent. Pause before a manual check and set up forwarding again when you resume. Unknown results disable forwarding without automatic replay.

Email uses [implicit TLS](https://docs.python.org/3.12/library/smtplib.html#smtplib.SMTP_SSL) on port 465 for gmail.com, qq.com and 163.com. Support depends on the provider and account policy. Protocol tests use local substitutes. Live acceptance and delivery are unverified.
