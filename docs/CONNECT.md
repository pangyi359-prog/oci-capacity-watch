# 可选的 OCI 直连

完整便携版含查询环境，无需另装 Python。请先核对[测试版来源与系统运行条件](PORTABLE.md)。只读[本地报告](REPORT.md)无需账号或 OCI 请求。

## 1. 便携版的首次连接

1. 请先确认下载来源和发布者。在「快速开始」执行离线自检。自检不会查看账户或验证权限。
2. 准备本人已获授权的 OCI API 配置。在 [Oracle 的 API 密钥指南](https://docs.oracle.com/en-us/iaas/Content/API/Concepts/apisigningkey.htm)中查看配置预览。把配置保存在 `%USERPROFILE%\.oci\config`，不要带 `.txt`。在 `key_file` 指向本机个人私钥的实际路径，保护文件访问权限。不要把配置、密钥或口令发给项目。
3. 在「快速开始」选「分步设置连接」。使用便携包内置环境，填配置名，例如 `DEFAULT`。按城市或区域代号筛选后点「填入区域」。输入必须与该配置一致。列表只在本机检索，未查询租户。
4. 点击「下一步」，手动填入自己的完整可用域，或点「读取可用域」并确认。选中域再点「填入可用域」。下一步核对两档规格和提醒，最后确认保存，返回概览手动启动。已有完整配置者也可使用「切回完整表单」。
5. 多区域监控请将每个已保存来源添加到看板。直连仅允许该应用目录中按清单验证的内置环境。自定义 Python 仅可用于主窗口的单个来源。

### 查询其他区域

例如选择 `ap-tokyo-1`、`ap-singapore-1` 或 `ap-seoul-1` 时，请先确认已经订阅该区域、配置的 region 完全一致，使用该租户在该区域实测返回的可用域。此版本仅接受固定 SDK 所识别的商业 OC1 区域，以及能与本区域匹配的完整可用域名称，部分旧区域采用 PHX 等缩写。无法匹配、未授权、限流或查询失败都不能记成无货。不要拼接或猜测可用域。

单区域监控可设置两档 Flex，启用提醒后可在本机看到库存变化。多区域看板最多四个来源，逐项查询。它不调用自动创建，也不转发外部通知。「主区域初查」会显示实际主区域及订阅列表。只有受支持的主区域允许进一步复核单次创建。[查阅区域清单](HOME-REGIONS.md)。请遵守 [Oracle 的免费资源条件](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)。

### 源码版和基础版可选的手动安装

在 Windows x64 安装可信的 CPython 3.12 x64。请在自己有写入权限的普通本机目录完整解压，通过可信渠道核对安装包散列。不要修改现有业务程序的环境。

1. 双击所在目录的 `setup-sdk.cmd`。如果标准安装路径未找到解释器，在本目录的 PowerShell 中用可信解释器运行 `py -3.12 -I -B -X utf8 .\setup_sdk.py`。
2. 检查解释器和新目录。**主动输入 INSTALL** 才会开始。直接回车取消。默认需要联网访问 PyPI，将 25 个锁定的二进制依赖装入 `%LOCALAPPDATA%\OCI Capacity Watch\sdk-0.3.0`。不获取 OCI 密钥。文件较多，请等到依赖检查结束。
3. 成功后进入「连接设置 → OCI 直连 → 查找专用环境」。也可手工选择安装了同一组依赖的可信 python.exe。程序只查找当前版本的标准位置，不会扫描整台电脑或主动安装依赖。

```powershell
# 仅检查标准目录的安装标记和版本，不联网或执行其中的解释器
py -3.12 -I -B -X utf8 .\setup_sdk.py --check

# 可选的离线安装。目录内须正好有 25 个与锁文件一致的 wheel
py -3.12 -I -B -X utf8 .\setup_sdk.py --wheelhouse "C:\Offline\OCW-Wheels"
```

安装程序验证锁文件 SHA-256，pip 启用哈希校验且只接受二进制包。需要 OCI SDK 2.195.1。版本检查不能判断解释器是否可信。已有目录不会被覆盖。安装中断后请先检查磁盘空间、依赖来源和组织策略。保留原目录并另选可信环境，或手动将**仅本次新建的未完成 SDK 目录**移到空闲位置后再试。不要移动 v2、once 或上游程序。不要禁用保护措施。详见 [pip 安全安装说明](https://pip.pypa.io/en/stable/topics/secure-installs/)。

## 2. 明确授权范围

- 普通监控仅针对商业区 OC1 调用 [CreateComputeCapacityReport](https://docs.oracle.com/en-us/iaas/tools/oci-cli/latest/oci_cli_docs/cmdref/compute/compute-capacity-report/create.html)。这是一个生成容量报告的 POST 操作。它不是创建实例，也不会保留库存。不能仅用 HTTP 方法判定权限。
- Oracle 将该调用列为资源类型 `compute-capacity-reports` 上的 `COMPUTE_CAPACITY_REPORT_CREATE` 权限。由租户管理员按实际组织策略核对授权范围。程序不修改 IAM。普通监控不要求管理实例、网络、磁盘、审计或账单的权限。参考 [Core Services 权限表](https://docs.oracle.com/en-us/iaas/Content/Identity/Reference/corepolicyreference.htm)。
- 直连在租户根区间查询，原始配置来自个人目录 `%USERPROFILE%\.oci\config` 的指定 profile。报告必须与该租户和可用域一致。[Oracle 容量报告字段](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.ComputeCapacityReport.html)
- 使用按组织政策准备的专用 API 密钥配置。需要 user、tenancy、region、fingerprint 和指向本机文件的绝对 key_file 路径。个人配置及密钥由用户管理，不放在本项目内。当前不支持需要交互的加密私钥、实例主体、会话令牌、内联密钥、自定义端点及代理配置。若个人策略要求其他方式，请使用本地报告。不要为了使用本工具放宽密钥保护。

可选的[一次性自动创建](AUTO.md)有独立的预检、权限要求和授权确认。普通监控不需要此功能的写权限，建议为普通监控保留独立的最小权限配置。已在其他程序使用的配置不能自动授权本工具。

## 3. 可选的连接助手

选择直连后有两个主动操作。每次显示解释器、配置和区域，确认前不会启动 SDK。两个操作只发 GET，不创建资源、不查库存，也不调用 Usage API 查询月度计费用量。选定区域是支持的主区域时，初查会读取 A1 配额中当前已用和剩余的核心与内存。可用域名称包含租户相关信息，分享截图前请遮挡。权限由租户管理员决定，不要为了获取附加结果扩大监控账户权限。

| 操作 | 读取内容 | 后续动作 |
|---|---|---|
| 读取可用域 | 当前商用区域 ListAvailabilityDomains | 选择 → 填入可用域 → 保存。也可直接手填 |
| 主区域初查 | 上述操作，以及 GetTenancy、ListRegionSubscriptions、ListSubscriptions、ListAssignedSubscriptions、两次 GetResourceAvailability | 非主区域、春川及不适用区域不会继续查套餐和配额。无法确认主区域时停在该步骤。订阅读取被拒可独立展示配额，限流与分页错误时停止后续查询 |

同一份结果仅可在当前编辑页使用 5 分钟。更改解释器、配置、区域或数据源会撤下结果。切换账号后请再次核对完整可用域。人工作出的选择只有主动保存才会写入偏好，额外的订阅和配额结果不写入历史。有效期间也可能发生外部变更。

- **主区域**要求同一租户、主区域与区域订阅记录一致，可用域数量、前缀及序号需与同一租户的区域一致。
- **订阅**核对归属、分配、标识、期限与计费标记。接口支持分页时读到末页，无法读取后页会显示未确认。初查通过只表示当前字段符合初步要求，完整预检另检查授权截止时间。
- **A1 配额**来自资源限额接口的 `used` 和 `available`。界面展示剩余值，并在已用量非零时提示。即使高于两档需求，也无法据此判断宿主机库存、免费权益或其他资源费用。
- **失败**不会替你改权限或切换配置。手动取消或超时会停止本次助手进程，先前已发出的只读请求无法撤回。助手无定时重试，限流后请等待。单次检查约 90 秒上限。

相关接口见 Oracle 的 [身份服务](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/identity/client/oci.identity.IdentityClient.html)、[订阅服务](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/tenant_manager_control_plane/client/oci.tenant_manager_control_plane.SubscriptionClient.html)和[资源限额](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/limits/client/oci.limits.LimitsClient.html)。

## 4. 设置与启动

1. 进入「连接设置 → OCI 直连」，核对内置环境或手动安装的 **python.exe**。仅运行确认可信的解释器，不接受他人提供的偏好文件。
2. 填写 profile、与配置一致的区域、从控制台复制的完整可用域名称。包含冒号前的专属前缀。可以不指定故障域，或选一个明确的故障域。不指定不代表分别检查了每个域。
3. 设置两个不同的标准 Flex 规格，填写整数 OCPU 和 GB。输入检查只判断基本格式及本工具的范围，实际可用组合与所在区域以 OCI 返回为准。
4. 点击「保存并返回概览」后，选择「立即检查」或「开始监控」，核对确认框中的路径、profile 和区域后决定是否联网。更改设置或重新启动必须重新确认。开机不会自启。
5. 成功后可在「巡检记录」查看。间隔为请求完成后再等待 60–3600 秒，默认 300 秒。仅监控窗口开启且明确开始时持续检查。直连在请求前记录等待期限。暂停及重开不会消除已记录的等待期限。

## 5. 监控失败处理

每次查询由单独子进程执行，SDK 禁用隐式重试，配置连接 5 秒、读 15 秒。主程序在子进程启动后为本次交互设置约 40 秒上限。受系统调度、启动和清理耗时影响，这不是实时保证。取消时仅停止当前窗口启动的查询，不触碰外部调度器。

- 本版直连在读取前先保存进度。异常、中断或带历史的升级后，首份有效新报告只供观察和提醒。之后仍要另取一份独立的新报告，且通过[所有原有条件](AUTO.md)才会启动额外复查。 详见[读图和升级说明](STABILITY.md)。
- 401、403、配置错误、响应范围不符等会停止直接轮询。先检查账户与设置，再主动重试。
- 429、超时及暂时不可用会按 2 倍增长等待时间。常规上限为 30 分钟或所选间隔中的较大值，服务器要求更长的 Retry-After 时继续等待。接受秒数和标准 GMT 日期，格式不明时暂停监控。
- 只接受实际报告中的两种配置，不回显原始响应或 API 错误文本。SDK 已生成报告不等于可以成功创建。[Oracle 规格容量字段](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.CapacityReportShapeAvailability.html)
- 容量监控不核价。请独立核对账户、主区域及实际用量。参考 [Always Free 官方说明](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)。

离线检查可以验证模型和调用边界。真实授权是否生效、租户是否返回所需字段、Windows 通知能否显示必须在各自环境中另外验证。
