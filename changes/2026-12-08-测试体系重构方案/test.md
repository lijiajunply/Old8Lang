# 测试计划与验证记录

## 1. 本轮方案验证（2026-12-08）

范围：只读现状调查与方案文档编写，没有修改生产代码、测试代码、运行脚本或 CI。

已做静态检查：

- 按索引阅读 TESTING_GUIDE §1–§4/§6、DEVELOPMENT_WORKFLOW §1/§4.1、MODE_SUPPORT 支持矩阵与已知限制、API_REFERENCE 调用形式。
- 阅读跨模式语法/API 矩阵、模块导入测试、测试项目与 runsettings、SequentialCollection、Hosting 宿主入口、文件公共 runner 和 CI。
- 使用 `rg --files` 与 Python Path 递归统计现有源码和 `.old8` 文件，结果见 spec §2；不代表已运行或有效覆盖数。

没有运行 `dotnet build`、`dotnet test`、四套 `.old8` 脚本，也没有生成代码覆盖率。原因：本轮交付为方案，生产与测试实现未改；现有套件通过率、完整性和运行成本留待 P0 实测。不得将本文件作为重构完成或三模式已验证的证据。

文档最终校验：

- `git diff --check`：通过；新增五份文档另检尾随空白与 Markdown 围栏配对。
- Python 检查五个必需文件及其相对文件链接、本次新增 AGENTS/README 入口：通过。未对所有文档锚点做语义校验。
- 扩大检查至两个原有索引的全部相对文件链接时，发现两处既有失效目标：`Docs/ROADMAP.md` 与 `changes/2026-12-07-Todo确定性缺口修复方案/spec.md`；已记入 `changes/Todo.md`，未修复原链接，不将其计为本轮新增链接失败。
- 范围检查：仅新增五份方案文档、补两处索引入口和一条既有问题记录；未修改测试实现与生产代码。

## 2. 后续验证顺序（未执行）

1. P0 运行现有基线，记录版本、平台、环境、发现数、通过/失败/Skip、耗时与日志路径。
2. P1 验证框架反例必失败、真实三端试点正确通过；结果、类型、输出、副作用、错误阶段和隔离分别验证。
3. P2/P3 每批先检查清单与预期，再对照旧新套件；新增语法遵守解析 → 解释 → IL → VM 门禁。
4. P4 验证共享文件发现、入口/资源区分、预期输出、相对导入、末行标记准备、超时与崩溃分类、固定 seed 复现。
5. P5 验证 CI 过滤和发现数，主动制造缺映射/错误预期/未知差异确认失败，再恢复。
6. P6 运行全部适用档位，按 spec 逐条验收并记录未执行项，不以重试通过覆盖首轮失败。

## 3. 基线与收口命令（计划，尚未执行）

```bash
dotnet build Old8Lang.sln
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --list-tests
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --logger "trx;LogFileName=default.trx"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --collect:"XPlat Code Coverage"
```

文件套件从 TestFiles 目录按顺序运行（前级失败先处理，不继续新增语法验收）：

```bash
cd TestFiles
bash run_syntax_tests.sh
bash run_interpreter_tests.sh
bash run_compiler_tests.sh
bash run_vm_tests.sh
```

改变模块装配/作用域派生时另运行：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

未来公共套件的筛选命令由 P1/P5 在 Trait 实现后实测补入，当前不提供不存在入口的可执行承诺。默认 runsettings 与命令行过滤的 AND 关系必须验证，发现数为零不算成功。

## 4. 每阶段记录模板

记录日期/提交或工作区状态、契约范围、命令、平台/依赖、逻辑用例数、三端执行数、预期拒绝数、差异、失败、已知缺陷、环境未执行、耗时及产物路径。给出覆盖分母与缺口清单，最后说明本阶段是否满足门禁以及下一阶段是否可开始。

---

## 5. P0 实测基线与盘点验收记录（2026-12-08）

