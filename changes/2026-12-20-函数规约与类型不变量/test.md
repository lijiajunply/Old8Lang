# 验收计划与记录

## 提案阶段

基线 efe1e643。只做资料核对和文档检查。原提案阶段未运行构建、xUnit 或 Rattle 编译器；以下实现阶段记录于 2026-12-21 补齐。

## 实现阶段实测（2026-12-21）

### 测试资产

- Parser：`tests/Old8Lang.Tests.Parser/Statements/ContractSyntaxTests.cs`、`tests/Old8Lang.Tests.Parser/Lexing/ContextualKeywordRegistryTests.cs`。
- 三后端一致性：`tests/Old8Lang.Tests.Backends/Contracts/{ContractTestHost,ContractCrossModeTests,TypeInvariantCrossModeTests,ContractStaticAndExportTests}.cs`。
- CLI 无执行与导出：`tests/Old8Lang.Tests.Integration/Contracts/ContractCliIntegrationTests.cs`。
- CLI / LSP 语义诊断：`tests/Old8Lang.Tests.LanguageServer/Services/ContractLanguageSupportTests.cs`、`ContextualKeywordLanguageServerTests.cs`。
- 共享文件 Conformance：`tests/TestFiles/Conformance/contracts/function_contracts.old8`（`CONTRACT-FN-001`）、`contracts/type_invariants.old8`（`CONTRACT-INV-001`），已登记 `manifest.json` 并由三模式进程内与 CLI 桥接执行。
- P2 示例消费者：`tests/Tools/contract_consumer.py` 与 `tests/Tools/test_contract_consumer.py`（从第一条 `requires` 提取边界，仅按声明的 `ensures` 下界生成断言，不推断精确返回值）。

