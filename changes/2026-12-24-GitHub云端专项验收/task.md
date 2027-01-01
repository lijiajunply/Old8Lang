# 执行清单

## 2027-01-01 待复验

- [ ] 接续 [Todo 遗留问题修复 P7-05](../../archive/2026-12-29-Todo遗留问题修复/task.md)。本机严格档已通过，选择包含 `966111350` 修复的候选提交重跑云端 full，记录提交、运行链接和三平台严格档、性能、长稳及 verify 结论。
- [ ] 对噪声超限的性能指标在低负载环境精测，记录复核结论。
- [ ] 连续三次可追溯且门禁完整后才启用项目提醒。

## 2026-12-29 继续验收

- [x] 核对主工作树 master、工作区干净以及远端 master 与本地一致。
- [x] 通过 GitHub API 复核 52421122539 三平台 worker、verify 与四份 artifact；strict 的测试步骤全部跳过，不计严格验收。
- [x] 使用既有公开候选完成 Linux strict：运行 52434212380；七项目 13076 个 xUnit 通过，但契约含 869 KnownFailure、24 Undecided，strict/verify 正确拒绝；证据已下载并核对。
- [x] 本地实现 default/Linux-only、三平台 strict 与 full 的顺序依赖，保留旧 Linux strict 和 platform/PR 的判据。
- [x] 本地实现七项目 Performance/strict、独立性能 A/A → A/B 交替采样、原始样本与受信任复算；噪声超限标为等待本机复核。
- [x] 本地实现生命周期、并发与阶段 5 原 30 分钟长稳，保留原阈值和分段样本。
- [x] 核验器拒绝反例、原门禁兼容测试与自检通过（strict 33、platform 28、special 22、Architecture 79）；actionlint 通过。
- [x] 独立审核首轮五项发现及长稳原始报告鲜度遗漏已逐项修订；最终只读复核通过。受审 11 文件摘要见 test.md。
- [x] 完成最终内容核对与本地冻结准备：11 个代码/工作流文件与独审摘要完全一致；候选提交及 gate-diff 清单在冻结后交由维护者审核公开范围。
- [x] 完成已调度真实云端运行，下载证据并核对身份、计数、时长、摘要和结论。
  - [x] 用户明确授权后，公开 e288c4b43 到 master 及 acceptance/cloud-closeout/e288c4b43；完整 SHA 与 gate-diff 已核对。
  - [x] 新 full 原生运行 52440010181：Linux strict 与旧公开候选一样被 869 KnownFailure / 24 Undecided 阻断；后续昂贵阶段跳过，verify 拒绝，29 文件摘要一致。
  - [x] 原生取消负例 52440642953：真实候选执行阶段取消，兜底保留 7 个 salvaged 文件，verify 拒绝。
  - [x] 原生分支漂移负例 52441093179：worker 执行期间已快进独立负例分支；platform-linux 完整通过且 29 文件摘要一致，verify 以分支头漂移拒绝；主候选分支未移动。
  - [x] 硬超时负例补充已独审并通过回归；原生 52443875649 在候选 platform-gate 执行阶段触发 job 超时取消，保留 6 个 salvaged 文件，verify 拒绝；不作为验收通过。
  - [x] 三平台 default/PR 52440538750：三端 worker 与 verify 全部 success，verdict accepted，三份 29 文件清单与摘要核对一致。
  - [x] 单独长稳 52440541106：30 分钟 / 31 样本 / 14 生命周期测试 / 固定十一组并发通过，verdict accepted，12 文件清单一致。
  - [x] 性能原生运行 52440012328 失败原因已定位并保留；修复 (clean) 标记与失败终态后独审通过、授权公开 `053fd51a8`，重跑 52449355399 正常完成 516 项性能用例与 16 组采样，受信任复算为 local-review，verify 按预期拒绝。
  - [x] 本机 A/A、A/B 控制组补测：云端队列清空后以 SDK 10.0.100 执行 16 组采样，控制锁实际持有 6.938 分钟，48 个负载采样（10 核 M4，1 分钟 load 中位 3.02）；A/A 61/89、A/B 62/89 为 local-review，无 rejected，噪声超限指标仍需无干扰环境下正式精测。
- [x] 最终回归：strict 35、platform 29、special 26 项全部通过；`dev_check.py` 布局/构建 0 警告/Architecture 79 通过；`git diff --check` 通过。

以下为 2026-12-29 当次验收的未满足项。后续复验见上方清单。
- Linux strict 受 869 KnownFailure / 24 Undecided 阻断，full 因此未进入 Windows/macOS strict、性能与长稳顺序阶段；不得调整预期或放宽 strict。
- 性能云端筛查（52449355399）与本机控制组均因噪声输出 local-review，没有可靠 accepted 性能结论，仍需维护者在低负载环境按原方案精确裁决。
- 迁移前历史共享锁原始计时缺失，无法给出前后同类任务锁分钟数对比；本轮仅记录新增控制组锁时。
- 云端证据环境记录实际 `dotnet --version` 为 11.0.101（setup-dotnet 安装 10.0.100 后宿主镜像仍解析最新 SDK）；本机控制组显式固定 10.0.100。若强制云端固定 10.0.100，需后续收紧并重跑。
- 尚无可核验 Dot 原生回传证据；项目提醒保持未启用。

VM 自适应优化仍暂停；本专项仅复用现有阶段 5 稳定负载，不推进 VM 优化方案。strict 发现的既有语义缺陷保留阻断，修复归所属任务；不能调整预期或放宽 strict 获得通过。
