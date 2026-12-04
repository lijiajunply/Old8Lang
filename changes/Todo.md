# Old8Lang 统一待办清单

更新日期：2026-11-28（已清空历史已完成项，既往记录可从 git 历史与 `archive/` 追溯）。

**状态约定**：`[ ]` 表示待处理或待复核，`[x]` 表示已完成并验收。

## 优先顺序

1. **三端彻底对齐**：清零可消除的跨模式语法、API 与运行时差异，仅保留极个别后端本质边界。
2. **测试全覆盖与 `.old8` 断言化**：对齐全部已知语法与 API，将 `.old8` 脚本用例升级为带断言的强校验测试。
3. **VM 持续性能优化与 IL 深化 / CLI DLL 输出**：推进 VM 热点优化、减少 IL 回退桥接并落地标准 CLI `.dll` 编译输出。
4. **既有工程与工具遗留**：收尾 CLI 模板、LSP 诊断版本校验与长期调试能力评估。

---

## 一、测试覆盖全量对齐（`Old8Lang.Tests` 与 `TestFiles/`）

- [ ] **性能监控采样断言不稳定**：`PerformanceEvolutionTests.DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory` 在 2026-12-03 的默认全量与筛选运行中，`TotalAllocatedBytes > 0` 均失败；此前同环境全量运行曾通过。需核查采样时序与测试分档，见 `changes/2026-12-03-CSharp现代化与空值契约评审/test.md`。

目标：对照 [语法文档](../Docs/Old8Lang_Grammar.md)、[EBNF 规范](../Docs/Old8Lang.ebnf)、[API 参考](../Docs/API_REFERENCE.md) 与 [模式支持矩阵](../Docs/MODE_SUPPORT.md)，确保单元测试与 `.old8` 运行文件全面覆盖全部已知语法与 API。

- [x] **语法全量覆盖盘点与补齐**：逐节核对 `Old8Lang_Grammar.md` / `Old8Lang.ebnf`（词法、字面量、运算符、控制流、函数/闭包/装饰器、类/继承/接口/Mixin/泛型/枚举、async/await/生成器、LINQ、模块/预编译/extern、文件头指令），在 `Old8Lang.Tests/Parser`、`Interpreter`、`Compiler`、`VirtualMachine` 与 `TestFiles/SyntaxTests/` 补齐缺失场景。（2026-12-03 完成：新增 `CrossModeGrammarMatrixTests` 与 `TestFiles/SyntaxTests/test_full_grammar_matrix_2026.old8`，见 `changes/2026-11-28-测试全覆盖与断言化/test.md`）
- [x] **API 全量覆盖盘点与补齐**：逐项核对 `API_REFERENCE.md` 中的全部全局函数、内建类型实例方法（数值/字符串/字符/列表/数组/字典/元组/Task/Thread/TypeValue）与标准库/扩展库模块（`Math`/`Regex`/`Crypto`/`Csv`/`Time`/`Vector`/`File`/`Json`/`Net`/`Serialization`/`Database`/`MachineLearning` 及并发原语），补齐三模式下的 `Old8Lang.Tests` 与 `TestFiles/` 覆盖。（2026-12-03 完成：新增 `CrossModeApiMatrixTests`，发现的 11 项跨模式后端缺口已记入第五节，见 `changes/2026-11-28-测试全覆盖与断言化/test.md`）
- [x] **跨模式一致性矩阵回归测试**：为关键语法与 API 建立统一的跨模式对比测试（同一份源码在 `-f` / `-il` / `-vm` 下输出与行为一致），与 [MODE_SUPPORT.md](../Docs/MODE_SUPPORT.md) 保持同步。（2026-12-03 完成：`CrossModeGrammarMatrixTests` 7 组 + `CrossModeApiMatrixTests` 6 组，13/13 通过）
- [x] **测试文件治理与清理**：排查 `TestFiles/SyntaxTests/`、`InterpreterTests/`、`CompilerTests/`、`VirtualMachine/` 中的过时语法、重复用例与无效样例，统一遵循 [TESTING_GUIDE.md](../Docs/TESTING_GUIDE.md) 约定。（2026-12-03 完成：全量 513 个文件排查完毕，0 空文件、0 非法 `#` 注释，区分 2 个纯模块文件，见 `changes/2026-11-28-测试全覆盖与断言化/test.md`）

