# Old8Lang 语言能力增强与语法/API 演进技术设计

本设计按工作包（W1–W6）说明受影响的程序集、核心数据结构、解析/执行链路与关键取舍。

---

## W1：Result 传播运算符重构（`<-?`）

### 1. 词法层（`Old8Lang.Core`）
- `LangTokenType.cs`：新增 `ResultPropagationAssignment`（紧邻 `NullishCoalescingAssignment` 与复合赋值 Token）。
- `LangToken.cs`：扫描 `<-` 时前瞻一位，遇 `?` 产出 `ResultPropagationAssignment`（`"<-?"`），并将其加入一元负号前驱判断集合（支持 `x <-? -1`）。
- `ParserContext.ResultPropagation.cs`：保留函数帧与清理块深度校验，更新文案为“Result 传播 `<-?`”；核实 `IsInsideForHeader` 无其他引用后移除。

### 2. 解析层（`Old8Lang.Syntax`）
- 赋值分派与 `StatementParser.Assignment.cs`（`ParseSet`、`StatementParser.Main.cs`、`StatementParser.SimpleStatements.cs`、`StatementParser.ControlFlow.cs`、`ParserBase.cs`）：
  - 平凡左值 `x <-? expr`、带注解左值 `x:T <-? expr` 校验上下文后解析完整右值并包装为 `ResultPropagationExpression(expr, opPosition)`，不再禁止裸 `await read()`。
  - `_ <-?`、成员/索引左值 `a.b <-?` / `a[0] <-?`、解构左值 `[a, b] <-?` / `{a} <-?` 在解析期报 `SYNTAX_ERROR`。
  - 移除 `ParseAssignmentValueExpression` 中普通 `<-` 末尾偷看 `?` 的逻辑。
- `ExpressionParser.cs`：清理 `_fallbackPropagationQuestionIndex`、`IsPostfixPropagationQuestionAtCurrent`、`IsQuestionAdjacentToPreviousExpression` 及三元回退逻辑，恢复三元 `? :` 纯净解析；旧语法 `v <- expr?` 不做特判、不报迁移提示。

### 3. AST、运行时、三后端与 LSP
- 保留 `ResultPropagationExpression`（挂在 `SetStatement.Value`，不改 `IVisitor<TResult>`，复用 `ResultPropagationLowering` 与 `ResultPropagationRuntime`），仅同步注释与报错文案。
- `Old8Lang.LanguageServer`（`SemanticTokensHandler`、`DocumentHighlightHandler`、`InlayHintHandler`、补全与重构分析器）及 `vscode-old8lang` TextMate 语法补齐 `<-?`（匹配顺序置于 `<-` 之前）。

---

## W2：类与接口支持 `async func` 方法

### 1. 语法与 AST（`Old8Lang.Syntax`）
- `ClassParser.cs` / `FunctionParser.cs`：确认类/接口/Mixin/Record 成员中 `async func` 方法的解析与 `IsAsync` 标记完整传递（含 `override`、访问修饰符、返回类型注解、泛型参数与 `Result<T, E>` 传播上下文放开）。
- 明确禁止 `async func init(...)`（构造函数不可异步，解析期 `SYNTAX_ERROR`）。

### 2. 三后端执行链路
- **解释器（`Old8Lang.Interpreter`）**：在实例方法/静态方法调用分派（`InterpreterVisitor.Values.InstancesAndTypes.cs`、`InterpreterVisitor.Expressions.cs`）识别异步方法定义，绑定 `this` 与实例作用域后创建并返回 `TaskLangValue`（与顶层 `AsyncFuncLangValue` 共享任务与异常/取消语义）。
- **IL（`Old8Lang.Compiler`）**：`CSharpTranspiler` 类方法生成路径根据 `IsAsync` 生成 `public async Task<object?>`（或特化 `Task<T>`）方法体，支持 `this` 访问、接口虚分派、以及 `await using` 直接调用 `DisposeAsync()`。
- **VM（`Old8Lang.VirtualMachine`）**：
  - `BytecodeCompiler.ClassMetadataAndMixins.cs` 保留类方法的 `IsAsync` 元数据，写入字节码（如字段已存在则复用，否则按字节码版本兼容扩展）。
  - `VirtualMachine.Helpers.CallDispatch*.cs` 与 `InlineCaches.cs` 对 `method.Function.IsAsync` 走异步帧创建与 `Task` 返回路径，而非同步帧执行。
