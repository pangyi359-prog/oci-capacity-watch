# Windows build verification

[Public build history](https://github.com/pangyi359-prog/oci-capacity-watch/actions/workflows/windows-build.yml) · [Published Windows prerelease](https://github.com/pangyi359-prog/oci-capacity-watch/releases/tag/v0.6.0-beta.1) · [Security and privacy](../../SECURITY.md)

## What the public check covers

The maintainer can request a Windows x64 build of [v0.6.0-beta.1](https://github.com/pangyi359-prog/oci-capacity-watch/tree/666fbd0c3167ef0280711c1babb1874c4653009b) on the **main** branch of the workflow. GitHub displays the workflow revision in the run header. The summary identifies the exact application commit and tree used inside that run. This distinction matters when checking the build history.

The job uses a standard GitHub-hosted Windows runner. It checks out a pinned release, compiles the native application and runs the 715 desktop checks, including two separate process invocations to verify stored state. It compares their ordered test names against the reviewed list and verifies the product version and x64 executable format. The Windows compiler can emit a different timestamp and module ID on each run. The reported file hash identifies this one build.

Only the repository owner can initiate this job. There are no inputs, schedules, push hooks, signing credentials or upload steps. Checkout uses read-only permissions. Tests use a temporary profile and synthetic data with no OCI account. The unsigned binary stays on the runner. The job does not package the Python SDK, test actual cloud capacity or establish a clean consumer Windows installation.

For local verification, use a separate clean checkout of the pinned source and PowerShell 7 on Windows x64. From the workflow repository's root, run the following command with the path to that checkout. The source folder must have no existing build files.

```powershell
./.github/ci/verify-windows.ps1 -Source 'D:\work\clean-beta' -Scratch $env:TEMP
```

To change the target, independently review the new source, update both commit pins, the expected Git tree, product version and frozen test list, and repeat the local checks before requesting a new run.

## Code signing policy

The published prereleases are unsigned. No signing service, publisher certificate or sponsorship is claimed. Do not bypass Windows security warnings.

The [repository owner](https://github.com/pangyi359-prog) maintains the project. Signing requests require manual approval by an authorized maintainer after independent review of the source, build provenance and exact binary. Before signed distribution the project must identify the actual reviewers and approvers, verify the publisher and trusted timestamp, recheck the final archive, and test it on a clean Windows environment. A green build has no authority to sign or release software.

## Privacy

Local demonstration and local report viewing require no user credentials. Direct checks use the OCI profile and region selected by the user and contact Oracle. External alert delivery requires user configuration. Optional dependency setup may contact package providers. Never post API keys, accounts, configuration files or private logs to GitHub. See [project security guidance](../../SECURITY.md) and [Oracle privacy information](https://www.oracle.com/legal/privacy/).

## 中文说明

[构建记录](https://github.com/pangyi359-prog/oci-capacity-watch/actions/workflows/windows-build.yml)公开展示一次手动触发的 Windows 桌面检查。以摘要中的应用提交和目录树识别被测源码。当前目标为已公布的 v0.6.0-beta.1，包含 715 项桌面检查。构建没有定时器，不连接真实 OCI，不发通知，不上传程序，也不负责签名或发布。

现有预发行版未签名。请保留系统的安全保护。正式签发前必须核验来源，由独立人员复核并经授权人员手动批准，最后核对实际签名包、时间戳与干净系统验收。费用、云端库存和实际创建均不在此公开检查范围内。