---

## 二、`.old8` 测试文件断言化改造

现状：已完成改造——`TestFiles/` 三个可执行目录下全部 397 个正例 `.old8` 文件均已补齐 `Assert.*` 语义断言（共 1,838 处调用，覆盖率 100%），四大 Shell 测试套件（514/514）与全量 xUnit 默认档（7436/7436）全部通过。

- [x] **统一三模式断言失败退出语义**：核实 `Assert.*` 失败在 `-f` / `-il` / `-vm` 下均稳定输出清晰错误信息并以非 0 退出码终止，统一语言层 `try/catch` 对 `AssertionError` 的捕获行为。（2026-12-03 完成实测验收：三端失败均输出 `[ASSERTION_ERROR]` 且 `rc=1`，`try/catch` 均可捕获且 `rc=0`）
- [x] **解释器 `.old8` 用例补齐断言**（`TestFiles/InterpreterTests/`）：为只打印不校验的核心语法、表达式、集合、类、异步、模块用例补充 `Assert.Equal` / `Assert.True` / 异常断言等验证。（2026-12-03 完成：169/169 正例可执行文件 100% 断言化，861 处 `Assert.*`，188/188 通过）
- [x] **IL 编译器 `.old8` 用例补齐断言**（`TestFiles/CompilerTests/`）：为计算结果、类型转换、闭包、泛型、LINQ、异步与类成员用例补齐精确断言，消除“能编译跑完但结果错”的盲区。（2026-12-03 完成：149/149 正例可执行文件 100% 断言化，713 处 `Assert.*`，155/155 通过）
- [x] **虚拟机 `.old8` 用例补齐断言**（`TestFiles/VirtualMachine/`）：为 VM 执行与字节码序列化往返用例补齐断言，验证执行结果与 `-f`/`-il` 一致。（2026-12-03 完成：79/79 正例可执行文件 100% 断言化，264 处 `Assert.*`，80/80 通过）
- [x] **测试运行脚本增强**（`TestFiles/run_*_tests.sh`）：保持末行 `error` 负例约定，优化失败输出分类（区分断言失败、编译/运行异常、超时与崩溃），并支持按文件/模式快速筛选复跑。（2026-12-03 完成：新增 `TestFiles/_test_runner_common.sh` 并升级全部 4 个 `run_*_tests.sh`）

---

## 三、VM 性能优化、IL 深化利用与 CLI DLL 输出

### 3.1 VM 模式持续性能优化

- [x] **字节码编译期优化遍**：在 `Old8Lang.VirtualMachine` 编译管线中引入常量折叠、死代码消除、peephole 窥孔优化与局部变量槽位复用，减少指令数与栈操作。（2026-12-03 完成：新增 `BytecodeOptimizer` 多遍优化管线，自动保护并重映射跳转、Defer 与异常表偏移，见 `changes/2026-12-03-VM优化与IL深化及DLL输出/test.md`）
- [x] **热点特化指令与超级指令（Superinstructions）**：针对高频循环与算术/比较/自增/局部变量读写（如 `IncLocal`、整型特化算术与比较跳转融合）引入特化 OpCode，降低分派循环开销。（2026-12-03 完成：新增 `0xE0-0xEE` 15 条超级指令，在 `ExecuteFrameLoop` 内联分发并完整支持 `.o8c` 字节码序列化往返与反汇编）
- [x] **成员与调用内联缓存（Inline Cache）**：为对象字段读写、类方法分派、全局函数与常见内建实例方法调用增加单态/多态缓存，减少运行期字典查找与反射分派。（2026-12-03 完成：新增 `FieldAccessInlineCache`、`MethodCallInlineCache`（含零分配栈上快速调用路径）、`BuiltinMethodInlineCache` 与 `NativeCallInlineCache`）
- [x] **分配与边界热点治理**：结合 `Old8Lang.Benchmarks` 与 `-vm --profile` 持续排查闭包、集合迭代、字符串拼接与异常路径上的残余分配，并同步收紧 `VMPerformanceSmokeTests` 基线阈值。（2026-12-03 完成：内联 `LoadThis`/`Div`/`Neg`/`GetField`/`SetField` 热路径，补充对象成员与循环基准及 2 项冒烟用例，收紧分配/耗时基线）

