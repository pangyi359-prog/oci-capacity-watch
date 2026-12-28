# OCI Capacity Watch 0.6.0-beta.1

[第一次使用](QUICKSTART.md) · [主区域清单](HOME-REGIONS.md) · [核价与授权](AUTO.md) · [核验清单](RELEASE-CHECKLIST.md)

**Windows x64 未签名预发行。** 未在全新 Windows 环境、真实租户或实际账单上验收。先核对附件 SHA-256，在信任来源且系统允许时试用。被系统拦截请停止，不要降低防护。

## 在自己的主区域等待 A1

1. 将 **windows-x64-portable** ZIP 完整解压到新的本机文件夹，打开 `CapacityWatch.exe`。点击「快速开始 → 离线自检」。[运行条件](PORTABLE.md)包括 .NET Framework 4.8 和 Visual C++ v14 x64。
2. 在「连接设置」选择内置环境和本人授权的 OCI 配置，填入匹配区域。点「主区域初查」确认真实主区域、订阅与可用域。非主区域可以监控，春川和未核实区域不开放自动创建。当前 43 个区域可进入进一步核验，实际资格取决于租户和 Oracle。
3. 只需提醒时直接保存并监控。「多区域看板」仍可比较四个来源。看板、离线演示、本机报告、手动查询都不能触发创建。
4. 自动创建默认关闭。必须有独立签发的 v2 零费用核价单、核价人指纹、云端预检与本人本次授权。只有核实两档全部费用为零、未升级且不能超额付费、不依赖试用金时才考虑启用。无法证明则请继续只监控。
5. 第一选择是 A1 1 核 6 GB，明确缺货才用 1 核 2 GB。程序复查费用、可见区间、所有可用域的卷和新的容量报告。只提交一次。提交后结果不明也不重试，请在控制台人工核对。

## 升级与回退

- 保留旧程序与本机记录，切勿覆盖原目录。只有当前 Windows 用户的 Capacity Watch 需要在切换版本前暂停。无需停用提供只读文件的其他监控程序。
- 从旧版本升级时，保留 `v2` 偏好与历史，以及同级的 `once` 目录。不要通过换区、回滚或删除记录重试。旧版核价单不能用于本版。重新选择内置环境、核对区域、可用域和设置。重开不会恢复创建授权。
- 如需回退，先停止新版并核清未决请求，再从旧版目录使用此前核实的程序。不要将新版签单交给旧程序。禁止多个设备、Windows 用户或其他创建器同时操作同一租户。
- 软件只能检查当前字段和独立复核声明，无法验证截图真伪或保证未来账单。免费额度、库存、权限和计量都有变化或延迟的可能。

## English

**Unsigned Windows x64 preview. No clean Windows, live OCI or billing validation.** Get the full portable ZIP, check its SHA-256, extract to a new local folder and open `CapacityWatch.exe`. Respect Windows and organizational restrictions. The bundled SDK needs Microsoft Visual C++ v14 x64.

Use **Connection → OCI → Check home**. This preview considers 43 commercial regions for home-region review. Chuncheon and unverified regions are excluded. Availability in another region never moves your order. Monitoring and the four-source board require no launch approval.

One-shot launch starts off. Both A1 sizes require independently signed v2 zero-cost evidence, a separately verified issuer fingerprint, complete preflight and explicit consent for the current window. A fresh report must confirm 1 OCPU / 6 GB or, only after explicit primary shortage, 1 OCPU / 2 GB. No automatic replay follows an uncertain submission. A successful estimate cannot guarantee a future invoice. Leave it off when in doubt.

Keep existing history and the shared one-shot record across versions and regions. Do not run multiple launchers. Previous approvals are invalid. Publisher signing, a trusted timestamp and clean Windows validation remain requirements for a stable release.
