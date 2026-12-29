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

## 2026-12-29：剩余档位补齐与独立审核

本轮在主工作树 `master` 开发，开始时本地与远端均为 `56a9c7cb15c0a983aaf94f6748b775136451d994`，工作区干净。修改仅限本专项工作流、核验/测试脚本与本 change 文档，未修改产品程序集、基准源码、原性能阈值或项目 AGENTS.md。

### 本地实际验证

| 命令 | 实际结果 |
|---|---|
| `python3 -I tests/Tools/test_cloud_acceptance.py` | 33 项通过；保留原 Linux strict 端到端、输入、历史、摘要、取消和伪造反例 |
| `python3 -I tests/Tools/cloud_acceptance_platform_test.py` | 28 项通过；新增 Linux-only default、三平台 strict 正例、strict 登记失败/环境延期拒绝、full 缺少专项证据拒绝 |
| `python3 -I tests/Tools/cloud_acceptance_special_test.py` | 22 项通过；原始 median/P95/分配复算、A/A 噪声、临界结果、输入元数据变化、完整十一组并发、原 30 分钟/阈值、Final 终态形状、旧报告/旧 TRX、缺样本、子进程非零退出、TRX Counters、上游失败/取消/跳过/attempt、摘要与身份篡改 |
| `python3 tools/dev_check.py` | 通过：布局、全解决方案构建 0 warning / 0 error、Architecture 79 通过 / 0 失败 / 0 跳过；本次不影响语言契约，工具未选择契约运行 |
| `actionlint 1.7.12 -shellcheck= .github/workflows/cloud-acceptance.yml` | 0 条诊断；工具从上游 GitHub release 下载到忽略的 scratch 目录，未改项目依赖 |
| `git diff --check` | 通过 |

这些是本地合成与静态证据，不能替代新入口的原生 GitHub 运行。未在本机启动完整七项目回归或正式性能/长稳；只执行仓库要求的开发自检、Python 核验测试与工作流检查。本轮没有申请共享测试锁；旧运行的本机持锁分钟数缺少可复算原始记录，不补造迁移前数据。

### 独立审核及修订

用户明确授权一个只读子代理审核。首轮发现五项阻断，均保留真实发现并修订，不把首轮结果写成通过：

1. 真实 runner 的 Final GC 快照可沿用最后一条 Steady 的工作量；原新核验器误判停滞。现允许最后一条同工作量，内部停滞仍拒绝。
2. 并发报告只有标题也可通过。现要求原八组 Strong/Weak 与三组单消息延迟，核对 worker、消息数、有限数值、分位数和完整性；缺组、重复及错计数拒绝。
3. 旧性能样本重封后可通过，TRX 也未核对时间。现将原始性能报告、Performance TRX、生命周期 TRX 与并发报告绑定对应 step 时间窗。
4. 基准 `.cs` 被普通产品源码豁免。现将 `Old8Lang.Benchmarks/` 整体纳入门禁审核，并拒绝 A/B 场景输入元数据变化。
5. Performance 项目全部 Passed 后，testhost 非零退出仍可能被共享 runner 接受。新专项核验器明确要求各项目 exitCode=0、TRX Completed、Counters 与原始行一致；共享 runner 问题登记到 changes/Todo.md，未顺带修改。

full 结论范围同时明确排除本机精确性能裁决与原方案专用验收。最终只读复核通过，无剩余实质阻断；审核者实际复跑专项 22 项、门禁分类/工作流策略 7 项、平台工作流策略 2 项与 diff 检查，全部通过。受审 11 个 Python/YAML 文件摘要为 `ada12f0bb9e440fdcd4ae1340c855f5f6832eb00529c2a770018a6a8dcd2add3`（按路径排序依次散列 `路径 + NUL + 内容 + NUL`）；冻结暂存检查另移除新测试文件一处行尾空格，审核者确认无行为变化并复算上述新摘要，22 项专项测试复跑通过。后续代码变化须重新核对。此结论仅为代码与本地证据审核。

### 旧公开候选的新增 strict 运行