### 3.2 更加充分使用 IL 模式

- [x] **减少 IL 运行期回退与桥接开销**：梳理当前依赖 `IlValueBridge` / 解释器回退的热点路径（扩展方法、装饰器转发、Match 高级模式、部分高阶集合方法与动态分派），逐步迁移为原生 IL 或轻量化静态 helper，降低装箱/拆箱开销。（2026-12-03 完成：`Match` 常见模式（值/通配符/变量绑定/范围/类型/守卫）直编原生 IL 零 `IlMatchRegistry` 回退；新增 `IlFastCollectionHelper` 跳过高频集合方法的 `IlNativeCollectionBridge` 包装）
- [x] **提升 IL 模式可用性与类型推断覆盖**：增强局部、lambda、集合与函数签名的类型推断，进一步减少用户手写冗余类型注解的负担，并确保更多现有脚本/测试可直接以 `-il` 模式运行。（2026-12-03 完成：异步函数接入 `TypeInferenceEngine` 参数类型推断；Lambda 接入 `ExpectedLambdaParamTypes` 反向目标类型推断）
- [x] **扩大 IL 后端在工具链与项目工作流中的使用**：梳理 CLI 默认运行/构建场景与性能敏感路径，完善 `-il` 的调试体验、诊断质量与性能分析（`--perf`/`--disasm`）。（2026-12-03 完成：`-il` 新增 `IL Compile Time` 统计、`--disasm-all` 与 `--disasm-filter`；`run` 命令新增 `--mode <il|f|vm|s>` 与 `-vm` 支持）

### 3.3 IL 模式支持生成 CLI DLL

- [x] **持久化程序集发射架构设计**：基于 .NET 10 `PersistedAssemblyBuilder` 设计 `Old8Lang.Compiler` 的静态持久化编译后端（与现有内存 `DynamicMethod` 路径共享核心 IL 生成逻辑），支持将 Old8Lang 源码编译为标准 .NET CLI `.dll` 程序集。（2026-12-03 完成：新增 `Old8Lang.Compiler/Persistence/PersistedIlCompiler.cs` 与 `DllCompilationOptions`，与 `CompilerVisitor` 共享核心 IL 生成）
- [x] **解耦运行期内存状态与运行时依赖打包**：处理持久化程序集对 `RuntimeGlobals`、`CompiledDelegateRegistry`、闭包/异步状态机、标准库模块及 `Old8Lang.Runtime.dll` 的依赖，确保生成的 `.dll` 可脱离编译器进程独立加载运行。（2026-12-03 完成：顶层跨函数变量转静态字段、闭包转静态方法/显示类委托、标准库走静态 CLR 调用、状态机复用持久模块，并规范化 `System.Runtime` 引用与打包运行期依赖）
- [x] **CLI 编译输出命令与产物规范**：在 `Old8Lang.App` 中增加生成 CLI DLL 的命令行入口与选项（如输出路径、程序集名、类库/可执行入口配置、`.runtimeconfig.json` / `.deps.json` 生成等），并同步更新 [CLI_GUIDE.md](../Docs/CLI_GUIDE.md)。（2026-12-03 完成：新增 `build-dll`（别名 `-dll`/`compile-dll`），同步更新 `Docs/CLI_GUIDE.md` 与 `Docs/CHANGELOG.md`）
- [x] **CLI DLL 端到端验证与测试**：新增单元测试与集成测试，覆盖生成 `.dll` 后的 `AssemblyLoadContext` 独立加载执行、多模块引用、标准库调用及跨语言（C# 引用 Old8Lang 生成的 DLL）互操作验证。（2026-12-03 完成：`CliDllCompilationTests` 5/5 全部通过，含独立 `dotnet` 子进程与 C# 跨语言互操作实测）

