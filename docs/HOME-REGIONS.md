# 主区域资格与区域清单 · Home regions

**查到库存、账户有配额、可按零费用创建，是三件事。** 在「连接设置」选择 OCI 直连，使用与本机配置相同的区域，点击「主区域初查」。程序显示该租户的主区域和已订阅区域，不会替你换区或下单。只想接收提醒时不需要核价单。

例子：东京为主区域，另订阅了新加坡。两个区域都可分别监控。即使新加坡先有货，也不会自动在那里创建。东京也需完成[两档独立核价及本次授权](AUTO.md)。已有其他创建程序在运行时，请只用本地报告或只读监控。

## 核对的依据

- [Oracle Always Free](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) 要求免费计算与卷位于租户主区域。A1 在韩国北部春川有明确例外。按本版核对时的规则，A1 的总额度为每月 1,500 OCPU 小时、9,000 GB 小时，启动卷与块卷合计 200 GB。规则和资格可能变化，以账户当前条款为准。
- 以每月 31 天举例，一台 1 核 6 GB 持续运行 744 小时会用掉 744 OCPU 小时、4,464 GB 小时。2 GB 对应 1,488 GB 小时。另有 50 GB 平衡启动卷。这个算例只说明量级。必须另查共享用量、镜像、性能、网络、流量、地址和其他费用。
- [Oracle 区域表](https://docs.oracle.com/en-us/iaas/Content/General/Concepts/regions.htm)与内置 OCI SDK 2.195.1 的 OC1 对照表共同限定本版范围。44 个区域里 43 个可进入候选检查，春川仅监控。每个候选仍须通过租户身份、唯一主区域、完整可用域、库存和费用复核。清单内的地区也可能没有 A1 或查询权限。
- 必须使用本租户实际返回的完整可用域名称。部分早期开区的名称使用 PHX 或 US-ASHBURN。代码同时核对返回值、主区域短码及可用域数量。跨区域的资源不能混用。表中 AD 为可用域数量，与故障域 FD 无关。
- [Oracle 费用报告可能延迟](https://docs.oracle.com/en-us/iaas/Content/Billing/Concepts/usagereportsoverview.htm)。本程序需要账户不能超额付费的独立证据。只看到 FREE_TRIAL、费用暂为零、还有试用金或策略签名通过，都不足以得出未来零账单结论。

## How to use this table

Choose **Connection → OCI → Check home** with a matching profile. A subscription allows a region to be considered for monitoring. Only the verified home region can proceed to a signed cost review. The app never moves an order to another region. A candidate row is a local validation rule, not a claim about an account, supported shapes or live stock. Always use the AD returned for your tenancy.

The review must cover both A1 sizes, an existing network, the eligible image, 50 GB boot storage at 10 VPUs/GB, address and traffic costs, usage, account restrictions and unresolved attempts. Check the [Oracle rules](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) again before issuing any approval. If any cost is uncertain, leave provisioning off. This preview has no live-cloud billing validation.

| 区域标识 / Region | 短码 / Key | AD | 本版路径 / Path |
|---|---|---:|---|
| `af-casablanca-1` | LEJ | 1 | 候选 / Check first |
| `af-johannesburg-1` | JNB | 1 | 候选 / Check first |
| `ap-batam-1` | HSG | 1 | 候选 / Check first |
| `ap-chuncheon-1` | YNY | 1 | **仅监控 / Monitor only** |
| `ap-hyderabad-1` | HYD | 1 | 候选 / Check first |
| `ap-kulai-2` | JBP | 1 | 候选 / Check first |
| `ap-melbourne-1` | MEL | 1 | 候选 / Check first |
| `ap-mumbai-1` | BOM | 1 | 候选 / Check first |
| `ap-osaka-1` | KIX | 1 | 候选 / Check first |
| `ap-seoul-1` | ICN | 1 | 候选 / Check first |
| `ap-singapore-1` | SIN | 1 | 候选 / Check first |
| `ap-singapore-2` | XSP | 1 | 候选 / Check first |
| `ap-sydney-1` | SYD | 1 | 候选 / Check first |
| `ap-tokyo-1` | NRT | 1 | 候选 / Check first |
| `ca-montreal-1` | YUL | 1 | 候选 / Check first |
| `ca-toronto-1` | YYZ | 1 | 候选 / Check first |
| `eu-amsterdam-1` | AMS | 1 | 候选 / Check first |
| `eu-frankfurt-1` | FRA | 3 | 候选 / Check first |
| `eu-madrid-1` | MAD | 1 | 候选 / Check first |
| `eu-madrid-3` | ORF | 1 | 候选 / Check first |
| `eu-marseille-1` | MRS | 1 | 候选 / Check first |
| `eu-milan-1` | LIN | 1 | 候选 / Check first |
| `eu-paris-1` | CDG | 1 | 候选 / Check first |
| `eu-stockholm-1` | ARN | 1 | 候选 / Check first |
| `eu-turin-1` | NRQ | 1 | 候选 / Check first |
| `eu-zurich-1` | ZRH | 1 | 候选 / Check first |
| `il-jerusalem-1` | MTZ | 1 | 候选 / Check first |
| `me-abudhabi-1` | AUH | 1 | 候选 / Check first |
| `me-dubai-1` | DXB | 1 | 候选 / Check first |
| `me-jeddah-1` | JED | 1 | 候选 / Check first |
| `me-riyadh-1` | RUH | 1 | 候选 / Check first |
| `mx-monterrey-1` | MTY | 1 | 候选 / Check first |
| `mx-queretaro-1` | QRO | 1 | 候选 / Check first |
| `sa-bogota-1` | BOG | 1 | 候选 / Check first |
| `sa-santiago-1` | SCL | 1 | 候选 / Check first |
| `sa-saopaulo-1` | GRU | 1 | 候选 / Check first |
| `sa-valparaiso-1` | VAP | 1 | 候选 / Check first |
| `sa-vinhedo-1` | VCP | 1 | 候选 / Check first |
| `uk-cardiff-1` | CWL | 1 | 候选 / Check first |
| `uk-london-1` | LHR | 3 | 候选 / Check first |
| `us-ashburn-1` | IAD | 3 | 候选 / Check first |
| `us-chicago-1` | ORD | 3 | 候选 / Check first |
| `us-phoenix-1` | PHX | 3 | 候选 / Check first |
| `us-sanjose-1` | SJC | 1 | 候选 / Check first |

[原始对照表 / Catalog](../bridge/home_regions.tsv) · [连接说明](CONNECT.md) · [升级注意事项](RELEASE.md)
