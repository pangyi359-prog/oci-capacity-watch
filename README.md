# OCI Capacity Watch

[English](README.en.md) · [三分钟上手](docs/QUICKSTART.md) · [版本说明](docs/RELEASE.md) · [公开构建与签名政策](.github/ci/BUILD.md)

Windows 桌面容量监控器。把两档 OCI Flex 规格放在一起看，有可选库存时发出本机提醒，清楚区分缺货、限流和数据过期。

**Windows x64 · .NET Framework 4.8 · 中文界面 · MIT · v0.4.0**

*Monitor two OCI Flex shapes, distinguish unavailable capacity from failed checks, and get a local alert. Optional one-shot provisioning for Osaka A1 is off by default. No background service. This independent project has no affiliation with Oracle.*

![离线演示中的容量看板，所有数据均为模拟](docs/overview.png)

上图是模拟场景。容量报告既不锁定库存，也不能证明配置免费或一定创建成功。**自动创建默认关闭。** 只要不单独授权，打开窗口、检查容量、开启监控和接收到货提醒都不会提交实例请求。

## 三种使用方式

| 来源 | 适用情况 | 运行条件 |
|---|---|---|
| 离线演示 | 第一次体验，切换两档有货、无货、限流、超时等场景 | 无需账户。只展示应用内预览，不发送 Windows 通知 |
| 本地报告 | 已有兼容的容量报告生成程序 | 每 10 秒复读用户选择的本地 JSON，不发 OCI 请求，不接管原程序 |
| OCI 直连 | 想自己查询两个标准 Flex 规格 | 用户主动确认后使用独立的 Python 3.12 和 OCI SDK 环境，默认等待间隔 300 秒 |

## 打开使用

1. 便携包用户先核对来源和 SHA-256，完整解压后双击 **CapacityWatch.exe**。保留同目录下的 bridge 文件夹。源码用户见下方构建步骤。
2. 首次默认离线。在「模拟场景」中先选「两档暂无库存」，再选「首选有货」，可看到应用内到货提示。模拟数据不会进入真实历史。
3. 打开「连接设置」选择 [本地报告](docs/REPORT.md) 或 [OCI 直连](docs/CONNECT.md)。保存后点击「立即检查」或「开始监控」。新开窗口默认不会自动恢复云端查询。
4. 「巡检记录」可按结果筛选和翻页。「库存提醒」显示本机已生成的提醒。记录生成不保证 Windows 一定展示了横幅。保持窗口打开或最小化即可监控。点击暂停或关闭窗口停止，关闭后没有驻留服务。

要在启动时自动读取本地文件，可加上以下参数。

```powershell
.\CapacityWatch.exe --report "C:\Reports\status.json"
```

该路径只是示例，请选可信的本机文件。不要将真实报告加入仓库。[合成示例](examples/status.example.json) 故意采用历史时间，打开时应显示过期。

## 已有监控程序，怎样看它查了多少次

进入本地报告模式，打开「巡检记录 → 核对上游日志」。也可以直接运行下面的命令，支持与已打开的主看板并行，无需安装 Python。

```powershell
.\CapacityWatch.exe --inspect "C:\Reports\status.json" "C:\Reports\checks.jsonl"
```

核对窗口把**留存巡检、有效报告、有货可选和登记创建尝试**分开显示。缺货与查询失败分别统计。按 F5 手动更新，文件更新中或数据过期时隐藏当前库存。它不订阅通知、不查看账户、不触发真实提交。详见[格式、示例和边界](docs/INSPECT.md)。

![合成数据，显示一份状态文件与逐行日志的核对结果](docs/inspector.png)

## 第一次连接

只看本机已有的容量报告可跳过这一步。直连用户可手动运行随包的 `setup-sdk.cmd`，在专用目录安装锁定版本。然后选择「查找专用环境」。如果不确定所选解释器、配置或权限来源，请先停下。

![合成示例，演示连接设置和账户检查](docs/guide.png)

- **读取可用域** 只获取指定区域的列表。选择后需点「填入可用域」并保存。也可直接手填。
- **大阪条件初查** 另读主区域、订阅和 A1 区域配额中的已用量与剩余量，不查月度计费用量。配额足够时也可能缺货、订阅证据不足或需要付费。结果展示 5 分钟，切换配置即清空。
- 两项均需单独确认。不会启动轮询、核价、请求实例或代替后续授权。具体接口、故障说明及手工方法见[连接指南](docs/CONNECT.md)。

