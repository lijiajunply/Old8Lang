# 实施计划：第五轮遗留边界与门禁修复

## 阶段划分

### 阶段 1：内存 IL 多闭包共享捕获修复
1. 在 `Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs` 补充 `PlannedSharedCaptureSlots` 等共享槽位契约。
2. 在 `Old8Lang.Compiler` 实现 `SharedCapturePlanner` 并在函数/方法/顶层入口接入。
3. 更新 `CompilerVisitor.SetValueToIl.cs`、`FuncLangValueIlCompilerExtensions.cs`、`ClosureDisplayClassFactory.cs`，支持多闭包复用同一 `SharedCaptureEnvironmentLocal` 并保留 `useDirectFields` 零数组优化。
4. 编写内存 IL 与三模式回归测试（先只读后写入、后声明变量、多闭包共写、外层读写、实例隔离、嵌套逃逸）并验证。

### 阶段 2：持久化 DLL 闭包写回与用户类字段捕获修复
1. 修复 `LocalManager.EmitLoadCapturedLocal`、`CompilerVisitor.Expressions.cs`、`FuncLangValueIlCompilerExtensions.cs` 对持久化 `TypeBuilder` 跳过 `castclass` 的问题。
2. 修复 `CompilerVisitor.Statements.cs` 对持久化 `TypeBuilder` 字段赋值跳过 `stfld` 导致堆栈不平衡的问题。
3. 接入 `PersistedAssemblyHelper.EmitPersistedLambdaClosure` 共享捕获环境复用，并补齐 `ReturnValueLocal`。
4. 更新 `ClosureAppBenchmarkRunner.cs` 对应持久化入口（如适用），新增持久化 DLL（ALC + 独立进程）回归测试并验证 `EventHandler_DispatchCycle` 与 `OrderPipeline_PrecreatedReuse`。

### 阶段 3：`CompileChurnRunner` 测量门禁与故障注入
1. 在 `Old8Lang.Benchmarks/Tools/CompileChurnRunner.cs` 实现 `AcceptanceResult`、`EvaluateAcceptance(ChurnReport)` 与退出码修正。
2. 在 `Old8Lang.Benchmarks/Tests/CompileChurnAcceptanceTests.cs` 编写全量故障注入测试（单元 + 端到端 + 历史第五轮 JSON 回放）。
3. 运行 `dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj` 验证全部通过。

### 阶段 4：全量回归与文档收尾
1. 补充 `.old8` 测试文件（`TestFiles/CompilerTests/`）。
2. 运行全量构建、`Old8Lang.Tests` 默认档、`Architecture` 测试、`Old8Lang.Benchmarks` 测试及 `build-dll` 独立进程验证。
3. 编写 `test.md` 完整测试报告，更新 `changes/Todo.md` 勾选对应项并记录解决证据。

## 回滚点
- 每个阶段独立可验证、可回滚；不改动历史归档目录与其他无关后端代码。
