# 评断与优化设计

## 现代 C# 实践评断

结论：工程已经具备现代 C# 基础，不需要全面语法翻新；优先收益来自真实契约修复和分析覆盖恢复。

22 个项目均为 net10.0；21 个使用 Nullable=enable，Tests 使用 annotations。LSP 显式 LangVersion=13，Runtime 的 MSBuild 有效值为 14.0。其余项目未显式设定语言版本；net10.0 默认 C# 14，无需为使用新语法设置 latest/preview。

生产代码（包含 CLI、CodeGen、LSP、扩展库，排除 Tests/Benchmarks）1,002 个文件，文本扫描命中主构造函数形态 229 处、record 关键字 21 处、`= [` 形态 315 处、Span/ReadOnlySpan 类型 9 处、required 关键字 78 处、三引号标记 8 处。这里只说明采用现状：含注释/字符串、未做 Roslyn 语义统计；集合表达式统计不含所有 return/参数形式。

值得保留的实践：

| 实践 | 代表证据 | 判断 |
| --- | --- | --- |
| 小型值对象 | Core/LangParser/LangToken.cs 的 readonly record struct、Core/SourcePosition.cs | 已使用值语义；不把整个 AST 转 struct |
| 主构造函数 | Core/AST/DocCommentInfo.cs 的 ParameterDoc、MachineLearningLib/DataLoader.cs | 已采用；有资源创建、校验、多重构造的类不必强改 |
| record 与显式初始化 | Modules.Abstractions/StandardLibraryModules.cs、LSP/Models/DocumentParseResult.cs | 已有 record 和 required；可按实际不变量继续扩展 |
| Span 与缓存 | Core/LangParser/LangToken.cs、Optimization/StringCache.cs | 热路径已有优化，继续改动应以基准证明收益 |
| switch / 属性模式 | Runtime/Compiler/CodeGeneration/StandardLibraryILHelper.cs | 类型检查与提取结合使用，避免嵌套过深 |
| 原始字符串 | 测试工程大量三引号脚本 | 已采用，无需把短字符串一律替换 |
| 公共边界防御 | Runtime/ModuleSystem/StandardLibrary/StandardLibraryCatalog.cs:47、59 | 已有 ThrowIfNull，可作为同类 API 范例 |

以下路径均相对仓库根；行号为评审时快照。

### M1（P2，配置一致性）：LSP 停留在 C# 13

`Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj` 显式写 13，阻止该项目使用 C# 14。建议删除该覆盖，采用 net10 默认值；若团队需要显式策略，再在共享 props 写 14.0。不要全局写 latest/preview。该项是能力基线不一致，不是当前编译失败。

### M2（P3，可选）：有针对性使用 field、集合表达式与 Span

- `Runtime/Bytecode/Core/Instruction.cs:20` 的 Operand 可考虑 field，保留 setter 同步 IntOperand；先检查所有 `_operand` 访问、反射和序列化依赖。
- `LanguageServer/Models/DocumentParseResult.cs:37` 的 Tokens setter 会失效 `_tokenIndex`，而 TokenIndex getter 直接访问 `_tokens`；不是机械替换候选。除非一起重构访问关系，否则保留字段。
- `Runtime/Bytecode/Closures/UpValueCell.cs` 两个属性共享 `_value`，保留显式字段，不能各自合成存储。
- `Observability/Profiler/PerformanceSummary.cs` 中无容量/比较器要求的 `new()` 集合可随附近修改改为 `[]`。带 comparer、capacity 或特定构造语义的集合保留构造函数。
- `LanguageServer/Services/TypeResolver.cs:64–84` 多次 Substring/Trim 是 Span 候选；先定位高频调用和分配，再评估切片，最终需存储的字符串仍需要物化。
- 不为已有经典扩展方法（如 SerializationLib/SerializerFactory.cs）全面迁移 extension 块；新增扩展属性或同 receiver 多成员时再考虑。

field 的 `??=` 惰性属性不提供 Lazy<T> 的线程安全和异常缓存；record struct 也不保证始终位于栈上。DTO 只有在确实需要值相等时才改 record；readonly 不意味着集合深不可变。性能与语义不能由语法替换直接推导。

