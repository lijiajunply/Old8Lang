# 批次 19：生成器清理、异步形态与 VM 重载分派

状态：已完成（四代理并行：generator-cleanup / async-shapes / pipeline-filter / vm-overload）。基线 HEAD `3eb674d8`（批次 18 提交后），探针在 `/tmp/b19a`~`/tmp/b19d`。

## 0. 范围与契约

| 项 | 基线下现象 | 裁决 / 目标 |
|---|---|---|
| 惰性推导式 `(x for x in src())` 提前 break | 解释器来源生成器 `finally` 不执行（trace=0），IL/VM 执行（trace=1） | 三模式提前终止都释放上游并执行 `finally` 一次 |
| `async for` 提前 break | 解释器不执行异步生成器 `finally`，IL/VM 执行 | 三模式 `finally` 执行一次 |
| `await WhenAny` 返回形态 | Delay+FromResult 混合在 IL 抛转换错误；两个异步函数时 IL 返回 Task，解释器/VM 返回首值 | 统一为「await WhenAny 直接得到首个完成任务的结果值」 |
| 嵌套异步异常 catch 值形态 | 解释器含 ANSI/位置/栈，IL 纯 message，VM 当返回值时 `TYPE_ERROR` | 统一为可观察 `Message`/`ErrorCode` 的语言错误值 |
| 同步生成器管线 `filter(source())` | 解释器 220，IL/VM 15（过滤丢失） | 三模式 220 |
| VM 泛型/专用重载分派 | `-f`/`-il` 专用优先；VM 永远命中泛型 | 统一为「参数类型精确匹配的非泛型重载优先」 |

## 1. 代理结果

### 1.1 generator-cleanup

- 结论：`async for` 迭代**异步**生成器在基线下三模式已一致（`p2_asyncfor` 1/1/1），真正可复现的差异是**同步**生成器在 `async for` 中提前退出时无清理。
- 改动：`InterpreterVisitor.Values.cs` 的 `EnumerateGeneratorForLazySequence` 改为 try/finally `generator.Dispose()`；`AsyncForInStatementExecutionExtensions.RunStandard` 同步分支加 try/finally `generator.Dispose()`。
- 探针：`/tmp/b19a/p1_lazy.old8` 三模式 `1`；`p1_full`、`p2j_full`、`p2j_syncgen`（`j:1`）三模式一致。
- 新发现（未修，记 Todo）：同步生成器在异步生成器上下文中的 `async for` 清理/计数差异；同步生成器 `async for` 分支 break 后未重置 `BreakFlag`。

### 1.2 async-shapes

- 改动：`DotOperatorILHelper.RuntimeWhenAny` 收集内层 `Task`/`TaskLangValue`，`Task.WhenAny` 后把已完成任务按其结果类型解包成 `Task<object>`（无结果任务得到 null）；IL 生成类型改 `typeof(Task<object>)`；`TypeInferenceVisitor` 的 `WhenAny` 返回类型同步。
- catch 值：`ErrorLangValue.Message`、VM `VMValueFormatter`、IL `ExceptionWrapper.Message` 统一取 `FriendlyMessage`（首行裸文本），`ErrorCode` 保留语言错误码；错误值可以原样从异步函数返回。
- 探针：`/tmp/b19b/whenany_mixed.old8` → `x/done`，`whenany_async.old8` → `fast/fast`，`async_nested_catch3.old8` → `除零错误 / ZERO_DIVISION_ERROR / 除零错误`，三模式一致。

### 1.3 pipeline-filter

- 结论：按 source/filter/transform 三层同步生成器管线（偶数平方和 220）在当前 HEAD 三模式均通过，缺陷已被前批生成器改动收口，无需代码改动。
- 产物：保留跨模式回归 `GeneratorPipelineFilterCrossModeTests` 防止回退。

### 1.4 vm-overload

- 契约：参数静态类型精确匹配的非泛型重载优先，未命中再回落泛型。
- 改动：`BytecodeCompiler` 增加「名称+参数类型」顶层重载登记与 `ResolveTopLevelOverloadIndex`；`BytecodeVisitor.Statements.Definitions` 按完整签名去重并逐个编译登记；`BytecodeVisitor.Values` 与 `Expressions.FunctionCall` 调用处先查专用重载；`BytecodeVisitor.Generics` 补 `GetStaticArgumentTypeNames`。无字节码格式变更。
- 探针：`/tmp/b19d/overload.old8` 三模式 `generic: 42 / int: 42 / generic: test / string: test`；`dedicated_only.old8` 三模式 `int: 7 / string: hi / two: 5`。
- 边界与遗留（记 Todo）：IL 对 double 实参误选 int 重载；解释器显式泛型调用要求泛型声明在首位；Runtime 并发测试偶发拖垮宿主。

## 2. 合并与验证

- 移植方式：`git -C <worktree> diff 3eb674d8` / `git diff HEAD` + `git apply --3way`；async-shapes 的 `ErrorLangValue.Split.cs` 与 `VMValueFormatter.cs` 两处冲突按主基线既有契约（`FriendlyMessage` 裸首行）保留 ours，`ExceptionWrapper` 的重复 `Message`/`ErrorCode` 定义删除并统一为 `FriendlyMessage`。
- 构建：`dotnet build Old8Lang.sln -c Release` → 0 错误。
- 三模式探针：见 §1，五组探针全部一致。
- 测试：Parser 955 / Backends 1927（2 skipped）/ Conformance 995 / 严格档 991+4 已知缺陷；`update_scenario_catalog.py` uncoveredScenarios=0；PR 门禁七项目 exitCode 0、failures 为空。明细见 test.md §8.42。
