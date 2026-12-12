# 执行任务清单

**2026-12-12 复核后重新打开**：七项目结构已迁移；后端公共行为合并、Parser 弱断言、未执行场景及逐断言精确证据门禁尚未完成。历史勾选仅记录原迁移批次，不代表下列剩余验收通过。详见 [review.md](review.md)。

## 剩余验收任务

- [x] 逐行为核对后端与 Conformance 的重复用例，保留独立预期和所有副作用断言，完成双跑后逐批删除旧用例。进展：批次 1 闭包已完成——Compiler/Interpreter/VM 三份闭包测试（68 项）逐方法核对，独立预期迁入 SYN-FN-003-N8/N9，删除后 Backends 5,657 通过；批次 2 集合已完成——Compiler/Collections 11 文件 131 项逐方法核对，独立预期迁入 SYN-COL-001-N3/SYN-COL-003-N3/SYN-COL-004-N5/SYN-OP-001-C1/SYN-PAT-001-N3/SYN-PAT-003-N2/API-INS-L005/L006/A001，4 项仅 IL 形态保留在 NativeCollectionMethodBridgeTests，删除后 Backends 5,533 / Conformance 833 全绿（TRX 对账移除 131、新增 0）；批次 3 函数/语句/集合已完成——11 个文件 128 项逐方法核对，独立预期迁入 SYN-FN-001-N2/SYN-FN-002-N3/N4/D1、SYN-FN-005-N5、SYN-CTL-003-N2、SYN-OOP-007-N2、SYN-OP-008-N3、SYN-COL-001-N4，7 项泛型约束/高阶/重载 IL 机制与 `() -> void` 解释器形态保留到回归文件，删除后 Backends 5,335 / Conformance 842 全绿（TRX 对账移除 128、新增 8 项搬迁）；批次 4 基础/边角已完成——23 个文件 499 方法/568 用例逐方法核对，独立预期迁入 SYN-OP-001-N2/N3/E2/N4、SYN-OP-008-N4、SYN-LEX-003-U2、SYN-LEX-005-C2、SYN-CTL-005-N3、SYN-CTL-003-N3、SYN-COL-001-N5，11 个 CLI 预置符号/解释器错误契约/IL 编译期诊断/VM 机制文件按领域搬迁，8 项未裁决差异记入 changes/Todo.md，删除后 Backends 4,770（4,768 通过 / 2 跳过）/ Conformance 852 全绿，TRX 对账删除文件 568 项与属性计数一致、搬迁 153 项无丢失；批次 5 类型/LINQ 已完成——27 个文件 308 方法（TRX 310 行）逐方法核对，独立预期迁入 SYN-PAT-005-N3/N4/E1/E2、SYN-MOD-005-N2/N3/N4、SYN-MOD-006-N2/D1、SYN-OOP-007-N3，8 个后端 Types 机制文件保留，删除后 Backends 4,460（4,458 通过 / 2 跳过）/ Conformance 862 全绿，TRX 对账移除 310 行/308 方法、新增 0；批次 6 异常处理已完成——Interpreter/Compiler Exceptions 11 个文件 134 个方法逐方法核对，独立预期迁入 SYN-ERR-001-N3/N4/N5/N6，解释器绑定差异（throw null、隐式 exception、分支作用域、typeof 错误名）与 IL 原值保真（数组/列表/字典/复杂对象/null/跨类型重抛）保留在两个机制文件，删除后 Backends 4,336 / Conformance 866 全绿（TRX 对账移除 134、新增 0），差异已记入 changes/Todo.md；批次 7 集成/并发已完成——7 个文件逐项核对，6 个整文件 66 方法删除、1 个文件 2 方法搬到 Compiler/Threading，独立预期迁入 API-GLB-006-N2/007-N2、API-INS-THR004-N1/THR005-N1/THR006-N1、SYN-COL-008-N1、SYN-LEX-008-N3，删除后 Backends 4,270 / Conformance 873 全绿（TRX 对账移除 66、新增 0），7 条 dedup 登记与 audit/layout 均通过；批次 8 跨模式根目录已完成——Compiler 根 5 个文件 77 方法逐方法核对，27 条新用例迁入 Conformance，4 个保留片段文件承接 VM 专有语义/临时文件/IL 编译期契约，5 条 dedup（batch `8-crossmode-root`，累计 110 文件、1,481 方法）登记，audit/layout/场景目录通过，默认档 7,048 项全绿（runId `20261212T090928Z-6fda1555`）；批次 9 语句域已完成——23 个文件 426 个方法逐方法核对，14 条用例迁入 Conformance（控制流 9、类/枚举 1、异常/错误 4），7 个保留片段文件建立，删除 21 个旧文件 409 个方法，dedup 登记 21 条（累计 131 文件、1,890 方法），审计/布局/场景目录通过，默认档 6,667 项全绿（runId `20261212T091551Z-9a52eec6`）；批次 10 错误/类型/泛型域已完成——28 个文件 307 个方法逐方法核对，9 条用例迁入 Conformance（函数 2、类 5、模块/类型 2），12 个保留片段文件建立，删除 20 个旧文件 137 个方法（另含 1 个无方法死辅助文件），dedup 登记 20 条（累计 151 文件、2,092 方法），审计/布局/场景目录通过，Backends 3,670 项（3,668 通过 + 2 跳过）与 Conformance 923 全绿。批次 11 模块导入域已完成——72 个文件 543 个方法逐方法核对，5 条用例迁入 Conformance，9 个保留片段文件建立，删除 51 个旧文件 368 个方法，dedup 登记 51 条（累计 202 文件、2,506 方法），审计/布局/场景目录通过，Backends 3,302 项（3,300 通过 + 2 跳过）与 Conformance 928 全绿。批次 12 类域已完成——28 个文件 307 个方法逐方法核对，15 条用例迁入 Conformance，15 个保留片段文件建立（两个扩展方法文件整文件保留），删除 21 个旧文件 246 个方法，dedup 登记 21 条（累计 223 文件、2,752 方法），审计/布局/场景目录通过，Backends 3,092 项（3,090 通过 + 2 跳过）与 Conformance 943 全绿。批次 13 函数域已完成——30 个文件 330 个方法逐方法核对，5 条用例迁入 Conformance，9 个保留片段文件建立，删除 16 个旧文件 244 个方法，dedup 登记 16 条（累计 239 文件、2,996 方法），审计/布局/场景目录通过，Backends 2,883 项（2,881 通过 + 2 跳过）与 Conformance 948 全绿。批次 14 async 域已完成——31 个文件 330 个方法逐方法核对，21 条用例迁入 Conformance，11 个保留片段文件建立，删除 16 个旧文件 206 个方法，dedup 登记 16 条（累计 255 文件、3,202 方法），审计/布局/场景目录通过，Backends 2,703 项（2,701 通过 + 2 跳过）与 Conformance 969 全绿。批次 15 集合域已完成——32 个文件 227 个方法逐方法核对，12 条用例迁入 Conformance（5 条因 ID 被占用改号），删除 18 个旧文件 92 个方法（9 个 MIXED 文件全部方法均有用例承接，无保留片段），dedup 登记 18 条（累计 273 文件、3,294 方法），审计/布局/场景目录通过，Backends 2,600 项（2,598 通过 + 2 跳过）与 Conformance 981 全绿；批次 16 反射/诊断域已完成——10 个文件 166 个方法逐方法核对，8 条用例迁入/扩展 Conformance，5 个保留片段文件建立，Parser 侧迁入 8 个方法，删除 5 个旧文件 62 个方法、片段化移除 78 个方法，dedup 登记 10 条（累计 283 文件、3,460 方法），审计/布局/场景目录通过，Backends 2,448 项（2,446 通过 + 2 跳过）、Parser 15/15 与 Conformance 989 全绿；批次 17 表达式域已完成——Interpreter/Compiler/VM 三个 Expressions 目录 44 个文件 518 个方法逐方法核对，5 条用例迁入 Conformance（双精度比较、范围字面量、常量传播、嵌套模板字符串、原始类型转换），`ConstantFoldingTests` 片段化为 `ConstantFoldingRetainedTests`（保留 1 个包装方法），删除 43 个旧文件、片段移除 3 个方法，dedup 登记 44 条（累计 327 文件、3,978 方法），审计/布局/场景目录通过，Backends 1,714 项（1,712 通过 + 2 跳过）与 Conformance 994 全绿。批次 18 文件头指令域已完成——Interpreter/Compiler 两个 FileHeader 目录 4 个文件 58 个方法逐方法核对，4 条用例以 OutOfProcess 隔离迁入 Conformance（SYN-LEX-001-N2..N5，文件头配置指令会改进程级静态状态），删除 4 个旧文件 58 个方法，dedup 登记 4 条（累计 331 文件、4,036 方法），审计/布局/场景目录通过，Backends 1,656 项（1,654 通过 + 2 跳过）与 Conformance 998 全绿。批次 19 VM 字符串内部 API 已完成——VMStringOperationTests 6 个方法逐方法核对，1 条 Boundary 用例迁入 API-INS-S002-B1，删除 1 个旧文件 6 个方法，dedup 登记 1 条（累计 332 文件、4,042 方法），审计/布局/场景目录通过，Backends 1,650 项（1,648 通过 + 2 跳过）与 Conformance 999 全绿，默认档全量门禁 4,611 项（4,609 通过 + 2 跳过，runId `20261212T101527Z-fcb89ac6`）全绿。其余后端目录（性能、调试器、字节码持久化、外部互操作、优化、单元/集成回归等）经分类核验为机制/回归域，不与 Conformance 重复公共行为，保留说明见 test.md「剩余域分类」。
- [x] 审查并补强 Parser 弱断言，验证 AST 结构、位置与诊断。（全部成功 `ParseProgram()` 路径接入 `AssertParsed`，925/925 通过）
- [x] 逐项处理仅声明/未执行场景，分别报告真实执行、已知缺陷和环境缺失。（门禁输出 102 条声明分类：27 已知缺陷 / 2 环境门控 / 73 其他声明未执行）
- [x] 实现逐模式、逐观察的证据对账；后置检查及清理失败不可被已知缺陷掩盖。（`AssertionPlan` + 逐断言证据 + R-ASSERTION/精确缺陷基线，门禁反例全部检出）
- [x] 完成默认、严格、环境及跨平台验收，更新 test.md 并分别报告体系与产品正确性。去重后本机默认档 4,611 项（runId `20261212T102023Z-371b2c38`，修复后 `20261212T105149Z-66e755d3`）、严格档同计数（`20261212T102342Z-67b4e06c`，最终 HEAD 复跑 `20261212T110355Z-643e134d`）、环境档 10/10（`20261212T102559Z-ec528df4`）、性能档 214/214（`20261212T102637Z-d6a24b68`）均退出码 0；远端最终 push 门禁 `48965588821` success，三平台完整档 `48965597762`（Linux/macOS/Windows）全部 success，三平台默认档各 4,611 行，仅 Windows 命中已登记精确缺陷 `DEF-WIN-EXTERN-LONG-IL`，无未登记失败。已记入 test.md 并分列体系与产品结论。