已调度 [52434212380](https://github.com/lijiajunply/Old8Lang/actions/runs/52434212380)，从公开 master `56a9c7cb15c0a983aaf94f6748b775136451d994` 运行旧 strict 入口。候选仍为公开分支 `acceptance/contract-closeout/ed58f28` 的 `ed58f2891cede94aa7cd8aaa7ccd49cf6312ae1b`，基线 `bc0f074a807611c67dbb9a8b8d1012c56abd5866`，原审核摘要 `a7519d0675c0161c8e684885fa2884913d78a5366821d71caebc1e1a36b44979`。该运行不能证明本轮未发布的新代码。

run 创建于 `2026-12-29T02:35:12Z`；validate 于 `02:35:20Z` 启动、`02:38:06Z` 完成；strict 于 `02:38:13Z` 启动、`03:04:04Z` 完成；verify 于 `03:04:25Z` 启动、`03:04:40Z` 完成。首次排队 8 秒，validate → strict 间隔 7 秒；strict job 25 分 51 秒，其中七项目及后置门禁步骤实际运行 24 分 41.713 秒；整体约 29 分 28 秒。

七项目共 **13076 个 xUnit Passed，0 Failed，0 Skipped**（Parser 1493、Conformance 6429、Runtime 464、Backends 2254、Libraries 297、LanguageServer 1012、Integration 1127），但逐模式原始契约记录为 **13488 Passed、869 KnownFailure、24 Undecided**，环境延期 0、缺失 0、重复 0。严格契约报告列出 893 个错误，`strict-gate` 返回 1，verify 为 `rejected`；summary.json 的 xUnit 全绿不能替代 strict 的语义结论。原有缺陷与待裁定问题仍由所属任务处理，本专项没有修改产品行为或降低验收标准。

| 证据 | 已核对身份与摘要 |
|---|---|
| strict job | 162202336745，failure；保留现场与上传均 success |
| verify job | 162213738527，failure；独立核验拒绝且 verdict 已上传 |
| strict artifact | 18109727940；ZIP SHA-256 `fa76d62ee45e47be8ff7f4d8da2e9228f56ae842a0c19483bd8ce426800b12fb`，与 GitHub API 的 digest 一致 |
| verdict artifact | 18108229620；ZIP SHA-256 `1e545369aad5a7882a5c34a80c3d445361c6da02849748870add4f270f10c784`，与 API digest 一致 |
| 逐文件清单 | SHA-256 `d1454ebc553bdeed7cc435e6ba68f00c5e2a790b9253f68b13d20cd34e86ad0d`；29 个文件全部按 size/hash 复核一致，收集问题为空，且与 verdict 绑定一致 |

原始 ZIP、解压证据在忽略目录 `tests/artifacts/cloud-closeout/52434212380/`。该失败及重试记录保留，不触发付费资源或自动合并。

### 仍不能宣称完成的项目

- 新入口公开前的具体 SHA、门禁摘要与授权，以及真实 default/strict/platform-strict/performance/soak/full 证据。
- 正式 A/A、固定公开提交 A/B、原方案要求的本机精测对照；合成数字不作为性能结果。
- 云端取消/超时后的原生证据保留、分支漂移等实际平台行为（已有本地反例，但不充作原生证明）。
- 迁移前后同类任务锁分钟数对比的完整原始计时。
- 连续三次可追溯且门禁完整的运行条件；未满足前不启用 AGENTS.md 中的云端优先提醒。

## 2026-12-29：授权公开后的原生专项

用户明确回复“授权公开推送并继续云端验收”。已原子推送提交 `e288c4b436c7c1dffd45f26e8af57a2bb0857f15` 到远端 master 与 `acceptance/cloud-closeout/e288c4b43`，两引用完整 SHA 一致；公开范围为冻结清单的 17 文件，11 项门禁文件摘要 `27d9a3b58ab21dd101a1a0360d30a1e823eabc115d0900e941be8843e4d1b1a1`。本节下表六个运行均从该受信任工作流 SHA 调度，不直接执行候选自带的工作流。

| 运行 | 当前实证 |
|---|---|
| [full 52440010181](https://github.com/lijiajunply/Old8Lang/actions/runs/52440010181) | 原生完成并拒绝：候选/工作流均为 e288c4b43；Linux default/strict 七项目 13076 xUnit 通过、0 失败，逐模式契约仍 869 KnownFailure / 24 Undecided；后续 Windows/macOS strict、性能、长稳按依赖跳过，verify 拒绝。29 文件摘要一致，收集问题为空 |
| [platform 52440538750](https://github.com/lijiajunply/Old8Lang/actions/runs/52440538750) | e288c4b43 三平台 default/PR，接续 full 排队后执行，最终证据待核对 |
| [performance 52440012328](https://github.com/lijiajunply/Old8Lang/actions/runs/52440012328) | 用两个既有公开提交 bc0f074a（A）与 ed58f289（B），从 e288c4b43 工作流执行性能严格档与 A/A → A/B；最终证据待核对 |
| [soak 52440541106](https://github.com/lijiajunply/Old8Lang/actions/runs/52440541106) | 同一公开 B，在 performance 后按 SHA 串行排队；最终证据待核对 |
| [取消 52440642953](https://github.com/lijiajunply/Old8Lang/actions/runs/52440642953) | 使用既有公开 56a9c7c、独立分支 acceptance/cloud-cancel/56a9c7c。真实候选执行阶段请求取消，job=cancelled；兜底 collect 与 upload 均 success，保留 7 个 salvaged 文件，逐文件摘要一致，verify=rejected |
| [漂移 52441093179](https://github.com/lijiajunply/Old8Lang/actions/runs/52441093179) | 使用既有公开 56a9c7c、独立分支 acceptance/cloud-drift/56a9c7c。确认 worker 的候选执行 step 于 03:35:35Z 开始后，使用 expected_sha 租约将负例分支快进到 e288c4b43；主候选分支未变。最终拒绝证据待核对；未捕获 API 精确服务器更新时间，不伪造该时间点 |

取消现场的 execution.status 仍为 running，缺少最终 exitCode，表明 GitHub 中断未让 Python 正常完成 finally；兜底按设计写出 salvaged 清单，明确列出尚不存在的 conformance 目录。它不能用于放行，但证实真实 GitHub 信号路径下仍可保存已有 context、执行计划、日志和部分运行计划。取消 worker job 162223908536；现场 artifact 18109983841，API ZIP digest `16bb84435c3d74308100480e4d7d1b2437a33dce4dd0d46464d05c5c40d89cb7`；拒绝 verdict artifact 18111577394，API digest `81b2318ae6fb2eebb632eb3979355995953acc0984bfa4d898efe360b0425036`。

full 的 Linux artifact 18110964802（API digest `9e1cfc29ecc073df633cc015947795d61849850e74901d50a529273d91e2b4e3`），拒绝 verdict artifact 18111328117（API digest `bc23936bef98488d8a14de000e17818b6ff68cdde3bdf174d90c5ced1a8e2d97`）。不能把 Linux xUnit 全绿或已跳过的下游阶段解释成 full 通过。

### 原生硬超时负例补充

为验证真实 job 硬超时而不耗用正常 110 分钟预算，新增默认关闭的 timeout_probe。仅允许 default；身份绑定目的，probe 即使全绿也强制拒绝。正常档预算与旧 strict 身份不变。4 个代码/工作流文件独立只读审核通过，摘要 `9ed95d0cf37fd6b8f5a35dc3b320f42e6858a24e4767a217946148eae1b275f1`，按此前路径+NUL+内容+NUL算法。35 项旧 strict 工具、29 项平台工具回归通过，定向请求/策略 11 项与全绿探针拒绝 1 项通过，actionlint 和开发自检通过（0 构建警告，Architecture 79 通过）。原生结果待补，不计入连续通过次数。

### 本机对照补测准备

用户回复不知道旧锁和历史记录位置，要求直接测试。已准备独立只读检出的公开 A、A、B，并在检出目录外固定 SDK 10.0.100（本机原默认 SDK 为 11.0.100），三个检出均无改动。云端队列清空后才启动本机 A/A、A/B 控制组，预热10、测量21、顺序 ABBA/BAAB；记录本次显式控制锁的实际持有分钟数、CPU 负载与原始样本。此补测不冒充遗失的历史共享锁计时，不改原 IL 第五轮正式配置，也不替代其专用验收。准备阶段尚未执行本机性能样本或申请该控制锁。

## 2026-12-29：原生负例结算、单独长稳与性能核验修复

### 原生分支漂移与硬超时负例

| 运行 | 实证 |
|---|---|
| [漂移 52441093179](https://github.com/lijiajunply/Old8Lang/actions/runs/52441093179) | 工作流 `e288c4b43`，候选分支 `acceptance/cloud-drift/56a9c7c`、候选 `56a9c7cb15c0a983aaf94f6748b775136451d994`、基线 `ed58f289`。`platform-linux` 于 03:35:18–03:56:32 执行成功，`execution.json` 为 `finished/0`，29 个文件清单完整、无收集问题，清单 SHA-256 `a91540460428e75f3dbee1a3092ae0287d89858609b192e59c08bf119157d0c1`；worker artifact 18112342229（digest `bd9fa85f…`, 与 API 一致）。worker 执行完后分支头已被快进到 `e288c4b43`，verify 于 03:56:38–03:56:50 只以分支头漂移一条拒绝（期望 `56a9c7c`，实际 `e288c4b43`）；verdict artifact 18112278045（digest `3008c32d…`）。候选执行结果不能跨分支头使用。 |
| [硬超时 52443875649](https://github.com/lijiajunply/Old8Lang/actions/runs/52443875649) | 工作流与候选均为 `4f9afd33c797dd8a8cfb24ecdba7537b4eb45177`、基线 `e288c4b43`、`profile=default`、`timeout_probe=true`。validate 03:49:12–03:51:52 成功；`platform-linux` 03:51:58 启动，候选 `platform-gate` 步骤 03:52:48.615 开始后因 1 分钟 job 限时在 03:53:14 被取消，发生在候选执行阶段而非准备阶段。兜底 collect 与 upload 均成功，保留 6 个 salvaged 文件、清单 SHA-256 `65e9b0bf38484a27b3f011b140fa464ab9e15d41ba3c1f89b85d738993f19f71`，明确记录缺少 `run`、`conformance`；artifact 18113021886（digest `4758ac20…`）。verify 03:53:21–03:53:35 以 17 条问题拒绝（cancelled、清单 salvaged、执行状态 running、缺少证据与探针不参与放行）；verdict artifact 18111769606（digest `8b9189c7…`）。该结果只证明硬超时拒绝与现场保留，不计入验收通过。 |

### 单独长稳运行 52440541106

[52440541106](https://github.com/lijiajunply/Old8Lang/actions/runs/52440541106) 从受信任工作流 `e288c4b43` 执行，候选 `ed58f289`、基线 `bc0f074a`、`profile=soak`。validate 于 03:48:19–03:51:53 成功，soak job 03:51:59–04:24:03 成功，verify 04:24:09–04:24:20 成功，`verdict.json` 为 `accepted`、problems 为空。

实际步骤：build-b 03:52:19–03:53:27，build-lifecycle 03:53:27–03:53:49，生命周期 03:53:49–03:53:55（14 项测试全部通过），并发 03:53:55–03:53:57（固定十一组：Strong 1/2/4/8、Weak 1/2/4/8、ResourceManager.Channel 1/2/4，消息数与完整性核对通过），30 分钟长稳 03:53:57–04:23:59（1800 秒、31 个分段样本；`liveGrowthMb=-0.025` ≤ 5 MB，`resourceGrowth=0` ≤ 16）。12 个证据文件清单完整、SHA-256 `fe8cf29990b733b80640d2c4201484f56b7367243dee712235e62775db2f11fd`；artifact 18113872550（ZIP SHA-256 `6eae21f9c4121512bc8090d185ea7641b023b6f3ba7a3cf494bed6511971d6b2`），verdict artifact 18114875691（`6afa3b1b5572bf0a53c5b97d7878726081dcd3a177d41751f32f726d542dea90`），均与 API digest 一致。证据环境记录 `dotnet=11.0.101`（setup-dotnet 安装 10.0.100 后宿主镜像中的最新 SDK 仍被解析）。

### 性能运行 52440012328 失败原因与修复

[52440012328](https://github.com/lijiajunply/Old8Lang/actions/runs/52440012328) 的 validate 通过；performance job 完成 516 个性能用例（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79）以及 16 组 A/A、A/B 原始采样，全部子步骤退出 0。受信任复算暴露两个工具缺陷，已保留原始失败证据：

1. 既有 `CrossModeBaselineRunner` 将干净工作树写为 `Environment.GitStatusShort="(clean)"`，原核验器只接受空字符串，错误拒绝全部原生报告（`ValueError: 性能报告工作树有改动`）。现仅接受精确 `""` 或 `"(clean)"`，其余值仍拒绝。
2. 复算异常未被 `run()` 记录为失败终态，`execution.json` 遗留 `status=running` 与最后子步骤的 `exitCode=0`。现在异常写入 `status=error`、`exitCode=2` 与错误摘要；仅当步骤链正常退出时才要求性能产物目录，超时保留 `timeout/124`、步骤失败保留原非零退出码。回归测试直接 mock 驱动 `run()` 覆盖分析异常、超时与步骤失败，并验证 verify 拒绝 error 终态。

使用修复后的 `cloud_samples.py` 对原运行原始样本离线复算（不改写原运行结论），`reanalysis-with-clean-marker-fix.json`：总体 `local-review`；A/A 与 A/B 各 89 个场景指标均为 79 个 `local-review`、10 个 `accepted`（分配 89 项全部 accepted；中位数 A/A 43 项、A/B 42 项 accepted；P95 A/A、A/B 各 11 项 accepted，78 项超噪）。A/A 最大配对偏差为 P95 118.4%、中位数 98.6%，因此云端筛查保守转入本机精测裁决，而不是放行或判回归。516 项性能用例计数与离线复算一致。

独立只读审核先后指出：缺少失败终态回归测试，以及超时/步骤失败测试未真正模拟缺少产物目录。已补充 26 项专项测试并让 copy_tree mock 与真实缺目录行为一致，最终复审通过。提交 `053fd51a82e4c2e84801b0b71cb0a7a84af5546e` 仅含上述 3 个受信任工具/测试文件，门禁摘要 `c493b3008a1dca76e444369ac8e7fcfc94aa2efb0e0cd320b57c832082249d0d`，受审文件摘要 `29ae84c08a1481fa260c488c210fd0d0d273200e004637c8daf39c7ee25a2db1`；经用户明确授权后已推送到远端 `master`，并以新工作流重跑性能档（52449355399）。

### 三平台 default/PR 运行 52440538750

[52440538750](https://github.com/lijiajunply/Old8Lang/actions/runs/52440538750) 从工作流 `e288c4b43` 执行，候选 `e288c4b43`、基线 `56a9c7cb`、`profile=platform`。validate 03:40:47–03:43:03 成功；三个 worker 均成功：Linux 平台门禁 03:44:06–04:10:34、Windows 04:12:14–04:43:54、macOS 04:16:53–04:47:58；verify 04:48:16–04:49:05 成功，`verdict.json` 为 `accepted`、problems 为空。三平台证据均为 29 文件完整清单、收集问题为空，逐文件摘要核对一致：

| 平台 | 实际角色/镜像 | 清单 SHA-256 | artifact ID / digest |
|---|---|---|---|
| Linux | `linux-x86_64`，Ubuntu 26（20261214.36.1） | `6826d52a2f28260111619d758e9f71e67d4932318b8b238840407d8d92e4c415` | 18112138942 / `sha256:f99ded94…` |
| Windows | `win32-amd64`，Windows 2025（20261213.340.1） | `a337f8d583fa3e6ff11d700e80281c95f84e631af25901f8a406d6ce54efbc6a` | 18114218674 / `sha256:5e28e2c3…` |
| macOS | `darwin-arm64`，macOS 26（20261215.0569.1） | `74424770c663a45cd99d9110659cbbd7e2a5e62bec2b8a3261e6ac909bfe5abe` | 18115068936 / `sha256:69c06514…` |

verdict artifact 18115612495（ZIP SHA-256 `7e975cbd03375d0fb89096cc791bd1fc0018270091a603a5cb569363dedf2304`）。证据环境记录三端 `dotnet=11.0.101`。

### 性能重跑 52449355399

[52449355399](https://github.com/lijiajunply/Old8Lang/actions/runs/52449355399) 使用受信任工作流 `053fd51a8`、候选 `ed58f289`、基线 `bc0f074a`、`profile=performance`。validate 04:31:43–04:34:48 成功；performance job 04:34:55–04:54:08 正常完成全部 20 个步骤并写出分析（`execution.json`：`status=finished`、`exitCode=1`、无异常），verify 04:54:13–04:54:27 按预期拒绝。

- 性能用例 516 项仍全部通过并独立复算；`performance-gate` 04:35:28–04:41:31，三次构建 04:41:31–04:43:21，16 组 A/A、A/B 采样 04:43:21–04:54:03 全部退出 0。
- 受信任复算 `analysis.json` 为 `local-review`：A/A、A/B 各 89 个场景指标中 70 个 `local-review`、19 个 `accepted`；中位数 58 项 accepted / 31 项超噪，P95 19 项 accepted / 70 项超噪（最大 710.2%，`CollectionList_10k/VM/ConstructAndExecute`；中位数最大 109.7%），分配 89 项全部 accepted。`performanceTests` 计数与前次一致。
- verify 仅以三条拒绝：上游 performance job 结果非 success（因分析结论为 local-review 而返回 1）、专项退出码期望 0 实际 1、专项结论期望 `accepted` 实际 `local-review`；未出现格式、摘要、身份或时间窗错误。
- 证据 71 个文件清单完整，SHA-256 `c5dd688bf5d9ad55f066b19030af055532d9d0c9922f0885b1647fa54568c315`；artifact 18114593890（ZIP SHA-256 `2a2f3a8fbbd6b7edf506081744a65b33e47c063cdbec0889f2a076c8f3f30cca`），verdict artifact 18116321504（`4747c4c3adeb6627697c3ed50c07794029aaf4077dc1000ee1bfb9d2092c1b4e`）。该运行证明核验修复在原生 runner 生效；云端筛查保守分流，最终性能结论仍由接下来的本机控制组精测给出。


### 本机 A/A、A/B 控制组补测

用户回复不知道旧共享锁路径和历史记录，要求直接补测。云端队列全部完成并核对后，于 `tests/artifacts/cloud-closeout/local-calibration/` 执行独立检出控制组：基线 `bc0f074a` 两份独立检出 a/aa、候选 `ed58f289` 检出 b，均无工作树改动；检出目录上层固定 `global.json` 为 SDK 10.0.100（`dotnet --version` 实核 10.0.100），实际报告记录 .NET 10.0.0、Release、Arm64、10 核 Apple M4（Darwin 27.3.0）。构建与采样子进程完整继承受信任环境过滤，三次 Release 构建 0 warning。预热 10、测量 21、顺序 `ABBABAAB`（ABBA、BAAB）；16 份原始报告的 `GitStatusShort` 均为精确 `"(clean)"`，`HasFailures=false`、`FailedMetricCount=0`，全部子步骤退出 0。

| 项目 | 实测 |
|---|---|
| 运行窗口 | 开始 05:14:44Z，结束 05:22:29Z，总 7 分 45 秒；云端运行在前后两次 `cloud_idle()` 检查中均为 completed，无云端并发 |
| 显式控制锁 | 路径 `local-calibration/exclusive.lock`（本次自建控制锁，不冒充遗失的历史共享锁）；05:15:33.684Z 获取，05:22:29.941Z 释放，实际持有 **6.938 分钟** |
| CPU 负载 | 48 个每 10 秒采样，1 分钟 load 最小 2.28 / 中位 3.02 / 最大 6.48（10 核，采样期间系统桌面等进程仍有活动） |
| A/A 判定 | `local-review`：89 个场景指标中 61 个 local-review、28 个 accepted；中位数 72 accepted / 17 超噪（最大 12.8%），P95 31 accepted / 58 超噪（最大 251.0%），分配 88 accepted / 1 超噪（11.7%） |
| A/B 判定 | `local-review`：89 个场景指标中 62 个 local-review、27 个 accepted；中位数 71 accepted / 18 超噪，P95 30 accepted / 59 超噪，分配 88 accepted / 1 超噪；无 `rejected` 指标，但超噪指标不能当作可靠性能结论 |

结论：本地控制组完成了独立的 A/A 和 A/B 采样，但由于该主机运行噪声超过 5% 筛查阈值，多数指标仍为 `local-review`，不能宣称性能已通过精确裁决，也没有把噪声指标判为回归或放行。原始 16 份报告、A/A 与 A/B 复算 JSON、CPU 负载采样（`context.json`）和控制锁计时均保留在忽略目录；若需正式精确裁决，须在无其他系统负载时按原方案重新采样并由维护者裁决。此补测不冒充遗失的历史共享锁计时，不改写 IL 第五轮正式配置，也不替代其专用验收。

## 2026-12-29 最终验收摘要

| 运行或补测 | 预期 | 实际与核对 |
|---|---|---|
| Linux strict 52434212380（旧公开阶段） | 严格门禁 | 13076 xUnit 通过，但 869 KnownFailure / 24 Undecided，strict/verify 拒绝；29 文件一致 |
| full 52440010181（工作流/候选 `e288c4b43`） | 全部顺序阶段 | Linux strict 同样拒绝，后续 Windows/macOS strict、性能、长稳按依赖跳过；verify 拒绝；29 文件一致 |
| 三平台 default/PR 52440538750（`e288c4b43`） | accepted | Linux/Windows/macOS 三端各 13075 xUnit 通过、零失败零跳过；verify accepted；三份 29 文件清单一致 |
| soak 52440541106（`ed58f289`） | accepted | 30 分钟 / 31 样本 / 14 生命周期 / 固定十一组并发通过；verify accepted；12 文件一致 |
| performance 52440012328（修复前） | 复算 | 516 用例与 16 组采样完整，但错误拒绝原生 `(clean)` 标记且失败终态未落盘；证据保留，工具修复并独审 |
| performance 52449355399（工作流 `053fd51a8`） | 复算筛查 | 516 用例与 16 组采样正常；受信任复算 `local-review`，verify 按非 accepted 拒绝；71 文件一致 |
| 取消 52440642953 | 拒绝并保留现场 | worker cancelled，7 个 salvaged 文件，verify 拒绝 |
| 漂移 52441093179 | 拒绝 | worker 完整通过 29 文件后，verify 以分支头漂移拒绝 |
| 硬超时 52443875649 | 拒绝并保留现场 | 候选 `platform-gate` 执行阶段 1 分钟 job 超时，6 个 salvaged 文件，verify 拒绝；探针不参与放行 |
| 本机 A/A、A/B 控制组 | 精确裁决对照 | SDK 10.0.100、16 组原始报告；控制锁 6.938 分钟，负载中位 3.02；A/A 61/89、A/B 62/89 为 local-review，无 rejected |

仍未满足的验收条件：Linux strict 的既有语义缺陷与待裁定契约（不在本专项修复）、因此 full 未执行昂贵的 Windows/macOS strict/性能/长稳顺序阶段；性能云端与本机控制组均因噪声未形成 accepted 结论；迁移前历史共享锁计时无原始记录；云端环境实际记录 `dotnet=11.0.101`（若要求严格固定 10.0.100 需单独收紧并重跑）；尚无可核验 Dot 原生回传证据。连续三次可追溯且完整通过的运行条件未满足，项目提醒未启用，`AGENTS.md` 未改动。
