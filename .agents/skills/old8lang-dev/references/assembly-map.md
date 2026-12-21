# 程序集边界速查

权威说明：`Docs/DEVELOPMENT_WORKFLOW.md §4.1`、`Docs/ARCHITECTURE.md §2`。

## 依赖方向

```text
Old8Lang.App / LanguageServer / Benchmarks / Tests
              ↓
Old8Lang.Hosting（组合根）  Old8Lang.Modules.Official（模块绑定）
              ↓
Interpreter / Compiler / VirtualMachine（三者互不引用）
              ↓
Old8Lang.Runtime（运行时值、内置函数、模块/类型系统、字节码格式、共享契约）
              ↓
Old8Lang.Syntax（AST + 解析器）
              ↓
Old8Lang.Core（SourcePosition、诊断、词法、预处理）
```

侧向程序集（不依赖执行后端）：`Old8Lang.Concurrency`、`Old8Lang.Observability`、`Old8Lang.ProjectSystem`、`Old8Lang.Modules.Abstractions`。

## 放哪里的判定顺序

1. 只是语法结构与解析 → `Old8Lang.Syntax`
2. 运行时值、类型、内置函数、模块系统、共享契约 → `Old8Lang.Runtime`
3. 只服务某一种执行方式 → 对应后端
4. 装配与注册 → `Old8Lang.Hosting` / `Old8Lang.Modules.Official`
5. 拿不准 → 先查上表与 `Docs/DEVELOPMENT_WORKFLOW.md §4.1`，不要新增跨层引用「先跑起来再说」

## 跨层契约（Runtime 提供的唯一通道）

- `RuntimeVisitors`：后端访问 Visitor 相关能力
- `ILangInterpreter`：调用解释执行
- `IVirtualMachine`：调用 VM
- `IBytecodeCompiler`：调用字节码编译
- `IAsyncStateMachineGenerator`：异步状态机生成

原则：需要另一种后端的能力时，通过上述契约注入，**不要** `new` 对方的 Visitor / 后端类型。

## 模块与作用域

- 官方模块只由组合根注册：`OfficialModules.RegisterAll(builder)`。
- 执行代码里不得调用会修改进程默认目录的 `RegisterAll()`。
- 新建 `VariateManager`、捕获闭包、克隆生成器时必须带宿主传入的 `StandardLibraryCatalog`。
- 没有宿主上下文的临时作用域用 `StandardLibraryCatalog.Empty`（失败关闭）。
- 执行实例不要读取 `StandardLibraryRegistry`。

## 边界测试

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"
```

固化约束的测试：

- `SyntaxParserBoundaryTests`
- `BackendAssemblyBoundaryTests`
- `HostModuleIsolationTests`

改动模块装配、作用域派生、csproj 引用后必须重跑。

## 自查 csproj 引用

```bash
# 列出各项目的 ProjectReference
grep -n "ProjectReference" */*.csproj

# 确认 Runtime 没有引用后端、后端互不引用
grep -rn "Old8Lang.Interpreter\|Old8Lang.Compiler\|Old8Lang.VirtualMachine" \
  Old8Lang.Runtime/*.csproj Old8Lang.Interpreter/*.csproj \
  Old8Lang.Compiler/*.csproj Old8Lang.VirtualMachine/*.csproj
```

预期：Runtime 的引用列表里不出现任何后端；三个后端的引用列表里不出现彼此。