状态（2026-12-12）：测试体系主体已实施——七项目 + Shared + 测量型 Benchmarks 就位，统一入口与门禁、
Conformance 契约、布局/资源索引、CI 迁移、AGENTS/Docs/技能同步、Benchmarks 去测试化均已完成；
去重批次 1–19 全部完成（332 个旧文件 / 4,042 个方法，审计 stale/unknown/mismatch/assertion loss 全 0），
默认档、严格档、容器环境档与性能整档本机通过。迁移采用保持断言的整文件搬迁：742 个旧文件 / 7,686 个旧方法
全部有目标并退出旧项目；旧 HEAD 测试项目双跑 8,400 项全绿，TRX 逐用例对账无丢失；断言语句差异
355 条全部登记（332 条为 Parser 弱断言补强的已批准令牌变化），未登记差异 0、未批准令牌丢失 0
（`tests/Catalog/assertion-changes.json`）。
远端最终 push 门禁 `48965588821` success；三平台完整档 `48965597762` 全部 success，三平台默认档各
4,611 行（4,609 通过 + 2 声明跳过），Windows 仅命中已登记精确缺陷 `DEF-WIN-EXTERN-LONG-IL`，无未登记失败；
证据与分平台计数见 [test.md](test.md)。
阶段依赖、验收与回滚见 [plan.md](plan.md)。

