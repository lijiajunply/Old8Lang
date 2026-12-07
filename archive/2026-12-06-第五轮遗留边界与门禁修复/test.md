# 测试报告：第五轮遗留边界与门禁修复

日期：2026-12-06

## 1. 变更范围摘要

1. **内存 IL 同函数内多闭包共享捕获写回**
   - `Old8Lang.Runtime/Compiler/CodeGeneration/CapturedLocal.cs`、`LocalManager.cs`：扩展 `CapturedLocal` 支持显式绑定每波次共享环境槽位；`LocalManager` 增加 `CanEmitCastClass` 及多共享环境加载辅助。
   - `Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs`、`ClosureDisplayClassFactory.cs`、`Compiler.cs`、`CompilerVisitor.Expressions.cs`、`CompilerVisitor.SetValueToIl.cs`、`CompilerVisitor.Statements.cs`：将顶层直线代码的共享捕获从“单次一次性接管”升级为“逐波次共享单元/环境合并”，后续闭包新增的局部变量同步纳入共享写回，既有共享变量保持同一引用不分裂，同时保留第五轮单直返闭包 `DirectFields` 零数组优化。
2. **持久化 DLL 闭包标量写回与用户类字段捕获**
   - `Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs`：接入统一的共享捕获环境机制，并补齐 `ReturnValueLocal`。
   - `LocalManager.EmitLoadCapturedLocal`、`CompilerVisitor.Expressions.cs`、`CompilerVisitor.Statements.cs`：修正 `PersistedAssemblyBuilder` 下用户类 `TypeBuilder` 被误跳过 `castclass` 与 `stfld` 导致 `System.InvalidProgramException`（ALC 下包装为 `TargetInvocationException`）的缺陷。
   - `Old8Lang.Benchmarks/Tools/ClosureAppBenchmarkRunner.cs`：恢复 `OrderPipeline_PrecreatedReuse_1k` 与 `EventHandler_DispatchCycle_1k` 的持久化 DLL 验证入口。
3. **`CompileChurnRunner` 测量门禁与测试侧故障注入**
   - `Old8Lang.Benchmarks/Tools/CompileChurnRunner.cs`：新增 `AcceptanceResult` 与公开判定函数 `EvaluateAcceptance(ChurnReport)`，将预算中止（`StoppedEarly`）、采样不完整、保留闭包校验失败、静态注册表非零/读取异常、弱引用残留/缺失追踪、以及存活动态程序集数异常全部纳入判定与退出码（`Run` 返回 `acceptance.Passed ? 0 : 1`），显式区分 `retain-closures` 预期 5 个存活、`concurrent-2`/`concurrent-4` 并发常量根（`<=2`/`<=4`）、`control-exec` 预编译基线（`<=1`）与异常增长。
   - `Old8Lang.Benchmarks/Tests/CompileChurnAcceptanceTests.cs`：补充 20+ 条单元测试故障注入与真实 `CompileChurnRunner.Run` 退出码端到端测试。

## 2. 实测记录

| 序号 | 测试项 | 命令 | 结果 |
|---|---|---|---|
| 1 | 解决方案全量构建 | `dotnet build Old8Lang.sln` | 通过（0 错误，0 警告） |
| 2 | 新增与既有闭包/持久化 DLL 回归 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~MultiClosureSharedCaptureTests\|FullyQualifiedName~TypedClosureOptimizationTests\|FullyQualifiedName~SharedCaptureRetypeAssignmentTests"` | 39/39 通过（0 失败） |
| 3 | 四级 `.old8` 回归脚本（`-s` / `-f` / `-il` / `-vm`） | `dotnet run --project Old8Lang.App -- {-s,-f,-il,-vm} TestFiles/CompilerTests/MultiClosureSharedCaptureTest.old8` | 四级全部通过，输出 `multi closure shared capture ok` |
| 4 | 持久化 DLL 独立编译与独立进程运行 | `dotnet run --project Old8Lang.App -- build-dll TestFiles/CompilerTests/MultiClosureSharedCaptureTest.old8 -o /tmp/old8-multiclosure-dll/test.dll && dotnet /tmp/old8-multiclosure-dll/test.dll` | 通过，输出 `multi closure shared capture ok` |
| 5 | ClosureApp 基准全场景校验（含 4 项 PersistentDLL） | `dotnet run --project Old8Lang.Benchmarks --no-build -- --closure-app --label verify --warmup 1 --rounds 1 --out /tmp/old8-closure-app-verify` | 通过（退出码 0，8/8 场景 C#/IL/VM/PersistentDLL 全部通过） |
| 6 | Benchmarks 与 CompileChurn 门禁故障注入测试 | `dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj` | 67/67 通过（含 `CompileChurnAcceptanceTests` 单元故障注入与真实 `--max-minutes 0` 返回 1 / `retain-closures` 返回 0） |
| 7 | 程序集边界 Architecture 测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 73/73 通过（0 失败） |
| 8 | xUnit 全量默认档 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build` | 7,658 通过 / 0 失败 / 3 跳过（既有 StackOverflow 跳过项） |

## 3. 结论

第五轮遗留的三个问题板块（内存 IL 同函数内多闭包共享写回、持久化 DLL 标量写回与用户类字段捕获、`CompileChurnRunner` 测量门禁与故障注入）均已修复并通过全量回归验证，无新增失败项与架构边界违例。
