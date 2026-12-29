# 公开候选分支与专用工作流

## 选择依据

公开候选分支允许在进入 master 前验证代码，代价是推送即公开，删除分支也无法保证撤回。私有仓库增加同步、权限和计费管理成本。仅使用已公开提交适合试点，无法覆盖尚未上传的改动。

保留 conformance-gate.yml 的 PR 与周期回归、performance-regression.yml 的夜间检查、CodeQL 和标签发布。现有 full 仅扩展 default/PR 的平台范围，夜间 30 分钟长稳也不能覆盖各优化方案。新增 .github/workflows/cloud-acceptance.yml 复用 tests/Tools/run_tests.py 和 Old8Lang.Benchmarks，独立管理阶段依赖。无需改动产品程序集或语言接口。

## 从审核到运行

1. 独立审核后冻结候选 B 和基线 A，检查将公开的全部提交、敏感文件、工作流及门禁改动。列出仓库、分支、完整 SHA 和公开范围，经授权只推送 acceptance/<任务>/<短SHA>。保密内容留在本地。
2. 初期由获授权的 AI 在推送后从受信任的 master 调度 workflow_dispatch，传入候选分支、candidate_sha、baseline_sha 和档位。避免直接执行候选自带的工作流。后续再评估自动触发。
3. 验证本仓库分支前缀、分支头和完整 SHA，按 SHA 检出并逐个核对 HEAD。完整拉取历史及比较引用，支持覆盖历史校验和自测。工作流仅 contents: read，关闭检出凭据持久化，不提供秘密或部署权限。候选修改测试入口或阈值须独立复审。
4. 结果只覆盖 B。合并前复核分支头和基线，若集成内容改变则重新验收。master 发起的运行状态不能直接充当 B 的必需检查，初期由审核者核对证据，合并另行授权。

## 档位与执行顺序

| 档位 | 执行内容 |
|---|---|
| default | Linux Release 七项目，--profile default --gate pr |
| strict | Linux Release 七项目，--profile default --gate strict，含对账与契约报告 |
| platform | 本轮固定 Linux、Windows、macOS 三方 Release 七项目，--profile default --gate pr；独立核对 OS、架构及环境延期 |
| performance | 按方案执行性能用例和同机基线对比 |
| soak | 生命周期、并发和指定时长长稳，保存分段样本 |
| full | Linux strict → Windows/macOS strict → 性能筛查 → 长稳 → 汇总 |

完整运行先检查布局、历史、构建，再核对 Integration/Architecture 测试发现和三端契约。禁止以单项目、跳过契约报告或 PerformanceSmoke 代替完整验收。专项档单独运行只能给出该项结论。上游失败停止昂贵下游，始终尝试收集已有证据。按候选 SHA 去重，附加平台最多并行两个，长稳串行，超时包含准备及上传余量。

## 专用入口实现（Linux strict 与三平台 default/PR）

工作流为 `.github/workflows/cloud-acceptance.yml`，只能从 master 手动触发。本轮新增 platform 档已有本地合成证据与独立审核，不代表 GitHub 原生运行通过。跨平台 strict、performance、soak 与 full 档仍是设计目标。

| job | 运行的代码 | 作用 |
|---|---|---|
| validate | 仅受信任脚本 | 校验触发来源、输入、分支头、历史关系和门禁审核摘要，并自测核验脚本。失败则不启动 strict |
| strict | 候选代码 | 按 SHA 检出候选，依次执行布局检查、门禁自测、覆盖历史检查（候选含该脚本时）和 `run_tests.py --profile default --gate strict`。首个失败即停止，保留日志与已有证据 |
| platform-linux / platform-windows / platform-macos | 候选代码 | 固定三方 runner，各自执行布局、门禁自测、覆盖历史（候选含该脚本时）和 Release 七项目 default/PR，分别上传证据 |
| verify | 仅受信任脚本 | 在全新 runner 上重新核对身份、分支头和启用档位全部必需证据，写出 `verdict.json`。必需上游失败、取消或跳过时也运行并拒绝；未启用档位的步骤不构成通过依据 |

受信任脚本包括 `tests/Tools/cloud_acceptance.py`、`cloud_evidence.py`、`cloud_acceptance_platform.py`、`cloud_evidence_platform.py`、过程/Windows Job 包装器与覆盖历史核验依赖，取自工作流所在的 master 提交（`github.workflow_sha`），不使用候选中的同名核验器。七项目执行仍复用候选的 `run_tests.py`。