## 规划

- [x] 通过问答确定项目拆分、职责、覆盖、迁移、CI 与环境边界。
- [x] 编写初始目录及逐文件职责清单。
- [x] 编写技术、覆盖、运行、迁移及阶段设计。
- [x] 静态复核候选清单、迁移依赖和门禁冲突，记录尚未验证的覆盖缺口。
- [x] 用户整体审阅并接受既有方案方向。
- [x] 补充当前 1,831 项文件只读快照和候选职责、数据契约与审查反例。
- [x] 对进一步细化的设计进行实测与持续校正（布局/门禁/默认档/环境档/性能档/旧基线双跑均已实测，差异已回写本文件夹）。

## P0：基线与盘点

- [x] 固定当前版本、工作树、旧执行与耗时基线（run-plan 记录 git 状态；HEAD detached worktree 旧项目 8,400 项 / 8,397 通过 / 3 跳过，测试 56 s，见 test.md）。
- [x] 按旧方法、数据行及实际断言建立迁移映射（742 文件/7,686 方法逐目标审计；TRX 逐用例对账；断言语句差异 355 条全部登记，未批准令牌丢失 0）。
- [x] 双向核对语法、API、真实注册、库能力及适用场景（api-catalog 786 项、syntax-catalog 62 项全部映射；104 条文档/注册差异已全部裁决，`discrepancies` 清零，见 test.md）。
- [x] 实测环境、隔离及已知产品缺陷（环境探针与容器档实测；默认档无失败需进 known-defects；3 项栈溢出跳过与 32 项 Conformance 已知缺陷均有声明）。
- [x] 据盘点修正目录清单、来源和数量，记录可追溯依据（`file-layout.json`、`migration-map.json`、`baseline-p0.json`、`resource-index.json`）。

