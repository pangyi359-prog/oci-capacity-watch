# OCI Capacity Watch

Windows 桌面容量监控器。把两档 OCI Flex 规格放在一起看，有可选库存时发出本机提醒，清楚区分缺货、限流和数据过期。

**Windows x64 · .NET Framework 4.8 · 中文界面 · MIT · v0.1.0**

*Monitor two OCI Flex shapes, distinguish unavailable capacity from failed checks, and get a local alert. No provisioning or background service. This is an independent project, not an Oracle product.*

![离线演示中的容量看板，所有数据均为模拟](docs/overview.png)

上图是模拟场景。容量报告既不锁定库存，也不能证明配置免费或一定创建成功。这个工具没有创建实例、卷或网络资源的功能。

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
$python = Join-Path $env:LOCALAPPDATA 'OCI Capacity Watch\sdk-0.1.0\Scripts\python.exe'
.\test.cmd $python --sdk
```

在干净的 Git 工作树可通过 `py -3.12 tools\package.py` 构建仅含许可清单内文件的便携 ZIP。归档的 BUILD.txt 和 SHA256SUMS.txt 对应此次构建。经典 C# 编译器每次构建的字节不一定相同，请以实际分发包哈希为准。没有远端发布步骤。

## 数据与卸载

应用只在当前用户的 `%LOCALAPPDATA%\OCI Capacity Watch\v1` 下保存本机偏好和摘要。没有开机自启、计划任务或遥测。卸载时关闭窗口，移除独立的解压目录和自己创建的快捷方式。若还要清除偏好与历史，先备份上述专用目录，注意删除历史也会重置提醒去重信息。不要移除其他程序、OCI 账户配置或密钥文件。

## 进一步了解

- [安全与隐私](SECURITY.md) · [贡献约定](CONTRIBUTING.md) · [许可](LICENSE)
- [Oracle 容量报告](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.ComputeCapacityReport.html) · [Oracle 账户免费范围](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)

应用代码和自绘图形使用 MIT 许可。可选的 Python、OCI SDK 及其他第三方依赖独立安装并遵循各自许可证，未随程序捆绑分发。