- **日期与工作区状态**：2026-12-08，基于提交 `eb2ea12c`；仅新增机器可读清单与 P0 审计报告，未修改任何生产代码或现有测试，未删除任何旧用例。
- **平台与依赖**：macOS 27.2.1（Build 26B131），.NET SDK `11.0.100`，目标框架 `net10.0`。
- **契约范围（P0 盘点分母，未宣称覆盖完成）**：
  - 语法清单：[syntax-catalog.json](../../Old8Lang.Tests/Conformance/Catalog/syntax-catalog.json) — **62 项**（覆盖 9 大语法族；含 15 处文档/EBNF 与 `MODE_SUPPORT.md` 冲突标注；已映射 0，状态 `Pending`）。
  - API 清单：[api-catalog.json](../../Old8Lang.Tests/Conformance/Catalog/api-catalog.json) — **786 项**（GlobalFunction 115、InstanceMethod 300、StaticClass 63、ModuleMethod 194、ModuleClassMethod 110、CliIntegration 4；经与源码双向核对发现 **104 项真实待裁决契约**，已映射 0，状态 `Pending`）。
  - 迁移映射表：[migration-map.json](../../Old8Lang.Tests/Conformance/Catalog/migration-map.json) — 689 个 C# 测试文件（`MigrateToConformance` 473、`KeepSpecialized` 179、`HybridKeepAndMigrateApi` 25、`PilotMigrationCandidate` 6、`Infrastructure` 3、`ReviewInP2P3` 3）+ 938 个 `.old8` 文件（`EntryTest` 901、`ModeSpecialized` 35、`HelperModule` 2；其中 85 个末行裸写 `error`，70 个在非语法目录）。
  - 审计与预算报告：[p0-audit.md](p0-audit.md)、基线快照：[baseline-p0.json](../../Old8Lang.Tests/Conformance/Catalog/baseline-p0.json)。
- **实测命令与结果**：
  1. `dotnet build Old8Lang.sln`：退出码 0，0 错误 / 14 警告，耗时 `20.22 s`。
  2. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --logger "trx;LogFileName=default.trx"`：**7,896 通过 / 0 失败 / 3 跳过**（总计 7,899），TRX 耗时 `53 s`（墙钟 `55.34 s`）。3 项 Skip 均为不可捕获栈溢出测试。
  3. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings --logger "trx;LogFileName=performance.trx"`：**210 通过 / 0 失败 / 0 跳过**，TRX 耗时 `31 s`（墙钟 `32.72 s`）。与默认档重叠 `PerformanceSmoke` 共 49 项，xUnit 去重可发现总数 **8,060**。
  4. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：**74 通过 / 0 失败 / 0 跳过**，耗时 `224 ms`。
  5. 四套 `.old8` 文件套件（`TestFiles/` 下 `--no-build` 顺序运行）：
     - `bash run_syntax_tests.sh --no-build`：**126/126 通过**，耗时 `128.39 s`
     - `bash run_interpreter_tests.sh --no-build`：**318/318 通过**，耗时 `345.46 s`
     - `bash run_compiler_tests.sh --no-build`：**285/285 通过**，耗时 `292.92 s`
     - `bash run_vm_tests.sh --no-build`：**209/209 通过**，耗时 `215.74 s`
     - 合计 **938/938 通过**，总耗时 `982.51 s`（瓶颈：`TestFiles/_test_runner_common.sh` 的 `sleep 1` 轮询导致单文件下界 >= 1 s）。
- **三端执行数 / 预期拒绝 / 差异 / 已知缺陷 / 环境未执行**：
  - 本阶段为 P0 基线与清单盘点，尚未构建 Conformance 三模式适配器（新框架三端执行数为 0）。
  - 已知缺陷引用 `changes/Todo.md`（15 项确定性既有缺陷 + 4 项未复现/待复检偶发项 + 2 项性能内存测量项），均已在清单与 [p0-audit.md](p0-audit.md) 中单列，不计入通过率。
  - 环境依赖（`python_runtime`、`js_runtime`、`native_c_abi`、`loopback_network`、`interactive_console`、`sqlite_memory_or_db_env`）已归类并制定分档预算。
