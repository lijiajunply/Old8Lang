# 执行清单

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
- [ ] 完成真实云端运行、下载证据并核对身份、计数、时长和结论。
  - [x] 用户明确授权后，公开 e288c4b43 到 master 及 acceptance/cloud-closeout/e288c4b43；完整 SHA 与 gate-diff 已核对。
  - [x] 新 full 原生运行 52440010181：Linux strict 与旧公开候选一样被 869 KnownFailure / 24 Undecided 阻断；后续昂贵阶段跳过，verify 拒绝，29 文件摘要一致。
  - [x] 原生取消负例 52440642953：真实候选执行阶段取消，兜底保留 7 个 salvaged 文件，verify 拒绝。
  - [ ] 原生分支漂移负例 52441093179：worker 执行期间已快进独立负例分支，等待最终核验；主候选分支未移动。
  - [ ] 硬超时负例补充已独审，35 项 strict、29 项平台工具、自检与 actionlint 通过，待原生运行。
  - [ ] 三平台 PR 52440538750、性能 52440012328、长稳 52440541106 继续核对。
- [ ] 连续三次可追溯且门禁完整后才启用项目提醒。

VM 自适应优化仍暂停；本专项仅复用现有阶段 5 稳定负载，不推进 VM 优化方案。strict 发现的既有语义缺陷保留阻断，修复归所属任务；不能调整预期或放宽 strict 获得通过。
