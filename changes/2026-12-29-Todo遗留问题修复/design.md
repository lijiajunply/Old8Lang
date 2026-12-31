# 方案：清理 Todo 遗留问题

[需求](spec.md) · [计划](plan.md) · [清单](task.md) · [验证](test.md)

## 1. 总体思路

90 条问题按**根因与代码位置**而不是按 Todo 的模式分节来分组。同一根因在三端各有表现时放进同一个工作包（WP），一次定契约、三端依次修，避免同一段校验逻辑被改三遍。

| WP | 主题 | Todo 条目数 | 主要代码位置 | 风险 |
|---|---|---|---|---|
| A | 低风险单点修复 | 8 | `libs/Old8LangLib/Csv.cs`、`DoubleLangValue`、`SyntaxTestCommand`、`Old8Lang.CodeGen`、文档 | 低 |
| T | 测试与门禁稳定性 | 6 | `tests/Tools/run_tests.py`、Backends 偶发用例、场景关联 | 低 |
| B | 解析器与预处理 | 4 | `ExpressionParser`、`PrimaryParser`、模块加载的预处理入口 | **高：改变用户代码结果** |
| C | 数值与运算符语义 | 6 | 三端算术、集合聚合、IL 类型推断 | **高：改变用户代码结果** |
| D | 类型校验与注解 | 17 | Runtime 类型校验、`IlClassInstance`/`IlDynamicIntrinsics`、VM `CallDynamic`/回调入口、`StaticSemanticAnalyzer` | 高：涉及 IL 特化快路径 |
| E | 作用域、闭包、推导式与生成器 | 10 | 解释器作用域派生、VM 推导式与上值捕获、生成器状态机 | 中 |
| F | 函数、类与访问控制 | 10 | 三端方法分派、私有访问判定、字段初始化、字节码格式 | 中：VM 字节码版本升级 |
| G | 异常、资源释放与控制流 | 12 | `using`/`defer`/`finally`、异常包装、IL 递归保护、VM 异步生成器关闭 | 中 |
| H | 宿主互操作、任务与模块 | 10 | `TupleLangValue`、宿主任务适配、命名实参、模块别名读取 | 中 |
| I | 错误定位与错误码统一 | 7 | 调用节点位置、VM 源码上下文、错误码映射 | 中：牵动大量负例行号 |

合计 90 条，逐条归属见 [task.md](task.md)；附录 §5 的已登记缺陷不计入此数。WP 内部仍按 语法 → 解释 → IL → VM 推进。

## 2. 裁定清单（已确认）

