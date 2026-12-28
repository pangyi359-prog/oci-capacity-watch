# OCI Capacity Watch 0.5.0-beta.1

[第一次使用](QUICKSTART.md) · [Windows 便携版](PORTABLE.md) · [核验清单](RELEASE-CHECKLIST.md)

**本次为未签名预发行，尚未通过全新 Windows 实测。** 仅测试版允许在必要离线测试和独立安全审查通过后公开。正式版仍须完成发布者签名、时间戳、全新系统验收及成品独立审查。下载前看清 [Windows 运行条件](PORTABLE.md)，只在信任来源且系统允许时试用。

## 对使用者的影响

- 增加 **windows-x64-portable** 版本，完整解压后双击主程序。包含经过固定摘要核对的 CPython 3.12.16、OCI SDK 2.195.1 和相关依赖。基础版仍可独立使用演示和本地报告。
- 快速开始提供离线演示、本机报告和 OCI 连接三条路径。可切换中英文。内置环境自动填入，连接前显示授权范围。提供离线包自检。
- 东京、新加坡、首尔等兼容区域可以查库存。多区域看板可以保存四个来源。来源串行读取，延续同一范围的退避记录。无自动创建或外部转发。退出前请暂停。
- 新增按检查时间分组的趋势统计。无样本、查询失败、两档无货和两档优先级有独立显示。
- 可为内置环境下的单一 OCI 持续监控开启会话级[外部提醒](FORWARDING.md)。默认关闭，不保存账号口令，未确认时停止。手动暂停和异常暂停都会解除转发授权。
- 监控期间禁用「立即检查」。暂停后可单独手动读取，不触发创建或外部转发。多区域看板与主窗口共用同一来源时，双方都允许才发出本地提醒。
- 容量报告和创建预检明确限定直连区域、HTTPS 及请求方式，禁用系统代理继承和自动重定向。创建使用单独会话。
- 延续巡检核对、Windows 通知和一次性授权。自动创建仍默认关闭。只要不能证明零费用，就不要启用。

## 升级与回退

1. 如果旧版 Capacity Watch 正在工作，请在合适的维护窗口先暂停它，核对未决请求。不要停止或重启提供报告的其他监控程序。
2. 将新版本解压到独立空目录，保留旧程序。0.2 至 0.5 的主窗口共享本机 `v2` 数据和单窗口锁。提交记录在同级的 `once` 目录。禁止为重试回滚、覆盖或删除该目录和历史记录。
3. 更新后在「快速开始」检查内置环境，重新核对来源。曾经使用手动安装环境的用户仍可显式选择内置环境并保存。修改目录时重新确认程序路径。新版本不会根据上次状态自动恢复云端查询或授权。
4. 回退只切换程序文件。停止新版本后打开经过核对的旧版，选择旧版支持的可信环境，保留所有历史记录。旧版不识别多区域、语言和外部转发功能。未决请求必须先人工核对。

## 发布与验证

只将带有可核对发布者签名和独立验收证据的文件作为正式下载。本次 Beta 只供评估。不可用自检或 ZIP 摘要代替发布者签名。当前源码支持离线回归，真实云端、最终费用、邮件和机器人投递均需要单独证据。

## English

**Unsigned preview. No clean Windows test yet.** Respect Windows warnings. The bundled SDK requires the Microsoft Visual C++ v14 x64 runtime. Version 0.5.0-beta.1 adds a Windows x64 portable package with CPython and the OCI SDK, a bilingual first-run experience, an offline package check, a four-source comparison board, history by time window and opt-in session alerts. No auto-create or external delivery is enabled by default. Extract to a new folder. Preserve all history and one-shot records when switching versions. Release acceptance requires separate package and publisher checks.
