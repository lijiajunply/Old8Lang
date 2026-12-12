# P0 基线审计、契约核对与运行预算报告

日期：2026-12-08（基于提交 `eb2ea12c`）。
关联清单：
- 语法清单：[syntax-catalog.json](../../Old8Lang.Tests/Conformance/Catalog/syntax-catalog.json)（62 项，覆盖 9 大语法族）
- API 清单：[api-catalog.json](../../Old8Lang.Tests/Conformance/Catalog/api-catalog.json)（786 项，含双向核对）
- 迁移映射表：[migration-map.json](../../Old8Lang.Tests/Conformance/Catalog/migration-map.json)（689 个 C# 测试文件 + 938 个 `.old8` 文件）
- 基线数据快照：[baseline-p0.json](../../Old8Lang.Tests/Conformance/Catalog/baseline-p0.json)

---

## 1. 现有测试断言抽样质量审计

针对 `Old8Lang.Tests`（689 个 C# 文件，8,060 个唯一可发现用例）与 `TestFiles`（938 个 `.old8` 文件）进行静态全量扫描与人工抽样复核，确认以下五类代表性质量风险：

### 1.1 仅校验“无异常”与宿主侧观察缺失
- **全量扫描**：180 个 C# 测试文件（占 26.1%）采用 `Assert.Null(Record.Exception(...))` 模式；启发式初筛约 888 个测试方法体内未直接出现 `Assert.`/`Verify` 调用（部分通过内部 helper 或语言内 `Assert` 完成）。
- **抽样复核 1（异步断言从未执行）**：`Old8Lang.Tests/Compiler/Async/AsyncFunctionTests.cs:11-44`（`BasicAsyncFunction_CompilesAndExecutesCorrectly`）中 `result <- main()` 未等待异步任务完成，仅断言 `result != null`；函数体内的 `await Task.Delay(100)` 与 `Assert.Equal("Data from server", data)` 在主流程返回前尚未执行，属于假绿风险。
- **抽样复核 2（纯语言内断言）**：`Old8Lang.Tests/Compiler/Expressions/ComparisonTests.cs:17-33` 仅校验 `Assert.Null(exception)`，完全依赖被测语言内部的 `Assert.Equal`，缺少宿主侧返回值/输出观察，若语言内断言实现出现共享缺陷无法在宿主侧检出。
- **抽样复核 3（静态全局配置污染）**：`AsyncFunctionTests.cs:34-39` 未声明 `[Collection("Sequential")]` 却直接修改 `Compiler.DebugOutputEnabled` / `Compiler.IlVerificationEnabled` 且无 `try/finally` 保护，在并行执行中存在污染其他 IL 测试的风险。

### 1.2 打印无检查（仅退出码 0）
- `TestFiles` 共 938 个 `.old8` 文件中，**300 个文件**仅有 `Print`/`PrintLine` 而无任何 `Assert.`（SyntaxTests 67、InterpreterTests 89、CompilerTests 73、VirtualMachine 71）；另有 **115 个文件**既无 `Assert.` 也无 `PrintLine`。
- 现有 `TestFiles/_test_runner_common.sh` 对正例仅校验 `exit_code == 0`，从不校验 stdout 内容。

### 1.3 任意非零通过与末行 `error` 标记误判
- **`.old8` 负例失真**：`TestFiles` 中共有 **85 个文件**在末行裸写 `error`（而非注释 `// error`），其中 **70 个位于运行时/编译期套件**（InterpreterTests 24、CompilerTests 23、VirtualMachine 23），例如 `TestFiles/InterpreterTests/g1_reject_closure_null_writeback.old8`。裸写 `error` 会先触发 `SyntaxError` 导致退出码非零，脚本直接判为 `PASS (expected failure)`，目标运行期/编译期错误路径根本未被执行（与 `changes/Todo.md` 记录一致）。
- **宽泛异常捕获**：17 个 C# 测试文件使用 `Assert.Throws<Exception>` 或 `Assert.ThrowsAny<Exception>`，未区分编译期/运行期阶段与错误码，存在“因其他意外异常通过负例”的风险。