以下 16 项覆盖 Todo 中标明「须先确定/待裁定」的条目与严格档的 6 个 `Contract.Undecided` 用例。维护者已于 **2026-12-30** 全部确认（R1–R15 按推荐结论，R16 选禁止；原[契约专项裁定表](../../archive/2026-12-23-语言契约测试体系/design.md#6-裁定表)已归档不回写，以本节为准）。开工后据此将 `Undecided` 用例改为断言。

| 编号 | 问题 | 裁定结论 | 依据 | 需改动的模式 |
|---|---|---|---|---|
| R1 | CMD-056 启动前 `Thread.Cancel()` 再 `Start()` | `Start()` 不报错，主体不执行，状态为已取消，`Join` 立即返回 | C#：预先取消令牌的 `Task.Run` 不抛出，任务直接为 Canceled | VM |
| R2 | CMD-057 `Assert.Throws` 回调内断言失败 | 断言失败原样上报，不算「抛出了异常」 | 避免假通过；VM 现状 | 解释器、IL；先扫描依赖旧行为的测试 |
| R3 | `Task.Run`、`Filter` 等回调抛出字符串，`catch` 得到的类型 | 与 CMD-103/104 一致：得到原值 | 维护者 2026-12-25 对异步函数与 `Map` 的裁定的延伸 | VM（`Task.Run`）；解释器、VM（`Filter` 等） |
| R4 | `using` 释放时 `dispose()` 抛出的异常 | 向外传播；若块体已有异常，释放异常取代它（与 C# 相同）。`dispose()` 内可读模块变量 | C# | 解释器、IL |
| R5 | `{"x": "s"} as Pt`（`x:int`）的错误类型 | `TYPE_ERROR` | 与字段写入 CMD-010 一致 | 解释器、VM、IL（非字面量初值） |
| R6 | `double` 字段写入整数 | 转为 `double`，`x / 2` 得 `1.5` | 与 CMD-009 变量、形参一致；C# | 全部 |
| R7 | 函数类型变量实参数量错误的错误码 | `ARGUMENT_ERROR` | 与普通函数调用一致 | IL |
| R8 | 内置函数参数个数不符的错误码 | `ARGUMENT_ERROR` | 与解释器、VM 及普通函数一致 | IL |
| R9 | `x <- "s"` 后 `x++` | `INVALID_OPERATION_ERROR` | 与 CMD-092 表达式形式一致 | 全部 |
| R10 | lambda 块体内的 `yield` | 允许，lambda 成为生成器 | 规则 3：生成器参考 Python；IL、VM 已支持 | 解释器 |
| R11 | 缺失扩展方法 / 未重载运算符的错误码 | `ATTRIBUTE_ERROR` / `INVALID_OPERATION_ERROR` | 名称查找参考 Python `AttributeError`；解释器与 IL 现状 | VM |
| R12 | CMD-106 `ShowValues` 输出格式 | 只作诊断 API：三模式都不保证输出，不报错；文档改写为「调试辅助，输出格式不作契约」 | 现有文档未规定格式，IL 没有变量表 | 文档；解释器 Debug 构建行为不变 |
| R13 | CMD-107 把属性 `TaskScheduler.Default` 按方法调用 | 报错，错误码与对其他不可调用属性加括号调用一致（IL 在编译期） | 两者都不允许调用非可调用值 | VM（接受）、IL（错误码） |
| R14 | 无语句块的 `async scope`、空类型参数 `func f<>(x)` | `SYNTAX_ERROR` | 两者都不允许 | 解析器 |
| R15 | 宿主任务超时后读 `.Result` | `OPERATION_CANCELLED_ERROR`，保留原消息 | 与 CMD-090 一致 | 解释器、IL、VM |
| R16 | CMD-085 函数体内声明类 | **禁止**，解析期报 `SYNTAX_ERROR` | 维护者 2026-12-30 裁定；与 C# 一致 | 解析器（三模式统一拒绝） |

R1–R16 中 R2、R4、R6、R9、R10、R14 及 R16 改变用户可见行为，须写 CHANGELOG。

## 3. 各工作包要点

### 3.1 A 低风险单点修复

- **CMD-035**：`DoubleLangValue.Divide`、`Mod` 的 `Math.Abs(x) < 0.000001` 改为 `x == 0.0`（`-0.0` 同样命中）。IL 的 `%` 走同一运行时助手，一并验证。
- **CSV**：`ParseCsvLine` 在引号内遇到连续两个引号时输出一个引号字符，不切换引号状态。补往返用例（含引号、分隔符、换行）。
- **不可变列表 `SetItem(i, null)`**：无注解或可空元素注解（如 `list<int?>` / `list`）保留 `null`；显式非可空 `list<int>` 沿用库级既有 `null -> 0` 转换，三模式共用 Runtime 代码并在文档写明口径。
- **`-s` 预处理**：`SyntaxTestCommand` 在 `StaticSemanticFrontend.Parse` 前接入与 `-f` 相同的预处理和 `-D` 符号解析；保持「不加载插件、无副作用」。复现文件 `Docs/examples/language-preprocessor.old8`。
- **文档**：Grammar §8 示例改为 `&&`、`||`、`!`；EBNF 补 `async { ... }` 异步流块（`SYN-ERR-005-CN1`）。
- **`FileHeaderDirective`**：解析器从不构造该节点。删除 AST 节点、`IVisitor` 方法与两端访问实现，重跑 CodeGen；`Old8Lang.Core/FileHeaderDirectives.cs` 与 Token 类型仍在使用，不动。
- **CodeGen**：`VisitorImplementationGenerator` 删除 `CompilerVisitor`、`TypeInferenceVisitor` 骨架，改为当前三端（`InterpreterVisitor`、`BytecodeVisitor`；IL 是转译器，确认是否需要骨架）。

### 3.2 T 测试与门禁

- **runner 退出码**：`run_tests.py` 对退出码 1 的子项目，若 TRX 中没有 Failed 结果则记为 `InfrastructureError`。补一条单元测试（伪造全 Passed + 退出 1 的 TRX）。
- **偶发用例**：`VMTaskStaticApiTests.TaskCompleted_WaitAll_WaitAny_WorkInVM` 与 `ScopeExtensionsCrossModeTests.ImportedLetAlso_...` 改用主线程放行的同步点，不再依赖 `Task.Delay` 先后。验证方式：Release 下各连续跑 25 次。
- **VM 分配冒烟**：`ClosureUpValueWriteBackLoop_ZeroPerIterationAllocation` 改为测量本线程分配（`GC.GetAllocatedBytesForCurrentThread`），排除并行测试噪声；阈值按 AGENTS 硬规则 5 取实测值 5~10 倍。
- **42 个场景关联**：脚本列出每个场景关联用例实际调用的 API，人工逐条核对，修正关联或补用例。
- **API-MOD-240**：在本机回环上循环运行 VM 模式 200 次收集失败现场；能复现则归入 H 修复，不能复现则记录运行环境与次数后转为观察项，并在用例中加 WebSocket 状态诊断输出。

### 3.3 B 解析器与预处理

- **CMD-028（C6）**：`ExpressionParser.ParseBoolOpera` 现在用一个循环把 `and`、`or`、`xor` 当作同级左结合。拆成 `ParseOr → ParseXor → ParseAnd → ParseBinaryExpression` 三层；短路求值不变。同步 `if` 模式绑定可见性检查、Grammar §4.1、EBNF。仓库内混用无括号的 5 行测试代码按新语义改写。
- **CMD-029（C7）**：`PrimaryParser.Main` 中 `await` 的操作数由 `ParseExpression()` 改为解析一元/后缀层（基本表达式 + 成员访问、调用、索引）；`-await v()` 有效。同步 EBNF `awaitExpression`。
- **CMD-115**：模块导入路径（解释器 `BuildModule`、VM 模块编译、IL 模块转译）都接收并应用 `PreprocessorSymbols`。符号沿用主脚本的全局定义，模块内 `#define` 只在模块文件内生效（逐文件预处理）。
- **R14**：`async scope` 缺少块、`func f<>` 空类型参数在解析期报 `SYNTAX_ERROR`。
- **CMD-094**（附录）：数组字面量直接接含三元表达式的下标，归入本包。

### 3.4 C 数值与运算符语义

按[契约专项 §6.2](../../archive/2026-12-23-语言契约测试体系/design.md#62-维护者裁定的细则) 的 C4、C5 实施：

- **CMD-026**：整数 `^` 用 checked 乘方；`Sum()` 对全 `int` 序列用 checked 累加，溢出报 `OVERFLOW_ERROR`。IL 的类型推断不得再把结果提升为 `double`/`long`。
- **CMD-027、CMD-032**：任一操作数为 `double` 的 `/`、`%` 除数为 `±0.0` 报 `ZERO_DIVISION_ERROR`；零的负数次幂报错。VM 去掉返回 `Infinity`/`NaN` 的分支；IL 取余的错误位置指向运算符所在行。
- **CMD-052**：正负无穷相加得 `NaN`（解释器当前报溢出，IL 局部变量与直接返回不一致）。
- **CMD-043**：VM `/`、`%` 接受枚举作右操作数，与 `+` 相同。
- **CMD-092、R9**：自增/自减非数值变量统一 `INVALID_OPERATION_ERROR`，语句形式和表达式形式一致。

### 3.5 D 类型校验与注解

这是规模最大的一包，先统一**校验入口**再逐个写入点接入：

1. Runtime 增加（或整理现有的）单一入口「按注解校验并转换值」：处理 `int → double` 转换（CMD-009、R6）、别名/精化类型、枚举不得写入 `int`（CMD-053）、透明类型别名（CMD-050）、联合类型（CMD-113）。
2. 三端的写入点全部调用该入口：局部声明、形参、返回值（CMD-007）、形参改写（CMD-008）、字段 `<-`/`+<-`（CMD-010、IL 非原生存储字段）、静态字段与属性（CMD-011、012）、`list<int>` 字段（CMD-013）、解构（CMD-003）、`字典 as 类`（R5）。
3. **IL 字段写入**：`GetConstrainedFieldAnnotation` 现在只覆盖原生存储和带别名约束的字段，其余字段走 `TrySetField` 直接写入。改为所有带注解的字段都返回约束；原生存储的快路径保持编译期强类型，不增加运行期检查。
4. **IL 泛型形参误判**（CMD-051）：只有出现在类型参数列表中的名字才当作泛型形参，单个大写字母的类名照常校验。
5. **VM 回调与函数值**（CMD-001、002、VM 回调入口、`Map(5)`）：`CallDynamic`、`CallFunctionObject`、`CallCallableReentrant`、可调用字段、运算符重载、属性访问器统一经过 `ValidateParameterTypes`；整数等非函数值作回调时报 `INVALID_OPERATION_ERROR`，不再当函数索引。
6. **CMD-017**：带注解的局部声明总在当前函数作用域创建新绑定，不写全局同名变量（解释器、VM）。
7. **静态检查**（Todo「函数类型变量直接调用的静态参数检查」）：`StaticSemanticAnalyzer.Expressions.BuiltinCallResolution.cs` 的函数类型变量分支补实参数量/类型诊断。只加诊断，不改动态契约。放在本包最后，可独立延期。

性能保护：第 3 步前后各跑一次 IL 字段读写的 `--profile performance` 用例，结果写入 test.md（验收 A7）。

### 3.6 E 作用域、闭包、推导式与生成器

- **CMD-018**：解释器、VM 的 `using` 块创建块作用域，与 `if`、`await using` 一致。
- **CMD-019、CMD-097、VM lambda 返回数组**：推导式每轮新建循环变量绑定并在自身作用域内，lambda 逐轮捕获；VM 推导式不得写回外层同名变量；VM 上值分析需覆盖数组字面量中的外层变量引用。IL 补生成 `__lambda_N`。
- **CMD-114**：VM 推导式元素为函数调用时结果为空，排查调用后的栈平衡。
- **CMD-016**：函数名被重新赋值后调用新值（解释器、VM 不再优先查函数表）。
- **CMD-005**：三端生成器在迭代完成或提前关闭时执行 `defer`，顺序在 `finally` 之后。
- **解释器生成器内具名局部函数**：局部函数闭包捕获生成器帧的形参作用域。
- **CMD-112**：解释器生成器内 `select` 发送分支的输出。
- **R10**：解释器把含 `yield` 的 lambda 块体当作生成器。
- 附录中的 CMD-076、077、078、081 归入本包。

### 3.7 F 函数、类与访问控制

- **CMD-021**：类中的 `async func` 方法三端可调用（含 `DisposeAsync()`）。
- **CMD-022**：私有方法判定统一为「调用点所在方法的声明类」。IL 在 `A().p()` 与未注解接收者路径上补运行期检查；VM 的 `ExecuteBytecodeInstanceMethodCall` 改为依据当前帧的函数元数据，而不是「任一活跃帧首参为同类实例」。
- **CMD-015**：派生类同名不同参方法按参数匹配，可选中基类版本（解释器、VM 参照 IL 的重载选择）。
- **CMD-040**：IL 对接口类型形参调用方法，转译为接口分派或动态分派。
- **CMD-030、CMD-044（C8）**：VM 的静态字段、mixin 字段、默认参数改为保存初始化表达式并在运行期求值；IL 的静态字段默认值能引用顶层变量。**这需要升级字节码格式版本**，与附录中的 CMD-039、CMD-084（字节码往返）合并为一次升级。
- **CMD-031**：IL 拒绝默认值引用其他形参，报 `NAME_ERROR`。
- **CMD-014、CMD-046**：VM 泛型实例的 `is` 判断按开放泛型定义比较；泛型类构造支持命名参数。
- **R16（已裁定禁止）**：解析器在函数/方法/lambda 体内禁止 `class` 声明，统一报 `SYNTAX_ERROR`；同步语法文档与 CHANGELOG。
- 附录中的 CMD-060、061、071、074、080 归入本包。

### 3.8 G 异常、资源释放与控制流

- **CMD-004、R4**：解释器 `using` 识别 `Dispose()`/`dispose()`；释放时能读模块变量；释放异常按 R4 传播（解释器、IL）。
- **CMD-100**：解释器给宿主只读属性赋值报错。
- **CMD-108、109、110**：IL 中 `del` 在 `defer`/实例方法/静态方法内的转译；`finally` 内循环的 `break`/`continue`；`finally` 内嵌套 `try/finally` 的 IL 校验失败。三者都在 `CSharpTranspiler` 的 try/finally 降级路径上，一起处理。
- **CMD-023**：IL 在函数入口维护递归深度计数，超过与解释器/VM 相同的上限时抛可捕获的 `RecursionError`；用 `RuntimeHelpers.EnsureSufficientExecutionStack` 兜底。须测量对 IL 调用开销的影响。
- **CMD-041**：IL 的 `spawn(f).Retry(n)` 实现重试。
- **R1、R2、R3**：按裁定修改。
- **VM 异步生成器提前关闭**：`BytecodeAsyncGeneratorLangValue.CloseQuietly` 只在没有待处理异常时吞掉，`finally` 中抛出的错误向外传播。
- 附录中的 CMD-073、075 归入本包。

### 3.9 H 宿主互操作、任务与模块

- **CMD-099**：`TupleLangValue.CreateValueTupleRecursiveStatic` 的 >7 分支已把第 8 项递归构造成 `TRest` 实例，随后又用这 8 个实参的类型调用 `GetValueTupleTypeStatic`，后者对长度 8 再次拆分，于是 `TRest` 被包成 `ValueTuple<ValueTuple<…>>`，找不到构造函数。改为在该分支直接 `typeof(ValueTuple<,,,,,,,>).MakeGenericType(types)`。VM 传给宿主前先解码内部嵌套编码（7 个元素时也受影响）。
- **VM 宿主任务**：`typeof` 对宿主 `Task` 返回 `Task`；失败任务读取 `.Result` 时解包 `AggregateException` 得到原错误；`Task.WhenAll`/`WhenAny` 接受宿主任务；R15 的超时取消。
- **命名实参**：VM 选择性导入的宿主函数（CMD-101）与宿主实例方法支持命名实参，可选参数按名称匹配。
- **IL 宿主回调签名**：IL 函数值记录逐个形参是否有默认值以及是否为生成器，供 `SetTextMessageReceivedHandler`、`WebApiServer` 等判断。
- **模块**：CMD-091 解释器经别名读模块变量取当前值；CMD-111 解释器模块函数内可用 `Task`。
- **CMD-048**：VM `ConvertTestResult` 返回的字典解包语言值。
- **R12、R13**：`ShowValues` 文档；`TaskScheduler.Default()` 的错误码。
- 附录中的 CMD-079、082、083、089、095、096 归入本包。

### 3.10 I 错误定位与错误码统一

放在最后，因为前面各包会改变部分负例的错误路径：

- **无实参语句调用的位置**：解析器为语句形式的调用节点和函数名填入 `SourcePosition`。
- **VM 模块源码片段**：运行时解析模块前保存当前源码上下文，结束后恢复（`-vm`、`-execute`）。
- **CMD-102**：解释器、IL 中异步按钮抛出字符串时位置指向 `throw`。
- **R7、R8、R11、CMD-047**：错误码映射。IL 调用边界把「参数个数检查失败」与「执行失败」分开。
- 附录中的 CMD-037、038、049、054、055、058、086、087、088、090 归入本包。CMD-087（105 条登记）按内置函数分批处理。

## 4. 共享文件与并行

- 各 WP 可在独立工作树并行，但以下文件只由集成者串行修改：`tests/Catalog/known-defects.json`、`changes/Todo.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`。WP 提交中只写自己的契约用例与产品代码，集成时一次更新这些文件。
- B 与 C 都改变用户代码结果，合并为一个发布节点写 CHANGELOG。
- F 的字节码格式升级与 G、H 中的 VM 改动可能冲突，F 的格式升级先合入。
- 新登记的缺陷编号从 CMD-116 起（P0 为 Todo 中尚无用例编号的条目补登记）。

## 5. 附录：Todo 未单列的已登记缺陷

以下 CMD 在 known-defects.json 中仍有登记，但 Todo 没有单列。严格档归零需要一并处理（括号内为登记条数）：

| WP | CMD |
|---|---|
| B | 063 函数外 `yield`（4）、094 数组字面量三元下标（4） |
| D | 062 三元条件非布尔（4）、065（2）、066（12）、067（6）、068 `list<T>` 索引写入（64）、069（2）、070（1） |
| E | 076（1）、077（10）、078（1）、081（2） |
| F | 039（4）、060（4）、061（2）、071（2）、074（3）、080（4）、084（18）；045 为 030 的用例编号（2） |
| G | 073（1）、075（1） |
| H | 024（2，候选已修复，复核后清登记）、079（2）、082（4）、083（2）、089（1）、095（2）、096（1） |
| I | 037（58）、038（35）、049（2）、054（1）、055（4）、058（15）、086（22）、087（105）、088（3）、090（1） |

## 6. 风险与对策

| 风险 | 对策 |
|---|---|
| C6、C7 改变现有用户代码结果 | 合入前全仓扫描 `.old8` 与 C# 原始字符串中的混用写法；CHANGELOG 写明需要加括号的情形 |
| D 包的校验落在 IL 快路径上导致性能回退 | 原生存储字段保持编译期强类型；第 3 步前后跑性能档对照（A7） |
| 修改异常包装使历史测试失败 | 按契约专项 §6.3 的方式：历史用例在 `migrated-feature-map.json` 标注冲突的裁定编号，修复时一并改写 |
| VM 字节码格式升级使旧字节码失效 | 升版本号，加载旧版本时给出明确错误；只升一次 |
| 行号修复牵动大量负例 | I 包放最后；每批修复后跑受影响契约并刷新登记 |
