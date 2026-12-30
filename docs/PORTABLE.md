# Windows 便携版构建与核验

## 给使用者

从[原仓库发布页](https://github.com/pangyi359-prog/oci-capacity-watch/releases)核对 v0.8.0 的正式发布记录。选择 `windows-x64-portable`，核对 ZIP 外部 SHA-256，完整解压并检查 `CapacityWatch.exe` 的数字签名、发布者和时间戳。正式记录缺失、系统拦截或核对失败时请停止。

演示和本地报告不需要 Python。内置查询组件使用操作系统里已有的 [Microsoft Visual C++ v14 x64 运行库](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170)。未随包提供独立 VC 运行库 DLL。错误码 14 时请先使用离线查看功能。如确需加载 SDK，请交由本机负责人从微软官方渠道确认运行条件。不要下载零散 DLL 或写入应用目录。

内置运行时位于 `ocw-runtime`。不需要另装 Python、运行安装脚本或加入计划任务。见[快速开始](QUICKSTART.md)。

基础版 `viewer` 支持演示、本地文件和已有的可信 SDK。完整便携版另含固定的 CPython、SDK 与转发组件依赖。可选外部提醒与多区域直连只接受完整便携版的内置环境。检查菜单会显示是否带有该组件。

## 维护者输入

仅在专用、可信的 Windows x64 开发目录构建。需要 Git、.NET Framework 4.8 和可信的开发用 CPython 3.12 x64。发布程序不执行依赖下载。本节所有包均来自上游，构建前独立核对。

| 输入 | 版本或校验方法 |
|---|---|
| [Astral 的 CPython 独立发行包](https://github.com/astral-sh/python-build-standalone/releases/tag/20261215) | `cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only_stripped.tar.gz`，SHA-256 为 `51ce1061f62891598a63d3adefd55d4e6381ac82f2d2dbc7fe352511789831da` |
| OCI Python SDK 及 24 个依赖 | `bridge/requirements-win-py312.lock` 内每个包的 Windows x64 或通用二进制 wheel，完整校验，禁止使用源码包 |
| 第三方声明 | 按源码树 `tools/notices.lock` 的文件名和 URL 收集 14 份上游声明，保存在 `notices`，校验 SHA-256 |
| 对应源码 | 将[两份 PyPI 原始源码包](THIRD-PARTY.md)按原名放到同一 `notices` 目录。打包时核对 SHA-256，无需解压。 |
| 运行时清单根 | `src/runtime.sha256` 固定 `ocw-runtime/index.sha256` 的摘要。文件、编译器或生成字节变化时需独立复核，不能直接接受新值 |

开发者自行在允许联网的环境准备依赖。下面仅示意从维护者输入目录构建的步骤。不要用生产环境或曾经导入其他包的解释器充当分发内容。

```powershell
$inputs = 'D:\OCW-Inputs'
$archive = Join-Path $inputs 'cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only_stripped.tar.gz'
$wheels = Join-Path $inputs 'wheels'
$notices = Join-Path $inputs 'notices'
py -3.12 -I -B -S .\tools\runtime.py $archive $wheels .\build\ocw-runtime
.\test.cmd
.\test.cmd .\build\ocw-runtime\python.exe --sdk
.\build\Checks.exe --bundle-checks
py -3.12 -I -B -S .\tools\package.py --portable $notices
```

构建目录必须是新的，任何一步返回非零都应停止。`tools/package.py` 不带参数时只打包基础版。两种构建都要求干净的 Git 工作树，都产生**未签名的本地评审包（unsigned-review）**。正式版另须签名与验收。打包器不会联网、签名或发布。

运行时打包使用指定的 Windows CPython 生成可复核的字节码缓存，保留 SDK 的原始模块。标准库仅含应用所需的运行环境，不含 pip、安装器和 Tk 界面。`python312._pth` 固定导入路径，不加载用户 site。主程序自检还会核对区域表和离线复核脚本。程序比对已嵌入的清单根、完整文件集合及摘要，子进程退出前保留已验证文件的只读句柄。缺失、替换、额外文件和重解析点都会阻断使用。请保护应用目录，文件校验不防范具有同等写权限的恶意本地进程或管理员。

## 离线检查

```powershell
$p = Start-Process -FilePath '.\CapacityWatch.exe' -ArgumentList '--self-check' -WindowStyle Hidden -PassThru -Wait
$p.ExitCode
```

| 退出码 | 含义 |
|---|---|
| 0 | 随包运行时、受保护适配器、TLS 信任包与 SDK 导入符合预期 |
| 10 | 缺少完整运行时，可能为基础版 |
| 11 | 组件、路径、权限或加载前核验失败 |
| 12 | 自检解释器或模块导入失败 |
| 13 | 本地自检超时 |
| 14 | 系统缺少 Visual C++ v14 x64 运行库组件 |

自检不读取 OCI 配置，不连接服务，不创建实例，不发送通知。它不能证明发布者身份、真实使用权限、云端结果或零费用。安装目录应为个人控制的普通本地短路径。组件路径超过 245 字符时请换用更短的解压位置。

## Independent checks

Use a new Windows x64 checkout and exactly the locked files above. The packaging tool emits a local unsigned candidate. Build and test without credentials. The following maintainer checks require a trusted checkout, an independently recorded digest and a PowerShell host allowed to run them. If policy blocks the script, retain that result and use a permitted review host. Do not change the policy. Users of the packaged app do not need PowerShell.

```powershell
.\tools\Test-Portable.ps1 -Archive $zip -Sha256 $reviewedHash -LocalReview
```

This review command verifies the archive, checks the file manifest, extracts to a fresh path with spaces and non-ASCII characters and executes the actual offline self-check with a restricted PATH. It leaves the extracted directory for review. It cannot attest a clean OS or a signed release. Use LocalReview only for local testing. Never publish these ZIPs. Stable packages require a verified publisher, a trusted timestamp, separate clean Windows acceptance and independent review.

```powershell
.\tools\Test-Portable.ps1 -Archive $zip -Sha256 $publishedHash -PublisherThumbprint $approvedSigner `
    -ExpectedCommit $approvedCommit -ExpectedTree $approvedTree -ExpectedSignedExeSHA256 $approvedSignedExe
```

The release command only accepts the signed-candidate format in the [release checklist](RELEASE-CHECKLIST.md). Check every final ZIP, including any re-signed build. Take the signer thumbprint, ZIP hash, commit, tree and signed EXE hash from independently approved records. Never derive your approval values from the package being checked. The command matches them before running the self-check.