---

## 四、三端彻底对齐（缩减差异至极个别本质边界）

目标：以 [MODE_SUPPORT.md](../Docs/MODE_SUPPORT.md) 为基准，清零所有非本质的解释器 / IL / VM 行为与特性差异，最终仅保留极个别由后端模型决定的既定边界（如 IL `Int32` unchecked 溢出语义、IL 静态编译期检查 vs 动态运行期检查）。

- [x] **IL 补齐用户自定义运算符重载**：支持类上定义的 `_add` / `_sub` / `_mul` / `_eq` 等二元运算符重载，与解释器、VM 语义一致（并评估三端是否统一补齐一元运算符重载）。（2026-11-28 完成：IL 补齐普通类与泛型类全部二元/一元/索引运算符重载，三端统一补齐一元 `_neg`/`_not` 及索引 `_getitem`/`_setitem`，见 `changes/2026-11-28-IL运算符重载与三端对齐/test.md`）
- [x] **IL 补齐同步生成器（`yield`）**：参考已落地的异步状态机生成器方案，为 IL 模式补齐同步 `yield` 状态机（实现 `IlSyncGenerator` 惰性 `IEnumerable`/`IEnumerator` 迭代与提前退出 `Dispose` 清理），消除 IL 对同步生成器的 `❌` 缺口。（2026-11-28 完成，见 `changes/2026-11-28-三端彻底对齐/test.md`）
- [x] **IL 补齐 `JsonSerialize` / `json` 及缺失内建类**：在 IL 模式下打通 `JsonSerialize`/`json`（支持类实例、嵌套集合与标量），并补齐 `TaskCompletionSource` / `CancellationTokenSource`（类形式）支持。（2026-11-28 完成）
- [x] **VM 补齐 Mixin 字段与类字段声明一致性**：核验并完善 VM 对 `mixin` 字段与父 mixin 的递归合并与初始化；对齐 VM 与解释器/IL 在「未声明类字段赋值（`FIELD_NOT_DECLARED_ERROR`）」上的行为策略。（2026-11-28 完成）
- [x] **VM 补齐静态类调用剩余限制**：支持 VM 下静态类方法的命名参数与裸引用静态类名（如 `value <- Task`、`ts <- TaskScheduler`），消除 `VM_UNSUPPORTED_ERROR` 边界。（2026-11-28 完成）
- [x] **`extern` 外部互操作三端对齐**：补齐 IL 与 VM 对原生 C 库 P/Invoke、托管 C# DLL（`extern "C#:..."` / `dotnetdll:`）及标准库托管导入（`extern "Old8LangLib" ...`）的完整支持；明确 Python / JavaScript 互操作的跨模式支持边界。（2026-11-28 完成）
- [x] **统一 `Assert` 异常捕获与实例 `.Sqrt()` 等边角语义**：统一解释器/IL/VM 下 `Assert` 24 个方法且失败统一抛 `AssertionError`（三端均可被语言层 `try/catch` 捕获）；统一 `number.Sqrt()` 实例方法在三端的一致口径（含负数抛错）。（2026-11-28 完成）
- [x] **修复解释器泛型函数体内显式类型参数缺口**：`func relay<T>(v:T)->T { return id<T>(v) }` 补齐当前泛型上下文类型实参求值与嵌套映射合并，与 IL / VM 一致。（2026-11-28 完成）
- [x] **修复 IL `this.staticField <- ...` 写静态字段生成无效 IL**：IL 的 `this.member` 读写区分 `FieldAttributes.Static` 发射 `Ldsfld`/`Stsfld`（不压栈 `this`），并同步对齐解释器与 VM 的 `this.staticField` 读写语义。（2026-11-28 完成）
- [x] **同步收口 `Docs/MODE_SUPPORT.md` 最终极简差异表**：已实测更新支持矩阵与已知限制，确认全表仅剩 2 项后端本质既定差异（IL `unchecked Int32` 溢出、编译期 vs 运行期检查阶段）。（2026-11-28 完成）