- **协同点**：`await using` 协议检查同时接受 `async func DisposeAsync()` 与返回任务的普通 `DisposeAsync()`；`Result.CaptureAsync` 评估同步挂到 `Result` 静态入口并保留全局函数。

---

## W3：旧 API 现代化与并发入口收敛

### 1. 标准库命名去冗余（`libs/Old8LangLib` + `Old8Lang.Modules.Official`）
- 在 `FileLib.cs`、`RegexLib.cs`、`MathLib.cs` 等中以静态方法/属性别名形式暴露现代命名（如 `File.Read` 委托至 `File.FileRead`，`Regex.IsMatch` 委托至 `Regex.RegexIsMatch`，`Math.PI` 暴露常量值），零运行时开销且与现有旧入口完全等价。
- 统一梳理 `API_REFERENCE.md` 中的推荐签名与旧名对照。

### 2. 并发 API 类入口（`Old8Lang.Runtime` + `Old8Lang.Concurrency`）
- 参考现有 `CancellationTokenSource` / `TaskCompletionSource` 的内置类注册模式，在 `Old8Lang.Runtime` 中为 `Mutex`、`Semaphore`、`Channel`、`ReadWriteLock`、`CountDownLatch`、`CyclicBarrier`、`AtomicInt` 提供类/构造器包装类型，内部直接持有既有并发资源句柄。
- 实现 `Dispose()` 以支持 `using` 语句自动释放底层并发资源；保持与 `select` 语句（对 `Channel`）在三模式下的无缝兼容。
- 既有 `MutexCreate` / `ChannelCreate` 等全局函数继续委托同一底层实现，确保零破坏。

---

## W4：新增基础数据类型——`Set<T>` 与 `Bytes`

### 1. 程序集归属
- 核心值类型 `SetLangValue`、`BytesLangValue` 及其内置实例方法注册进 `Old8Lang.Runtime`（与 `ListLangValue`、`DictionaryLangValue`、`ArrayLangValue` 同层），确保三后端共用同一契约且互不引用。

### 2. `Set<T>` 设计
- 底层采用带语言值语义比较器（对齐 `DictionaryLangValue` 的相等/哈希规则，支持 `record`/`union`/标量）的 `HashSet<LangValueType>`（IL 强类型场景可复用 `HashSet<T>` 或 `SetLangValue` 桥接）。
- 支持 `in` 运算符（在三后端的 `In` 操作路径增加 `Set` 分支）、`for x in s` 迭代、`.AsLazy()` 入口、`Len(s)` 全局函数、以及 `JsonSerialize`（序列化为数组或按明确契约文档化）。
- 不新增独立字面量符号（避免与列表 `{1, 2}` / 字典 `{k: v}` 的花括号冲突），采用简洁构造 `Set()` / `Set({1, 2, 3})` / `Set<int>()`。

### 3. `Bytes` 设计
- 底层封装 `byte[]`（不可变视图或明确区分只读 `Bytes` 与可变 `ByteBuffer`，设计细节在 W4 启动前锁定：推荐首版不可变 `Bytes` + 工厂构造 `Bytes.FromUtf8` / `FromHex` / `FromBase64` / `FromList` / `Alloc`）。
- 支持索引返回 `int`（`0..255`）、切片返回 `Bytes`、`+` 拼接、`Length`、`ToUtf8`、`ToHex`、`ToBase64`、`ToList`。
- 在 `HostCollectionConverter` 与宿主调用适配层支持 `Bytes` ↔ `byte[]` / `ReadOnlyMemory<byte>` 零拷贝或直接转换，打通 `File`、`Crypto`、`Net`、`Serialization`。

---

## W5：模式匹配轻量扩展（`or` 模式与形参解构）