## P1：项目、共享工具与运行基础

- [x] 创建七测试项目与 Shared，维护父级 MSBuild 属性与依赖边界（`check_layout.py` 校验导入与禁入路径）。
- [x] 实现独立进程调度、发现、证据对账和结果门禁反例（`run_tests.py`、`reconcile_results.py`、自检反例）。
- [x] 迁移共用工具并按需调整友元与显式宿主初始化（Shared 非测试库；Benchmarks 仅对 Integration 开放友元）。

## P2：纵向试点

- [x] 对象解构试点覆盖 AST、语义、部分赋值和求值次数（Pilot 套件）。
- [x] 验证最终 evidence 含清理与后置断言；检查真实 VM 序列化往返及子进程无末尾换行输出（`BytecodePersistenceTests`/`VMBytecodeSerializationTests` 38/38；`PrintWithoutTrailingNewline` 精确 stdout；Conformance 自检覆盖清理失败与“已知缺陷 + 清理失败”阻断）。
- [x] 字符串 API 试点区分语言绑定、直接库能力及适用边界。
- [x] 双跑、逐断言核对并删除已替代旧方法（HEAD 旧项目 8,400 项全绿并与新 TRX 对账；断言审计 0 丢失；旧方法/文件已全部退出）。

## P3：Parser 与语言契约

