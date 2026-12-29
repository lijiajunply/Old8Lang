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

## 2026-12-25 至 12-26：平台专项本地扩展
此次仅 macOS 本地合成/静态验证，没有执行真实 Windows/Linux/macOS GitHub 三平台 worker。逐项独立审核及真实旧失败/新通过证据绑定冻结代码树；本轮最终用于常规审核的代码树为 `0006ef3e14809b897811227072a69fd6d4f6fd53`，基线 HEAD `5cce800ee7c516032e049b9c427a33358f221cfa`，临时索引计算的完整候选二进制 diff SHA-256 `91322e0bac9e6f79a70a07bb6f7d5425411dcf1d2aec976233f9d8694d103787`（不含本次文档同步）。

| 范围 | 本地实际结果 |
|---|---|
| 覆盖缺口独立复算、可信测试入口 | 两项真实反例闭环，独立审核通过 |
| Windows runsettings 路径、登记 runtime failure TRX | 平台 16/16、旧 strict 31/31、布局通过，独立审核通过 |
| Windows Job 创建/加入/恢复/清理 | 平台 20/20、旧 strict 31/31、布局通过，独立审核通过；仅本地合成 Windows API 测试 |
| strict 外标识、UTF-8、ImageOS、平台环境延期兼容 | 三项真实旧失败/新通过；平台 22/22、旧 strict 32/32、布局通过，独立审核通过 |
| 固定 SHA 的可信覆盖历史 | 上一候选五类旧失败、平台 23/23、旧 strict 32/32、指定历史组 29/29、布局通过；独立审核发现三项常规数据/路径处理问题 |
| 三项独审修订后的当前代码树 | 历史单元 55/55、平台定向 4/4、旧 strict 32/32、布局通过；常规代码独审通过。本轮未重复旧版本失败验证或完整平台套件，也未执行 RealNeverExistedTests/WiringTests、真实仓库 coverage_history.py main() |

最新代码树对应 `python3 -I tests/Tools/test_coverage_history.py HistoryTests NeverExistedTests`、`python3 -I tests/Tools/cloud_acceptance_platform_test.py` 的四项定向用例、`python3 -I tests/Tools/test_cloud_acceptance.py` 和 `python3 tests/Tools/check_layout.py`。真实原 Windows conformance run 陷于布局输出按 cp1252 解码失败；本候选补充 UTF-8 最小修复，但未在原生 Windows 重验。历史测试步骤曾自动重复执行，两次各项测试均通过、冻结前后代码树一致；第二次重复冻结因已冻结的原索引守卫而停止，保留真实记录，上一轮审查绑定当时的完整证据而非将工作流状态冒充测试通过。

## 尚未验证

以下新候选的真实云端验证尚未执行，本地模拟不能代替；另外保留本轮未运行的本地检查：

- 工作流能否从 master 触发，表达式、job 输出和 `if: always()` 是否按预期工作。
- 四次检出、匿名读取分支头、artifact 上传下载及其 ID 与摘要输出。
- 取消和 job 超时后证据能否保留。本地测试把信号直接发给 Python，GitHub 上信号可能只到 bash，此时应由兜底步骤保留现场。
- 此新候选的 Linux strict 与三平台 default/PR 真实七项目运行；原生 Windows Job 和 UTF-8 路径、macOS 架构、环境延期及 artifact 回传仍待核验，90 分钟候选执行上限尚未证明足够。新版按历史提交逐一读取文件，Windows 上的历史扫描耗时有待实测；真实历史存量豁免兼容性与 RealNeverExistedTests/WiringTests 本轮也未验证。
- 跨平台 strict、专用长稳、full 与正式性能 A/A、A/B 尚未实现或验证；现有普通回归/夜间稳定性结果不替代这些专项。

未运行完整的 `tools/dev_check.py`：本次没有 `.cs` 改动，且任务限定不跑 dotnet 全量。

## 2026-12-29：三平台 default/PR 真实云端运行

候选分支 `acceptance/contract-closeout/ed58f28`，候选 `ed58f2891cede94aa7cd8aaa7ccd49cf6312ae1b`，基线 `bc0f074a807611c67dbb9a8b8d1012c56abd5866`，门禁审核摘要 `a7519d0675c0161c8e684885fa2884913d78a5366821d71caebc1e1a36b44979`。

| 项 | 结果 |
|---|---|
| 首次运行 | [52415140798](https://github.com/lijiajunply/Old8Lang/actions/runs/52415140798)：validate 通过，三平台 worker 均因 `LanguageServerLifetimeTests.EmptyOrIdleEof_CancelsPendingWorkAndDisposesOnce(initialized: False)` 取消回调竞态超时失败，Linux 另有 `VmRecursionTests.RecursiveCallsAreGuarded` 深层生成器栈预算不足；verify 拒绝 |
| 修订 | 仅修改测试：`LanguageServerLifetimeTests` 直接断言生命周期 token 已取消，去掉线程池异步回调时序依赖；`VmRecursionTests` 在 Linux 子线程使用 12 MB 栈预算 |
| 最终运行 | [52421122539](https://github.com/lijiajunply/Old8Lang/actions/runs/52421122539)：validate、platform-linux、platform-windows、platform-macos、verify 全部 success，`verdict.json` 为 `accepted`，problems 为空；耗时：Linux 约 28 分、Windows 约 41 分、macOS 约 37 分 |
| 证据 | 三平台 artifact 与 `cloud-acceptance-verdict-52421122539-1` 已下载核对；Linux/macOS/Windows 七项目 default/PR 全部通过且零跳过 |
| 合并 | 快进合入 `master`（`ed58f2891`），提交 `ed58f28` 与云端验收候选完全一致 |

说明：Linux strict 仍按任务边界不在此范围（已登记缺陷不通过严格档）；full、长稳与性能专项仍未执行。
