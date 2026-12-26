# 可选的 OCI 直连

只在需要由这个程序直接查询容量时安装。已有监控程序的电脑可选[本地报告](REPORT.md)，不需要 Python，也不会新增 OCI 请求。

## 1. 准备独立的 Python 环境

在 Windows x64 安装可信的 CPython 3.12 x64。以下 PowerShell 命令在解压目录或仓库根目录运行。会从 PyPI 下载锁定的二进制依赖，并在当前用户的应用数据目录建立新的虚拟环境。不要使用现有生产程序的 Python 环境。

```powershell
$envDir = Join-Path $env:LOCALAPPDATA 'OCI Capacity Watch\sdk-0.2.0'
if (Test-Path -LiteralPath $envDir) { throw '请选择一个新的虚拟环境目录' }
py -3.12 -m venv $envDir
$python = Join-Path $envDir 'Scripts\python.exe'
& $python -m pip install --only-binary=:all: --require-hashes -r .\bridge\requirements-win-py312.lock
& $python -I -B -c "import oci; print(oci.__version__)"
$python
```

预期 SDK 版本为 2.195.1。锁文件只覆盖此 Windows/Python 组合。安装失败时不要取消哈希检查。离线演示和本地文件模式不依赖上述安装。

## 2. 明确授权范围

- 普通监控仅针对商业区 OC1 调用 [CreateComputeCapacityReport](https://docs.oracle.com/en-us/iaas/tools/oci-cli/latest/oci_cli_docs/cmdref/compute/compute-capacity-report/create.html)。这是一个生成容量报告的 POST 操作。它不是创建实例，也不会保留库存。不能仅用 HTTP 方法判定权限。
- Oracle 将该调用列为资源类型 `compute-capacity-reports` 上的 `COMPUTE_CAPACITY_REPORT_CREATE` 权限。由租户管理员按实际组织策略核对授权范围。程序不修改 IAM。普通监控不要求管理实例、网络、磁盘、审计或账单的权限。参考 [Core Services 权限表](https://docs.oracle.com/en-us/iaas/Content/Identity/Reference/corepolicyreference.htm)。
- 直连在租户根区间查询，原始配置来自个人目录 `%USERPROFILE%\.oci\config` 的指定 profile。报告必须与该租户和可用域一致。[Oracle 容量报告字段](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.ComputeCapacityReport.html)
- 使用按组织政策准备的专用 API 密钥配置。需要 user、tenancy、region、fingerprint 和指向本机文件的绝对 key_file 路径。个人配置及密钥由用户管理，不放在本项目内。当前不支持需要交互的加密私钥、实例主体、会话令牌、内联密钥、自定义端点及代理配置。若个人策略要求其他方式，请使用本地报告。不要为了使用本工具放宽密钥保护。

可选的[一次性自动创建](AUTO.md)有独立的预检、权限要求和授权确认。普通监控不需要此功能的写权限，建议为普通监控保留独立的最小权限配置。已在其他程序使用的配置不能自动授权本工具。

## 3. 设置与启动

1. 在「连接设置 → OCI 直连」选择上述虚拟环境的 **python.exe**。仅执行自己可信的解释器，选择其他程序可能执行不受信任的本地代码。
2. 填写 profile、与配置一致的区域、从控制台复制的完整可用域名称。包含冒号前的专属前缀。可以不指定故障域，或选一个明确的故障域。不指定不代表分别检查了每个域。
3. 设置两个不同的标准 Flex 规格，填写整数 OCPU 和 GB。输入检查只判断基本格式及本工具的范围，实际可用组合与所在区域以 OCI 返回为准。
4. 点击「保存并返回概览」后，选择「立即检查」或「开始监控」，核对确认框中的路径、profile 和区域后决定是否联网。更改设置或重新启动必须重新确认。开机不会自启。
5. 成功后可在「巡检记录」查看。间隔为请求完成后再等待 60–3600 秒，默认 300 秒。仅监控窗口开启且明确开始时持续检查。直连在请求前记录等待期限。暂停及重开不会消除已记录的等待期限。

## 4. 失败处理

每次查询由单独子进程执行，SDK 禁用隐式重试，配置连接 5 秒、读 15 秒。主程序在子进程启动后为本次交互设置约 40 秒上限。受系统调度、启动和清理耗时影响，这不是实时保证。取消时仅停止当前窗口启动的查询，不触碰外部调度器。

- 401、403、配置错误、响应范围不符等会停止直接轮询。先检查账户与设置，再主动重试。
- 429、超时及暂时不可用会按 2 倍增长等待时间。常规上限为 30 分钟或所选间隔中的较大值，服务器要求更长的 Retry-After 时继续等待。
- 只接受实际报告中的两种配置，不回显原始响应或 API 错误文本。SDK 已生成报告不等于可以成功创建。[Oracle 规格容量字段](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.CapacityReportShapeAvailability.html)
- 容量监控不核价。请独立核对账户、主区域及实际用量。参考 [Always Free 官方说明](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)。

离线检查可以验证模型和调用边界。真实授权是否生效、租户是否返回所需字段、Windows 通知能否显示必须在各自环境中另外验证。
