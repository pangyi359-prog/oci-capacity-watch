# 安全与隐私

本项目由社区独立开发。请只使用有权访问的账户和区域。演示、本地文件和普通直连不会创建实例。另行启用[自动创建](docs/AUTO.md)会授予本次会话最多一次真实提交机会，可能产生资源和费用。

## 巡检核对的范围

独立 `--inspect` 入口只读指定状态和日志，不持久化内容，不进入 SDK、监控会话、锁、提醒或一次性创建流程。请使用本人信任的普通本机目录，并保护路径和截图。命令行、快捷方式和系统文件选择器可能留下本地路径。文件配对和读取前后的校验不能证明云端库存、实际扣款、上游身份或日志没有被事先修改。详见[巡检核对](docs/INSPECT.md)。

## Code signing policy

The [repository owner](https://github.com/pangyi359-prog) maintains the project. Only a maintainer trusted by the owner may authorize a signing request. A reviewer who did not implement the change must verify the source and the exact package. The maintainer must record the actual human roles, approved build origin, signer identity, timestamp and final artifact digest for each release. Automated checks alone cannot grant approval. No signing service or certificate is claimed for unsigned evaluation builds.

**Privacy.** The offline demo, file inspector and package self-check need no account or network. Direct monitoring requires a user-selected OCI profile and sends requests to Oracle. Outbound alerts require separate opt-in and use the selected destination. Optional SDK setup can retrieve packages from the configured package source. Review [direct access](docs/CONNECT.md), [alerts](docs/FORWARDING.md) and [single-launch limits](docs/AUTO.md) before enabling those features. Never send credentials, raw reports or account identifiers to a project discussion or signing provider.

发布者须核对本人授权的提交、受信构建来源、发布者签名和时间戳，并在发布记录里列明实际人员和最终摘要。仅签署本项目维护的程序。第三方运行环境按各自许可证和来源单独核验。请勿向签名服务发送云端配置、凭据和个人日志。

## 信任边界

- 默认演示不联网。读取本地报告时只访问选定的本机文件，不执行文件内容，不修改上游任务或数据库。文件模式不验证报告提供者身份，不能用于不可信数据源。
- 完整便携版由主程序内嵌的摘要绑定运行时文件目录，核对文件集合与 SHA-256，运行子进程前对组件保持只读句柄。请先验证发布者签名和独立公布的压缩包摘要，解压到仅本人可写的本机目录。校验依赖可信主程序和操作系统，本机恶意管理员超出保护范围。
- 也可为单一监控连接指定受信 Python。自动创建仅使用本版内置环境。选择路径等价于允许执行该本地程序。每次启动都要重新确认联网。不得导入未经审核的本机偏好文件。
- 可选的 SDK 安装仅由用户运行，默认使用 PyPI，可用离线 wheel 目录。安装标记只说明曾完成版本检查。解释器及其依赖仍在本机信任范围内。
- 连接助手独立确认，只读选定范围。检查失败请不要反复提交。账户字段不会写入监控历史，用户主动保存的可用域与配置档名称除外。诊断信息不能用作授权或核价材料。
- 直连把配置档名、区域和规格交给本机子进程，密钥由 SDK 在该进程使用。程序不要求粘贴凭据，也不把密钥写入项目。依赖、解释器、操作系统和当前用户本机可信是前提。请勿在不受信任的环境授权运行。
- 偏好中包含本机报告路径、解释器路径、配置档名和可用域。历史包含时间、状态和请求摘要等。它们位于当前用户应用数据目录，未加密。校验和用于检出意外损坏。不要分享此目录。系统通知可能在锁屏显示区域与规格，敏感场景可关闭。
- 多区域看板将选定路径、区域、可用域和配置名称等保存在同一个人的应用数据目录。最多四个来源，需核对清单后启动，不恢复授权。当前主来源沿用该来源的提醒和等待间隔。看板不会提交实例或向外部转发。
- [可选转发](docs/FORWARDING.md)只向用户明确指定的目标发送有限的库存摘要。默认关闭。收件目标和专用口令仅在当前进程及短期子进程使用。内存、系统诊断和对端服务仍需用户信任。不提供凭据绝对擦除保证。误发、泄露或怀疑泄露时，请停用并在服务端立即撤销相应口令。
- 正式版要求在同一最终 ZIP 上核对发布者身份、有效签名、可信时间戳、完整清单、全新 Windows 验收和独立安全审查。旧版预发行条件不适用于 v0.8.0。不要绕过系统拦截或发布未签名评审包。
- 维护者离线构建，独立复核人核对提交和制品，获授权的发布者使用独立托管的签名密钥。测试签名和 ZIP 哈希不能证明发布者身份。Windows 代码签名、独立核价单、OCI API 身份分别验证不同事项。见[签名与验收政策](docs/RELEASE-CHECKLIST.md)。
- 状态诊断的导出文本只包含程序版本、生成时间、状态枚举和聚合计数。由用户手动保存，不会自动上传。请预览后再决定是否分享。配额试算不读取账户或授予权限。

## 本机历史和恢复

每个直连来源保留滚动统计、等待时间与读取中断标记。新格式的紧凑行只包含时间、周期及分类。明细、设置、提交凭证与上游日志分别受本机账户保护，均不建议对外分享。首次使用新版直连会升级该来源的历史。旧客户端不能继续写入。请保留原件。校验和不能对抗本机整体回滚、管理员改写或并发使用其他机器。具体见[恢复说明](docs/STABILITY.md)。

## 提交边界

- 默认关闭。没有自动启用的命令行参数、配置开关、常驻服务或定时任务。请勿将普通监控账户改为全权管理员。创建需要另行核准的最小权限及完整的租户清单可见性。
- 仅单一来源直连能触发。租户主区域、已订阅列表、SDK、[本版区域表](docs/HOME-REGIONS.md)、计划、可用域及区域资源必须吻合。核价单须为本版 v2。已有提交记录不会因换区或换版本而重置。
- 通过第二个可信渠道确认核价人及其公钥指纹。核价单含真实资源标识与 SSH 公钥，请在仓库外保管。独立签名密钥仅由复核人在受信的离线环境保存，不可与 OCI API 或登录密钥混用。软件无法证明操作者和签发者确为不同人员。
- 仅在一个可信 Windows 用户配置和一个本机数据目录中提供一次提交保护。系统时钟、磁盘写入、凭据与 OCI 回应均在信任边界内。恶意本地管理员、多设备并发操作、系统快照还原、计量延迟和云端竞态不在本地锁的保证范围内。禁止跨机器复制核价单并重复运行。
- 签名验证、额度和用量检查不能取代 Oracle 的计费裁定。免费资格变化、超额网络流量和其他用户操作都可能造成费用。不能确认不收费时请保持关闭。
- 发生意外时先暂停并保存 once 目录。使用授权控制台核对实例、卷、网络、工作请求、审计和用量。不要为消除不确定状态重复下单。需要时按组织流程停用相关授权。程序不会自动清理资源。

## 反馈

发现敏感问题时，请先使用维护者批准的私密渠道。正式仓库开放前，使用项目所有者已有的私密沟通方式。公开问题只使用合成输入。不要提交私钥、口令、令牌、真实配置、账户标识、控制台截图、完整日志、原始云响应、个人路径或任何未经授权的数据。

提供应用版本、Windows 版本、数据源类型、预期与实际行为，以及使用虚构字段的最小示例。维护者应验证影响、保留失败证据、完成修复和独立复核后再考虑发布。