- **门禁判定**：满足 `plan.md` P0 全部验收条件（清单候选完整、未裁决契约明确、基线可复现、未宣称覆盖完成、纯新增无测试删除）。**P0 已完成，下一阶段 P1（最小框架与代表试点）可开始。**


---

## 6. P1 最小框架与代表试点验收记录（2026-12-08）

- **日期与工作区状态**：2026-12-08，基于 P0 基线；仅在 `Old8Lang.Tests/` 下新增测试基础设施与 P1 试点用例，未修改任何生产代码，未删除任何旧用例（支持直接回滚）。
- **平台与依赖**：macOS 27.2.1，.NET SDK `11.0.100`，目标框架 `net10.0`。
- **新增交付物**：
  - 核心基础设施（`Old8Lang.Tests/TestInfrastructure/`）：
    - [ConformanceModels.cs](../../Old8Lang.Tests/TestInfrastructure/ConformanceModels.cs)：`ExecutionMode`（含独立 `VmRoundTrip` 变体）、`ExecutionStage`、`ExecutionStatus`、`ExecutionPolicy`（`FullRegression` / `StagedGate`）、严格类型化 `ObservedValue`（区分 `Int`/`Double`/负零/NaN/有序集合）、`ModeExpectation`、`ConformanceCase` 与诊断报告 `ConformanceReport`。
    - [ObservedValueConverter.cs](../../Old8Lang.Tests/TestInfrastructure/ObservedValueConverter.cs)：解释器/IL `LangValueType` 与 VM 原生对象到 `ObservedValue` 的无损类型归一化。
    - [CatalogRegistry.cs](../../Old8Lang.Tests/TestInfrastructure/CatalogRegistry.cs) & [CaseValidator.cs](../../Old8Lang.Tests/TestInfrastructure/CaseValidator.cs)：P0 清单加载与校验（拦截空套件、空观察预期、重复 `CaseId`、悬空 `FeatureIds`/`ApiIds`、缺少文档锚点的模式覆写）。
    - [BackendAdapters.cs](../../Old8Lang.Tests/TestInfrastructure/BackendAdapters.cs)：`IsolatedHostFactory`（经 `Old8HostBuilder` + `OfficialModules.RegisterAll(builder)` 构建隔离宿主，不调用 `InstallAsDefault()`）、`ConsoleCaptureScope`（互斥捕获 stdout/stderr/stdin、固定 `InvariantCulture`、分离 IL 编译器 `Info` 日志）、`IsolatedTempWorkspace`（每模式独立临时目录与 `finally` 清理）、`ExceptionClassifier`（仅解包已知包装器，严禁把未识别 `HostException`/超时/崩溃归为语言错误）、`InterpreterAdapter` / `IlAdapter` / `VmAdapter`（支持 `VmRoundTrip`）及 `OutOfProcessCliAdapter`（独立子进程执行，超时 `Kill(entireProcessTree: true)`）。
    - [ConformanceRunner.cs](../../Old8Lang.Tests/TestInfrastructure/ConformanceRunner.cs)：独立预期评估 + 共同契约跨模式差分比较 + 环境依赖探测 + `ConformanceAssert.Pass`。
  - 框架反例自测：[ConformanceFrameworkSelfTests.cs](../../Old8Lang.Tests/TestInfrastructure/ConformanceFrameworkSelfTests.cs)（16 项：覆盖全端同错、int/double 类型混淆、空输出退出 0、丢失文件副作用、错误阶段不对、不支持端意外成功、超时/崩溃/宿主异常不能冒充语言错误、单端失败不遮蔽后续模式、`StagedGate` 阻断、环境缺失单列 `SkippedEnvironment`、清理失败检测、清单/配置校验、真实三端故障注入）。
  - P1 代表试点：[P1PilotConformanceTests.cs](../../Old8Lang.Tests/Conformance/Pilot/P1PilotConformanceTests.cs)（15 项：11 项确定性三模式试点 + `StagedGate` 语法拦截 + `python_runtime` 缺失环境声明 + `OutOfProcess` 死循环超时杀进程树 + 套件清单校验）。