### 1. `or` 模式（`|`）
- **AST（`Old8Lang.Syntax`）**：在 `StructuralPatterns.cs` 新增 `StructuralOrPattern(IReadOnlyList<StructuralPattern> alternatives, SourcePosition position)`。
- **解析**：在 `switch` 分支模式与 `is` 模式解析中，将 `|` 作为模式级低优先级中缀组合符解析为 `StructuralOrPattern`（注意与类型注解联合 `A | B` 的语境区分）。
- **绑定校验**：解析期检查 `or` 各分支的绑定变量集：首版禁止在 `or` 模式内引入局部绑定（或要求所有分支绑定同名变量集），避免未初始化变量泄漏。
- **三后端 & 静态分析**：
  - 解释器 / IL / VM 按从左到右短路匹配各子模式；
  - `StaticSemanticAnalyzer` 的 union 穷尽性检查将 `StructuralOrPattern` 展开为所有无守卫分支标签的并集。

### 2. 函数/Lambda 形参解构
- **语法与 AST**：扩展形参描述支持位置元组解构 `(a, b)` 与对象解构 `{name, age}`（可嵌套弃元 `_` 与类型注解）。
- **降级策略（推荐）**：在解析或函数体前端降级为「合成隐藏形参 + 函数体首行插入既有解构赋值语句」，使解释器、IL、VM、闭包与调试器几乎零重复实现，语义与赋值/循环解构 100% 一致。
- **边界**：不与默认参数/命名参数产生歧义——解构形参仅作位置形参，不可按名传参。

---

## W6：工程标准库、测试体验与异步底座

### 1. 工程标准库（`libs/Old8LangLib` + `Old8Lang.Modules.Official` + `Old8Lang.Hosting`）
- **`PathLib.cs`**（模块名 `"Path"`）：封装 `System.IO.Path` 跨平台语义，提供 `Join`、`Normalize`、`DirName`、`BaseName`、`Extension`、`WithoutExtension`、`IsAbsolute`、`RelativeTo`。
- **`LogLib.cs`**（模块名 `"Log"`）：支持级别（`Debug`/`Info`/`Warn`/`Error`）、结构化键值对字典字段、时间戳与输出格式配置（文本/JSON），按执行上下文隔离配置，不污染全局静态状态。
- **`ArgsLib.cs`**（模块名 `"Args"`）：接收命令行参数数组（默认取脚本运行期实参），定义标志/选项/位置参数并输出解析结果字典与自动生成的帮助文本。

### 2. `@test` 装饰器与 `old8 test` CLI
- 在 `Old8Lang.Runtime` / 官方模块注册 `@test`、`@beforeEach`、`@afterEach` 装饰器元信息登记表（按执行会话隔离）。
- 在 `apps/Old8Lang.App` 新增 `test` 子命令（支持 `--mode f|il|vm`、`--filter`、目录递归发现 `*_test.old8` / `*.test.old8`），复用 `TestRunner` 输出汇总与非零失败退出码。

### 3. 解释器/VM 异步等待模型改进
- 调研 `await using` 清理路径与 VM 异步生成器恢复路径当前使用 `.GetAwaiter().GetResult()` / 同步阻塞等待的位置。
- 将等待点重构为基于状态机挂起/回调续体（continuation）的非阻塞等待，减少高并发场景下的工作线程占用；保持取消、双故障 `AggregateError` 与 `async scope` 语义不变。

---

## 跨工作包程序集边界总览

| 工作包 | 主要涉及程序集 | 是否改 `IVisitor` |
|---|---|---|
| W1（`<-?`） | `Core`、`Syntax`、`Runtime`(文案)、三后端(文案)、`LanguageServer`、`vscode-old8lang` | 否 |
| W2（类 `async func`） | `Syntax`、`Runtime`、`Interpreter`、`Compiler`、`VirtualMachine` | 否 |
| W3（API 现代化） | `Old8LangLib`、`Modules.Official`、`Concurrency`、`Runtime` | 否 |
| W4（`Set` / `Bytes`） | `Runtime`、`Interpreter`、`Compiler`、`VirtualMachine`、`Old8LangLib`、`NetLib` | 否 |
| W5（`or` 模式 / 形参解构） | `Syntax`、`Runtime`(Semantic)、`Interpreter`、`Compiler`、`VirtualMachine` | 视模式/降级策略而定（优先复用） |
| W6（工程库 / 测试 / 异步底座） | `Old8LangLib`、`Modules.Official`、`Hosting`、`App`、`Interpreter`、`VirtualMachine` | 否 |
