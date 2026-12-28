# Old8Lang `changes/Todo.md` 存量问题系统治理方案 — 问题定位与修复设计（Design）

2026-12-22 · 基线 `5464df4b`

本文逐项给出 6 个存量问题的**问题代码位置、精确根因、修复设计、边界取舍与预期结果**，供执行 Agent 直接实施。

---

## T-01：文档链接检查（R-DOCS 3 处断链 + 门禁行号偏移）

### 1. 问题代码定位
运行 `python3 tests/Tools/check_layout.py` 实测报错：
```text
- [R-DOCS] Docs/DEVELOPER_TOOLS.md:342 失效链接: ../changes/2026-12-19-统一键位预设为VSCode与VS/research.md
- [R-DOCS] Docs/README.md:60 失效链接: ../archive/2026-12-16-管道退役与第一阶段开发体验/spec.md
- [R-DOCS] Docs/README.md:61 失效链接: ../archive/2026-12-16-第二至第四阶段语言演进/spec.md
```

逐处核验：
1. **[Docs/DEVELOPER_TOOLS.md:L438](../../Docs/DEVELOPER_TOOLS.md#L438)**：链接目标 `../changes/2026-12-19-统一键位预设为VSCode与VS/research.md` 已归档至 [archive/2026-12-19-统一键位预设为VSCode与VS/research.md](../../archive/2026-12-19-统一键位预设为VSCode与VS/research.md)。
2. **[Docs/README.md:L60-L61](../../Docs/README.md#L60-L61)**：`../archive/2026-12-16-管道退役与第一阶段开发体验/spec.md` 与 `../archive/2026-12-16-第二至第四阶段语言演进/spec.md` 所在归档目录已于提交 `cbfe5258` 中被整批删除，仓库中已不存在。
3. **[tests/Tools/check_layout.py:L456](../../tests/Tools/check_layout.py#L456)**：
   ```python
   # 忽略围栏代码块
   text = re.sub(r"```.*?```", "", text, flags=re.S)
   ```
   删除代码块时未保留 `\n`，导致 `text.count("\n", 0, match.start()) + 1` 计算出的行号比真实文件行号少 96 行（真实第 438 行被误报为第 342 行）。

### 2. 修复建议
1. 将 [Docs/DEVELOPER_TOOLS.md:L438](../../Docs/DEVELOPER_TOOLS.md#L438) 中的链接修正为 `../archive/2026-12-19-统一键位预设为VSCode与VS/research.md`。
2. 清理 [Docs/README.md:L60-L61](../../Docs/README.md#L60-L61)：移除指向已删除归档的两条旧条目；已落地语言演进入口改由 [CHANGELOG.md](../../Docs/CHANGELOG.md) 与 [LANGUAGE_FEATURES.md](../../Docs/LANGUAGE_FEATURES.md) 承载，进行中的待办统一经 `../changes/Todo.md` 索引，避免 `Docs/README.md` 硬编码易归档失效的临时路径。
3. 修复 [tests/Tools/check_layout.py:L456](../../tests/Tools/check_layout.py#L456)：
   ```python
   text = re.sub(r"```.*?```", lambda m: "\n" * m.group(0).count("\n"), text, flags=re.S)
   ```
   保证剥离代码块内容但行号 1:1 对齐原文件。

### 3. 预期结果
- `python3 tests/Tools/check_layout.py` 中 `[R-DOCS]` 零报错；代码块之后存在断链时报错行号与编辑器行号精确一致。

---

## T-02：架构测试 `SyntaxNodeSources_DoNotReferenceExecutionBackends` 排查与盲区补全

### 1. 问题代码定位
1. **历史 3 处违规已清零**：`b59d352f` 已将 `ErrorLangValue.cs` 从 `Old8Lang.Runtime/AST/Expression/Advanced/Other/` 迁至 `Old8Lang.Runtime/AST/Expression/Value/`，并删除了 `ErrorLangValue.Split.cs`、`GeneratorLangValue.Split.cs`、`AsyncGeneratorLangValue.Split.cs`（生成器执行逻辑迁至 `GeneratorExecutionExtensions`），当前 `Old8Lang.Runtime/AST` 目标目录对 `VariateManager`/`ILGenerator` 扫描结果为 **0 违规**。
2. **测试自身存在严重扫描盲区** — [SyntaxBackendBoundaryTests.cs:L18-L67](../../tests/Old8Lang.Tests.Integration/Architecture/SyntaxBackendBoundaryTests.cs#L18-L67)：
   - L37 仅定位 `Old8Lang.Runtime/AST`，L40-L48 列出的 `Expression/Core`、`Expression/Generics`、`Expression/Async` 在语法节点迁往 `Old8Lang.Syntax` 后**已不存在**，被 `.Where(Directory.Exists)` 静默跳过；
   - **真正的语法节点目录 `Old8Lang.Syntax/AST/{Statements,Expressions}` 完全未被扫描**；
   - `BackendTypeNames` 仅检测 `VariateManager` 与 `ILGenerator`，未拦截 `Old8Lang.Interpreter`、`Old8Lang.Compiler`、`Old8Lang.VirtualMachine` 等后端命名空间/类型。
3. **残余过时引用/注释**：
   - [LinqExpressionStreamingAnalysis.cs:L8](../../Old8Lang.Runtime/AST/Expression/Linq/LinqExpressionStreamingAnalysis.cs#L8) XML 注释仍指向 R6 已删除的 `Old8Lang.Compiler` / `LinqExpressionRuntimeExtensions`。
   - [AsyncGeneratorLangValue.cs:L3](../../Old8Lang.Runtime/AST/Expression/Generators/AsyncGeneratorLangValue.cs#L3) 仍 `using Old8Lang.Interpreter;`（因 `AsyncGeneratorStateMachine` 仍在 `Old8Lang.Interpreter` 命名空间）。

### 2. 修复建议
1. 重构 [SyntaxBackendBoundaryTests.cs:L18-L67](../../tests/Old8Lang.Tests.Integration/Architecture/SyntaxBackendBoundaryTests.cs#L18-L67)：
   - 明确扫描 **`Old8Lang.Syntax/AST`**（包含 `Statements/`、`Expressions/` 与根目录下语法节点 `.cs`，并 `Assert.NotEmpty(syntaxFiles)` 禁止静默空扫）；
   - 对 `Old8Lang.Syntax/AST` 禁用标识扩展为：`VariateManager`、`ILGenerator`、`Old8Lang.Interpreter`、`Old8Lang.Compiler`、`Old8Lang.VirtualMachine`、`InterpreterVisitor`、`CompilerVisitor`、`BytecodeVisitor`；
   - 对 `Old8Lang.Runtime/AST` 仅保留现存目录（`Statement`、`Expression/Advanced`、`Expression/Linq`、`Expression/Generators`），移除已不存在的 `Core`/`Generics`/`Async` 避免误导，并断言这些目录真实存在。
2. 更新 [LinqExpressionStreamingAnalysis.cs:L8](../../Old8Lang.Runtime/AST/Expression/Linq/LinqExpressionStreamingAnalysis.cs#L8) 注释为当前 Roslyn 转译器对应位置（或中性表述“由 IL 后端消费”）。
3. [AsyncGeneratorLangValue.cs:L3](../../Old8Lang.Runtime/AST/Expression/Generators/AsyncGeneratorLangValue.cs#L3) 仅在无需破坏 `Old8Lang.Runtime` 公开命名空间的前提下清理；否则在设计注释中说明原因，避免引入大面积命名空间破坏。

### 3. 预期结果
- `SyntaxBackendBoundaryTests` 全绿，且如果未来在 `Old8Lang.Syntax/AST` 中误引入后端类型或命名空间会被立即拦截。

---

## T-03：VM 返回嵌套闭包写回外层共享变量时运行期按 `null` 处理

### 1. 问题代码定位与完整调用链分析
复现用例（源自 [TypedClosureOptimizationTests.cs:L280-L291](../../tests/Old8Lang.Tests.Backends/Compiler/Functions/TypedClosureOptimizationTests.cs#L280-L291)）：
```old8
func make(seed:int) -> object {
    state:int <- seed
    return () -> {
        state <- state + 1
        return () -> { state <- state + 10; return state }
    }
}
outer <- make(0)
first <- outer()
second <- outer()
result:int <- first() * 10000 + first() * 100 + second()
// 期望：first()=12, first()=22, second()=32 -> 122232
```

**根本原因**位于 VM 字节码编译期局部槽位预声明，共 3 处关键代码：

1. **[BytecodeCompiler.FunctionAndExtensionDefinitions.cs:L408-L424](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.FunctionAndExtensionDefinitions.cs#L408-L424)**（`CompileFunctionBody`）：
   ```csharp
   DeclareParameters(parameters, discardParameters);

   // 嵌套闭包会按引用捕获本函数的局部变量，提前为这些变量分配槽位
   PredeclareLocalsCapturedByNestedClosures(body, parameters);

   if (capturedVars is { Count: > 0 })
   {
       func.CapturedVariables = new List<string>(capturedVars);
   }
   ```
   `PredeclareLocalsCapturedByNestedClosures` 在 `func.CapturedVariables` 填充**之前**即执行，此时 `IsCapturedVariable("state")` 必然返回 `false`。

2. **[BytecodeCompiler.FunctionAndExtensionDefinitions.cs:L291-L303](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.FunctionAndExtensionDefinitions.cs#L291-L303)**（`PredeclareLocalsCapturedByNestedClosures`）：
   ```csharp
   foreach (var neededName in preScan.NamesNeededByNestedClosures)
   {
       if (preScan.AssignedVariables.Contains(neededName))
       {
           DeclareLocalVariable(neededName);
       }
   }
   ```
   `ClosureCaptureAnalyzer.AssignedVariables` 收集了函数体里所有 `SetStatement` 左值，不区分该名字是否属于**外层捕获变量、全局变量、类字段或导入符号**。于是编译 `outer` 时：
   - `state <- state + 1` 使 `"state" ∈ AssignedVariables`；
   - 内层 lambda 使 `"state" ∈ NamesNeededByNestedClosures`；
   - `DeclareLocalVariable("state")` 为 `outer` 强行分配了一个**未初始化的新局部槽 `Locals[0]`**。

3. **后续发射全部被虚假 `Locals[0]` 劫持**：
   - [BytecodeVisitor.Expressions.Basic.cs:L17-L22](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Expressions.Basic.cs#L17-L22)（`VisitLangId`）优先命中 `IsLocalVariable("state")` → 发射 `LoadLocal 0`（运行期为 `VmValue.Null`）而非 `LoadGlobal "state"`；
   - [BytecodeVisitor.Statements.Basic.SetAndSliceAssignment.cs:L130-L154](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.SetAndSliceAssignment.cs#L130-L154)（`VisitSetStatement`）优先命中 `IsLocalVariable("state")` → 发射 `StoreLocal 0`；
   - [BytecodeVisitor.Values.FunctionsAndClosures.cs:L177-L187](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Values.FunctionsAndClosures.cs#L177-L187)（`EmitClosureOrFunction`）令内层 lambda 以 `kind = 0, operand = 0` 捕获 `outer` 的虚假 `Locals[0]`，而不是 `kind = 1, operand = -1` 沿 `frame.ClosureEnvironment` 继承 `make` 的 `UpValueCell`。
   - 执行 `first <- outer()` 时，`LoadLocal 0; LoadConst 1; Add` 直接抛出 `INVALID_OPERATION_ERROR 无法对类型 Null 和 Int 执行加法`。

4. **同类作用域衍生缺陷**：
   - **全局/类字段同类崩溃**：函数内写回顶层全局变量或类字段且同时被嵌套闭包捕获时（如 `g <- 0; func f() { g <- g + 1; return () -> { g <- g + 10; return g } }`），同样因 `AssignedVariables ∩ NamesNeededByNestedClosures` 被误预声明为 `Locals[0]` 并报 `Null + Int`。
   - **多余外层捕获装箱** — [BytecodeVisitor.Values.FunctionsAndClosures.cs:L127-L134](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Values.FunctionsAndClosures.cs#L127-L134)（`AnalyzeClosureCaptures`）：构建 `ownLocals` 时遗漏了 `paramNames`，中间层闭包形参遮蔽外层同名变量时会将该名字多余地加入 `actualCapturedVars`。

### 2. 修复建议
1. **调整 `CompileFunctionBody` 初始化顺序**（[BytecodeCompiler.FunctionAndExtensionDefinitions.cs:L408-L424](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.FunctionAndExtensionDefinitions.cs#L408-L424)）：
   - 先完成 `func.CapturedVariables = new List<string>(capturedVars)` 及捕获变量注解/只读快照登记；
   - **之后**再调用 `PredeclareLocalsCapturedByNestedClosures(body, parameters)`。
2. **补全 `PredeclareLocalsCapturedByNestedClosures` 作用域过滤**（[BytecodeCompiler.FunctionAndExtensionDefinitions.cs:L291-L303](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.FunctionAndExtensionDefinitions.cs#L291-L303)）：
   镜像 `VisitSetStatement`（[BytecodeVisitor.Statements.Basic.SetAndSliceAssignment.cs:L130-L191](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.SetAndSliceAssignment.cs#L130-L191)）的解析顺序：
   ```csharp
   foreach (var neededName in preScan.NamesNeededByNestedClosures)
   {
       if (!preScan.AssignedVariables.Contains(neededName))
           continue;
       if (IsLocalVariable(neededName) ||
           IsCapturedVariable(neededName) ||
           IsGlobalVariable(neededName) ||
           IsClassField(neededName) ||
           IsImportedName(neededName))
       {
           continue;
       }

       DeclareLocalVariable(neededName);
   }
   ```
   > **边界核对**：执行前须核对带显式类型注解的同名赋值（如内层写 `state:int <- 100`）在解释器与 IL 模式下的遮蔽语义；如存在显式局部遮蔽语义，应按与解释器/IL 一致的规则处理，不可引入新分歧。
3. **补全 `AnalyzeClosureCaptures` 参数集合**（[BytecodeVisitor.Values.FunctionsAndClosures.cs:L127](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Values.FunctionsAndClosures.cs#L127)）：将 `paramNames` 并入 `ownLocals`。
4. **复核运行期与 JIT 透传**：确认 `ClosureEnvironment` 链式查找（[VirtualMachine.CompiledRuntime.cs:L148-L241](../../Old8Lang.VirtualMachine/VM/VirtualMachine.CompiledRuntime.cs#L148-L241) `CompiledLoadGlobal`/`CompiledStoreGlobal`）以及 `VmRoundTrip` 序列化反序列化后的 `CapturedVariables` 均可透传共享 `UpValueCell`，且 `const` 只读约束与捕获变量类型注解在跨层写回时仍然生效。

### 3. 预期结果
- 解释器、IL、VM、VM 字节码往返四种路径执行 `make(0)` 均输出 `122232`。
- 三层嵌套闭包写回、全局变量/类字段在嵌套闭包中写回、中间层形参遮蔽、`const` 捕获变量拒绝写回均三模式一致。

---

## T-04：`PersistedIlCompiler` / 持久化 ILVerify 131 条缺口收口

### 1. 问题代码定位
- 历史 131 条缺口（54 Conformance + 77 Migrated）随 Roslyn C# 14 转译器上线（`e9c77324` / R5-02）已全部清零，[known-defects.json](../../tests/Catalog/known-defects.json) 已删除 `persistedIlVerificationGaps`，[CatalogParityTests.cs:L152-L157](../../tests/Old8Lang.Tests.Conformance/Infrastructure/CatalogParityTests.cs#L152-L157) 已锁死禁止回流。
- 残余收口点：
  1. [ConformanceModels.cs:L474-L475](../../tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceModels.cs#L474-L475)：0 引用的死属性 `SkipIlVerification` 及过时注释；
  2. [BackendAdapters.cs:L603-L604](../../tests/Old8Lang.Tests.Conformance/Infrastructure/BackendAdapters.cs#L603-L604) 与 [MigratedConformanceBridge.cs:L73,L260-L262](../../tests/Old8Lang.Tests.Conformance/Infrastructure/MigratedConformanceBridge.cs#L73)：过时注释仍描述旧的按 CaseId 跳过持久化缺口机制；
  3. [EcmaIlVerificationService.cs:L57-L65](../../Old8Lang.Compiler/Verification/EcmaIlVerificationService.cs#L57-L65) 仅校验内存编译路径（`persisted: null`），而 [RoslynPersistedCompiler.cs](../../Old8Lang.Compiler/Roslyn/RoslynPersistedCompiler.cs) 生成的持久化 DLL 包装层尚未有显式 `VerifyAssemblyBytes` 断言。

### 2. 修复建议
1. 移除 `ConformanceModels.cs:L474-L475` 死属性 `SkipIlVerification`，更新上述过时注释。
2. 在 [CliDllCompilationTests.cs](../../tests/Old8Lang.Tests.Backends/Compiler/Persistence/CliDllCompilationTests.cs) 或 [PersistedIlTests.cs](../../tests/Old8Lang.Tests.Backends/Compiler/AdvancedSemantics/PersistedIlTests.cs) 中，为 `PersistedIlCompiler.CompileToDll` 生成的磁盘 DLL 增加 `EcmaIlVerificationService.VerifyAssemblyBytes(File.ReadAllBytes(dllPath))` 断言（覆盖普通脚本、类/方法包装与含闭包/泛型脚本）。
3. 勾销 [Todo.md](../Todo.md) 第 4 项。

### 3. 预期结果
- 内存 IL 与持久化磁盘 DLL 包装层均经真实 `ILVerify`（`SanityChecks = true`）零豁免通过；`conformance_report.py --strict` 无缺口告警。

---

## T-05：遗留回归测试中的笼统异常断言审计（实测 84 处 / 34 文件）

### 1. 问题代码全景清单
全量扫描结果：`Assert.Throws<Exception>` = **0**，`Assert.ThrowsAny<Exception>` = **84 处（34 个文件）**，另发现 `Assert.NotNull(Record.Exception(...))` = **19 处**（其中 17 处在 [DiscardAndDeleteTests.cs:L428-L515](../../tests/Old8Lang.Tests.Conformance/Language/ControlFlow/DiscardAndDeleteTests.cs#L428-L515)）。

> **继承关系陷阱**：[CompilerException.cs:L6](../../Old8Lang.Core/Error/CompilerException.cs#L6) 与 `VmException`（[VirtualMachine.Helpers.Validation.cs:L390](../../Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.Validation.cs#L390)）直接继承 `Exception` 而非 `Old8Exception`；IL 动态委托调用可能外包 `TargetInvocationException`。改造时必须通过统一拆包辅助或 `ConformanceCase` 的 `ExpectError` 精准断言，切勿机械替换为 `Assert.Throws<Old8Exception>`。

#### 分批清偿文件清单（34 文件 / 84 处）

| 批次 | 类别 | 文件路径 | 处数 | 行号 | 关键问题与目标断言 |
|---|---|---|---:|---|---|
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Parser/Declarations/ClassBlockEofTests.cs` | 2 | L18, L27 | 紧跟 `IsType<SyntaxError>` → 直接 `Assert.Throws<SyntaxError>` |
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Backends/Interpreter/Collections/TupleTests.cs` | 1 | L120 | 紧跟 `IsType<TypeError>` → 直接 `Assert.Throws<TypeError>` |
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/CrossModeDefectsRetainedTests.cs` | 3/8 | L307, L311, L315 | 已断言 `Old8Exception`+`TYPE_ERROR` → 走统一拆包断言或 `ExpectError` |
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/E2ExecutionIntegrityRegressionsTests.cs` | 5 | L135, L150, L165, L178, L192 | L135/150/165/192 已 `IsType<TypeError>`；L178 补齐精确异常类型 |
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/ModuleBridgeCallSiteTests.cs` | 1 | L16 | 拆包 `VmException` → 改用精准拆包辅助 |
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/NamedArgumentsAndListIndexCrossModeTests.cs` | 1/2 | L58 | 已断言 `ArgumentError` → 精确拆包（L61 随批 2 一并收口） |
| 批 1 | A（冗余包装） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/TupleIndexAndCreateInstanceErrorTests.cs` | 2 | L35, L65 | 紧跟 `IndexError`/`ArgumentError` → 精准拆包断言 |
| 批 1 | C（IL 单测） | `tests/Old8Lang.Tests.Backends/Compiler/Async/AsyncUnsupportedAwaitTests.cs` | 1 | L246 | 混跨 Parse+Compile 两阶段 → 拆分阶段精确断言 `SyntaxError`/`CompilerException` |
| 批 1 | C（IL 单测） | `tests/Old8Lang.Tests.Backends/Compiler/Async/TaskStaticMethodIlTests.cs` | 1 | L118 | 精确断言 `CompilerException` + 消息 |
| 批 1 | C（IL 单测） | `tests/Old8Lang.Tests.Backends/Compiler/Exceptions/ErrorCompilationRetainedTests.cs` | 2 | L150, L160 | L150 改 `CompilerException`；L160 改 `NameError` |
| 批 1 | C（IL 单测） | `tests/Old8Lang.Tests.Backends/Compiler/GuiIlBackendTests.cs` | 4 | L266, L281, L305, L322 | 收敛为精确 `Old8Exception` 子类（`ArgumentError`/`InvalidOperationError`） |
| 批 1 | C（IL 单测） | `tests/Old8Lang.Tests.Backends/Compiler/Types/GenericNullableIlRetainedTests.cs` | 1 | L62 | 精确断言 `CompilerException`/泛型错误 |
| 批 1 | D（VM 单测） | `tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/VMBytecodeSerializationTests.cs` | 2 | L705, L1546 | L705 精确反序列化异常+消息；**L1546 (`10/0`) 零断言 → 改 `ZeroDivisionError`** |
| 批 1 | D（VM 单测） | `tests/Old8Lang.Tests.Backends/VirtualMachine/Exceptions/VMTypeErrorTests.cs` | 1 | L24 | **外层 `catch (Exception)` 吞异常漏洞** → 移除兜底 `catch`，精确断言 `TypeError`/`CompilerException` |
| 批 1 | D（VM 单测） | `tests/Old8Lang.Tests.Backends/VirtualMachine/GuiVmBackendTests.cs` | 2 | L252, L267 | 收敛为精确 `Old8Exception` 子类 |
| 批 1 | D（VM 单测） | `tests/Old8Lang.Tests.Backends/VirtualMachine/Types/VMAnnotatedLocalAssignmentRetainedTests.cs` | 5 | L29, L47, L62, L81, L116 | 全部收敛为 `TypeError` |
| 批 1 | E（GUI 集成） | `tests/Old8Lang.Tests.Integration/Gui/GuiBindingIntegrationTests.cs` | 8 | L130, L157, L195, L220, L276, L293, L353, L414 | 与同文件 L240/253/308/322 对齐，收敛至精确 `Old8Exception` 子类 |
| 批 2 | B1（高危盲测） | `tests/Old8Lang.Tests.Conformance/Language/Functions/BuiltinShadowingTests.cs` | 3 | L67, L72, L76 | **三模式零类型零消息盲测** → 升级 `ConformanceCase` + `ExpectError` |
| 批 2 | B1（高危盲测） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/AdvancedSemantics/ScopeExtensionsCrossModeTests.cs` | 3 | L286, L288, L290 | **三模式零类型零消息盲测** → 升级 `ExpectError` |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/CrossModeDefectsRetainedTests.cs` | 5/8 | L73, L77, L111, L114, L118 | **L73/77 零断言盲测**；L111/114/118 仅取 `.Message` → 精确异常类型+错误码 |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/IlInvalidProgramDefectRegressionTests.cs` | 4 | L217, L218, L219, L233 | L217–219 精确 extern 缺失错误；L233 精确 `Old8Exception` 子类 |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/Modules/CircularImportRetainedTests.cs` | 2 | L47, L60 | 循环依赖精确 `ImportError`/`CompilerException` |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/NamedArgumentsAndListIndexCrossModeTests.cs` | 1/2 | L61 | VM 精确断言 `ArgumentError` |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/NullableStorageRegressionTests.cs` | 3 | L27, L31, L35 | 升级为 `ExpectError`（`TYPE_ERROR`/`TypeError`） |
| 批 2 | B1（高危盲测） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/Semantics/SemanticsTests.cs` | 1 | L283 | **零类型零消息盲测** → 精确越界错误类型（`IndexError`） |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/TodoGapRetainedMechanismTests.cs` | 3 | L35, L39, L43 | 空接收者赋值精确语言错误类型（非仅判非 NRE） |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/Types/GenericBodyLocalAnnotationSpecializationTests.cs` | 3 | L137, L140, L143 | `struct` 泛型约束违反 → `TypeConstraintError` / `ExpectError` |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/Types/GenericInferenceRetainedTests.cs` | 3 | L218, L222, L226 | 泛型推断失败 → `TypeInferenceError` / `ExpectError` |
| 批 2 | B1（跨模式） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Interpreter/Classes/GenericStaticMemberCrossModeTests.cs` | 3 | L203, L208, L213 | 泛型静态成员约束违反 → `TypeConstraintError` / `ExpectError` |
| 批 2 | B2（阶段差异） | `tests/Old8Lang.Tests.Conformance/Language/Concurrency/LockBindingTests.cs` | 1 | L36 | IL 编译期阶段差异 → `ModeOverrides[Il]` + `differenceDocAnchor` 或 `CompilerException` |
| 批 2 | B2（阶段差异） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/AsyncBlockScopeCrossModeTests.cs` | 1 | L55 | IL 编译期 vs Interp/VM 运行期 → `ModeOverrides[Il]` 或 `CompilerException` |
| 批 2 | B2（高危盲测） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/CrossModeBlockScopeIsolationTests.cs` | 1 | L27 | **IL 编译期零消息盲测** → 精确 `CompilerException` + 消息或 `ExpectError` |
| 批 2 | B2（阶段差异） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/Modules/ModuleAliasBareNameLeakCrossModeTests.cs` | 1 | L109 | IL 编译期阶段差异 → `CompilerException` + 消息或 `ExpectError` |
| 批 2 | B2（高危盲测） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Compiler/Semantics/SemanticsReviewRegressionTests.cs` | 1 | L111 | **IL private getter 零消息盲测** → 精确权限/编译错误断言 |
| 批 2 | B2（阶段差异） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/Interpreter/Functions/LexicalScopeCrossModeTests.cs` | 2 | L76, L171 | IL 编译期未声明变量 → `CompilerException` + 消息或 `ExpectError` |
| 批 2 | B2（阶段差异） | `tests/Old8Lang.Tests.Conformance/Language/Migrated/VirtualMachine/Execution/VMUnassignedGlobalReadCrossModeTests.cs` | 1 | L73 | IL 编译期阶段差异 → 与 Interp/VM `NameError` 对齐为 `ExpectError` + `ModeOverrides[Il]` |

### 2. 修复建议与防回流设计
1. **统一拆包辅助**：在 [MigratedConformanceBridge.cs](../../tests/Old8Lang.Tests.Conformance/Infrastructure/MigratedConformanceBridge.cs) 增加 `AssertThrowsUnwrapped<TException>(...)`，仅拆包 `TargetInvocationException`/`VmException` 且要求最终异常精确匹配 `TException`（严禁放行 `NullReferenceException` 等宿主崩溃）。
2. **契约升级与目录同步**：按五维测试契约，将 B1/B2 跨模式负例优先转为静态 `ConformanceCase` + `ModeExpectation.ExpectError(stage, errorCode, exceptionTypeName, messageContains, expectedLine)`，绑定真实 `FeatureIds`/`ApiIds` 并设 `:error` 维度；每批次完成后运行 `ScenarioInventoryTests` + `python3 tests/Tools/update_scenario_catalog.py` 刷新 [scenario-catalog.json](../../tests/Catalog/scenario-catalog.json)。
3. **附带清理**：同步将 [DiscardAndDeleteTests.cs:L428-L515](../../tests/Old8Lang.Tests.Conformance/Language/ControlFlow/DiscardAndDeleteTests.cs#L428-L515) 的 17 处 `Assert.NotNull(Record.Exception(...))` 收敛为精确异常类型断言。
4. **静态门禁防回流**：在 [tests/Tools/check_layout.py](../../tests/Tools/check_layout.py) 的 `R-LAYOUT-08` 中新增静态拦截——禁止测试源码出现 `Assert.ThrowsAny<Exception>`、`Assert.Throws<Exception>`、`Assert.ThrowsAnyAsync<Exception>`、`Assert.ThrowsAsync<Exception>` 以及无异常类型校验的 `Assert.NotNull(Record.Exception(...))`。

### 3. 预期结果
- 全仓 `Assert.ThrowsAny<Exception>`、`Assert.Throws<Exception>` 清零；`check_layout.py` 固化防回流；`ScenarioInventoryTests` 与 `conformance_report.py --strict` 全绿。

---

## T-06：并行全量门禁下 Backends 6 个并发/异步/性能冒烟用例瞬态失败

### 1. 问题代码定位（逐用例实锤）

| # | 用例 | 问题代码 | 实锤根因 |
|---|---|---|---|
| 1 | `VMConcurrencySemaphoreTests.Semaphore_ZeroInitialCount_BlocksAcquire` | [VMConcurrencySemaphoreTests.cs:L226-L249](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Concurrency/VMConcurrencySemaphoreTests.cs#L226-L249) | **缺 `t.Join()` + 硬编码 `Sleep(200)`**：高负载下子线程尚未结束主线程就调用 `SemaphoreDispose(sem)` 并读取 `stringWriter`，导致已释放句柄异常或漏读 `"Timeout"` |
| 2 | `VMConcurrencyMutexTests.MutexTryLock_Timeout_ReturnsFalse` | [VMConcurrencyMutexTests.cs:L102-L149](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Concurrency/VMConcurrencyMutexTests.cs#L102-L149) | L119 丢弃 `CountDownLatchWaitTimeout(holderReady, 5000)` 返回值；线程池饱和时 `holder` 启动慢导致 `tryLockTask` 越过等待抢先持锁；未标 `[Collection("Sequential")]` |
| 3 | `VMPerformanceSmokeTests.ChannelMpmc4Workers_CompletesWithoutLosingMessages` | [VMPerformanceSmokeTests.cs:L199-L277](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VMPerformanceSmokeTests.cs#L199-L277)、[ResourceManager.cs:L433-L446](../../Old8Lang.Concurrency/Concurrency/ResourceManager.cs#L433-L446) | **消费者存在真实漏排空竞态**：`ChannelTryReceive(ch, 10)` 超时返回 `null` 后，若最后一生产者恰好完成发送并把 `producerDone` 加到 4，消费者执行 `elif producerDone == 4 { break }` 直接退出，遗弃通道缓冲区剩余消息；叠加 `TryReceiveChannel` 10ms 纯 `SpinWait` 空烧 CPU 与无 `[Collection("Sequential")]` 易超 5s 上限 |
| 4 & 5 | `VMPerformanceSmokeTests.HighArgCount_CallHotPath_StaysWithinSmokeLimits` & `ObjectFieldAndMethodCallHotPath_StaysWithinSmokeLimits` | [VMPerformanceSmokeTests.cs:L20-L53,L129-L163,L218-L235](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VMPerformanceSmokeTests.cs#L20-L53) | 同目录 `VMEdgePerformanceTests`/`VmLifecycleRetentionTests` 均标 `[Collection("Sequential")]`，唯独 `VMPerformanceSmokeTests` 漏标，与全量并行测试及 Roslyn 编译抢占 CPU/GC；且 `ExecuteMeasured` 仅单样本计时，受单次抢占抖动直接误报 |
| 6 | `AsyncGeneratorSameProcessProbeTests.ConsecutiveIlCompilations_AsyncGeneratorPipelineConsumesAllItems` | [AsyncGeneratorSameProcessProbeTests.cs:L12,L87-L137](../../tests/Old8Lang.Tests.Backends/Compiler/Generators/AsyncGeneratorSameProcessProbeTests.cs#L12)、[ErrorException.cs:L57](../../Old8Lang.Core/Error/ErrorException.cs#L57)、[Compiler.cs:L181-L203](../../Old8Lang.Compiler/Compiler.cs#L181-L203) | 未标 `[Collection("Sequential")]`；且暴露**生产并发缺陷**：`Old8Exception.CurrentSourceContextProvider` 是**进程级普通静态属性**（非 `AsyncLocal`），并行调用 `Compiler.Compile` / `RoslynIlCompiler.CompileInMemory` 时存在跨线程读写覆盖竞态 |

### 2. 修复建议
1. **修复生产代码静态共享竞态**：
   - 将 [ErrorException.cs:L57](../../Old8Lang.Core/Error/ErrorException.cs#L57) 的 `CurrentSourceContextProvider` 改为由 `private static readonly AsyncLocal<ISourceContextProvider?> CurrentSourceContextProviderSlot = new();` 支撑的属性（对外静态属性签名保持不变，实现按异步上下文隔离）。
   - 核查 [IlDebugMap.cs:L44](../../Old8Lang.Compiler/IlDebugMap.cs#L44) 的 `_current` 字段是否为 `[ThreadStatic]` 或 `AsyncLocal`；若为普通 `static`，一并改为 `AsyncLocal<IlDebugMap?>`。
2. **修复测试中的真实并发 Bug**：
   - [VMConcurrencySemaphoreTests.cs:L226-L249](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Concurrency/VMConcurrencySemaphoreTests.cs#L226-L249)：删除 `Sleep(200)`，改为显式 `t.Join()` 后再 `SemaphoreDispose(sem)`，确保子线程完整打印并退出后再销毁信号量与读取输出。
   - [VMConcurrencyMutexTests.cs:L119](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Concurrency/VMConcurrencyMutexTests.cs#L119)：改为阻塞 `CountDownLatchWait(holderReady)`（或在 `WaitTimeout` 返回 `false` 时显式抛错/断言），并同时断言 `timeoutOccurred == 1` 与输出 `"Lock timeout"`。
   - [VMPerformanceSmokeTests.cs:L256-L271](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VMPerformanceSmokeTests.cs#L256-L271)：修复 MPMC 消费者终止条件——收到 `null` 且观察到 `ChannelIsClosed(ch)` 或 `producerDone == workers` 时，**必须做最终排空（再次调用 `ChannelTryReceive(ch, 0)` 直到确认通道已关闭且队列为空）**，绝不在可能残留缓冲元素时提前 `break`。
   - 评估 [ResourceManager.cs:L433-L446](../../Old8Lang.Concurrency/Concurrency/ResourceManager.cs#L433-L446) 的 `TryReceiveChannel(int, int)`：当 `timeoutMs > 0` 且短自旋（如数次 `SpinOnce`）未命中时，退避至可取消的异步等待（避免多线程 10ms 纯自旋打满 CPU），同时确保不回归 MPMC 吞吐基准。
3. **补齐并行隔离与稳健采样**：
   - 为 [VMPerformanceSmokeTests.cs](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VMPerformanceSmokeTests.cs) 与 [AsyncGeneratorSameProcessProbeTests.cs](../../tests/Old8Lang.Tests.Backends/Compiler/Generators/AsyncGeneratorSameProcessProbeTests.cs) 添加 `[Collection("Sequential")]`。
   - 将 `VMPerformanceSmokeTests.ExecuteMeasured`（L218-L235）调整为 1 次预热 + 3 次采样取最佳耗时（分配量仍严格断言不退化），消除单次 OS 抢占/后台 GC 毛刺，同时继续拦截任何数量级的性能退化。

### 3. 预期结果
- 6 个用例在并行全量门禁及单类 20 轮连续压测下 **100% 稳定通过**；`CurrentSourceContextProvider` 在高并发多线程编译场景下无跨线程上下文串扰。
