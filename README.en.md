# OCI Capacity Watch

[中文说明](README.md) · [中文上手指南](docs/QUICKSTART.md) · [Release notes](docs/RELEASE.md) · [Public builds and Code signing policy](.github/ci/BUILD.md)

A small, independent Windows desktop app for comparing two OCI Flex configurations, watching availability over time and getting local alerts. Windows x64, .NET Framework 4.8, Simplified Chinese interface. MIT license. No affiliation with Oracle.

![The dashboard with synthetic demo capacity](docs/overview.png)

**Demo data is synthetic.** An availability report is a point-in-time observation. It cannot reserve a host, prove a zero bill or guarantee a successful launch. Automatic provisioning starts **off**. Keep it off unless you have reviewed and accepted all operational and billing conditions.

## Get started

1. Verify the source and SHA-256 digest of the package, extract the entire directory and open **CapacityWatch.exe**. If using a source checkout, build first. The application does not register a system service or a scheduled task.
2. The first session opens in **离线演示** (offline demo). Try switching **模拟场景** from no stock to preferred availability. The demo shows an in-app preview without sending Windows notifications.
3. Use **连接设置** (connection settings) to choose a source. **本地报告** watches one compatible local JSON file. It uses no OCI credentials and cannot place an order. A separate producer must keep the file fresh. [Format and example](docs/REPORT.md).
4. Select **保存并返回概览** to save. **立即检查** runs one check. **开始监控** starts polling while this window is open. **暂停监控** pauses the session. Opening the app does not reconnect to OCI. The optional `--report "C:\Reports\status.json"` argument starts local observation only.

## Compare an existing status file with its run log

```powershell
.\CapacityWatch.exe --inspect "C:\Reports\status.json" "C:\Reports\checks.jsonl"
```

View retained polls, usable reports, selectable capacity, and the last recorded number of launch attempts separately. The fourth number cannot establish delivery or successful provisioning. The chart covers the preceding 24 hours. Press F5 to take another snapshot or Esc to cancel. This independent view needs neither an SDK nor access to the regular dashboard's settings, notification handler or order state. It can run alongside the dashboard. Use absolute paths on a trusted local drive.

The [input guide](docs/INSPECT.md) includes a synthetic pair with five polls, four usable reports, two shortages, two selectable observations, one throttle and no recorded attempts. Old files display as stale. The chart screenshot uses a separate synthetic day.

## Direct monitoring is optional

Use a trusted Windows x64 CPython 3.12 installation and a dedicated local API-key profile in `%USERPROFILE%\.oci\config`. Never paste a key, passphrase or token in the UI. Do not repurpose a production Python installation. See the [connection guide](docs/CONNECT.md).

- Run **setup-sdk.cmd** yourself. Confirm the path before typing `INSTALL`. It installs 25 pinned binary dependencies into a new per-user virtual environment. By default pip uses PyPI. For a preverified local set, run `py -3.12 -I -B -X utf8 setup_sdk.py --wheelhouse "C:\Offline\OCW-Wheels"`. An existing environment is never overwritten.
- Choose **OCI 直连**, then **查找专用环境**. Check the interpreter, profile and region. Enter an availability domain manually or confirm **读取可用域** to list domains, then select **填入可用域** to fill the form. Only explicit save persists your preference.
- **大阪条件初查** is a separate optional read of home region, subscription and A1 limits, including currently used and available cores and memory. Incomplete data is not interpreted as a zero balance. The helper never reads inventory, submits an order or grants permission. It does not query the Usage API for monthly metering, verify billing or check pending requests.
- Direct monitoring requests a [compute capacity report](https://docs.oracle.com/en-us/iaas/tools/python/latest/api/core/models/oci.core.models.ComputeCapacityReport.html) after your separate confirmation. The default interval is 300 seconds. Unknown, stale, throttled and partial results do not mean out of stock. Only an explicit lack of preferred capacity allows the second choice. A new eligible choice can trigger a local alert. Windows decides whether to show it.

![Optional Osaka read checks, using fictitious data](docs/guide.png)

## Optional one-shot creation

Only a separately authorized, foreground Osaka A1 session can submit one instance request. The fixed order is 1 OCPU / 6 GB, then 1 OCPU / 2 GB if 6 GB is explicitly unavailable. No fallback to a different shape. This path requires a separately signed plan, independent price and history review, additional live checks, current-session approval and a fresh capacity recheck. A submitted or uncertain request locks further automatic attempts on that local user profile. Preserve the `once` directory. Never start a second creator, reset the lock or restore an old copy to try again.

This feature can create real, potentially billable resources. Signatures and usage checks cannot guarantee a future zero bill. Some active subscriptions, including accounts with older trial dates, may not satisfy the strict checks. **If anything is unclear, use monitoring only.** Read the full [Chinese provisioning guide](docs/AUTO.md) and [Oracle Free Tier conditions](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) before considering it. Real provisioning and billing have not been validated.

## Build and test

From the source root on Windows x64, use PowerShell. No administrator access or Visual Studio is needed.

```powershell
.\build.cmd
.\test.cmd
$python = Join-Path $env:LOCALAPPDATA 'OCI Capacity Watch\sdk-0.3.0\Scripts\python.exe'
.\test.cmd $python --sdk
```

The extended suite uses temporary files, simulated signers and in-memory responses. It does not require an OCI tenancy. Run `py -3.12 tools\package.py` from a clean Git checkout to create a local ZIP. Distributions contain no credentials or bundled Python environment. See [security](SECURITY.md), [contribution notes](CONTRIBUTING.md) and [license](LICENSE).
