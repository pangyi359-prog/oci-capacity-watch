# 第三方组件与对应源码 · Component sources

应用及自绘素材采用 [MIT 许可](../LICENSE)。第三方组件各自沿用上游许可，应用的 MIT 许可不覆盖它们。下载页中的 Source code 提供同一版本的应用、测试和构建脚本，完整 Windows 便携包另带以下材料。使用已有运行环境的基础查看版不包含这些运行时组件。

- 在 `ocw-runtime/LICENSE.txt` 查阅 CPython 许可及附加条款，在 `licenses/` 中查阅 SDK、运行时组件、依赖声明及来源。`licenses/DEPENDENCIES.txt` 记录锁定的 wheel，`licenses/SOURCES.txt` 记录运行时来源。
- 构建采用 [Python 独立 Windows 发行包](https://github.com/astral-sh/python-build-standalone/releases/tag/20261215)的组件子集，重排模块、加入隔离搜索路径与缓存。OCI SDK 2.195.1 来源见[上游源码](https://github.com/oracle/oci-python-sdk/tree/v2.195.1)。保留 SDK 模块和原声明。SDK 和标准库缓存由 `tools/cache_sdk.py` 生成。
- 不附带单独的 VC 运行库 DLL、合并模块或安装程序。Windows 版 Python 使用系统已安装的 [Microsoft Visual C++ v14 x64 运行库](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170)。应保留上游 Windows 附加条款及版权标志，不得暗示微软背书。
- `licenses/wheels/` 下保留各依赖的许可原文。便携包中 `licenses/sources/` 另附下列未经更改的对应源码压缩包，包括构建、安装脚本和许可。应用不会解包或执行这里的文件。

| 软件 | 源码包名 | SHA-256 |
|---|---|---|
| [crc32c 2.8](https://pypi.org/project/crc32c/2.8/#files) · LGPL-2.1-or-later | `crc32c-2.8.tar.gz` | `578728964e59c47c356aeeedee6220e021e124b9d3e8631d95d9a5e5f06e261c` |
| [certifi 2026.11.20](https://pypi.org/project/certifi/2026.11.20/#files) · MPL-2.0 | `certifi-2026.11.20.tar.gz` | `af1cb240a8133f105aa52684a3a3258339d7f2fd0bd4e2812698ff5cf5588c4e` |

## 修改、调试和重新构建

你可以依各自的许可修改、替换和调试相关组件，包括为调试所作修改而进行的逆向工程。完整性检查只用于识别本次分发的字节。无需私有签名密钥即可从公开源码构建自己的版本。保留原始报告和用户提交记录，在独立开发目录使用合成数据测试。

1. 在单独的 Windows x64 开发环境准备 CPython 3.12、符合上游 `pyproject.toml` 要求的构建工具和匹配的 C 编译器。核对源码及许可，修改库后按上游脚本构建兼容的 wheel。例如在修改过的源码根目录用 `py -3.12 -m build --wheel --no-isolation`，需要事先安装本地构建依赖。
2. 在自有源码副本及离线 wheel 目录中替换对应 wheel 和 `bridge/requirements-win-py312.lock` 的固定散列。保留一份每项依赖。若需随自建包分发修改后的库，请保留适用许可、修改说明和相应完整源码，更新 `tools/portable_files.py` 的源码名称和摘要，标明自建身份。
3. 依照[构建说明](PORTABLE.md)重新生成运行时。首次预期会因根摘要变化而停止。逐项审查变化后，仅在自己的源码分支更新 `src/runtime.sha256`。从新目录重建，复测，另行标明分发来源。不要把自建文件混入下载的原包。

## English

The application is MIT licensed. Third-party licenses remain in effect. The portable ZIP includes CPython notices in `ocw-runtime/LICENSE.txt`, third-party notices in `licenses/` and full, unmodified source distributions for crc32c (LGPL 2.1 or later) and certifi (MPL 2.0) under `licenses/sources/`. The links, versions and hashes above identify the corresponding sources. No standalone Visual C++ redistributable DLLs or installers are included. Python uses the Windows system runtime. Retain upstream notices and the Windows-specific conditions.

The matching application source archive includes the build scripts. Modification and replacement for your use and reverse engineering for debugging such modifications are permitted. To relink, build a compatible replacement wheel from the corresponding sources with the upstream build scripts. In your own checkout, replace the wheel and its lock hash. Include corresponding modified sources and notices as applicable. Review the full runtime catalog delta before updating its root in your build. Recompile, test and identify your own distribution. No vendor key is needed for a local build. See the [build guide](PORTABLE.md), [LGPL 2.1](https://opensource.org/license/lgpl-2-1) and [MPL 2.0](https://www.mozilla.org/en-US/MPL/2.0/).