### 1.4 大用例首错遮蔽
- 23 个跨模式测试文件（如 `CrossModeGrammarMatrixTests.cs`、`CrossModeApiMatrixTests.cs`、`StandardLibraryCrossModeImportTests.cs`）在单个 `[Fact]` 内串行调用解释 → IL → VM 且捆绑多个契约；任一前端失败立即中断，丢失后续模式观察证据，且难以按单一契约定位。

### 1.5 跨后端重复用例与辅助文件误执行
- **跨后端重复**：在 `Interpreter/`、`Compiler/`、`VirtualMachine/` 目录间存在 **129 组同名测试文件**（如 `ArithmeticTests`、`ArrayTests`、`AssignmentTests`、`AsyncGeneratorTests` 等），维护成本高且断言口径易漂移。
- **辅助模块误执行**：`TestFiles/InterpreterTests/modules/simple_math.old8` 与 `TestFiles/InterpreterTests/test_import_module.old8` 为被 `import` 的辅助模块，但当前 `run_interpreter_tests.sh` 使用 `find *.old8` 将其作为独立测试用例执行。

---

## 2. 文档与源码双向核对：待裁决契约清单

本次核对以 `Docs/Old8Lang.ebnf`、`Docs/Old8Lang_Grammar.md`、`Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md` 为文档入口，以 `GlobalFunctionInitializer.cs`、`InstanceMethodInitializer.cs`、`OfficialModules.cs`、`VmStaticClassRegistry.cs`、`StaticClassCompiler.cs` 为源码导出入口。

### 2.1 语法文档与支持矩阵冲突（15 处，详见 `syntax-catalog.json`）
1. **`Old8Lang_Grammar.md` §5.14–§5.17 过时标记**：托管库/C# DLL/P/Invoke 仍标 `[✅ | ❌ | ❌]` 或 `[✅ | ⚠️ | ⚠️]`，而权威矩阵 `MODE_SUPPORT.md §12` 已为三模式 ✅；Python/JS 标 `[✅ | ❌ | ❌]`，权威矩阵为 `[✅ | ❌ | ⚠️]`。
2. **`Old8Lang.ebnf` 缺口与过时项**：
   - 注释 #7 仍称泛型仅解释器模式（与 `MODE_SUPPORT.md §6/§7` 冲突）。
   - L459 `INT` 终结符正则误含小数分支 `/[0-9]*\.[0-9]+/`。
   - 缺少方括号列表推导式、LINQ 查询、对象解构赋值、预编译指令的独立产生式；`OPERATORS` 列表漏列 `??`、`?.`、`\|>`；`accessModifier` 缺 `protected`/`abstract`；`KEYWORDS` 含 `isnot` 而规则写 `"is" "not"`。

### 2.2 API 文档与源码导出差异（104 项待裁决，详见 `api-catalog.json`）
| 类别 | 数量 | 核对结论与待裁决事项 |
|---|---:|---|
| `undocumented_static_class_api` | 50 | `Assert`（24 方法）、`TestRunner`（13 方法）、`Mock`（12 方法）、`TaskScheduler.Default` 已在运行期与 `VmStaticClassRegistry` 公开，但 `API_REFERENCE.md` 未列完整签名；且 `StaticClassCompiler.cs` 仅显式支持 `Assert`/`Task`/`Thread`，`TestRunner`/`Mock`/`TaskScheduler` 在 IL 模式的契约需裁决 |
| `doc_scope_gap_tuple` | 42 | `InstanceMethodInitializer.cs` 为 `Tuple` 注册了 42 个通用 `ILangList` 方法，但 `API_REFERENCE.md §3.7` 仅列 `Get`/`Slice`/`ToList` |
| `undocumented_instance_method` | 6 | `TaskCompletionSource` 的 6 个实例方法（`SetResult`/`SetException`/`SetCanceled`/`TrySet*`）已注册并在 `MODE_SUPPORT.md §9` 声明三模式支持，但 `API_REFERENCE.md §3.9` 未列出 |
| `doc_scope_gap_dict` | 3 | `Dictionary` 注册了 `ToArray`/`ToTuple`/`ToDict`，`API_REFERENCE.md §3.4` 仅列 `ToList` |
| `doc_scope_gap_valuetype` | 2 | `IntSqrtMethod`/`DoubleSqrtMethod`（`.Sqrt()`）已在 `MODE_SUPPORT.md` 声明三模式支持，但 `API_REFERENCE.md §3.1` 未列出 |
| `doc_behavior_conflict` | 1 | `API_REFERENCE.md §2.6` 称全局 `Assert()` 在解释器抛普通异常不可捕获，而 `MODE_SUPPORT.md §16` 称 `Assert` 静态类三模式统一抛 `AssertionError`；需明确全局 `Assert()` 与静态类 `Assert.*` 的契约边界 |