## Nullable 与 API 实践评断

结论：生产项目普遍开启 NRT，但少量真实空值被 `!` 隐藏；测试关闭流分析形成了明显覆盖缺口。应先修契约，再增加门禁，不应继续用抑制维持表面低警告。

文本扫描生产代码有 26 处 `null!`/`default!`，Benchmarks 52 处，Tests 1 处。只有 Syntax/Literals/LiteralSyntax.cs 的两个 TryParse 方法使用 NotNullWhen，提供了仓库内可复用范例。`!` 的总量不是错误数：基准 GlobalSetup 初始化与成功分支检查可能有合理不变量，必须逐项核对。

### N1（P1，已实测诊断）：调试器字典键未收窄

`Runtime/Debugging/DebugValueAccess.cs:211` 将 object? item 传入 IDictionary.Contains；`DebugExpressionEvaluator.cs:735` 对 arguments[0] 同样如此。全解构建各报一条 CS8604。标准字典通常不接受 null 键，输入空值可触发底层异常；本次未运行该路径，不能声称已复现崩溃。

方案：先定义调试表达式空键策略（返回 false 或抛 DebugEvaluationException），在字典分支收窄局部值，再调用 Contains。保留 IList 允许查找 null 的语义。测试覆盖正常键、缺失键、null 键、null 列表元素，两处入口保持一致。

### N2（P1，已证实契约不实）：互操作集合元素可能为 null

`Runtime/Apis.cs:56–62` 的 ListToObjects 声明 List<object>，却调用返回 object? 的 GetValue 并加 `!`。`Runtime/AST/Expression/Value/Primitives/NullLangValue.cs` 的 GetValue 明确返回 null，因此正常的语言 null 就能产生带 null 元素的列表。第一个元素的 `== null!` 也不能证明其余元素非空。

方案：优先采用 `List<object?>`，保持语言 null 的位置和数量，清理无意义的 null 比较抑制。独立决定是否允许 C# null 作为 LangValueType 集合元素，不将其与 NullLangValue 混淆。沿 ListLangValue、ArrayLangValue、NativeDelegateFuncLangValue、模块构造、VM 调用边界传播元素注解；不要用过滤或空字符串替换语言 null。

同时核查 `Runtime/AST/Expression/LangValueType.cs:23` 的 `GetValue()?.ToString()!`：基类声明非空字符串却存在返回 null 的路径。先核对各子类 ToString 覆盖和显示规范，再决定非空回退策略；不能仅删除 `!` 或强行断言不为空。

### N3（P2，已证实契约不实）：Try API 失败输出伪装非空

代表位置：`Runtime/Runtime/LiteralCollectionRuntimeFactory.cs:14–44`、`Runtime/Compiler/CodeGeneration/StandardLibraryILHelper.cs:18–41`、`VirtualMachine/Bytecode/Optimization/BytecodeOptimizer.cs:179–224`。失败分支返回 false 并赋 `null!`，调用方签名却看见非空输出。

方案：成功保证非空时使用 `[NotNullWhen(true)] out T?`；泛型 default 场景再评估 MaybeNullWhen(false)，不要批量加约束。先修 internal/private，再检查 public 调用方。正常分支应无需 `!`；失败分支读取输出应得到分析提示。若某 Try API 成功时允许语言 null，不可添加错误的 NotNullWhen 保证。

### N4（P2，初始化与状态边界）：模型、生成器、泛型 Visitor

- `Observability/Profiler/PerformanceSummary.cs:11` Session=`null!`，ToString 会访问 Session；`Runtime/AsyncGeneration/GeneratorAstScanner.cs:21` 的 YieldPoint.Statement 同类。构造函数或 required 可阻止普通调用方遗漏初始化；现有 object initializer 在 PerformanceAnalyzer、GeneratorAstScanner 中，应连同序列化与反射调用核查。init 仅适用于后续不需要重新赋值的成员。
- `Runtime/AsyncGeneration/GeneratorStateMachineBuilder.cs:33` 明确以 null! 调用非空 FuncInit 构造参数；`GeneratorStateMachine.cs:53、66` 存储 Function。先核查 Function 的全部用途，若不使用则移除依赖，若可选则标 FuncInit? 并处理读取，不制造虚拟函数填充。
- `Runtime/AST/Expression/AnyValues/EnumTemplate.cs:67` Accept<TResult> 返回 default!。这是需决定语义的泛型边界：元数据不参与访问时考虑明确拒绝访问，或给 Visitor 设计真实结果；不要把整个 Visitor 的 TResult 草率改为 TResult?。

