# 自动创建一台大阪 A1

**默认关闭。** 只看库存或收提醒请保持关闭。第一次使用可直接打开「自动创建 → 离线演练」。演练只在本机计算四种结果，不加载 OCI 配置、不发网络请求、不写提交记录。

## 先判断是否适用

| 必要条件 | 无法确认时 |
|---|---|
| 仅一个受信的 Windows 用户、一个设备、一份数据，整个租户没有其他创建者或未决请求 | 暂停在监控模式 |
| 主区域为大阪，目标位于租户根区间，有完整资源可见性 | 不申请全权管理权限来换取通过 |
| 未升级 Free Tier，明确不能产生付费超额，两个方案逐项核价为零，无需试用金 | 保持关闭。看到“免费”图标、尚有余额或容量都不充分 |
| 核价由独立复核人完成，签发密钥和公钥指纹来自可信渠道 | 不自签代替核对，不使用网上提供的核价单和指纹 |
| 该账户的订阅、限额与计量 API 可以返回本版支持的全部字段 | 保留只读监控，不把接口缺失解释成符合条件 |

当前没有在真实租户验证创建或账单。不要在必须得到绝对零费用保证、又无法取得这种证明的账户上启用。计量延迟、账户升级、网络流量、其他操作者和事后配置变化都可能改变费用。Oracle 的容量报告不保留资源，估价也不会覆盖所有情形。请核对 [Always Free 说明](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)、[账户升级状态](https://docs.oracle.com/en-us/iaas/Content/Billing/Tasks/changingpaymentmethod.htm)和[估价工具范围](https://docs.oracle.com/en-us/iaas/Content/Billing/Tasks/signingup_topic-Estimating_Costs.htm)。

## 选择和停止规则

| 第一份完整直连报告 | 新一轮资格检查和第二份独立容量报告 | 行为 |
|---|---|---|
| 1 核 6 GB 有货，另一档结果也明确 | 仍优先 6 GB | 提交一次 6 GB 请求 |
| 6 GB 明确缺货，1 核 2 GB 有货 | 仍只有 2 GB 有货 | 提交一次 2 GB 请求 |
| 两档都无货，首选未知、规格不支持、重复报告或过期 | 不触发提交 | 等下一轮有效检查或按错误提示停止 |
| 已有候选规格 | 库存消失或目标改变 | 不提交，等下一轮 |
| 已有候选规格 | 资格、签名、时钟、清单或复查异常 | 不提交，撤销授权，核对原因 |
| 已写入本机提交记录 | 请求已受理、超时、取消、回执缺失或出错 | 停止创建，不自动重试，不自动改用另一规格 |

只有本次授权生效后、监控开启时，新写入历史的完整直连报告才能触发。报告生成距当前最多 60 秒，复查报告使用不同的请求标识，准备提交时距生成最多 45 秒。监控状态下点击立即检查也可能触发。关闭提醒不会关闭已授权的创建。要停用请点「停用自动创建」或「暂停监控」。

## 1. 明确将要创建的资源

在仓库和分发目录外建立仅本人和复核人可访问的私有文件夹。将 [plan.example.json](../examples/plan.example.json) 复制到其中并命名为 plan.json。保留字段及类型，不要在示例原件内填真实数据。

| 字段 | 值 |
|---|---|
| profile、region、domain、fd | 与直连配置完全相同。固定 ap-osaka-1。可用域填含租户前缀的完整名称。fd 留空表示不指定，或填写 FAULT-DOMAIN-1 至 3 之一 |
| tenancy、user | 预期的根区间及专用 IAM 用户 OCID。不能填登录口令或 API 密钥 |
| image | 经核实免授权费、支持两档资源的 Oracle Linux 或 Canonical Ubuntu 平台 AArch64 镜像 OCID。排除市场、付费、合作伙伴和自定义镜像 |
| subnet、nsg | 已有根区间子网 OCID。可使用同一 VCN 的一个现有 NSG，或将 nsg 留作空字符串。预先检查路由与访问控制 |
| public_ip | 默认 false，只能通过已有的合规私网通道访问。改为 true 会请求临时公网 IPv4，必须重新核对费用、子网条件和暴露范围 |
| name、ssh_public_key | 实例名以英文字母开头，最多 40 个英文字母、数字或连字符。只填无注释的 OpenSSH Ed25519 **公钥**。私钥绝不能填入计划 |

创建请求固定为一台 VM.Standard.A1.Flex、1 OCPU、6 GB 或 2 GB 内存、一块 50 GB 平衡引导卷（10 VPU/GB）和主网卡。使用现有网络，不新建或修改 VCN、路由、NSG、安全列表，不开放端口。禁止自定义启动脚本，禁用旧版实例元数据端点。[不使用默认容量预留](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.LaunchInstanceDetails.html)。请求带 ocw-order 标签供后续核对。本程序不启动 SSH、不保证登录可达，也不会自动回收资源。

## 2. 复核费用与历史

授权的独立复核人应逐份核实四份不同的原始材料，包含对应租户、范围、生成时间和具体方案。签发人判断语义并妥善保留原文。工具检查文件类型、大小、摘要、签名和有效期，无法判断截图真伪，不能代替人工核对。

| 参数 | 所需材料 |
|---|---|
| account | 当前套餐、订阅归属、主区域、当月已用和剩余额度、不可超额付费依据 |
| primary | 精确 1 核 6 GB 的零费用依据，涵盖计算、镜像、引导卷容量和性能、备份、网络、流量、公网地址等，无抵扣 |
| fallback | 精确 1 核 2 GB 的同项依据，不能以 6 GB 方案代替 |
| history | 以完整可见范围核对历史创建意图、工作请求、审计、实例、网卡和卷。确认没有未决请求和并发创建者。404、过期记录或空清单单独均不充分 |

核价人使用自己的独立设备和[可信 Python 环境](CONNECT.md)。下面的命令从解压目录运行，示例私有目录必须预先准备。init 只做一次，密钥口令在终端隐式输入。不要使用 OCI 密钥。离线使用前先核对工具来源和校验清单。

```powershell
$python = Join-Path $env:LOCALAPPDATA 'OCI Capacity Watch\sdk-0.2.0\Scripts\python.exe'
$private = Join-Path $env:USERPROFILE 'PrivateReview'
& $python -I -B -X utf8 .\bridge\review.py init "$private\reviewer.ocwkey"
```

人工核对完成后，使用四份独立 PDF、PNG 或 JPEG 文件，每份不超过 16 MiB。本例签发 4 小时。按提示逐条确认，任何一项有疑问都应退出。

```powershell
& $python -I -B -X utf8 .\bridge\review.py sign `
  --key "$private\reviewer.ocwkey" --plan "$private\plan.json" `
  --account "$private\account.pdf" --primary "$private\primary.pdf" `
  --fallback "$private\fallback.pdf" --history "$private\history.pdf" `
  --output "$private\order.ocw" --hours 4
```

核价单使用独立的 Ed25519 签名，绑定计划、两档固定策略、四份材料的 SHA-256、随机订单 ID、复核及到期时间。有效期最多 24 小时且不跨 UTC 月界。只向获授权的操作者提供 .ocw，公钥指纹经另一条可信渠道核对。不要把签发私钥、口令、真实证据、核价单或计划提交到仓库。核价单不能远程撤销，签发者与操作者的组织独立性必须另行保证。

## 3. 仅在当前窗口授权

1. 在「连接设置」保存大阪 OCI 直连和规定的两档 A1。暂停普通监控。保存设置和普通查询不会开通创建。
2. 进入「自动创建」，选择 .ocw 并输入经独立渠道核对的 64 个十六进制字符的指纹。点击「核对凭据与云端」，确认查询范围。这一步只做预检。
3. 核对显示的租户、子网、镜像、安全组和 SSH 公钥摘要及地址计划。最后确认框的计划 SHA-256 应与签发时的计划摘要完全一致。勾选本次授权，点击「本次启用」，确认可能产生的真实资源。默认选择拒绝。已核准的授权生效后不再逐次弹窗，有货时程序会按上述规则尝试一次。
4. 监控期间保持窗口打开。会话授权仅存内存，关窗、停用、暂停监控或核价失效后不能自行恢复。已发出的操作无法靠关闭窗口撤回。

## 4. 当前支持边界

- 普通容量报告、额外的预检读取、实例创建是三组不同权限。预检会读租户、主区域、可用域、区间、镜像、规格、网络、配额、月用量、订阅、实例、卷和工作请求。用量查询和报告生成使用 POST。只有最终提交会调用 LaunchInstance。具体权限由管理员按组织政策核定，参考 [OCI Core 权限表](https://docs.oracle.com/en-us/iaas/Content/Identity/Reference/corepolicyreference.htm) 和 [ComputeClient 文档](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/client/oci.core.ComputeClient.html)。
- 本版采取严格的兼容范围。要求大阪为主区域、仅一个对应可用域、根区间现有网络与指定平台镜像、足够的 A1 区域限额、已用核心和内存为零、当月所识别的 A1 计量无用量。可见区间内存在非终态实例或云盘、仍可见创建类工作请求、未知工作状态或分页不完整都会阻止操作。该检查不能代替全租户独立核对。
- 订阅仅接受支持的 Classic V1 结构。要求唯一自有及分配记录均属于本租户、服务 CLOUDCM、状态 ACTIVE、Classic 标识为真、同一订阅与起止时间，且自有记录的 payment_model 为 FREE_TRIAL。**该组合只是一项本地准入条件，无法据此认定账单为零。** 不接受仅靠试用金抵扣。V2、升级账户、试用到期后仍享免费权益但缺乏完整字段的账户均可能无法启用。即使用户确有免费资格，也不会降级跳过。尚未确认真实租户能满足该组合。[Oracle Classic 订阅模型](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/tenant_manager_control_plane/models/oci.tenant_manager_control_plane.models.ClassicSubscriptionSummary.html)
- 云端清单和计量可能滞后，其他设备可能在检查后操作。不能确认历史、资金或并发边界时应拒绝启用，不要通过更改系统时间或删文件绕开提示。

## 5. 已提交或结果不明

在首个可能发送的动作前，程序独占写入并刷盘 `%LOCALAPPDATA%\OCI Capacity Watch\once\intent.json`。该文件先标记结果未定。只允许一次指定地址的创建请求，禁用自动重试及重定向。两次进程间确认分别发生在占用名额前与准备发出 HTTP 请求时。受理回执须有独立的可见 ASCII 请求编号，不允许空白、控制字符、合并值、超过 300 个字符或沿用任一报告的编号。实例归属、镜像、规格、订单以及正在创建、启动或运行的状态必须匹配。合格的回执另写 receipt.json。记录含订单、时间和摘要，不含 SSH 私钥、API 私钥或明文令牌。

**已受理不等于已运行。** 任何保留记录，包括空文件、异常退出和未确认回执，都会使同一 Windows 用户后续创建停用。程序不会自动清理锁。不可删除记录后重试。系统盘回滚、删除记录、其他机器和其他系统用户不在此本地保护范围内。

暂停监控并保存记录。在授权的 OCI 控制台核对区域、时间、区间、实例名、标签 ocw-order 与工作请求，继续检查实例状态、附属资源、审计和实际账单。缺少回执时不要换一个配置继续尝试。需要帮助时仅私下提供脱敏材料。