### 命令与结果

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx` / `dotnet build Old8Lang.slnx -c Release` | 0 错误；2 条既有警告（`CompilerVisitor.ExpressionsAndValues.cs(3097) CS0162`、`DocumentFormattingHandlerTests.cs(311,9) xUnit2013`） |
| `python3 tests/Tools/test_contract_consumer.py -v` | 4/4 通过 |
| `dotnet test tests/Old8Lang.Tests.Parser/... --filter "FullyQualifiedName~ContractSyntaxTests\|FullyQualifiedName~ContextualKeywordRegistryTests"` | 71/71 通过 |
| `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~Contracts"` | 61/61 通过（含解释、IL、VM、VM 字节码往返与复核补修用例） |
| `dotnet test tests/Old8Lang.Tests.Integration/... --filter "FullyQualifiedName~ContractCliIntegrationTests"` | 5/5 通过（无执行导出、失败保留旧文件、三目标警告位置、`-s` 仅解析） |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/... --filter "FullyQualifiedName~ContextualKeywordLanguageServerTests\|FullyQualifiedName~ContractLanguageSupportTests"` | 17/17 通过（语义高亮与 checked/strict/dynamic 诊断） |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj` | 1284/1284 通过（2m45s） |
| `dotnet test tests/Old8Lang.Tests.Integration/... --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 75/75 通过 |
| `dotnet test tests/Old8Lang.Tests.Conformance/... --filter "FullyQualifiedName~ScenarioInventoryTests"` 后 `python3 tests/Tools/update_scenario_catalog.py` | 清单映射更新完成，未覆盖场景 0，映射率 0.9041 |
| `python3 tests/Tools/refresh_resource_index.py` 后 `python3 tests/Tools/check_layout.py` | 资源索引 1407 文件 / 1218 入口；布局检查通过 |
| 首轮门禁失败项修复后定向复跑 `dotnet test tests/Old8Lang.Tests.Backends/... -c Release --no-build --filter "FullyQualifiedName~VMBytecodeSerializationTests\|FullyQualifiedName~VMPerformanceSmokeTests\|FullyQualifiedName~VMValueRepresentationTests.ClosureUpValueWriteBackLoop\|FullyQualifiedName~Stage2_NamedTupleAndSpread"` | 68/68 通过（字节码 2.3 断言与 2.1 降级兼容 helper 更新；VM 仅在函数带契约时进入契约检查，恢复零分配热路径） |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（复核微调后最终门禁） | **exit 0**（run `20261221T040010Z-f357e6a9`）：Parser 1417、Conformance 1284、Runtime 405、Backends 2882 通过/2 跳过/0 失败、Libraries 170、LanguageServer 925、Integration 559；失败 0、基础设施错误 0 |

### 复核补修（2026-12-21）

审查提出的 5 项高优先级、3 项中优先级及补充项已修复并补测试：

- 解释器实例方法/构造器的契约字段读取按字段绑定帧与形参遮蔽状态区分，同名形参不再遮蔽 `this.field`；构造路径补设 `ParameterShadowedFields`。
- `PreconditionError` / `PostconditionError` / `InvariantError` 在语言层暴露 `.ContractOwner` / `.ClauseIndex` / `.ClauseText` / `.CallPosition`，三模式 `catch (e)` 可读取。
- VM 正常返回的契约出口检查移到 `defer` 执行之后；IL/VM 的类方法 defer 闭包保留类上下文，可写私有受约束字段；`finally` 抛错时跳过 `ensures` 并保留原异常。
- `ContractBinder.ValidateDefaultValue` 解包一元负号整数字面量；构造函数体校验排除与实例方法同名的形参/局部变量。
- 静态分析类方法副本保留 `ContractClauses` 并通过原始语法节点取绑定结果；类方法 `ensures` 与唯一 `init` 构造调用接入 `O8-CONTRACT-001/002`；顶层语句调用使用语句位置兜底。
- 解释器闭包拷贝补齐 `Contract` / `OwnerContract` / `ContractSyntax`；VM 入口校验全部契约形参（不再仅限谓词引用形参）；`CheckCommand` 导出异常兜底改为 `O8-CONTRACT-003`。
- 新增测试覆盖：负整数默认值、函数值别名契约、契约错误成员访问、非标量实参先报 `TypeError`、未引用形参严格标量、`finally` 抛错跳过 `ensures`、形参遮蔽字段、`defer` 恢复不变量与 `defer` 抛错后继续执行、构造期形参/方法同名、类方法与构造器静态检查、契约 IL 发射器分支清理；架构债记录到 `changes/Todo.md`。
- 后续微调：`ExecuteMethod` 透传 `instance.Position` 且 `FuncLangValue` 五参 `Run` 不再丢弃调用点位置，解释器外部方法契约错误的 `.CallPosition` 指向真实调用点；构造体遮蔽名收集改为“形参始终遮蔽 + 局部声明仅在其源码位置之后生效”，避免先调用实例方法后赋值同名局部被预收集放行。

### 手工探针

- `floorAt` 与 `Counter` 共享文件在 `-f` / `-il` / `-vm` 输出一致，包含 `PRECONDITION_ERROR`、`POSTCONDITION_ERROR`、`INVARIANT_ERROR` 捕获与退出码行为。
- `check invalid --emit-contracts old.json` 返回非零并保留原文件；脚本顶层 `PrintLine` 不执行。
- `--type-check strict` 对 `floorAt(4, -1)` 在 `-f` / `-il` / `-vm` 均在执行前报告 `O8-CONTRACT-001`，三目标位置一致。
- 实例方法规约直读 `this.count`（`requires` / `ensures`）与类型不变量跨三模式行为一致。

## 后续验收矩阵

| 阶段 | 用例 | 必须断言 |
|---|---|---|
| P0 | 同名函数、成员、变量，大小写、单词边界、字符串、注释、旧箭头及表达式体 | 原有 AST 与绑定不变，登记身份及位置正确 |
| P1 解析 | 空子句、逆序、缺右括号、跨行、多条件 | AST 顺序、源码位置、错误恢复。绑定阶段另测非 bool、调用、同名形参 |
| P1 入口 | 示例的负下界、默认值、递归、函数值调用、实参带计数 | 实参只算一次，体内计数不变，首个失败子句和错误码准确 |
| P1 出口 | 提前返回、参数改写、带计数的返回表达式、finally 抛错、体内异常 | 入口快照不变，正常返回只算一次，原异常不被覆盖，调用者能捕获规约错误 |
| P1 VM | 字节码保存重载后重跑违规输入 | 不丢检查、阶段、错误码及源码行 |
| P2 | 同名重载、重复导出、顶层写文件、无效源码 | 标识可区分，结果稳定，无执行副作用，失败不覆盖原文件 |
| P3 | 设计中的四行判定表 × 三档 × 三目标 | 逐条比较 CLI 与 LSP 位置和严重性，未知不拦截，运行时仍检查 |
| P4 | 构造失败、临时破坏后恢复、重入、异常后再调用、外部可写字段 | 入口和出口规则一致，原异常优先，拒绝不支持组合 |

## 执行顺序

每项新增语法先构建 `dotnet build Old8Lang.slnx`。依次用 `dotnet run --project apps/Old8Lang.App -- <模式> <用例>` 跑 -s、-f、-il、-vm，前一级未通过即停止。按 [测试指南 §4](../../Docs/TESTING_GUIDE.md#4-新语法的测试顺序) 补 Parser、Backends、Conformance 和 syntax-catalog。共享文件登记 manifest，负例断言阶段、错误码、行号。若改动作用域派生或模块装配，加跑 Integration 的 Architecture 测试。

最后运行 `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj` 和 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。各阶段在此追加实际命令、结果及失败项。