> **已核实非差异项**：`API_REFERENCE.md §3.2` 中的 `String.Count` 经核实为 `StringLengthMethod` 的合法别名（`Names => ["Count", "count", "Length", "length"]`）；`Math.VectorAbs/Cos/Exp/Log/Sqrt/Tan` 在文档中以斜杠简写存在。另有代码 hygiene 项：`InstanceMethodInitializer.cs` 中 `Dictionary.DictToListMethod` 与 `Tuple.TupleToListMethod` 各重复注册了两次（P0 不改生产代码，记录备查）。

---

## 3. 已知缺陷、Skip 与环境依赖确认

### 3.1 现有 xUnit Skip（3 项，均属 CLR 不可捕获栈溢出）
1. `Compiler.Basic.ErrorHandlingTests.InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted`
2. `Compiler.Basic.ErrorHandlingTests.DeepRecursion_ThrowsStackOverflowException_WhenExecuted`
3. `Compiler.EdgeCases.UnexpectedInputsTests.StackOverflow_CompilesAndExecutesCorrectly`
- **处置方案**：P1/P4 迁入独立子进程隔离执行器，通过进程崩溃/超时或受控栈线程验证，消除长期 Skip。

### 3.2 已知产品缺陷（引用 `changes/Todo.md`，不计入通过率）
- 未复现的偶发/待复检项（4 项）：IL await 条件分支偶发空串；IL async 局部类实例快照 await NRE；IL 同步 lambda 内 await 静默跳过；VM async 内同步 lambda 捕获局部待复检。
- 确定性既有缺陷（15 项）：IL 带注解顶层全局/块局部/闭包写回非 null 错误类型守卫缺失；IL 无注解动态变量写 null 报 NRE；IL 未知类型注解非 null 放行；IL `list<int> <- null` 编译期拒绝；IL `del` 形参/外层后重绑定 null；IL `try/catch` 直接 `return` 无效 IL；IL 方法体内嵌套具名函数捕获 `this`；IL 无类型大整数乘法溢出截断差异；IL match 守卫内 `await` 不支持；IL 闭包捕获与 `is` 窄化交互；解释器内层具名函数逃逸写回报 `NAME_ERROR`；VM 同名嵌套函数按名冲突；VM 注解守卫 catch 污染操作数栈；VM Tuple/纯变量/类型模式绑定写穿外层或栈空；无剩余捕获旧解构不查 `const` 且 IL 写坏槽位；换行 `[` 歧义。
- 性能测试测量项（2 项）：`VMMemoryUsageTests` 两项全进程净内存断言受 GC 波动影响。

### 3.3 环境依赖分类
| 依赖标签 | 涉及特性/API | 隔离与验证策略 |
|---|---|---|
| `python_runtime` | `extern` Python (`PYTHONNET_PYDLL`) | 需 Python 3.10–3.13 动态库；纳入专用环境档，缺失报 `SkipEnvironment` 不算通过 |
| `js_runtime` | `extern` JavaScript (Jint) | 独立环境验证，IL 明确编译期拒绝 |
| `native_c_abi` | `extern` P/Invoke | 按平台（macOS/Linux/Windows）选择系统库或测试夹具库 |
| `temp_filesystem` | `File.*`、`Json*File`、CLI build/pack | 每模式独立临时目录，finally 清理 |
| `loopback_network` | `Net.*` (`SocketClient`/`HttpWebClient`/`WebSocketClient`/`MqttClientWrapper`) | 本地回环服务，禁止依赖公网 |
| `interactive_console` | `ReadLine`/`Input`/`Clear`/`Terminal.*`/`ColorfulTerminal.*` | 注入重定向流或子进程验证，归入互斥集合 |
| `sqlite_memory_or_db_env` | `Database.*` | 优先 `:memory:` SQLite；外部数据库服务归专用环境档 |

