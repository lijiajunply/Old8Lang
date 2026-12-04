# 任务清单（Task）

- [x] 调研 `ResourceManager`、`VMThreadWrapper`、`VMThreadLangValue`、`SpawnFunction`、`VmThreadMethods` 及 Phase 5 Soak 复现路径
- [x] 编写 `spec.md`、`design.md`、`plan.md`、`task.md`
- [x] 改造 `Old8Lang.Concurrency/Concurrency/VMThreadWrapper.cs`
- [x] 改造 `Old8Lang.Concurrency/Concurrency/ResourceManager.cs`
- [x] 改造 `Old8Lang.Runtime/AST/Expression/Value/Async/VMThreadLangValue.cs`
- [x] 改造 `Old8Lang.Runtime/GlobalFunctions/Implementations/SpawnFunction.cs`
- [x] 改造 `Old8Lang.Runtime/InstanceMethods/Implementations/Thread/VmThreadMethods.cs`
- [x] 修复 `Old8Lang.Runtime/Bytecode/Core/CallFrame.cs` 中 `ClearForPool()` 未清空 `Function`/`Locals`/`ProfileSample` 导致的 `[ThreadStatic]` 帧池 GC Root 滞留
- [x] 编写 xUnit 回归与内存回收测试（`VMThreadLifecycleAndReclamationTests.cs`）
- [x] 运行构建、Architecture 测试、xUnit 默认档、VM 并发性能档与 VM `.old8` 脚本测试
- [x] 运行 Release 2 分钟 Phase 5 Soak 复测并记录对比数据
- [x] 编写 `test.md` 测试报告并更新 `changes/Todo.md`