平台角色固定：Linux X64 为 `linux-x86_64`，Windows X64 为 `win32-amd64`，macOS 按实际 ARM64/X64 为 `darwin-arm64`/`darwin-x86_64`；旧 strict 外部 artifact/run ID 使用 `linux-x64` 不变。角色、runner、attempt、证据目录、artifact 名称/ID/摘要和清单摘要不可互相混用。Windows 子进程采用 UTF-8，并在执行候选前加入 Job，异常清理须保留失败证据；本地合成 API 测试不是原生 Windows 证明。

**触发输入**

- `candidate_branch`：`acceptance/<任务>/<短SHA>`，短 SHA 须是候选 SHA 的前缀。
- `candidate_sha`、`baseline_sha`：40 位小写完整 SHA。候选须等于分支头；基线须在 master 历史中，且是候选的祖先。
- `profile`：`strict`（默认）或 `platform`。
- `gate_review_digest`：候选改动门禁相关文件时必填。

基线可以落后于 master，此时候选可能沿用较旧的门禁。`verdict.json` 的 `baselineLag` 会列出落后的提交数和有差异的门禁文件，由审核者决定是否先更新候选。

**门禁改动审核**。默认所有改动都算门禁改动，新增普通测试也包括在内；只豁免 `.github/`、`tests/`、`tools/`、`.config/` 之外的普通 `.cs`、`.axaml` 和 `.md` 文件。MSBuild 会自动加载 `Directory.Build.rsp`、`*.csproj.user` 等文件，逐个列举容易遗漏，所以未知类型一律需要审核。审核者用 master 上的脚本取得文件清单和摘要，审核后把摘要交给触发者：

```bash
python3 tests/Tools/cloud_acceptance.py gate-diff --baseline <基线SHA> --candidate <候选SHA>
```

摘要绑定基线、候选和每个文件的前后内容，候选一变就失效。摘要只证明触发者填写了对应内容，不能证明审核人的身份，审核记录仍须另外留存。

**放行依据**。只看 verify 的结论和 `verdict.json`，strict 变绿不代表通过。核验器由 TRX 重新计数，由 inventory 和逐条证据重新核对三端契约，并用 master 上的 `reconcile_results.py` 再次对账。它还检查逐文件哈希、run 与 attempt、执行时间窗和 Architecture 必跑类。运行结束时分支头已移动，结果作废。重跑须选择 Re-run all jobs，跨 attempt 的结果会被拒绝。

**与 PR 档的差异**。strict 沿用标签发布的做法提供 libpython，使 `python_runtime` 契约真实执行；任何环境延期都会被拒绝。platform 仍采用 default/PR 原规则，环境延期按固定角色的实际探测记录和已登记要求复算，已可用环境不接受延期。TRX 的 Failed 只有真实计数、已登记 runtime failure 与具体用例证据对账一致时才按既有规则处理；未登记、跳过或异常 outcome 不放行。

**可信覆盖历史**。platform verifier 从受信任检出固定读取 baseline、candidate 的目录普通 blob、候选 EBNF 和已登记缺陷，不跟随工作树 HEAD 或 replace ref；要求完整历史及固定 anchor → baseline → candidate 祖先链。独立复算覆盖计划、真实 TRX、维度历史、缺口和已失效豁免，不信任候选脚本的成功码或空 errors。缺口增长、违规删除登记维度或伪造退役不能通过。

**信任边界**

- 候选进程拿不到令牌和 `GITHUB_*`、`ACTIONS_*` 变量，检出凭据不落盘，权限仅 `contents: read`。
- 候选代码与 TRX 的生成在同一台机器上，恶意候选仍可能伪造测试结果。云端核验能发现缺失、错配和不一致，不能代替对候选代码的独立审核。
- 核验器不比较各项目与基线的用例数，用例被删除或筛除要靠门禁改动审核发现。
- 证据内容由 strict job 输出的清单 SHA-256 绑定。artifact 按名称下载，其 ID 和摘要只作记录，不与下载内容比对。
- 任何分支都能带一份同名工作流。核对结果时须确认运行来自 `workflow_dispatch`，分支为 master，且 `verdict.json` 的工作流 SHA 在 master 历史中。
- action 沿用现有工作流的主版本标签，未固定到提交 SHA。

## 性能与证据

同一 job 分目录构建 A/B，固定 SDK、Release、输入和参数，分别预热，按 ABBA、BAAB 交替多组。先以同 SHA 做 A/A 校准，再比较配对差值、P95、吞吐、分配和 GC。记录 CPU、架构、镜像与原始样本。不同平台分开看，噪声接近允许回归幅度或临界结果转本机复核。Mac mini 沿用原方案裁决精确性能。

