# OCI Capacity Watch 0.8.0

**版本说明。** 是否可下载请以[原仓库正式发布记录](https://github.com/pangyi359-prog/oci-capacity-watch/releases)为准。若只有旧版或评审包，请等待。正式版需有签名、时间戳、全新 Windows 验收和最终独立审查。离线验证不涵盖云端容量或账单。

## 本轮更新

现在手动核对和跟随核对都检查本窗口上次成功读取的日志前缀。即使状态文件和日志一致退回旧版本，也会停止显示旧结果。正常追加可继续读取。合法轮转后请先核对档案再打开新窗口。

终版增加可选的「跟随日志更新」。需要阅读持续写入的本机日志时，在「巡检记录」选这个入口，也可以用 `--inspect-live` 指定两份文件。手动入口继续按 F5 读取。新入口可暂停，能识别同窗历史缩短、替换、写入中断和读取超时造成的过期。文件指纹仅留在内存中，不包含账号授权。详见[跟随与恢复](INSPECT.md)。

Windows 构建和测试入口在编译失败时返回非零结果。维护者还应核对日志与当前版本，避免误用旧的二进制文件。

打开「核对上游日志」，直接看三个问题。本轮读取是否完整？两档费用凭据是否齐全？是否还有早期请求或资源要核对？新增清单读取过程的交叉检查，标出重试、分页中断以及整轮超时。记录不一致时停止合并。旧格式不需要迁移。上游控制、直接连接、通知、费用计算和创建路径都未变更。本地查看器没有权限代替用户核价或核实历史终态。

核对上游日志时，如果容量能读到，但资源清单或用量查询失败，概览会给出单独提示。打开 24 小时、7 天或 30 天窗口可看各自的失败次数及最近一次重叠。早期请求暂时读不到时仍会提示核对。历史核对只读指定文件，无需额外云连接。

## 本版可以试什么

1. 核对上游日志时切换 24 小时、7 天或 30 天。可看两档库存、最近出现时间、时间段、连续异常、恢复与长间隔。先核对实际留存范围。参看[读图说明](STABILITY.md)。
2. 直连在「状态诊断」显示按来源保存的三档统计和恢复条件。离线自检也可在这里运行。本机打包环境能正常读取，不代表云端授权或价格已确认。
3. 遇到限流时遵从服务器的等待秒数或标准 GMT 日期。主动取消、读取中断和异常后，首份有效新报告只供观察与提醒。切换来源或重启不清除已保存的等待期限。
4. 直连、独立复查和最终回执统一按请求主编号核对。仅大小写或路径后缀不同不能证明取得独立证据。提交结果不确定时保留名额占用，禁止自动重放。
5. 保留分步设置、区域搜索、诊断、用量试算、离线演练和主区域初查。外部提醒和自动创建默认关闭。

[离线图解](LOCAL-GUIDE.html) · [核对已有程序](INSPECT.md) · [首次连接](CONNECT.md) · [容量、核价和创建](AUTO.md)

## 保持不变的限制

- 手动开通云端读取。检查费用与历史请求、独立核价、本人确认和二次库存复查仍全部适用。演示、区域看板、本地文件、试算和诊断永远不授予创建权限。
- [Oracle 公共参考](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) 的额度只供用量比较。其他用量、流量、备份、卷性能、地址和账单时滞需要单独核实。本软件无法承诺未来费用。
- 所有截图使用模拟资料。无需账户可查看本地图解和演示。真实云操作、实际渠道投递、全新 Windows 验收均未因本地检查通过而获得确认。

## 升级与回退

保留旧程序和本机记录。不要覆盖原目录，也不要停止提供报告的其他程序。主看板继续使用同一 Windows 用户的 `v2` 偏好、历史和单窗口锁，另有共享的 `once` 记录。旧版选择过的解释器可能需重新选中当前程序包的内置环境。不会因重启恢复创建授权。

**首次直连该来源时，历史会升级到格式 2。** 旧明细仍能在新版看到，新增滚动统计从此次升级开始。0.7 会拒绝读写升级后的历史。需兼容旧版时使用独立日志查看器。不要以旧历史覆盖新历史，保留所有提交记录。

切换版本前关闭本软件的主窗口，核清未决请求和上游状态。请勿使用换区、回滚或删除记录来重试。不要让其他设备、用户或程序对同一租户并发创建。完整便携包和源码为两种独立交付。手动卸载仅需关闭本软件并移除解压目录，不会回收资源或撤销已发送的请求。

## Code signing policy

See [signing roles and privacy](../SECURITY.md#code-signing-policy). Check the release record for the actual signer, timestamp, signed package digest, clean Windows validation and independent review before use. An unsigned review build is ineligible.

## English

Both manual refresh and live mode check the original log prefix. They withhold results on paired rollback or rewritten history within a window. Verify rotations before opening a new window.

Windows x64 edition. Review the last 24 hours, 7 days and 30 days. A separate direct timeline shows completed reads, failures and long gaps. Recovery after a disrupted read starts with observation only. Direct checks and the final recheck compare root request identifiers. Version 0.7 will refuse the upgraded per-source history. Keep all records. The standalone inspector does not upgrade history.

Open [the offline guide](LOCAL-GUIDE.html#en). Use a new folder. Keep v2 and once records. Never run a second creator against the same tenancy. Use only a signed stable package with independent review and clean Windows evidence. Stop if unavailable.
