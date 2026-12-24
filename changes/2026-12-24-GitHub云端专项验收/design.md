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
| platform | Linux、Windows、macOS 分别执行指定门禁，记录 OS 与架构 |
| performance | 按方案执行性能用例和同机基线对比 |
| soak | 生命周期、并发和指定时长长稳，保存分段样本 |
| full | Linux strict → Windows/macOS strict → 性能筛查 → 长稳 → 汇总 |

完整运行先检查布局、历史、构建，再核对 Integration/Architecture 测试发现和三端契约。禁止以单项目、跳过契约报告或 PerformanceSmoke 代替完整验收。专项档单独运行只能给出该项结论。上游失败停止昂贵下游，始终尝试收集已有证据。按候选 SHA 去重，附加平台最多并行两个，长稳串行，超时包含准备及上传余量。

## 首版入口（仅 Linux strict）

工作流为 `.github/workflows/cloud-acceptance.yml`，只能从 master 手动触发。平台扩展、性能与长稳档尚未实现。

| job | 运行的代码 | 作用 |
|---|---|---|
| validate | 仅受信任脚本 | 校验触发来源、输入、分支头、历史关系和门禁审核摘要，并自测核验脚本。失败则不启动 strict |
| strict | 候选代码 | 按 SHA 检出候选，依次执行布局检查、门禁自测、覆盖历史检查（候选含该脚本时）和 `run_tests.py --profile default --gate strict`。首个失败即停止，保留日志与已有证据 |
| verify | 仅受信任脚本 | 在全新 runner 上重新核对身份、分支头和全部证据，写出 `verdict.json`。上游失败、取消或跳过时也运行并拒绝 |

受信任脚本是 `tests/Tools/cloud_acceptance.py` 和 `cloud_evidence.py`，取自工作流所在的 master 提交（`github.workflow_sha`），不使用候选中的同名文件。七项目执行仍复用候选的 `run_tests.py`。

**触发输入**

- `candidate_branch`：`acceptance/<任务>/<短SHA>`，短 SHA 须是候选 SHA 的前缀。
- `candidate_sha`、`baseline_sha`：40 位小写完整 SHA。候选须等于分支头；基线须在 master 历史中，且是候选的祖先。
- `gate_review_digest`：候选改动门禁相关文件时必填。

基线可以落后于 master，此时候选可能沿用较旧的门禁。`verdict.json` 的 `baselineLag` 会列出落后的提交数和有差异的门禁文件，由审核者决定是否先更新候选。

**门禁改动审核**。默认所有改动都算门禁改动，新增普通测试也包括在内；只豁免 `.github/`、`tests/`、`tools/`、`.config/` 之外的普通 `.cs`、`.axaml` 和 `.md` 文件。MSBuild 会自动加载 `Directory.Build.rsp`、`*.csproj.user` 等文件，逐个列举容易遗漏，所以未知类型一律需要审核。审核者用 master 上的脚本取得文件清单和摘要，审核后把摘要交给触发者：

```bash
python3 tests/Tools/cloud_acceptance.py gate-diff --baseline <基线SHA> --candidate <候选SHA>
```

摘要绑定基线、候选和每个文件的前后内容，候选一变就失效。摘要只证明触发者填写了对应内容，不能证明审核人的身份，审核记录仍须另外留存。

**放行依据**。只看 verify 的结论和 `verdict.json`，strict 变绿不代表通过。核验器由 TRX 重新计数，由 inventory 和逐条证据重新核对三端契约，并用 master 上的 `reconcile_results.py` 再次对账。它还检查逐文件哈希、run 与 attempt、执行时间窗和 Architecture 必跑类。运行结束时分支头已移动，结果作废。重跑须选择 Re-run all jobs，跨 attempt 的结果会被拒绝。

**与 PR 档的差异**。strict 沿用标签发布的做法提供 libpython，使 `python_runtime` 契约真实执行；试点的 PR 档没有提供。任何环境延期都会被拒绝。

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
