# OCI Capacity Watch

[English](README.en.md) · [第一次使用](docs/QUICKSTART.md) · [本版改动](docs/RELEASE.md) · [分发校验](docs/PORTABLE.md)

Windows 桌面应用，帮你查看 Oracle Cloud 两档 Flex 规格的库存、对比多个区域、辨别查询失败和真实缺货。已有监控程序时也可以只读本地报告。

**Windows x64 · .NET Framework 4.8 · 中文 / English · MIT · v0.6.0-beta.1**

[下载 Windows 测试版](https://github.com/pangyi359-prog/oci-capacity-watch/releases/tag/v0.6.0-beta.1)，在 Assets 选择文件名含 **windows-x64-portable** 的 ZIP。Source code 需要自行编译。

> **未签名的 Beta，尚未在全新 Windows 上验收。** 建议先试离线演示。ZIP 摘要只能核对内容，不能证明发布者身份。遇到 Windows 或单位拦截请停止，不要关闭防护。需要可信签名时请等待正式版。

**此次新增主区域 A1 单次创建。** 例如你的主区域是东京，就可以在东京核对两档费用和账户条件。可以同时比较新加坡的库存，但不会在那里自动下单。先看[主区域清单](docs/HOME-REGIONS.md)。仅监控不需要核价单。

双击程序即可看演示和本地报告。内置查询组件还需系统已有 [Microsoft Visual C++ v14 x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170)。程序不代装任何组件。

![便携版快速开始，未连接任何账户](docs/welcome.png)

**自动创建和外部转发默认关闭。** 打开应用、看演示、开始监控、查看可用库存均不授予创建权限。容量报告不能锁定库存或证明费用为零。

## 三种使用方式

| 来源 | 适用情况 | 运行条件 |
|---|---|---|
| 离线演示 | 第一次体验，切换两档有货、无货、限流、超时等场景 | 无需账户。只展示应用内预览，不发送 Windows 通知 |
| 本地报告 | 已有兼容的容量报告生成程序 | 每 10 秒复读用户选择的本地 JSON，不发 OCI 请求，不接管原程序 |
| OCI 直连 | 在自己的 OCI 账户中查询 | 完整便携版自带 Python 和 SDK，确认后查询。默认每轮完成后等待 300 秒 |

## 打开使用

1. 核对本仓库的版本和发布页 SHA-256。只在信任来源且允许试用未签名软件时，完整解压到本机新目录，双击 **CapacityWatch.exe**。保持 `bridge` 和 `ocw-runtime` 文件夹原样。无需管理员权限、安装 Python 或修改 PATH。
2. 选择「打开演示」，切换到「两档暂无库存」，再切到「首选有货」。演示只显示应用内提醒。在左下角可切换语言、返回快速开始或运行离线自检。
3. 选择[本地报告](docs/REPORT.md)或[设置连接](docs/CONNECT.md)。真实查询需要自己的 OCI API 配置和相应读取权限。保存后选择「立即检查」或「开始监控」，核对确认框后再联网。
4. 保持窗口打开或最小化。暂停或关闭即停止查询，没有驻留服务。「立即检查」在监控时禁用，暂停后可手动查询。暂停会解除外部转发和创建授权。已生成提醒可在「库存提醒」查看，Windows 可能受通知设置影响。重新打开不会自动联网。

![模拟库存概览](docs/overview.png)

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

只看本地文件可跳过。完整便携版选择「快速开始 → 离线自检」，确认随包组件可用，再选择「设置连接」。打开「第一次连接？」查看配置步骤。可选的手动安装流程只供源码版和基础版使用。

![合成示例，演示连接设置和账户检查](docs/guide.png)

- **读取可用域** 只获取指定区域的列表。选择后需点「填入可用域」并保存。也可直接手填。
- **主区域初查** 另读租户主区域与已订阅区域，匹配且适用时才读取订阅和 A1 区域配额中的已用量与剩余量，不查月度计费用量。配额足够时也可能缺货、订阅证据不足或需要付费。结果展示 5 分钟，切换配置即清空。
- 两项均需单独确认。不会启动轮询、核价、请求实例或代替后续授权。具体接口、故障说明及手工方法见[连接指南](docs/CONNECT.md)。

## 大阪以外也可以查吗

可以。例如东京 `ap-tokyo-1`、新加坡 `ap-singapore-1`、首尔 `ap-seoul-1`。先确认账户已订阅该区域、配置与权限匹配，再在「连接设置」选择 OCI 直连，填写该区域的配置名和区域标识，点「读取可用域」并选择、填入、保存。回到「多区域看板」添加这个来源。每换一个区域，重复上述步骤。请使用本租户返回的可用域，不要照抄示例。

只支持 SDK 已登记且域名格式兼容的 OC1 商业区域。每个已启用提醒的来源可发出本机提示。看板不会自动提交实例。单一来源的 A1 自动创建默认关闭，仅限核实后的租户主区域。春川及无法核实的区域只允许监控。[Oracle Always Free 计算资源](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)受主区域和资格限制。其他区域有货不代表可免费创建。

## 看不同区域和变化趋势

- **多区域看板** 支持最多四个来源。每次保存一个连接后在看板添加，也可直接挑选本地报告。确认后按顺序读取，各来源独立退避。看板不自动创建、不转发外部提醒。
- **巡检记录** 支持 1 小时、6 小时、24 小时和 7 天。按检查时间分 12 段，统计范围受最近 180 条记录限制。无数据和异常不会计入缺货，也不用于预测到货时间。
- **[转发提醒](docs/FORWARDING.md)** 仅限单区域直连的持续监控。可选 Telegram 或发到本人邮箱。显式确认后仅在当前会话使用，取消、改换来源或退出会清除设置。不会补发此前的提醒。

![多区域模拟对比](docs/regions.png)

![离线样本的区间统计](docs/trends.png)

## 可选功能 · 在自己的主区域尝试创建一台 A1

![自动创建页默认关闭，离线演练不会发送请求](docs/automatic.png)

在「自动创建」点 **离线演练** 就能查看取舍。演练无需账户，不会触发创建。实际启用必须使用完整便携包的[内置环境与直连配置](docs/CONNECT.md)、独立复核人签发的 v2 零费用核价单和本次会话的最终确认。不得与其他创建程序同时使用。

请先在「连接设置」选「主区域初查」。选择自己的主区域和可用域，保存后在「自动创建」核对 v2 凭据、主区域、账户、镜像与网络，按提示单独授权。旧版核价单不能复用。预检成功仍保持关闭。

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

维护者请阅读[便携版构建与校验](docs/PORTABLE.md)和[发布检查表](docs/RELEASE-CHECKLIST.md)。`tools/package.py` 默认只生成基础版。完整便携版要求锁定的 Windows 运行时、25 个依赖和第三方声明。两种本地构建均为待审包。

## 数据与卸载

当前用户的 `%LOCALAPPDATA%\OCI Capacity Watch\v2` 继续保存 v0.2 至 v0.6 的本机偏好和监控摘要，主看板共用单窗口锁。v0.1 使用独立的 v1 目录。提交记录另存于 `%LOCALAPPDATA%\OCI Capacity Watch\once`。只要记录存在，自动创建就会锁定。不要删除、回滚或覆盖这些记录来重试。

没有开机自启、计划任务或遥测。卸载时关闭窗口，移除独立的解压目录和自己创建的快捷方式。卸载不会回收云资源，也不会撤回已发送的请求。请妥善保存复核材料和提交记录，不要删除其他程序、OCI 账户配置或密钥。

## 进一步了解

- [安全与隐私](SECURITY.md) · [贡献约定](CONTRIBUTING.md) · [许可](LICENSE)
- [Oracle 容量报告](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.ComputeCapacityReport.html) · [Oracle 账户免费范围](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)

应用代码和自绘图形采用 MIT 许可。完整便携版中的 Python、OCI SDK 及其他组件各自保留上游许可，详见包内 `licenses` 和 `ocw-runtime/LICENSE.txt`。[第三方组件与对应源码](docs/THIRD-PARTY.md)。本项目由社区独立维护。