- [x] 按词法、表达式、集合、函数、类、异步及模块等批次迁移（作为一次整文件搬迁完成，未做逐特性 Merge/Split；Parser 925 项、syntax-catalog 62 项全部映射）。
- [x] 增强 AST/诊断、独立语义预期与模式差异记录（Parser 断言与 Conformance/Pilot 覆盖；模式支持由 MODE_SUPPORT 与契约报告记录）。
- [x] 每批完成映射、执行证据及旧测试退出（整批映射/证据/退出一次完成，见 migration-map、TRX 对账与旧项目移除）。

## P4：API 与库

- [x] 按全局/实例/静态类/模块和各库实现逐族补齐适用场景（api-catalog 786 项覆盖六类调用形式，0 未覆盖场景；104 条文档/注册差异已全部裁决：补文档锚点或修正 modeExpectation，`discrepancyCount` 为 0）。
- [x] 实现必要本地夹具、真实服务测试及依赖探测（环境档探针 + `prepare.py` 已交付）。
- [x] 核对语言可调用性与 C# 库能力，逐批退出旧测试（api-catalog 逐项记录 modeExpectation；旧项目已整体退出）。

## P5：Runtime、后端、LSP、集成与基准

- [x] 保留真实机制、生命周期、协议与架构验证，迁出公共行为（按目录机械迁移；等价性由默认档全绿支撑）。
- [x] 迁移 Benchmarks 全部 xUnit 测试并退出其测试项目身份（测试移入 Integration/Parser，`--validate` 可启动）。
- [x] 核验七项目各自发现及必要性能档（默认档七项目均非零发现；性能整档 214/214 通过，runId `20261212T050207Z-0517aef8`）。

## P6：组合、环境和平台

- [x] 完成定向、成对和有界性质测试以及生成器反例（Directed/Pairwise/Properties 三层；固定种子、前提、坐标二分缩小与复现工件）。
- [x] 支持容器服务和已有服务；实际探测 Python、native 与控制台依赖（Compose 容器 MQTT/MySQL/Postgres 已实跑并通过 10/10 严格门禁，runId `20261212T050900Z-1cbd924e`；本机已有服务 loopback/sqlite/jint/python/native/console 亦实测通过）。
- [x] 验证 Linux PR 默认档和三平台完整档（本地 Linux 容器默认档 runId `20261212T053236Z-b686c872`；远端最终 push 门禁 `48965588821` success；三平台完整档 `48965597762` 的 gate/macOS/Windows 三个作业全部 success，默认档各 4,611 行（4,609 通过 + 2 声明跳过），Windows 仅命中已登记 `DEF-WIN-EXTERN-LONG-IL`，无未登记失败，证据包 `conformance-evidence-linux` 与 `gate-evidence-{macos,windows}-latest` 已核对）。

## P7：退出与验收

- [x] 完成全部旧断言及文件归属，移除旧项目、旧四模式目录和脚本调用（旧项目/目录/runner 已移除；`audit_migration.py` 证明 742 个旧文件指纹/方法/断言归属，旧基线双跑与 TRX 对账无丢失）。
- [x] 同步 AGENTS.md、Docs、技能、CI 与运行入口。
- [x] 检查布局、覆盖、环境、性能、基线和完整证据（布局/覆盖/默认档/Linux 容器默认档/环境档/性能整档均通过；本机批次 5 后默认、严格、环境、性能四档全部退出码 0；远端 `48965597762` 三平台 TRX、summary 与门禁结果已回填 test.md，Linux 契约报告 PASS，Windows 已知缺陷精确匹配）。
- [x] 分别记录测试体系验收与严格产品正确性验收（见 [test.md](test.md) 结论与限制）。
