# 执行入口、环境与 CI 门禁

本文件是 D11–D17、D19–D20 的具体技术草案。以下命令为未来目标接口，当前尚未实现；禁止将这里的设计命令作为已执行记录。

## 1. 统一入口

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile default --project Parser --gate pr
python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --gate strict
python3 tests/Tools/run_tests.py --profile performance --gate strict
python3 tests/Tools/run_tests.py --profile extended --gate strict
python3 tests/Tools/run_tests.py --profile default --gate strict
```

run_tests 负责还原/构建或验证显式 --no-build 产物、环境计划、测试发现、逐项目独立进程、原始 TRX 和结构化证据、最后统一门禁。默认 project 集合必须精确包含七个可发现项目；单项目诊断重跑不得宣称完整验收。

--profile 选择执行域，--gate 选择结果接受规则，二者不能混成一个隐式开关。默认只运行确定性功能和 PerformanceSmoke；EnvironmentRequired 与 Performance 维度正交。显式选择环境或性能档时必须替换默认 runsettings，不能让多个筛选条件叠加成零匹配。

--no-build 必须验证 Configuration、TFM、commit/工作树指纹和产物路径，不猜 Debug/Release。本机未安装依赖会输出准备说明，不能自动安装到系统全局或修改用户数据库。

## 2. 返回码与原始结果

| 返回码 | 聚合入口含义 |
|---|---|
| 0 | 当前门禁接受；不代表所有产品契约正确通过，需看 KnownFailure 摘要 |
| 1 | 未登记产品失败、缺陷表现变化或 strict 下的产品契约失败 |
| 2 | 计划、清单、发现、证据或测试运行器错误 |
| 3 | 本轮显式请求的必需环境缺失或准备失败 |

保留原始 dotnet test 退出码和 TRX。聚合器可以在完整有效 TRX 中将精确已登记失败归为 KnownFailure，但不能将原始失败改写成 Passed；退出异常、进程崩溃、缺 TRX 或证据不完整一律不能靠基线放行。流程不能使用 shell 的无条件 `|| true` 隐藏测试失败。

每个 CI 项目步骤若只转发 dotnet test 原始非零，会导致已知缺陷绕不过 D17；因此 CI 调用聚合入口，由它完整收集后统一判定。新测试的正确预期失败时，xUnit 仍输出真实失败，不以“匹配错误结果”为成功断言替代。

## 3. 本轮计划与证据

运行前生成 run-plan.json：runId、源码版本/工作树指纹、catalogVersion、配置、平台、profile、七项目集合、完整发现集与适用执行键。框架自测与工具自测也属于项目发现集，但不能算作产品语义覆盖。

Conformance 逐 Case×Scenario×Mode×Variant 写证据。其他项目的 TestId、数据行键及观察证据须在 P1 通过真实发现/TRX 纵向试验证明可用；普通 xUnit 当前没有 Conformance 的 EvidenceRecorder，不能假定已经存在。对动态 Theory，必须定义可重现数据行键和运行时生成数据的失败处理。试验失败先暂停依赖该机制的门禁建设并修订设计，不允许以汇总数替代逐项对账；重命名/FQN 变化在迁移映射中登记。结构化发现使用所选 test platform 支持的 discovery/export 方式，P0/P1 验证数据行、动态 Theory 和程序集过滤；不把不稳定本地化控制台文本解析作为唯一门禁真值。

结果按 `tests/artifacts/<runId>/<project>/<profile>/<platform>/` 隔离，包含 plan、TRX、原始日志、JSONL、环境探测、失败复现、summary。这些是运行产物，未列入静态文件清单；人工报告写当前 change/test.md。BenchmarkDotNet.Artifacts 与 Reports 继续仅用于既有性能基准产物。

对账检查：完整发现不为零；计划=适用发现；本轮每执行键恰好有一条终态；TRX 与证据一致；catalog/source/runId 匹配；异常/超时/缺执行不被误报支持差异；未选环境与不适用单列；预期项目缺失即失败。并行写 JSONL 使用单写者、文件分片或原子提交，不能靠竞争追加产生半行。

## 4. 精确已知缺陷基线

known-defects 的每条至少包括：DefectId、Todo 链接、稳定 TestId/CaseId、ScenarioId、执行器/模式与变体、平台范围、正确期望引用、实际失败阶段、断言差异/错误类别指纹、源码与基线版本、登记理由和审阅记录。禁止仅按异常大类、测试名称前缀或功能目录放行。

| 状态 | pr | strict | 统计 |
|---|---|---|---|
| 正确契约通过且无旧缺陷条目 | 接受 | 接受 | Passed |
| 真实失败与已审阅基线精确匹配 | 接受并显著列出 | 失败 | KnownFailure，不计正确通过 |
| 未登记失败/同缺陷新表现 | 失败 | 失败 | Regression/ChangedFailure |
| 有旧基线但当前正确通过 | 失败，要求清理过时基线 | 失败至基线清理 | RecoveredNeedsReview |
| 未执行、漏模式、未核实 | 失败 | 失败 | Incomplete |

恢复需阻断的原因是防止静默保留失效豁免；清理条目后实际通过即可恢复正常。新缺陷先记 Todo 和正确测试，不由测试实现 AI 自动追加允许基线。P0 建立当前历史基线时记录范围和事实证据，批次审阅确认后启用；不得在同一次运行中自动学习失败并允许自身通过。

多观察断言场景要求所有不匹配都被精确说明。例如已知 VM 值错误不能允许同一行新增文件损坏、超时或 IL 失败。一个 Theory 行包含三端时对每端独立分类，聚合器不能按整行 KnownDefectLink 放过其他模式。必须有 TRX 行到 Case×Mode×观察断言的一对多结构化关联；缺少任何已计划断言、执行中断或只看到首个失败即视为证据不完整。先在 P1/P2 实现并用混合已知/新增失败反例证明；若框架不能收集全部观察，拆分执行单元或采用完整观察收集器，不能仅靠 TRX 失败文本归类。

## 5. 环境准备

```bash
python3 tests/Environment/prepare.py --services mqtt,mysql,postgres --run-id <id>
python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --run-id <id> --gate strict
python3 tests/Environment/cleanup.py --run-id <id>
```

以上为设计接口。prepare 输出当前运行的服务端点配置与 ownership 清单；cleanup 仅处理确认归属的资源。配置已有服务时不停止服务、不删非本轮 schema/topic。为本轮生成的短期凭据与端点留受控运行配置，日志和提交文件不包含秘密。

| 依赖 | 默认/专项 | 准备与实际探测 |
|---|---|---|
| 临时文件/环境变量 | 默认 | 实际写读删与环境恢复，唯一目录 |
| 回环 TCP/HTTP/WebSocket | 默认 | 本机动态端口、就绪信号、请求/响应、资源关闭 |
| SQLite/InMemory | 默认 | provider 实际初始化、独立实例和清理 |
| Jint 托管 JS | 可自包含时默认 | 加载项目依赖并真实执行固定脚本，不错误要求 Node |
| MQTT | 环境专项 | Compose/已有 Broker，真实连接、订阅、发布确认，唯一 topic |
| MySQL/PostgreSQL | 环境专项 | Compose/已有服务，provider 连接+查询，唯一 schema/数据库和事务 |
| Python.NET | 环境专项 | 锁定兼容 Python/架构，共享库路径及真实初始化调用 |
| native C ABI | 平台专项 | 本平台构建固定 C 测试库，加载并调用已知符号 |
| shell/子进程 | 按依赖判定 | 明确可执行文件与参数，真实启动和退出，杀进程树 |
| 交互控制台/蜂鸣 | 平台人工/专项 | 实际 TTY/系统能力；缺失列未执行，不以 OS 名替代 |

HTTP 默认测试使用自建回环服务替代公网网站；若某 API 契约必须访问公网，放显式专项并声明网络条件。Mock MQTT 是封装逻辑单测，不计真实 Broker 覆盖。ML 使用固定小数据和明确性质，禁止网络下载大模型作为默认测试前提。

Compose 固定服务镜像 tag/digest，在实施期按生产 provider 兼容性实测锁定版本；当前规划不虚构已验证版本。使用独立 Compose project 名、动态端口和有界健康超时，保存启动/失败日志，退出和取消均清理本轮资源。Linux CI 支持容器；Windows/macOS 默认完整档不强制容器，可连接已有服务或在 Linux 专项证明平台无关协议，平台专属行为仍需本平台证据。

## 6. CI 分层提案

| 触发 | 平台 | 内容 | 门禁 |
|---|---|---|---|
| PR、master push | Linux | 七项目全部默认档，含固定组合/性质种子与 PerformanceSmoke | pr，精确已知失败基线 |
| 每日定时/手动 | Linux/Windows/macOS | 七项目各平台全部适用默认档 | pr + strict 正确性报告 |
| 每日定时/手动 | Linux 服务环境 | 容器服务和互操作专项；平台依赖按需扩平台 | pr + strict 报告 |
| 每日定时/手动 | 独占性能 runner | Performance、基准 Quick、扩展组合 | 独立性能判定，正确性先验 |
| 每周/手动 | 独占 runner | Nightly/soak、较长稳定性和扩展服务矩阵 | 独立报告 |
| Tag 发布 | 三平台适用完整默认及已要求环境验收 | 严格产品正确性 | strict |

频次是本草案的可调整执行参数，不是问答中确认的具体时间；实现只修改仓库工作流，不创建 Codex 自动化提醒。所有时区/UTC cron 转换需在改工作流时核对。

既有 conformance-gate 改为调用统一默认入口，不再只跑 Category=Conformance。performance-regression 的 PR Smoke 不与默认门禁重复跑；保留性能与稳定性专项。ci-cd Tag 移除退役四模式脚本，保留 CLI 子集的真实启动验收。每次上传项目分离的 TRX/证据，不能覆盖同名结果。

Tag 是否因精确已知失败阻断尚未由用户决定；表中 strict 仅为待审提案。实施时在用户确认前保留现有发布策略并报告差异，不能声称 strict 发布已获确认。

## 7. 性能档

沿用 Category=Performance 与 PerformanceSmoke。运行性能档需明确 settings，避免与默认过滤 AND 后零发现。全进程 GC、耗时、Sleep 同步等按既有规范分档，先验证完整结果，再测分配/保留/回收性，不能用净内存增量必须大于零证明分配或泄漏。

默认 Smoke 保留粗阈值，不在重构时顺手收紧阈值或变更工作负载。Benchmarks 负责统计测量，xUnit 只验证必要门槛和工具算法。性能 runner 独占资源、按场景隔离进程；历史基线变更需记录硬件/运行时与噪声范围。

## 8. 验证运行工具自身

Integration/TestTooling 必测：零发现、显式过滤零匹配、项目缺失、TRX 失败/Skip、原始进程崩溃、证据缺模式/重复/旧版本、缺环境、已知失败匹配与新表现、基线恢复、stdout 不合法归一化、工作目录不同、Debug/Release 产物错配、清理越权反例。

工具可以在 --self-test 下共用上述反例，但不能用脚本自检替代真实七项目执行。完整验收必须同时检查执行证据和反例检出证据。

## 9. 过渡期运行与容量

迁移期旧项目和新项目各自拥有明确测试清单，常规门禁中每个旧逻辑测试只在一个集合执行；仅迁移对照档对单批显式双跑。启用的新项目零发现失败，尚未启用的项目在过渡计划中列明且不能算通过；最终默认档要求七项目均启用。

P0 测量现有发现和执行耗时，P1/P2 实测动态发现、证据体积、构建时间及试点迁移开销；CI 超时按观测值留余量。若超时或资源不足，先优化隔离、调度或性能并反馈约束，不能悄悄缩小 PR 全量范围或性质覆盖。

## 10. 当前宽松缺陷处理与输入指纹

现有 `ConformanceHarness.Verify` 调用 `ConformanceAssert.Pass`，其非严格路径对 KnownFailure 可直接返回，使 TRX 显示 Passed。P1/P2 须先改造这一行为并与旧 `conformance_report.py` 同步验证：真实不匹配保留失败、结构化证据完整、聚合器仅对精确基线放行；同一多模式行同时注入一个已知错误和一个新错误时必须阻断。旧/新逻辑按同一组正反例双跑，不能把旧 TRX 的 Passed 当真实正确性。

工作树指纹基于明确列出的源代码、项目配置、测试源、资源、清单及相关未跟踪输入的内容和相对路径，纳入 staged 与 unstaged；排除 `.git`、bin、obj、运行产物、日志、证据和时间戳，不能随本次测试写文件而变。P0 记录输入清单及工具版本；未跟踪输入应显式纳入或使 --no-build 失效，不得悄悄忽略。

基准内部类型如 `BenchmarkArgumentParser` 先评估能否通过公开 CLI 验证；确需内部访问时，向 `Old8Lang.Tests.Integration` 精确添加友元，更新 Benchmarks csproj 并测试原有工具入口。

## 11. 子进程真实执行与流精度

当前 OutOfProcessCliAdapter 将 VmRoundTrip 映射到普通 `-vm`，不能证明序列化往返。实施必须通过独立可发现 helper 在子进程显式执行 compile→serialize→deserialize→execute，记录 distinct variant、产物摘要和输出；不能改名普通 VM 代替。helper 及协议需列入 file-inventory 并归 Conformance 私有设施或测试工具；验证直接 VM 与往返均确实运行。

当前按 OutputDataReceived/AppendLine 重建输出会丢失行尾信息。新进程 runner 使用异步读取 stdout/stderr 原始流或字节，明确定义编码和解码失败策略；只在契约允许时统一 CRLF/LF，不增删末尾换行、不裁空行。并行读取两路防止管道阻塞，超时终止整个进程树并收集已收到字节。反例包含无末尾换行、多个空行、非 ASCII、stdout/stderr 混合、缓冲区大输出及超时后无残留子进程。

证据生成时序应覆盖功能断言、模式完整性、清理与后置验证；详见 [contracts.md](contracts.md)。