这些是静态风险，不表示所有当前正常流程都会出错。BenchmarkDotNet 的 GlobalSetup 字段可保留有说明的 `null!`；若用 MemberNotNull 标记初始化辅助方法，必须保证每条正常返回路径都赋值。

### N5（P2，已确认语言盲区）：readonly struct 的 default 状态

`Core/Error/SourceContextWindow.cs:13–38` 是含非空 string[] Lines 的 readonly struct；构造器初始化不影响 default(SourceContextWindow)，IsEmpty/ResolveStartLine 会直接访问 Lines.Length。`Empty` 静态值不能约束 default 状态。

方案：可空私有存储配非空 getter 回退到空数组，或让所有读取显式处理 default；保留公开 API 的有效构造语义。验证 default、Empty、正常窗口和 FromLines(null)。同步审视 LangToken 等包含引用的 struct，不把“readonly”当成非空保证，也不盲目改引用类型。

### N6（P2，已量化覆盖缺口）：Tests 全局关闭流分析

`Old8Lang.Tests.csproj` 使用 annotations。命令行临时设置 Nullable=enable 后测试项目新增 238 条诊断（详见 test.md），不是 238 个已确认运行时缺陷。

方案：先按目录/文件 `#nullable enable` 迁移；验证当前 xUnit 实际程序集的分析特性，不能单凭 csproj 注释断言断言库完全无支持。优先保留 Assert.IsType<T> 的返回值、模式提取与成功路径局部变量；必要的自定义断言辅助方法才考虑 NotNull/DoesNotReturn，确保实现符合保证。故意传 null 测试公共防御的用例允许局部、有理由的抑制。

### N7（P2，治理）：无 nullable 编译门禁

共享 props 与项目未配置 WarningsAsErrors；当前两条 Runtime 警告不会阻止合入。先清现有警告，再在 CI 或生产工程设 `WarningsAsErrors=$(WarningsAsErrors);nullable`，测试在迁移期间单独跟踪基线，不立刻把全仓所有警告升级为错误。用新增 nullable 警告的失败构建验证门禁有效。

## 公共兼容性与库边界

NRT 不增加运行时检查。公共入口应表达并防御真实约束，StandardLibraryCatalog 已是范例；对数据库连接、网络客户端、MLContext 注入等入口按需补 ThrowIfNull，避免在每个内部方法重复校验。

`SerializationLib/ISerializer.cs` 的泛型反序列化接口与 MessagePackSerializer 委托第三方库，需要补 nil/reference/value-type 的契约测试后再判断返回注解；当前零警告不能证明第三方泛型不会产生 null。本项列为互操作核查候选，不宣称已复现错误。

修改公共 T/T?、元素 nullability、required/init、接口/虚方法注解时，编译 nullable 开启且警告即错误的外部调用样例；required/init 会改变源码调用方式。需要对比已发布契约并记录有意的兼容性变化。仅在语言语法/API 对用户发生变化时更新 Docs/CHANGELOG.md，纯内部重构不写入。

## 依据

- 两个指定技能及 NRT 的 nullable-attributes-reference.md；项目开发规范 §4.1、§9.1 与测试指南 §1–§5。
- [Microsoft：语言版本与目标框架](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-versioning)：net10 默认 C# 14。
- [Microsoft：C# 14](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-14)：field 与 extension members 的能力边界。
- [Microsoft：nullable 分析特性](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/attributes/nullable-analysis)：条件后置保证与初始化保证。

技能作为评审标准，具体诊断与行为判断以源码、构建和上述官方文档为依据；本次不依赖 C# 15 特性。