---

## 4. 运行成本实测与分档预算建议

### 4.1 P0 基线实测耗时（macOS 27.2.1，.NET SDK 11.0.100，Target `net10.0`，commit `eb2ea12c`）

| 套件 | 命令 | 用例/文件数 | 结果 | 实测耗时 |
|---|---|---:|---|---:|
| 全量构建 | `dotnet build Old8Lang.sln` | 22 项目 | 0 错误 / 14 警告 | 20.22 s |
| xUnit 默认档 | `dotnet test Old8Lang.Tests --no-build` | 7,899 | 7,896 通过 / 0 失败 / 3 跳过 | 55.34 s（TRX 53 s） |
| xUnit 性能档 | `dotnet test ... --settings performance.runsettings` | 210 | 210 通过 / 0 失败 / 0 跳过 | 32.72 s（TRX 31 s） |
| xUnit Architecture | `dotnet test ... --filter ...Architecture` | 74 | 74 通过 / 0 失败 / 0 跳过 | 0.22 s |
| 文件：语法 | `bash run_syntax_tests.sh --no-build` | 126 | 126 通过 / 0 失败 | 128.39 s |
| 文件：解释器 | `bash run_interpreter_tests.sh --no-build` | 318 | 318 通过 / 0 失败 | 345.46 s |
| 文件：IL | `bash run_compiler_tests.sh --no-build` | 285 | 285 通过 / 0 失败 | 292.92 s |
| 文件：VM | `bash run_vm_tests.sh --no-build` | 209 | 209 通过 / 0 失败 | 215.74 s |
| **四套文件合计** | — | **938** | **938 通过 / 0 失败** | **982.51 s（16m23s）** |

> **关键瓶颈定位**：`TestFiles/_test_runner_common.sh:107-114` 采用 `while` + `sleep 1` 轮询每个子进程是否存活。即使单个 `.old8` 文件实际只执行 ~150 ms，只要启动瞬间进程尚未退出即强制睡眠 1 秒，导致 938 个文件串行执行存在 **>= 938 秒**的硬性轮询下界。

### 4.2 分档预算与平台范围（供 P5 CI 落地）

| 档位 | 目标预算 | 覆盖范围 | 目标平台 | 超预算治理策略 |
|---|---:|---|---|---|
| **PR 默认确定性档** | ≤ 180 s（3 分钟） | Build + xUnit 默认档（含 `Conformance` 核心与 `PerformanceSmoke`）+ Architecture + 少量 CLI 冒烟 | `ubuntu-latest` | 共享文件用例经 P4 进程内 xUnit 桥接运行，不串行启动 938 个 shell 子进程；不删断言、不自动 Skip |
| **完整组合与文件档** | ≤ 600 s（10 分钟） | PR 档 + 扩展 pairwise/性质测试多 seed + 全量四级 `.old8` CLI 验收 + VM 字节码往返 | `ubuntu-latest`, `macos-latest`, `windows-latest`（主干/定时/发布） | P4 消除 `_test_runner_common.sh` 的 `sleep 1` 轮询下界，并按需分片并行 |
| **专用环境档** | ≤ 300 s（5 分钟） | Python/JS `extern`、原生 P/Invoke、回环网络、Database/ML 可选模块 | 具备对应运行时的专用 Runner | 缺失必需依赖时明确报失败或单列 `SkipEnvironment`，不计入通过率 |
| **性能/并发档** | ≤ 120 s（2 分钟） | `performance.runsettings`（`Performance` \| `PerformanceSmoke`） | 独立串行 Runner | 串行独立进程运行，避免与默认档争抢 CPU 与 GC |

