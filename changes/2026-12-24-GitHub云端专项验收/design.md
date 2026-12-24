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

## 性能与证据

同一 job 分目录构建 A/B，固定 SDK、Release、输入和参数，分别预热，按 ABBA、BAAB 交替多组。先以同 SHA 做 A/A 校准，再比较配对差值、P95、吞吐、分配和 GC。记录 CPU、架构、镜像与原始样本。不同平台分开看，噪声接近允许回归幅度或临界结果转本机复核。Mac mini 沿用原方案裁决精确性能。

按候选 SHA、run ID、attempt、平台及档位区分 artifact。保存工作流 SHA、实际 A/B、命令、环境、项目计数、TRX、summary、inventory、契约报告及适用的性能样本。Codex 从 GitHub 核对运行链接、job、artifact ID 和下载摘要，保留失败及重试记录。通过 Dot 回传通过、失败、证据不足或等待本机复核。不得仅凭 summary.json 判绿，后续对账或报告仍可能失败。

## 项目级 AI 提醒（上线后拟写入 AGENTS.md）

完整回归、跨平台和长稳优先使用仓库专用 CI。先检查公开授权，再按任务选择档位并核对 SHA 和证据。本地只做必要验证和精测。云端阻塞时报告原因，避免自动启动长时间本机回归。不得擅自推送、合并或启用付费 runner。

AGENTS.md 仅保留通用规则和入口，具体阶段与进度留在本 change。
