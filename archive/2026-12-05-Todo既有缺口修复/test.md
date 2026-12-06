# 测试报告

## 环境与范围

- 2026-12-05，基于 `059601e2`，.NET 10 / Release。
- 生产改动仅为 Compiler 的持久化全局读取转换；不改语法、模块装配、VM 或 async 运行时。
- 原始命令输出保存在 `artifacts/`。本任务没有开展吞吐基准或长期 soak，不报告性能收益。

## IL 持久化 DLL 编译

- 修复前 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~DynamicCollections_PersistedDllAndProcess`：11 通过、1 失败。失败脚本 `sum:int <- 0; values:list <- {3}; sum <- values.Pop(); Assert.Equal("3", sum.ToStr())` 在 `Old8Program.Execute` 抛 `InvalidProgramException`。见 `repro-before.txt`。
- 修复为字段读取按分析槽位类型转换；最终矩阵覆盖 int/double/bool/string，从动态集合取值后用于 ToStr 接收者及 Add 实参；每条都验证 AssemblyLoadContext 加载和独立 dotnet 进程。
- CLI：`dotnet Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -il TestFiles/CompilerTests/persisted_global_value_methods.old8` 通过，输出 PASS。
- CLI：同入口 `build-dll TestFiles/CompilerTests/persisted_global_value_methods.old8 -o /tmp/old8-todo-dll-validation/program.dll`，再 `dotnet /tmp/old8-todo-dll-validation/program.dll`，均通过，输出 PASS。

## 性能测试口径

- 原字符串用例由全进程 GC 净差正值断言改为：预热后同步 VM.Execute 当前线程分配在 `[expected.Length * sizeof(char), 10_000_000]`；逐字符校验 0～999 拼接的完整结果；保留 VM 根、GC 后再次校验结果。
- 另一个独立用例用 NoInlining 隔离强引用，验证 VM 与最终字符串弱引用均可回收。这只验证该工作负载的可回收性，不将堆净差或单次 GC 当作长期泄漏证明。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings`：166 通过、0 失败。
- 同命令追加 `--filter FullyQualifiedName~MemoryUsage_StringAllocation`，三轮独立进程均 2 通过、0 失败，见 `string-memory-r{1,2,3}.txt`。

## 集合验收与 await 调查

- 集合 DLL、解释器 JSON/AnyLangValue 索引、VM 捕获集合索引赋值的已有修复纳入相关回归。
- 新增 `AwaitInConditional_ControlledCompletionPreservesBothBranches`：嵌套 fastTask/slowTask，TaskCompletionSource 控制任务，分别覆盖 inline / RunContinuationsAsynchronously 续体策略；各 200 次、合计 400 次调用包含同步完成、明确挂起恢复及线程池完成竞争。
- 原始 await 条件回归、delay=0/1/10 各 50 次双分支回归与新受控回归通过。检查状态派发、提升变量、awaiter 字段保存/恢复和 builder 协议未确定原偶发失败根因。未改 async 生产代码，Todo 保持未解决。
- 相关项命令：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~CliDllCompilationTests|FullyQualifiedName~Stage4CollectionOptimizationTests|FullyQualifiedName~CollectionAcceptanceGapTests|FullyQualifiedName~Closure_CapturedCollectionIndexAssignment|FullyQualifiedName~AwaitInConditional|FullyQualifiedName~DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory'`：38 项中 37 通过、1 失败；唯一失败为下述监控断言，集合与 await 项均通过。随后最终完整默认档全部通过。

## 构建与默认档

- `dotnet build Old8Lang.sln -c Release`：成功，0 警告、0 错误。
- 首轮 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-restore`：7590 通过、3 Skip、1 失败。
- 最终 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build`：7591 通过、3 Skip、0 失败，见 `default-final.txt`。
- 失败项 `PerformanceEvolutionTests.DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory` 第 69 行 `metrics.TotalAllocatedBytes > 0`；相关项筛选也失败。本任务未改该实现或断言，未做旧版本对照，不宣称已证明为基线缺陷；已记入 Todo，未顺手修复。

## 验收结论

IL 全局值类型持久化问题和 VM 字符串测试口径已修复；集合已有修复复验通过。await 原偶发空结果未复现，尚不能关闭；完整性能档与最终默认档通过；首轮及相关项筛选的监控分配断言失败仍保留为偶发问题记录。
