# OCI Capacity Watch 0.3.0

**Windows x64 · 中文界面 · 本地候选版本**

## 本版更新

- 连接助手按需读取可用域。用户选择后填写表单，账号、区域或解释器变化时撤下旧检查结果。
- 大阪 A1 初查将主区域、订阅、配额和未核价分开显示。只有在用户确认时读取，不开启监控和实例提交。
- 增加可选的 SDK 安装助手，支持哈希锁定的 PyPI 二进制包和完整本地 wheel 集。安装不会覆盖已有目录。
- 演示库存使用醒目标记。设置页增加顶部保存入口，适合高度较小的显示器。
- 提供[中文快捷指南](QUICKSTART.md)与[英文使用说明](../README.en.md)。

## 升级或回退

1. 先暂停监控并退出旧版本。确认没有授权或未决的实例请求。使用不同的解压目录保留旧程序。
2. 0.2 与 0.3 共享用户目录 v2 和单窗口锁。一次提交记录仍在同级 once 目录。切换版本不会重新开放已占用的名额。不要回滚任何业务数据或删除锁。
3. SDK 安装目录按版本隔离。旧版使用同一锁定依赖时可手选原先可信的专用解释器。升级后再次检查数据源、区域与配置。只有手动确认才会发生云端查询。
4. 如需回退，先关闭新版本，再打开经验证的原始程序包。仅回退程序文件。结果不明时停止操作，先向管理员核对。

本版不承诺真实云端库存、创建成功、最终费用、Windows 横幅展示或所有租户兼容性。创建仍默认关闭。发布者应在签名和最终打包后重新核对哈希，见[发布检查表](RELEASE-CHECKLIST.md)。

## English summary

Optional domain lookup, read-only Osaka eligibility hints, a dedicated SDK installer and clearer demo labels. Monitoring stays separate from provisioning. Close the previous app before switching versions. Keep the existing per-user history and one-shot lock intact. This local candidate does not represent a public release.
