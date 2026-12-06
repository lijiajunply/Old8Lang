# 规格说明：第五轮遗留边界与门禁修复

日期：2026-12-06

## 1. 背景与目标

根据 `changes/Todo.md` 中第五轮性能再验收与综合评估记录的三类开放问题（对应 `changes/2026-12-06-第五轮性能再验收与编译生命周期/assessment.md` §6 的 P0 项），本次任务解决以下全部问题点：

1. **内存 IL 同函数内多闭包共享写回**：修复同一函数体内第二个（及后续）闭包对新增局部变量的写回不反映回外层直接读取的问题，以及同函数内多个闭包共享同一外层变量时的状态一致性。
2. **持久化 DLL 闭包标量写回与用户类字段捕获**：
   - 修复 `PersistedIlCompiler` 模式下闭包对标量局部变量的写回不反映回外层的问题（如 `EventHandler_DispatchCycle`）。
   - 修复持久化 DLL 闭包捕获并读写用户类实例字段时抛出 `InvalidProgramException`（在 ALC 反射调用中表现为 `TargetInvocationException`）的问题（如 `OrderPipeline_PrecreatedReuse`）。
3. **`CompileChurnRunner` 测量门禁缺口**：修复 `CompileChurnRunner.Run` 仅以 `FinalRetainedClosuresValid` 决定退出码的缺口，增加独立验收判定（涵盖预算中止、采样不完整、弱引用残留、静态注册表增长、异常动态程序集存活）与测试侧故障注入，显式区分 `retain-closures` 预期 5 个存活、并发常量根与异常增长。

## 2. 范围与非目标

### 纳入范围
- `Old8Lang.Runtime`：`LocalManager` 共享捕获槽位规划与 `EmitLoadCapturedLocal` 持久化 `TypeBuilder` 转换。
- `Old8Lang.Compiler`：函数体共享捕获预分析、多闭包共享环境发射、持久化 DLL 共享捕获接入、持久化 `TypeBuilder` 字段赋值与 `ReturnValueLocal` 补齐。
- `Old8Lang.Benchmarks`：`CompileChurnRunner` 独立验收判定、退出码修正、报告输出以及 `ClosureAppBenchmarkRunner` 持久化 DLL 入口恢复（若适用）。
- `Old8Lang.Tests` 与 `Old8Lang.Benchmarks/Tests`：完整的单元测试、持久化 DLL（ALC + 独立进程）回归测试、三模式一致性测试及故障注入测试。
- `TestFiles/`：按规范补充 `.old8` 回归脚本。
- `changes/Todo.md` 与 `Docs/MODE_SUPPORT.md`（若支持矩阵备注需更新）。

### 明确不做
- 不修改历史 `await` 条件分支偶发空串问题（仍保持未解决状态）。
- 不修改 VM 后端执行代码（VM 闭包写回已正常）。
- 不牺牲第五轮单直返闭包（`useDirectFields`）的零 `object[]` 分配优化。
- 不破坏已有嵌套逃逸闭包的实例隔离与快照语义（如 `TypedClosureOptimizationTests.WritableCaptureCases`）。

## 3. 验收标准

1. **内存 IL 多闭包共享写回**：
   - 先只读闭包后写入闭包（含后声明局部变量如 `matchedCount`）、不同捕获集合、多闭包共写同一变量、外层直接读写、实例隔离、嵌套与逃逸等场景在解释器、内存 IL、VM 三模式结果一致。
   - 现有 `TypedClosureOptimizationTests`、`SharedCaptureRetypeAssignmentTests` 全部通过；单直返闭包仍走 `useDirectFields`。
2. **持久化 DLL 闭包写回与用户类字段捕获**：
   - `EventHandler_DispatchCycle` 与 `OrderPipeline_PrecreatedReuse` 在内存 IL、VM、持久化 DLL（ALC 加载 + 独立进程）均输出完全一致的预期结果。
   - 覆盖多闭包共享写回、标量写回、用户类字段读写、方法调用、实例隔离的持久化 DLL 回归全部通过。
3. **`CompileChurnRunner` 验收门禁**：
   - `EvaluateAcceptance` 显式校验预算中止、检查点完整性、弱引用卸载、静态注册表、预期保留与并发常量根。
   - `CompileChurnRunner.Run` 退出码严格由 `Acceptance.Passed` 决定。
   - 故障注入单测与真实进程/方法调用故障注入测试全部通过；第五轮既有 final 原始 JSON 通过新判定。
4. **全量回归**：
   - `dotnet build Old8Lang.sln` 通过。
   - `Old8Lang.Tests` 默认档全量通过，`Architecture` 测试全量通过，`Old8Lang.Benchmarks` 测试全量通过。
   - 报告写入本 change 的 `test.md`，并同步更新 `changes/Todo.md`。
