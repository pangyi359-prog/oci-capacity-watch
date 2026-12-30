# OCI Capacity Watch 0.8.0 · Windows source preview

[Build history](https://github.com/pangyi359-prog/oci-capacity-watch/actions/workflows/windows-build.yml) · [Application snapshot](https://github.com/pangyi359-prog/oci-capacity-watch/tree/965f4cd54f1b3c3a384950a61218ddee67303efc) · [Published releases](https://github.com/pangyi359-prog/oci-capacity-watch/releases)

The owner can run this verification manually on the `ci/verify-v0.8.0` branch. No installer or executable is distributed from this branch. The default branch still checks the published 0.6.0 beta. Check the branch and application commit before using a result.

The run header shows the workflow revision. Its single parent is the exact application revision compiled in a separate directory. Read the summary for the application commit, tree, version, test hashes and temporary executable digest. The compiler may emit different timestamps or module identifiers on a new build.

The Windows manifest now uses the managed assembly version 0.8.0.0. The verification step reads the embedded manifest (resource type 24, ID 1) directly from the compiled file and checks it against the reviewed source. The product version is 0.8.0 and the file version is 0.8.0.8.

## What gets tested

A standard GitHub-hosted Windows x64 runner compiles the desktop program and runs test.cmd without an SDK. The checks use a fresh profile, synthetic data and no cloud account. Two separate process invocations cover persisted state. The verifier checks the exit code, an empty error stream, 1,498 ordered assertions, the full 1,512-line transcript and the version and architecture of the new executable. A mismatch stops verification.

The log prints each verified test with an OCW-CHECK prefix. To reproduce the list hash, take the text beginning with PASS and its two spaces from each numbered record in order. Join with a single LF in UTF-8, without a trailing newline. The full transcript hash additionally includes the compiler and suite markers, using the same conventions.

There are no scheduled, push, pull-request, signing or deployment triggers. The workflow has read-only source access, no credential persistence and no artifact or cache upload. The GitHub job does not run cloud checks, package the SDK or test installation on a clean Windows client.

## Reproduce locally

Use a separate, clean checkout of the application snapshot in the link above and a short empty scratch folder. From the workflow checkout on Windows x64 with PowerShell 7, run the command below. Keep the scratch folder and the source directory separate.

```powershell
./.github/ci/verify-windows.ps1 -Source 'D:\work\clean-080' -Scratch 'D:\work\temp'
```

## Code signing policy

The published prereleases are unsigned. No signing service, publisher certificate or sponsorship is claimed. Do not bypass Windows security warnings.

The [repository owner](https://github.com/pangyi359-prog) maintains the project. Signing requests require manual approval by an authorized maintainer after independent review of the source, build provenance and exact binary. Before signed distribution the project must identify the actual reviewers and approvers, verify the publisher and trusted timestamp, recheck the final archive, and test it on a clean Windows environment. A green build has no authority to sign or release software.

## Privacy

Local demonstration and local report viewing require no user credentials. Direct checks use the OCI profile and region selected by the user and contact Oracle. External alert delivery requires user configuration. Optional dependency setup may contact package providers. Never post API keys, accounts, configuration files or private logs to GitHub. See [project security guidance](../../SECURITY.md) and [Oracle privacy information](https://www.oracle.com/legal/privacy/).

## 中文说明

这是 v0.8.0 的源码预览分支。构建会核对 Windows 程序内嵌的清单和源文件，确认其版本与程序集版本 0.8.0.0 相同。产品版本为 0.8.0，文件版本为 0.8.0.8。查看构建记录时，请核对分支和作业摘要中的应用提交。运行标题显示的是工作流提交。它的唯一父提交是被测应用源码。默认分支仍验证已发布的旧版 Beta。

维护者可以手动运行 1,498 项离线桌面检查。程序使用临时目录和模拟数据，按顺序核对测试清单及全部输出，成功后在日志中逐项列出。构建不使用 OCI 账号，不执行真实创建，不上传未签名程序，也不自动签名或发布。

正式版尚未发布。须先核对签名、可信时间戳、完整便携包、全新 Windows 客户端验收和最终独立审查。请保留系统安全保护。
