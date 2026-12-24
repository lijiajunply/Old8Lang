# 测试记录

## 第一阶段：固定公开提交试点（GitHub 真实运行）

| 项 | 结果 |
|---|---|
| 提交 | 7145ba26f6bd651bc1253b4a23a1902cdbcb71fc |
| 运行 / 新 job | [51491284627](https://github.com/lijiajunply/Old8Lang/actions/runs/51491284627) / 159476196278 |
| 平台 | Linux x64；full（Windows/macOS）被跳过 |
| 七项目 | 8179 通过，0 失败，0 跳过 |
| artifact | 17773622317，下载成功 |

该运行使用原有 `conformance-gate.yml` 的 PR 档。它不覆盖 strict、长测、当前候选或性能。

## 第二阶段：专用入口（仅本地离线验证）

2026-12-24，macOS arm64，Python 3.13，除工作流语法解析外，均经共享测试锁串行执行。未访问 GitHub，未构建，也未运行真实七项目测试。

| 命令 | 结果 |
|---|---|
| `python3 -I tests/Tools/test_cloud_acceptance.py` | exit 0，30 项通过 |
| `python3 tools/dev_check.py --fast` | exit 0，布局检查通过 |
| `python3 tests/Tools/run_tests.py --self-test` | exit 0 |
| 本机已装 GitHub Actions 语言服务解析工作流 | 0 条诊断；故意写错的副本被检出 |
| 用已有的真实七项目产物核对格式 | 8217 条结果全部解析，只因非 strict、工作树有改动和 Python 环境延期被拒绝 |

首次运行单元测试为 exit 1：本机 framework 版 Python 的动态库路径未被识别，另有一个反例的基线分支设置错误。两处修正后通过。

独立审核发现门禁改动清单漏掉 `Directory.Build.rsp` 和 `*.csproj.user`：候选可借此筛掉测试，而不触发审核。原因是清单逐个列举门禁文件。现改为默认需要审核，只豁免普通产品源码和文档，并补充了反例。同时改为按候选提交重算契约 `catalogVersion`，并在结论中标出基线落后 master 的情况。

**端到端模拟**。测试从工作流文件取出 `run` 命令原文，在临时 git 仓库中按 validate → strict → verify 执行，七项目由 `tests/Tools/fixtures/cloud_acceptance/fake_gate.py` 合成。

| 类别 | 用例 |
|---|---|
| 正例 | 无门禁改动的候选；门禁有改动且审核摘要正确的候选 |
| 输入 | 短 SHA、大写 SHA、分支名作 SHA、换行、shell 注入、非法分支、不支持的档位、错误摘要 |
| 来源 | 非 workflow_dispatch、从候选分支触发、候选自带工作流、工作流 SHA 错配、自托管 runner |
| 历史 | 分支头漂移或不存在、基线不在 master、基线不是祖先、提交不存在 |
| 门禁改动 | 未填或填错摘要；只新增根目录或产品目录的 `Directory.Build.rsp`、`*.csproj.user`；未知类型、符号链接和子模块 |
| 执行 | 证据全绿但进程失败、布局失败后短路、运行中改动源码、超时、取消、强制终止 |
| 证据 | 逐个删除必需文件、篡改、符号链接、身份错配、重复 TRX 或契约记录、非通过结果、零发现、旧时间、错误程序集、`catalogVersion` 与候选不符、Architecture 缺失、三端缺失 |
| 上游 | 失败、取消、跳过、缺结果、跨 attempt、缺 artifact |
| 伪造 | 候选替换同名核验脚本不生效 |

## 尚未验证

以下只能在 GitHub 上确认，本地模拟不能代替：

- 工作流能否从 master 触发，表达式、job 输出和 `if: always()` 是否按预期工作。
- 四次检出、匿名读取分支头、artifact 上传下载及其 ID 与摘要输出。
- 取消和 job 超时后证据能否保留。本地测试把信号直接发给 Python，GitHub 上信号可能只到 bash，此时应由兜底步骤保留现场。
- 真实候选的 strict 门禁能否在 Linux 上通过，包括 `python_runtime` 契约；90 分钟执行上限是否足够。

未运行完整的 `tools/dev_check.py`：本次没有 `.cs` 改动，且任务限定不跑 dotnet 全量。