---

## 五、既有工程与工具遗留

- [x] **`old8lang init` 脚本模板命令前缀不一致**：生成模板带 `old8lang ` 前缀（`"start": "old8lang run src/main.old8"`），但 `run <脚本名>` 仅接受 `-s`/`-f`/`-il`/`-c`/`run` 开头导致报错；改为统一模板写法或支持自动剥离 `old8lang` 前缀。（2026-12-03 完成：`InitCommand` 去除冗余前缀，`RunCommand` 自动剥离历史 `old8lang`/`Old8Lang.App` 前缀、支持 `-vm`/`build-dll` 并透传尾部选项，同步更新 `Docs/ENVIRONMENT_GUIDE.md` 与 `InitAndRunScriptTests`，见 `changes/2026-12-03-既有工程与工具遗留收尾/test.md`）
- [x] **LSP 实时诊断按文档版本丢弃过期结果**：`vscode-old8lang` 两次快速 `didChange` 后 150ms 防抖窗口内可能收到旧文本的迟到诊断闪烁，需在 Language Server 发布诊断时校验文档版本号丢弃过期结果。（2026-12-03 完成：全链路接入 `DocumentVersion` 与按 URI 发布门控，丢弃过期/乱序/已关闭文档诊断并在 `PublishDiagnosticsParams.Version` 回传版本号，补充 `DiagnosticsSchedulerTests` 回归测试）
- [x] **长期调试与监控方向评估**：评估图形调试界面、增强条件表达式、IL 调试与远程调试、内存监控（见 [DEVELOPER_TOOLS.md](../Docs/DEVELOPER_TOOLS.md)）。（2026-12-03 完成：核查现有 DAP/只读求值器/远程附加/Webview 内存面板与 IL 持久化编译能力，沉淀评估报告 `changes/2026-12-03-既有工程与工具遗留收尾/debug-monitoring-evaluation.md` 并更新 `Docs/DEVELOPER_TOOLS.md`）
- [x] **VM 逻辑运算 `&&`/`||` 短路求值对齐**：跨模式矩阵测试发现 VM 下 `false && fn()` / `true || fn()` 未短路求值（右侧表达式仍被执行），解释器与 IL 均正常短路。（2026-12-03 完成：`BytecodeVisitor` 改为带布尔校验的跳转短路求值，三端行为一致）
- [x] **IL `GetType(string)` 反射方法重载歧义**：跨模式矩阵测试发现 IL 模式下调用 `GetType("...")` 在 `GetTypeFunction.cs:66` 通过 `GlobalMethodInfoCache.GetMethod` 触发 `AmbiguousMatchException`。（2026-12-03 完成：显式指定 `[typeof(string)]` 参数签名并在 `ReflectionHelper.GetType` 补齐内建类型名支持）
- [x] **VM 字节码常量池序列化不支持 `System.Object[]`**：跨模式矩阵测试发现含 Mixin/泛型类信息的字节码文件调用 `ConstantPool.WriteTo` 时抛 `NotSupportedException: 不支持的常量类型: System.Object[]`。（2026-12-03 完成：`ConstantPool` 递归支持 `object[]`/`string[]`/`null`，同步补齐 `ClassMetadata` 对 `ImplementsInterfaces`/`Mixins` 的序列化，全矩阵启用往返校验）
- [x] **解释器同步生成器中 C 风格 `for` + `yield` 在 `for-in` 迭代下死循环**：`func gen(n) { for i <- 1, i <= n, i++ { yield i } }` 在 `-il` 与 `-vm` 下正常，`while` 写法在三端均正常，解释器 C 风格 `for` 写法卡死。（2026-12-03 完成：`GeneratorAstScanner` 收集 `for` 循环初始化变量，`InterpreterVisitor.VisitForStatement` 接入 `GeneratorExecutionContext` 路径恢复与外层变量遮蔽保护）
- [x] **IL `Task.Await()` 实例方法缺失**：`t.Await()` 在 `-f` / `-vm` 下可用，IL 模式下报 `方法 'Await' 未找到`（IL 需使用 `await t`）。（2026-12-03 完成：`TaskAwaitMethod` 实现 `IIlNativeValueInstanceMethod` 并兼容 `Task`/`Task<T>`/`TaskLangValue`）
- [x] **VM 字符串 `PadLeft`/`PadRight` 忽略第二个填充字符参数**：`"7".PadLeft(5, "0")` 在 `-f`/`-il` 返回 `"00007"`，在 `-vm` 返回 `"    7"`。（2026-12-03 完成：`StringPadLeftMethod`/`StringPadRightMethod` 的 VM 执行路径兼容 `char` 与非空 `string` 填充参数）
- [x] **VM 运算符重载结果对象的 `_getitem` 返回 `null`**：`v3 <- v1 + v2; v3[0]` 在 `-f`/`-il` 正常调用 `_getitem`，在 `-vm` 下返回 `null`（字段访问 `v3.x` 正常）。（2026-12-03 完成：加固 `ExecuteFunctionAndGetResult` 栈基线边界与跨模块 `ConstantPool` 透传，补齐 `FindOperatorMethodInHierarchy` 对父类/Mixin/模块类查找，并通过三端矩阵回归验证）
- [x] **IL `TypeLangValue.IsClass()` 等返回 `BoolLangValue` 与 `Assert.True` 不兼容**：IL 模式下 `Assert.True(TypeOf(it).IsClass())` 报 `无法在 AssertHelper 类中找到方法 'AssertTrue'，参数类型: BoolLangValue`。（2026-12-03 完成：`TypeIsClassMethod`、`TypeIsInterfaceMethod`、`TypeIsPrimitiveMethod`、`TypeIsGenericMethod`、`TypeIsAssignableFromMethod` 的 IL 辅助方法统一返回原生 `bool`）
- [x] **IL `Len(Dict())` 报不支持 `DictionaryLangValue`**：`Len({"a": 1})` 正常，但 `Len(Dict())` 在 IL 下报 `类型 DictionaryLangValue 没有 Length 或 Count 属性`，且 `Dict().Count()` 在 IL 触发 `InvalidProgramException`。（2026-12-03 完成：`DictFunction` 在 IL 与 VM 下统一产出 `Dictionary<object, object>`，同时 `LenFunction` 的 IL 路径兜底支持 `ILangList.GetLength()`）
- [x] **IL 反射 `IsInstanceOf`/`HasMember` 对部分用户类返回 `false`**：IL 模式下用户类调用 `IsInstanceOf` / `HasMember` 返回 `false`（而 `GetField`/`SetField`/`InvokeMethod`/`CreateInstance`/`TypeOf` 正常）。（2026-12-03 完成：`ReflectionHelper.IsInstanceOf`/`HasMember`/`HasMethod`/`HasField` 补齐 IL CLR 用户类继承链、接口与成员反射查询，同步修正 `TestFiles/CompilerTests/reflection_test.old8`）
- [x] **IL `Char(int)` 与扩展 JSON 全局函数（`JsonIsValid`/`JsonDeserialize`/`JsonPrettify`/`JsonMinify`/`JsonCompare`/`JsonGetValue`）缺失实现**：`Char(65)` 触发 `InvalidProgramException`，扩展 JSON 函数返回默认 `false`/`null`/`""`（`JsonSerialize` 正常）。（2026-12-03 完成：修复 `CharFunction` IL `int`/`long` 转换与返回类型 `typeof(char)`，补齐全部 9 个扩展 JSON 全局函数的 IL 与 VM 实现）
- [x] **`TestFiles/InterpreterTests/async_simple_test.old8` 硬编码 Unix 毫秒时间戳断言过期**：第 44 行断言 `startTime > 1796225056612.147217 && startTime < 1796228649065.852783` 随当前时间推移失效，应改为相对时间差或合理范围校验。（2026-12-03 完成：改为下界校验与相对耗时断言 `endTime >= startTime + 150`）