- **Trait 筛选入口（已实测）**：
  - `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "Category=Conformance"`（全部 P1 框架自测 + 试点，31 项）
  - `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "Category=Conformance&Phase=P1SelfTest"`（框架反例自测，16 项）
  - `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "Category=Conformance&Phase=P1Pilot"`（代表试点，15 项）
- **实测命令与结果**：
  1. `dotnet build Old8Lang.sln`：退出码 0，0 错误 / 0 警告，耗时 `0.97 s`（增量构建）。
  2. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "Category=Conformance"`：**31 通过 / 0 失败 / 0 跳过**，耗时 `2 s`（含 1.5 s 子进程超时验证；其余 30 项约 `0.5 s`）。
  3. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：**74 通过 / 0 失败 / 0 跳过**，耗时 `226 ms`。
  4. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build`（全量默认档）：**7,927 通过 / 0 失败 / 3 跳过**（总计 7,930，较 P0 基线净增 31 项，原有 3 项栈溢出 Skip 不变），耗时 `56 s`。
- **试点执行统计与覆盖说明**：
  - 逻辑试点用例数：11 项确定性三模式试点 + 1 项语法门禁反例 + 1 项环境缺失声明 + 1 项子进程超时隔离 = **14 项逻辑试点**（另 1 项批量清单校验 + 16 项框架自测）。
  - 真实后端执行数：11 项确定性试点全部执行 Interpreter / IL / VM（33 次），其中 3 项额外执行 `VmRoundTrip`（3 次），合计 **36 次确定性模式执行** + 1 次真实三端故障注入（3 次）+ 1 次子进程超时（1 次）= **40 次真实执行**；全部通过各自独立预期与跨模式差分，未出现未预期差异，每模式临时目录均独立且清理成功。
  - 试点期间检出的既有跨模式差异（按硬规则 6 不顺手改生产代码，已记入 `changes/Todo.md`）：
    1. 整数幂 `2 ^ 3` 返回类型三模式不一致（解释器/IL 返回 `Int(8)`，VM 返回 `Double(8.0)`）；
    2. VM 集合注解元素类型不匹配（`items:list<int> <- {1, "x"}`）在运行期抛未包装 CLR 异常而非 `Old8Exception`；
    3. `Docs/MODE_SUPPORT.md` 对 VM 32 位 `int` 溢出结果类型的表述（实际为 64 位整数 `Int(4294967293)` 而非 `Double`）。
  - 已知缺陷 / 环境未执行：`P1-ENV-PYTHON-001` 验证了缺少 `python_runtime` 时返回 `SkippedEnvironment` 且不计入通过率。
- **后续批次（P2/P3）迁移成本实测评估**：
  - 单条三模式确定性逻辑用例在进程内平均耗时约 **10–40 ms**（含三端独立宿主、独立解析与临时目录清理），30 项并发/顺序合计仅 **~0.5 s**，远低于 shell 子进程方案（P0 实测 >= 1 s/文件）。
  - 按 P0 清单 62 项语法特性（预计 ~250–350 条逻辑契约用例）和 786 项 API 入口（预计 ~450–600 条逻辑契约用例）估算：全量进程内 Conformance 套件总执行时间可控制在 **15–35 s** 内，完全满足 PR 默认确定性档 ≤ 180 s 预算。
  - 迁移主要工作量在于将现有 `CrossModeGrammarMatrixTests`、`StandardLibraryCrossModeImportTests` 及各后端重复用例拆解为带宿主侧类型化观察（`ObservedGlobals` / `ExpectedStdout` / `ObservedFiles`）的独立契约行，并逐条核对错误阶段与既定差异文档锚点。
- **门禁判定**：满足 `plan.md` P1 全部验收条件（试点正确结果通过、故意错误与 16 类框架反例必失败、独立宿主/临时目录/子进程超时隔离可用、旧套件零删改且全量默认档 0 回归）。**P1 已完成，下一阶段 P2（语法行为迁移与缺口补齐）可开始。**