## 可选功能 · 有货后尝试创建一台大阪 A1

![自动创建页默认关闭，离线演练不会发送请求](docs/automatic.png)

在「自动创建」点 **离线演练** 就能查看取舍。演练无需账户，不会触发创建。实际启用必须使用[直连配置](docs/CONNECT.md)、独立复核的签名核价单和本次会话的最终确认。不得与其他创建程序同时使用。

1. 两档完整可核实时，优先 1 核 6 GB。只有 6 GB 明确缺货且 2 GB 有货，才可能选 1 核 2 GB。不切换付费规格。
2. 自动创建使用新报告复查。库存变化先等待，不用缓存结果抢先下单。提交一次后停止，丢失回执也不会重发。
3. 暂停或关窗撤销本次授权，已经提交的请求无法撤回。应用不提供开机自启或自动续权。

**这项功能可以产生真实资源。** 它只接受严格限定的账户信息和核价证据。计量可能滞后，签名证明复核来源，不能确保未来账单。实际订阅字段可能不符合准入要求，真实创建与账单未验证。任何费用不确定时请只使用监控。详细步骤、限制与结果核对见[一次性自动创建指南](docs/AUTO.md)。

## 库存判定

- 默认首选 A1 1 OCPU / 6 GB，备选 A1 1 OCPU / 2 GB。直连可改为其他受支持的标准 Flex 组合。区域开放情况和具体容量取决于租户与 Oracle 返回。
- 两档完整时，优先首选。只有首选明确缺货才将备选判为可选。返回数量未知、响应不完整、鉴权失败、限流和过期都不能作为缺货依据。
- 同一来源重复结果不会重复提醒。暂停、临时故障和正常重开保留历史，只有明确恢复供货或首选与备选发生切换时才会再次提醒。具体规则见[数据契约](docs/REPORT.md)。
- 图中最近 36 条是已记录的样本，间距不表示实际时间跨度。统计限于所选来源的最近 180 条记录。读取文件次数与 OCI 查询次数分开理解。

## 源码构建与测试

在 Windows x64 的 PowerShell 中，从源码根目录执行。使用系统 .NET Framework 4.8 的编译器，不需要管理员权限、Visual Studio 或额外的 .NET SDK。

```powershell
.\build.cmd
.\build\CapacityWatch.exe
.\test.cmd
```

带 Python 适配器的扩展测试使用 [直连说明](docs/CONNECT.md) 中创建的独立环境。模拟 SDK 调用，不需要账户。

```powershell
$python = Join-Path $env:LOCALAPPDATA 'OCI Capacity Watch\sdk-0.3.0\Scripts\python.exe'
.\test.cmd $python --sdk
```

在干净的 Git 工作树可通过 `py -3.12 tools\package.py` 构建仅含许可清单内文件的便携 ZIP。归档的 BUILD.txt 和 SHA256SUMS.txt 对应此次构建。经典 C# 编译器每次构建的字节不一定相同，请以实际分发包哈希为准。没有远端发布步骤。

## 数据与卸载

当前用户的 `%LOCALAPPDATA%\OCI Capacity Watch\v2` 继续保存 v0.2 至 v0.4 的本机偏好和监控摘要，主看板共用单窗口锁。v0.1 使用独立的 v1 目录。提交记录另存于 `%LOCALAPPDATA%\OCI Capacity Watch\once`。只要记录存在，自动创建就会锁定。不要删除、回滚或覆盖这些记录来重试。

没有开机自启、计划任务或遥测。卸载时关闭窗口，移除独立的解压目录和自己创建的快捷方式。卸载不会回收云资源，也不会撤回已发送的请求。请妥善保存复核材料和提交记录，不要删除其他程序、OCI 账户配置或密钥。

## 进一步了解

- [安全与隐私](SECURITY.md) · [贡献约定](CONTRIBUTING.md) · [许可](LICENSE)
- [Oracle 容量报告](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.ComputeCapacityReport.html) · [Oracle 账户免费范围](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)

应用代码和自绘图形使用 MIT 许可。可选的 Python、OCI SDK 及其他第三方依赖独立安装并遵循各自许可证，未随程序捆绑分发。