按候选 SHA、run ID、attempt、平台及档位区分 artifact。保存工作流 SHA、实际 A/B、命令、环境、项目计数、TRX、summary、inventory、契约报告及适用的性能样本。Codex 从 GitHub 核对运行链接、job、artifact ID 和下载摘要，保留失败及重试记录。通过 Dot 回传通过、失败、证据不足或等待本机复核。不得仅凭 summary.json 判绿，后续对账或报告仍可能失败。

## 项目级 AI 提醒（上线后拟写入 AGENTS.md）

完整回归、跨平台和长稳优先使用仓库专用 CI。先检查公开授权，再按任务选择档位并核对 SHA 和证据。本地只做必要验证和精测。云端阻塞时报告原因，避免自动启动长时间本机回归。不得擅自推送、合并或启用付费 runner。

AGENTS.md 仅保留通用规则和入口，具体阶段与进度留在本 change。

## 2026-12-29：剩余档位的本地实现约定

以下为尚未发布的新实现；此前真实云端运行不证明这些入口可用。

- `default`：仅 Linux 七项目 default/PR；`platform` 继续使用三平台 default/PR。Linux 结束后最多启动两个附加平台，platform/PR 的 Linux 失败不妨碍收集另两方证据。
- `platform-strict`：三平台七项目 default/strict，逐平台提供真实 libpython，拒绝环境延期、已登记失败、待裁定结果及缺口。Linux 失败即阻止附加平台，最终 verify 仍执行并拒绝。
- `performance`：Linux 七项目 Performance/strict（允许没有该分类的项目为空，但整轮不得零发现），之后在同一 runner 的三个独立检出目录分别构建 A、A、B。先做 A/A 的 ABBA、BAAB 八组，再做 A/B 的同样八组；每组固定预热 10 次、测量 21 次。不得删场景或修改 OperationsCount、Category、OperationUnit、ExpectedResult 后继续当作同负载比较。
- `soak`：串行执行生命周期类（明确使用 extended runsettings，覆盖这些类的普通与 Performance 用例）、阶段 5 原 1/2/4/8 worker 的八组 Strong/Weak 并发、三组单消息延迟及原 30 分钟长稳，每 60 秒分段采样。保留原 max(5 MB, 10%) 存活量增长与资源阈值 16，允许最后的 Final GC 快照沿用最后一批工作量。
- `full`：Linux strict → Windows/macOS strict → Performance/strict 与 A/A、A/B → 生命周期、并发、长稳 → 最终独立 verify。任何上游失败停止后续昂贵阶段；各专项仍可单独运行，只对该专项作结论。

性能与长稳 worker 由工作流 SHA 中的 `cloud_acceptance_special.py` 编排，最终 runner 用同一受信任脚本和 `cloud_samples.py` 重新读取原始样本、TRX 和逐文件摘要。性能项目子进程必须退出 0，TRX 必须 Completed，Counters 与原始行逐一对齐；原始性能报告、性能 TRX、生命周期 TRX 和并发报告须位于对应真实 step 时间窗内。并发报告须包含固定十一组及正确消息数/完整性，只有标题不构成证据。异常、超时、取消和缺少证据均拒绝，已产生的日志/结果仍尝试上传。

新增工具对 median、P95 和分配采用 **10% 云端筛查带**：A/A 最大配对偏差达到 5%，或 A/B 结果与筛查边界的距离不大于 A/A 偏差时，记为 `local-review` 并拒绝放行。此规则只是新工具的保守分流，不替换任何原方案的输入、阈值或本机精确裁决。吞吐、分配、GC 和全部配对样本随证据保留。即使 full 云端筛查通过，其范围也明确排除本机精确裁决、原方案专用验收和合并后的提交。

`Old8Lang.Benchmarks/` 自此整体纳入门禁审核范围：修改基准输入、时长、采样或阈值不得再按普通产品 `.cs` 豁免。其余权限、完整 SHA、分支漂移、attempt、artifact 与候选独立审核规则不变。IL 第五轮继续沿用原验收和正式配置，不使用本专项的筛查结果代替；VM 自适应优化仍暂停。

原生硬超时负例使用可选 `timeout_probe` 布尔输入（默认 false），只允许 `default` 档。启用时 Linux job 的总限时为 1 分钟；普通 Linux/Windows/macOS 仍为 110 分钟，旧 strict 默认身份不变。探针身份额外绑定 `timeoutProbe: true`，即使所有证据全绿，verify 也强制拒绝；它只能证明超时拒绝与现场保留路径，不计入正式验收或连续三次通过。须按真实 step 时间确认超时是否发生于候选执行阶段，准备阶段超时不能冒充候选运行超时。
