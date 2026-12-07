# 独立代码审核报告：惰性推导式、管道、数据流与集合容量（P0–P6）

- **审核日期**：2026-12-07
- **基线提交**：`66cbd1a4`
- **审核范围**：`changes/2026-12-07-惰性推导式与管道/`（`spec.md` / `design.md` / `plan.md` / `task.md` / `test.md`）对应的全部未提交改动（94 个已修改文件 + 20 个新增源码/测试文件 + 新增 `.old8` 用例）
- **审核方式**：只读代码审查 + 使用既有 `Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll` 在 `/tmp` 执行小型定向复现（未改动任何产品/测试/配置文件，未重复运行全量套件或性能档）
- **总体结论**：**不建议直接合入（阻塞项 5 个 Critical/High + 若干 Medium/Low）**。核心设计方向清晰且三后端均为真实原生实现（未走解释回退、未新增不兼容字节码操作码），但存在 **VM `return`/`finally` 栈损坏回归**、**解释器管道重求值与生成器破坏**、**解释器惰性推导式作用域泄漏与闭包变量丢失**、**`ParallelMap` 内存无界泄漏**、**三元与管道优先级违背契约**、**IL 异步状态机缺少 `PipelineExpression`/`LazyComprehension` 分析** 等实质性缺陷。

---

## 一、按严重程度分类的问题清单

### [Critical] C1：VM `ExecuteFinallyBlocksForReturn` 在 `finally` 中 `return` 或 `throw` 时导致求值栈损坏

- **位置**：
  - `Old8Lang.VirtualMachine/VM/VirtualMachine.Exceptions.cs:235-276`（`ExecuteFinallyBlocksForReturn` / `ExecuteFinallyBlock`）
  - `Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs:1054-1065`（快路径 `OpCode.Return` / `OpCode.ReturnVoid`）
  - `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs:131-143`（慢路径 `OpCode.Return` / `OpCode.ReturnVoid`）
- **触发条件**：
  1. `try { return 1 } finally { return 2 }`（或循环体内 `return` 触发含 `return` 的 `finally`）；
  2. `try { try { return 1 } finally { throw "boom" } } catch (e) { return 99 }`（`return` 展开 `finally` 期间抛出异常并被外层 `catch` 捕获）。
- **根因**：
  - `OpCode.Return` 执行时，待返回值（如 `1`）已压在共享 VM `Stack` 栈顶，随后直接调用 `ExecuteFinallyBlocksForReturn`。
  - 场景 1：`finally` 内的 `return 2` 再次向 `Stack` 压入 `2` 并执行 `OpCode.Return`，原返回值 `1` 未被弹出，永久残留在 VM 求值栈上，导致后续任意表达式读到错误栈值。
  - 场景 2：`finally` 内 `throw "boom"` 经 `ExecuteFinallyBlock`（第 271 行不捕异常、不恢复 `savedIP`、不清理待返回值）抛到外层 `HandleException`，残留的返回值与异常对象叠加在 `Stack` 上，导致外层 `catch` 块返回错误结果。
- **预期 vs 实际**：
  - 场景 1 预期输出 `g=4`（解释器实测 `g=4`；IL 编译期禁止 finally 内 return）；**VM 实测输出 `14`**（栈顶残留的 `1` 被拼入后续字符串）。
  - 场景 2 预期输出 `sum=198`（解释器实测 `sum=198`）；**VM 实测输出 `sum=boomboom`**。
- **可复现证据**：
  ```old8
  // 复现 1：dotnet exec Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -vm /tmp/repro1.old8
  func f() -> int {
      try { return 1 } finally { return 2 }
  }
  func g() -> int {
      a <- f()
      b <- f()
      return a + b
  }
  PrintLine("g=" + g().ToStr())
  // 实际：-f 输出 g=4；-vm 输出 14
  ```
  ```old8
  // 复现 2：dotnet exec Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -vm /tmp/repro2.old8
  func f() -> int {
      try {
          try { return 1 } finally { throw "boom" }
      } catch (e) {
          return 99
      }
  }
  a <- f()
  b <- f()
  PrintLine("sum=" + (a + b).ToStr())
  // 实际：-f 输出 sum=198；-vm 输出 sum=boomboom
  ```

---

### [High] H1：解释器 `VisitPipelineExpression` 将已求值 `leftValue` 当 AST 节点再次访问，破坏生成器且重复求值复合字面量

- **位置**：
  - `Old8Lang.Interpreter/Visitors/InterpreterVisitor.Pipeline.cs:10-14`
  - 联动行为：`Old8Lang.Interpreter/Visitors/InterpreterVisitor.Values.cs:80-150`（`VisitArrayLangValue` / `VisitDictionaryLangValue` / `VisitTupleLangValue`）、`:1044-1097`（`VisitGeneratorLangValue` / `VisitAsyncGeneratorLangValue` / `VisitAsyncStreamLangValue`）
- **触发条件**：解释模式（`-f`）下，管道左侧求值结果为 `GeneratorLangValue`、`AsyncGeneratorLangValue`、`AsyncStreamLangValue`、`TupleLangValue`、`DictionaryLangValue` 或 `ArrayLangValue`。
- **根因**：`VisitPipelineExpression` 先执行 `var leftValue = node.Left.Accept(this);`，随后把 `leftValue` 直接作为实参 AST 塞进 `PipelineCallLowering.Lower(node, leftValue).Accept(this)`。被调用函数在求值参数时会**再次**对 `leftValue` 调用 `Accept(this)`：
  - 对 `GeneratorLangValue`：`VisitGeneratorLangValue` 会推进一次 `MoveNext()` 并返回首个 `yield` 值（如 `IntLangValue`）而非生成器本身；
  - 对 `TupleLangValue` / `DictionaryLangValue` / `ArrayLangValue`：会清空/覆盖并**重新求值**内部元素表达式（违反「左侧只求值一次」），且对仅填充 `ItemValues`/`Value` 而 AST 表达式列表为空的运行时构造元组/字典会直接清空为空。
- **预期 vs 实际**：
  - `gen() |> Take(2) |> ToList()`：IL 与 VM 均输出 `2 / 10 / 20`；**解释器报错 `[TYPE_ERROR] 惰性序列的可迭代对象必须是列表...但得到 IntLangValue`**（生成器已被提前步进成 `10`）。
  - `(next(), 99) |> takeFirst`：**解释器输出 `hits=2 res=2`**（`next()` 被执行两次）。
  - `{"a": next()} |> getA`：VM 输出 `hits=1 r=1`；**解释器输出 `hits=2 r=2`**。
- **可复现证据**：
  ```old8
  // 复现：-f 失败，-il/-vm 通过
  func gen() { yield 10; yield 20; yield 30 }
  r <- gen() |> Take(2) |> ToList()
  PrintLine(r.Count())
  // -f 实际：[TYPE_ERROR] ... 但得到 IntLangValue
  ```
  ```old8
  // 复现：-f 重复求值左侧字典/元组
  hits <- 0
  func next() -> int { hits <- hits + 1; return hits }
  func getA(d) { return d["a"] }
  r <- {"a": next()} |> getA
  PrintLine("hits=" + hits.ToStr() + " r=" + r.ToStr())
  // 实际：-vm 输出 hits=1 r=1；-f 输出 hits=2 r=2
  ```

---

### [High] H2：解释器 `VisitLazyComprehension` 顶层泄漏循环变量并覆盖同名全局变量，且函数返回推导式后丢失局部捕获

- **位置**：
  - `Old8Lang.Interpreter/Visitors/InterpreterVisitor.Values.cs:737-788`（`VisitLazyComprehension` / `EvaluateLazyBound`）
  - 联动行为：`Old8Lang.Runtime/Interpreter/VariateManager.cs:1366-1374`（`NewManger` 共享 `Scopes[0]`）
- **触发条件**：
  1. 在顶层作用域创建并消费惰性推导式（如 `x <- 99; s <- (x * 2 for x in [1, 2]); ToList(s)`）；
  2. 在函数内创建捕获局部参数/变量的惰性推导式并返回给调用方消费（如 `func makeSeq(k:int) { return (x * k for x in [1, 2]) }`）。
- **根因**：
  - `EvaluateLazyBound` 使用 `var child = manager.NewManger()` 后**未调用 `child.AddChildren()`** 就直接 `child.Set(loops[i].Variable, active[i])`。由于 `NewManger()` 共享 `Scopes[0]`（全局作用域引用），在顶层消费时循环变量直接写入并污染/覆写全局作用域（违反 `spec.md §3`「循环绑定不泄漏到外部」）。
  - `VisitLazyComprehension` 仅闭包捕获活体 `manager` 引用，未在创建时快照/保持当前局部帧；当外层函数返回并弹出局部作用域后，消费推导式时调用 `manager.NewManger()` 找不到局部变量 `k`（而 IL/VM 均编译为真实闭包，正常通过）。
- **预期 vs 实际**：
  - 场景 1 预期 `x_after=99 r0=2`（IL 与 VM 实测均为 `x_after=99 r0=2`）；**解释器实测 `x_after=2 r0=2`**（全局变量 `x` 被篡改）。
  - 场景 2 预期 `r0=10 r1=20`（IL 与 VM 实测均为 `r0=10 r1=20`）；**解释器报错 `[NAME_ERROR] 名称 'k' 未定义`**。
- **可复现证据**：
  ```old8
  // 复现 1：顶层变量泄漏（-f 失败，-il/-vm 通过）
  x <- 99
  s <- (x * 2 for x in [1, 2])
  r <- ToList(s)
  PrintLine("x_after=" + x.ToStr() + " r0=" + r[0].ToStr())
  // 实际：-f 输出 x_after=2 r0=2；-il/-vm 输出 x_after=99 r0=2
  ```
  ```old8
  // 复现 2：函数返回推导式丢失局部捕获（-f 失败，-il/-vm 通过）
  func makeSeq(k:int) { return (x * k for x in [1, 2]) }
  r <- ToList(makeSeq(10))
  PrintLine("r0=" + r[0].ToStr() + " r1=" + r[1].ToStr())
  // 实际：-f 报 [NAME_ERROR] 名称 'k' 未定义；-il/-vm 输出 r0=10 r1=20
  ```

---

### [High] H3：`AsyncSequenceRuntime.ParallelMapIterator` 的 `wrappers` 列表只增不减，长流/无限流存在 O(N) 无界内存泄漏

- **位置**：`Old8Lang.Runtime/Runtime/AsyncSequenceRuntime.cs:144, 196-199, 309-325`
- **触发条件**：消费元素数量较大的流或无限流（如持续事件流、百万级 `ParallelMap` 流水线）。
- **根因**：`var wrappers = new List<Task>();` 在每次启动回调时 `wrappers.Add(wrapper);`，但回调完成后**从未从 `wrappers` 移除**，直到整个 `ParallelMapIterator` 退出 `finally` 才释放列表引用。
- **预期 vs 实际**：预期在途跟踪集合大小不超过 `concurrency`（常数/有界空间，符合 `spec.md §3`「限制在途工作与缓冲」）；实际按已处理元素总数 `N` 线性增长，持有全部历史 `Task` 对象直至会话结束。
- **修复方向（供主控转交）**：改用 `HashSet<Task>` 或 `ConcurrentDictionary<long, Task>`，在 `RunCallbackAsync` 的 `finally` 中移除已完成任务。

---

### [High] H4：三元表达式与管道 `|>` 优先级实现违背规格与文档（`cond ? a : b |> F` 错误绑定到假分支）

- **位置**：
  - `Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs:54-63`（`ParsePipelineOperand` 调用 `ParseTernaryExpression`）
  - `Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs:145-175`（`ParseTernaryExpression` 的 `falseExpr` 调用 `ParseExpression()` 而非 `ParsePipelineOperand()`）
- **触发条件**：不加括号写出 `cond ? a : b |> F`。
- **根因**：`ParseTernaryExpression` 第 166 行调用 `ParseExpression()`，而 `ParseExpression()` 包含 `ParsePipelineContinuation`，导致 `|>` 被吞进三元的 `falseExpr`，整句被解析为 `cond ? a : (b |> F)`，而非 `(cond ? a : b) |> F`。
- **预期 vs 实际**：按 `design.md §3`、`Docs/Old8Lang_Grammar.md §4.1`、`Docs/CHANGELOG.md` 承诺「`|>` 优先级低于三元」，`true ? 10 : 20 |> twice` 预期输出 `r=20`；**三模式实测全部输出 `r=10`**。
- **可复现证据**：
  ```old8
  func twice(x:int) -> int { return x * 2 }
  r <- true ? 10 : 20 |> twice
  PrintLine("r=" + r.ToStr())
  // 实际：-f / -il / -vm 均输出 r=10（预期 r=20）
  ```

---

### [High] H5：IL `AsyncStateMachineGenerator.AnalyzeExpression` 未登记 `PipelineExpression` 与 `LazyComprehension`，含 `await` 时 IL 编译失败

- **位置**：`Old8Lang.Compiler/AsyncGeneration/AsyncStateMachineGenerator.cs`（`AnalyzeExpression` 缺少 `PipelineExpression` 和 `LazyComprehension` 分支）
- **触发条件**：IL 模式下在 `async func` 内于管道两侧（如 `(await getVal()) |> add(await getVal())`、`x |> f(await g())`）或惰性推导式外层来源（如 `(x * 2 for x in await getList())`）使用 `await`。
- **根因**：分析阶段未遍历 `PipelineExpression.Left` / `Right` 与 `LazyComprehension.Iterable`，导致其中的 `AwaitExpression` 未登记进状态机挂起点表；代码生成阶段触发 `CompilerException`。
- **预期 vs 实际**：解释器与 VM 均正常执行（`r=10` / `r=6`）；**IL 报 `[编译错误] await 位于异步状态机无法恢复的表达式位置（分析阶段未登记该节点）`**。
- **可复现证据**：
  ```old8
  async func getVal() -> int { return 5 }
  func add(a:int, b:int) -> int { return a + b }
  async func run() -> int { return (await getVal()) |> add(await getVal()) }
  PrintLine("r=" + (await run()).ToStr())
  // 实际：-f/-vm 输出 r=10；-il 编译失败
  ```

---

### [Medium] M1：`ParallelMapIterator` 消费者 `break` 退出时静默吞掉上游清理异常（`CleanupError`）

- **位置**：`Old8Lang.Runtime/Runtime/AsyncSequenceRuntime.cs:219-222, 260-268, 290-326`
- **触发条件**：`ParallelMap` 消费方通过 `break` 提前退出（无原故障），且上游 `source.DisposeAsync()` 抛出清理异常。
- **根因**：`state.CleanupError` 仅在正常耗尽路径（第 262 行）检查并重抛；消费者 `break` 直接进入 `finally`（第 290–326 行），等待 `pump` 完成（此时 `source.DisposeAsync()` 异常被记录到 `state.CleanupError`）后直接结束，未检查并抛出 `state.CleanupError`。
- **预期 vs 实际**：违反 `design.md §5`「清理错误不得覆盖原故障；无原故障时清理错误正常传播」。

---

### [Medium] M2：`ParallelMapIterator` 存在并发可见性与唤醒隐患（`ProducerDone` 非受锁读取、`CompleteWithoutResult` 未唤醒）

- **位置**：`Old8Lang.Runtime/Runtime/AsyncSequenceRuntime.cs:247-268, 466, 502-508`
- **根因**：
  - `state.ProducerDone` 在 `MarkProducerDone()` 中持 `lock (Gate)` 写入，但消费者主循环第 260 行在 `lock (state.Gate)` 外部读取，且属性非 `volatile`；
  - `CompleteWithoutResult()` 减少 `_outstanding` 后未调用 `wake.Release()`（当前因 `sessionToken` 取消会唤醒 `wake.WaitAsync`，但状态机对取消时序隐式依赖，不够健壮）。

---

### [Medium] M3：VM `InvokeFunctionObjectAsync` 拒绝「返回 Task 的普通函数」，与解释器/IL 不一致

- **位置**：`Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.AsyncSequence.cs:47-51`
- **触发条件**：VM 模式下向 `ParallelMap` / `ForEachAsync` 传入普通（非 `async`）包装函数（如 `func wrap(x:int) { return workAsync(x) }`）。
- **根因**：第 47 行直接检查 `if (!function.IsAsync)` 就抛 `TypeError`，未像解释器（`AsyncSequenceFunctions.cs:70-77`）和 IL（`AsyncSequenceRuntime.cs:591-607`）那样先调用函数再校验返回值是否为任务。
- **预期 vs 实际**：解释器与 IL 均输出 `r0=10 r1=20`；**VM 报错 `[TYPE_ERROR] 异步数据流的回调必须返回任务，但函数 'wrap' 不是异步函数`**。

---

### [Medium] M4：IL/VM 的 `Where` / `Select` / `SelectMany` / `ParallelMap` 未在构建期校验回调合法性

- **位置**：
  - `Old8Lang.Runtime/Runtime/NativeLazySequenceValue.cs:140-176`
  - `Old8Lang.Runtime/Runtime/NativeAsyncSequenceValue.cs:58-78`
- **触发条件**：在 IL 或 VM 中执行 `Where([], 123)` 或 `Select([], 123)` 或 `ParallelMap([], 123, 2, 2, true)`。
- **预期 vs 实际**：`design.md §4` 要求「构建时求值并校验参数，遍历时运行回调」，解释器在构建期即报 `TYPE_ERROR`；**IL 与 VM 在空来源上静默通过（`survived count=0`）**，仅在有元素消费时才报错。

---

### [Medium] M5：IL/VM 惰性推导式非布尔条件抛裸 `InvalidCastException` 而非 `TypeError`

- **位置**：`Old8Lang.Runtime/Runtime/NativeLazySequenceValue.cs:83`
- **触发条件**：`(x for x in [1, 2] if 123) |> ToList()`。
- **根因**：直接硬转 `!(bool)Invoke(...)!`，未复用同类 `LazySequenceCallbacks.ToBool(...)`。
- **预期 vs 实际**：解释器报 `[TYPE_ERROR] 期望布尔表达式，但得到 IntLangValue`；**IL 报 `[RUNTIME_ERROR] Unable to cast object of type 'System.Int32' to type 'System.Boolean'`，VM 报 `InvalidCastException`**。

---

### [Medium] M6：两处回退路径调用无参 `new VariateManager()` 违反宿主隔离规则

- **位置**：
  - `Old8Lang.Runtime/Runtime/NativeLazySequenceValue.cs:283`（`LazySequenceCallbacks.Invoke`）
  - `Old8Lang.Runtime/Runtime/AsyncSequenceRuntime.cs:597`（`AsyncSequenceRuntime.InvokeCallbackAsync`）
- **根因**：对 `FuncLangValue` 回退执行时调用 `new VariateManager()`，未显式传入 `StandardLibraryCatalog.Empty`（违反 `AGENTS.md` 硬规则 7 / `old8lang-dev` §3 宿主隔离约定）。

---

### [Low] L1：解释器 `AsyncForInStatementRuntimeExtensions.RunWithGeneratorContext` 未补 `IAsyncSequenceProvider` 分支

- **位置**：`Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow/AsyncForInStatementRuntimeExtensions.cs:233, 347`
- **说明**：`IAsyncSequenceProvider` 仅添加到 `RunStandard`，未添加到生成器上下文路径 `RunWithGeneratorContext`；在异步生成器内写 `async for x in flow { yield x }` 会退化到 `ILangList.GetItems()` 阻塞分支。

---

### [Low] L2：容量 API 次要边界（`long` 参数、`SetSlice` 入口、VM 命名参数缺失首参报错类型）

- **位置**：
  - `Old8Lang.Runtime/GlobalFunctions/Implementations/CapacityListFunctions.cs:59-64`：`ToCapacity(object?, ...)` 仅认 `int`，未像 `NativeAsyncSequenceRuntime.ToIntArgument` 兼容 `int` 范围内的 `long`。
  - `ListLangValue.SetSlice`（切片插入扩容）未接入 `CapacityListRuntime.EnsureBeforeAdd`（`Add` / `AddList` / `Insert` 三大主入口在三端均已完整接入）。
  - `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs:406-447`：VM 命名参数全局函数若传未知参数名，回退到 `MethodNotFoundError` 而非参数名错误；IL `TryEmitNamedGlobalFunctionCall`（`CompilerVisitor.ExpressionsAndValues.cs:712`）仅取 `Overloads[0]`，若未来有重载全局函数会漏匹配。

---

## 二、测试覆盖、文档准确性与性能分档核查

### 1. 测试未覆盖的关键承诺
- **未覆盖 H1**：`pipeline_p3.old8` 未测试 `gen() |> Take(2)`、`(next(), 1) |> f`、`{"a": next()} |> f` 等复合字面量/生成器管道左侧，故未暴露解释器重求值缺陷。
- **未覆盖 H2**：`lazy_comprehension_p1.old8` 未在顶层用同名外层变量验证不泄漏，也未测试函数返回惰性推导式后跨作用域消费。
- **未覆盖 H4**：`pipeline_p3.old8` 中三元用例加了括号或未测无括号 `true ? 10 : 20 |> twice`，漏检了优先级反转。
- **未覆盖 H5**：未测试 IL `async func` 内在管道或惰性推导式外层来源中出现 `await`。
- **未覆盖 C1**：`test.md` 声称验证了普通 `try/finally` + `return`，但未覆盖 `finally` 内含 `return` 或 `throw`（尤其是外层有 `catch` 捕获）的 VM 回归场景。
- **未覆盖 M1 / M3 / M4 / M5**：未测 `ParallelMap` 消费方 `break` 时的 `CleanupError` 传播、VM 传入返回 `Task` 的普通函数、空来源上的非法回调构建期校验、非布尔条件类型错误。

### 2. 文档夸大或与实测不符处
- `Docs/Old8Lang_Grammar.md`、`Docs/CHANGELOG.md`、`Docs/MODE_SUPPORT.md` 宣称：
  - 「`|>` 优先级低于三元」——与实际解析器行为不符（见 H4）；
  - 「`|>` 左侧只求值一次，三模式语义一致」——解释器对元组/字典/数组/生成器不成立（见 H1）；
  - 「圆括号惰性推导式三模式实测，循环绑定不泄漏」——解释器顶层会泄漏覆盖全局变量，函数返回丢失局部捕获（见 H2）；
  - 「异步数据流回调必须返回任务，三模式一致」——VM 拒绝非 `async` 包装函数（见 M3）。
- `Docs/API_REFERENCE.md` 对 `ListWithCapacity` / `ListWithCapacityHint` 及同步/异步函数签名的描述整体准确，与代码一致。

### 3. 性能测试分档与证据核查
- **分档合规性**：`Old8Lang.Tests/Runtime/AsyncSequenceRuntimeTests.cs:13` 类级标注 `[Trait("Category", "PerformanceSmoke")]`；其 14 项用例以 TCS/屏障为主，辅以 100–150ms 窗口做「无额外工作启动」负向确认与 5s 超时，非严格 5~10 倍墙钟阈值但属关键并发契约烟雾验证，归档说明基本合理；`CapacityListRuntimeTests.cs` 为纯确定性逻辑单元测试，无需性能分档。
- **性能报告缺口**：`plan.md` 与 `test.md` 性能计划明确要求「分别报告构建/编译、冷启动、热执行、分配、峰值/释放后存活、吞吐与延迟」，但 `test.md` P6 实测记录**仅用脚本内 `Time.GetUnixTimeMilliseconds()` 测了墙钟耗时**（且 VM 仅单轮），**完全缺少 GC 分配字节数、峰值内存、释放后存活与冷/热启动拆分证据**；同时 IL 异步并发 8×20ms 仅测得 ~1.3×（`test.md` 已如实记录未夸大，这点值得肯定）。

---

## 三、P0–P6 验收评估汇总

| 阶段 | 状态评估 | 实际覆盖与通过部分 | 遗漏 / 阻塞项 |
|---|---|---|---|
| **P0** | 基本达标 | 冲突核对详实（识别了 IL 旧列表推导式空壳、生成器 `GetItems` 为空、Channel 阻塞接收等并记入 `design.md §8` / `changes/Todo.md`） | 无阻塞 |
| **P1** | **未完全达标** | AST/CodeGen/解析基本正确；三后端均为原生惰性实现；单次来源原子守卫、IL 顶层 `RuntimeGlobalWriter` 防回写枚举、IL `for-in` 捕获槽同步修复有效；VM 字节码复用既有指令无序列化破坏 | **H2**（解释器顶层泄漏+函数返回丢捕获）、**H5**（IL 异步状态机缺 `LazyComprehension`）、**M5**（IL/VM 非布尔条件抛 `InvalidCastException`） |
| **P2** | **基本达标（有中危项）** | 9 个全局函数三端语义核心共享 `LazySequenceOperations`，`Take(0)` 零触碰、无限来源短路、`ToList`/`Any`/`Fold`/`ForEach` 逻辑清晰 | **M4**（IL/VM 缺构建期回调校验）、**M6**（回退路径无参 `new VariateManager()`） |
| **P3** | **未达标** | 降级结构 `PipelineCallLowering` 简洁、语句形式与命名/默认参数在普通标量场景工作正常 | **H1**（解释器重求值左侧+破坏生成器）、**H4**（三元优先级反转）、**H5**（IL 异步状态机缺 `PipelineExpression`） |
| **P4** | **基本达标** | `CapacityListRuntime` 整数溢出保护（`long` + `MaxListCapacity`）、空集合零分配、渐进公式、`Add`/`AddList`/`Insert` 与 IL 原生列表桥接、命名参数三端原生分发、10 项 xUnit 单测覆盖完整 | **L2**（`long` 入参/`SetSlice`）；P6 缺分配/峰值内存实测证据 |
| **P5** | **未达标** | 并发/容量双许可设计、有序/无序交付、首故障优先、外部取消链接、IL `async for` try/finally + `EmitSuspendedFinallyGuard` 整体思路正确、14 项核心契约 xUnit 覆盖到位 | **C1**（VM `return`/`finally` 栈损坏回归）、**H3**（`wrappers` O(N) 泄漏）、**M1**（`break` 丢 `CleanupError`）、**M2**（`ProducerDone` 可见性）、**M3**（VM 拒绝普通 Task 函数）、**M4/M6/L1** |
| **P6** | **未达标** | `MODE_SUPPORT` 修正旧 IL 列表推导式为空壳、CHANGELOG 格式合规范、未夸大惰性/Hint/IL 并发收益 | 需在修复 C1/H1–H5 后重跑门禁并同步修订文档表述，补齐分配/峰值内存证据 |

---

## 四、无问题/已核实正常区域与未验证限制

### 已核实无问题的实现点
- **程序集边界**：Syntax（仅引用 Core）、Runtime（不引用三后端）、Interpreter / Compiler / VirtualMachine（互不引用）分层严格遵守，无跨后端直接实例化。
- **Visitor 生成**：`Old8Lang.Syntax/AST/IVisitor.cs` 与 `Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs` 同步完整，`visitor-codegen.json` 排除项合理。
- **字节码序列化兼容性**：`VisitLazyComprehension`、`VisitPipelineExpression`、`for-in` finally 均只发射既有操作码（`CallNative`、`StoreLocal`、`LoadLocal`、`DisposeResource`、`Jump`）与标准 `ExceptionTableEntry`，未破坏 `.o8b` 二进制格式。
- **IL `async for` 状态机基本路径**：`AsyncStateMachineGenerator.cs:248-260` 将 `asyncForInStmt` 设为受保护子区域，`CompilerVisitor.Statements2.cs:65-118` 用 `EmitSuspendedFinallyGuard` 防止挂起时误释放，正常/break/throw/return 路径结构合理（除 `PipelineExpression`/`LazyComprehension` 缺分析节点外）。
- **容量核心算法**：`CapacityListRuntime.EnsureCore` 使用 `long` 计算 `required`/`2L * currentCapacity`/`4L * currentCapacity` 并按 `MaxListCapacity` 封顶，无 `int` 溢出缺陷；空列表 `Capacity == 0`，首次按 `max(1, min)` 分配。

### 本次审核未验证的限制
- 遵守任务约束，未运行全量 `dotnet test`（默认档 / Architecture / 性能档）与四套 `TestFiles/run_*.sh` 脚本，亦未独立复跑 `test.md` 中记录的全部通过数（`7762/0/3`、`73/73`、`193/193`、`121/259/227/150`）；上述数字系 `test.md` 自报记录，待上述问题修复后由串行门禁统一重新验收。
- 未进行 Release 模式下的内存分配/GC 压测与 `.o8b` 落盘再加载端到端运行测试。

---

# 第二轮独立复审报告（针对 fixes.md 修复与 P6 证据补齐）

- **复审日期**：2026-12-07
- **复审范围**：逐项核验首轮 C1、H1–H5、M1–M6、L1–L2 的实际代码修复与 P6 性能/内存证据（`LazyPipelineEvidenceTests.cs` / `test.md`），并对新增复杂机制（VM `PendingReturnState`/`ExecuteFinallyBlock`、H2 `LazyComprehensionCapture`/`IFramePoppingListener`、L1 `PersistentStreamObjects`、并发 `_activeCallbacks`/`_drainTcs`）做反向对抗检查。
- **复审方式**：只读代码审查 + 使用既有 `Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll` 在 `/tmp` 复跑首轮最小复现与新增反向探针（未改动任何产品/测试/配置文件，未重复运行全量套件）。
- **总体结论**：**不通过，暂不可进入最终全量验收**。首轮 H1、H3、H4、H5、M1–M6、L2 修复扎实并通过独立复验；但 **C1**（VM `finally` 展开）、**H2**（`LazyComprehensionCapture`）和 **L1**（`PersistentStreamObjects`）的复杂新修复引入或遗留了 **4 项 High + 3 项 Medium** 实质性缺陷，需先修复后再放行最终门禁。

---

## 一、首轮问题逐项复验矩阵

| 项 | 复验结论 | 独立核验依据 |
|---|---|---|
| **C1** | **未通过（引入新缺陷 R2-1 / R2-2 / R2-3）** | 原 `c1a`/`c1b` 复测通过（`-f/-vm` 均 `c1a=4 c1b=198`）；但反向检查发现 `finally` 内含自捕获 `try/catch` 时 VM 会丢失返回值或吞掉原异常，且异常路径 `finally` 内 `return` 后语句继续执行（详见下方 R2-1～R2-3）。 |
| **H1** | **通过** | `InterpreterVisitor.Pipeline.cs:16` 改用 `new ValueExpression(leftValue)`；实测 `-f/-vm` 均 `gen=2 hits=1`。 |
| **H2** | **未通过（引入新缺陷 R2-4 / R2-5 / R2-6）** | 原 `h2a`/`h2b` 复测通过（`x=99 fn=20`）；但 `LazyComprehensionCapture` 存在全局作用域永不出栈导致的监听器永久泄漏（R2-4）、跨线程 `ParallelMap` 退回创建期快照破坏局部晚绑定（R2-5）、以及函数返回后闭包写回三模式不一致（R2-6）。 |
| **H3** | **通过** | `AsyncSequenceRuntime.cs:193-195, 309-310, 457-508`：`_activeCallbacks` 在 `pump` 线程 `Register()`、`WaitForCallbacksDrainedAsync()` 在 `await pump` 之后执行、`concurrencyGate.Release()` 先于 `CallbackFinished()`，双侧均持 `lock (Gate)` 且 TCS 用 `RunContinuationsAsynchronously`，无 O(N) 保留与唤醒竞态。 |
| **H4** | **通过** | `ExpressionParser.cs:159, 167` 将三元真假分支改为 `ParsePipelineOperand()`；实测 `true ? 10 : 20 |> twice` 三模式均输出 `20`。 |
| **H5** | **通过** | `AsyncExpressionAwaitLowerer.cs:224-237, 545-589` + `AsyncStateMachineGenerator.cs:448-470` 正确提升管道两侧与推导式外层来源中的 `await` 并拦截延迟部分 `await`；实测 `(await getVal()) |> add(await getVal())` 三模式均 `h5=10`。 |
| **M1** | **通过** | `AsyncSequenceRuntime.cs:226, 261-265, 314-318`：`cleanupErrorPropagated` 防止重复抛出，消费者 `break` 退出且无故障/取消时在 `finally` 传播 `CleanupError`（注：消费者体自身抛异常时 `DisposeAsync` 抛清理异常会按 C# `await foreach` 常规语义覆盖，属固有边界）。 |
| **M2** | **通过** | `AsyncSequenceRuntime.cs:249, 530-538`：`ProducerDone` 已在 `lock (state.Gate)` 内快照，`CompleteWithoutResult` 已释放 `wake`。 |
| **M3** | **通过** | `VirtualMachine.Helpers.AsyncSequence.cs:54-93` 允许非 `async` 包装函数执行后经 `ToAsyncResult` 校验；实测三模式 `m3=20`。 |
| **M4** | **通过** | `LazySequenceCallbacks.EnsureCallable` 接入 `Where`/`Select`/`SelectMany`/`ParallelMap` 构建期；实测空来源非法回调三模式均 `m4=true`。 |
| **M5** | **通过** | `NativeLazySequenceValue.cs:83` 改用 `LazySequenceCallbacks.ToConditionBool`；实测三模式均抛 `TYPE_ERROR`（`m5=true`）。 |
| **M6** | **通过** | `NativeLazySequenceValue.cs` 与 `AsyncSequenceRuntime.cs:629` 两处回退路径均显式设置 `StandardLibraries = StandardLibraryCatalog.Empty`。 |
| **L1** | **未通过（引入新缺陷 R2-7）** | 正常消费与内层 `break` 跨 `yield` 恢复已通；但 `PersistentStreamObjects` 在外层消费者提前 `break`/取消或 `Reset()` 时未 `DisposeAsync()` 缓存的 `IAsyncEnumerator`（详见 R2-7）。 |
| **L2** | **通过** | `CapacityListFunctions.ToCapacity` 补 `long` 分支、`ListLangValue.SetSlice:293` 补 `EnsureBeforeAdd`、VM 未知命名参数报 `ArgumentError`、IL 多重载候选匹配已修正。 |

---

## 二、第二轮新发现问题清单（按严重程度）

### [High] R2-1：VM `ExecuteFinallyBodyForReturn` 在 `finally` 内存在自捕获 `try/catch` 时，丢失 `return` 返回值并穿透执行后续代码

- **位置**：`Old8Lang.VirtualMachine/VM/VirtualMachine.Exceptions.cs:378-394`（`ExecuteFinallyBodyForReturn` 的 `case OpCode.Throw`）
- **触发条件**：函数在 `try`（或循环）中执行 `return`，其 `finally` 块内包含 `try { throw ... } catch (e) { ... }`（清理逻辑捕获自身异常是非常常见模式）。
- **根因**：
  1. 第 385–386 行在调用 `TryHandleExceptionInline` **之前**就无条件清空了 `state.HasValue = false; state.Value = VmValue.Null;`；
  2. `TryHandleExceptionInline` 命中位于**当前 `finally` 范围之内**（`frame.IP >= finallyStart && frame.IP < finallyEnd`）的内部 `catch` 块后返回 `true`，第 390 行却将其一律视为异常已逃逸到外层 `catch`，直接返回 `FinallyBodyOutcome.Transferred`；
  3. 调用方 `OpCode.Return` 收到 `false` 后放弃返回并从内部 `catch` 继续主循环，执行完 `finally` 剩余指令后直接**穿透到 `try/finally` 之后的语句**，原 `return 1` 彻底丢失，外层 `finally` 也被跳过。
- **预期 vs 实际**：解释器与 IL 均输出 `caught:ignored` 后返回 `r=1`；**VM 实测输出 `caught:ignored` 后返回 `r=999`**。
- **可复现证据**：
  ```old8
  // dotnet exec Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -vm /tmp/r2_1.old8
  func f() -> int {
      try {
          return 1
      } finally {
          try { throw "ignored" } catch (e) { PrintLine("caught:" + e.ToStr()) }
      }
      return 999
  }
  PrintLine("r=" + f().ToStr())
  // 实际：-f/-il 输出 caught:ignored / r=1；-vm 输出 caught:ignored / r=999
  ```

---

### [High] R2-2：VM `ExecuteFinallyBlock`（异常传播路径）在 `finally` 内自捕获 `try/catch` 时，吞掉外层正在传播的原异常

- **位置**：`Old8Lang.VirtualMachine/VM/VirtualMachine.Exceptions.cs:446-459`（`ExecuteFinallyBlock` 的 `case OpCode.Throw`）
- **触发条件**：`try` 抛出异常 `"orig"`，进入 `finally` 后，其内部的 `try { throw "inner" } catch (e) { ... }` 捕获了内部异常。
- **根因**：与 R2-1 同源。`TryHandleExceptionInline` 命中了 `finally` 内部的 `catch`（`frame.IP` 仍在 `[finallyStart, finallyEnd)` 内），第 454 行却直接返回 `FinallyBodyOutcome.Transferred`，导致外层 `HandleException`（第 234–236 行）误以为异常已被外层处理而返回 `true`，原异常 `"orig"` 被静默吞掉，控制流直接穿透到 `try/finally` 之后。
- **预期 vs 实际**：解释器与 IL 均输出 `inner_caught` 与 `outer_caught:orig`；**VM 实测输出 `inner_caught` 与 `ESCAPED:999`**。
- **可复现证据**：
  ```old8
  func f() -> int {
      try {
          throw "orig"
      } finally {
          try { throw "inner" } catch (e) { PrintLine("inner_caught") }
      }
      return 999
  }
  try {
      v <- f()
      PrintLine("ESCAPED:" + v.ToStr())
  } catch (e) {
      PrintLine("outer_caught:" + e.ToStr())
  }
  // 实际：-f/-il 输出 inner_caught / outer_caught:orig；-vm 输出 inner_caught / ESCAPED:999
  ```
- **修复提示（供主控转交）**：在 R2-1 与 R2-2 中，若 `TryHandleExceptionInline` 成功且新的 `frame.IP` 仍落在 `[finallyStart, finallyEnd)` 内部，应留在 `while` 循环内继续执行内部 `catch`（不清除 `state`，不返回 `Transferred`）；仅当 `frame.IP` 跳出 `[finallyStart, finallyEnd)` 时才清除 `state` 并返回 `FinallyBodyOutcome.Transferred`。

---

### [High] R2-4：`LazyComprehensionCapture` 在 `VariateManager._framePoppingListeners` 中永久泄漏强引用，且退化为 O(N) 出栈开销

- **位置**：
  - `Old8Lang.Interpreter/Visitors/LazyComprehensionCapture.cs:51-59, 85-88`
  - `Old8Lang.Runtime/Interpreter/VariateManager.cs:121-151, 982-985`
- **触发条件**：解释模式下任何持续存活的 `VariateManager` 中创建惰性推导式（即使推导式早已消费并丢弃）。
- **根因**：
  - `Capture` 把所有作用域（含索引 0 的全局作用域 `Scopes[0]`）加入 `_slots`，并调用 `manager.AddFramePoppingListener(capture)` 登记强引用；
  - `VariateManager.RemoveChildren` 仅在 `Scopes.Count > 1` 时出栈，**全局作用域 `Scopes[0]` 永远不出栈**，因此 `_slots[0].Frozen` 恒为 `null`；
  - `OnFramePopping` 第 85 行判断 `_slots.TrueForAll(s => s.Frozen is not null)` **恒为 `false`**，`_home.RemoveFramePoppingListener(this)` **永远不会被调用**；
  - 后果：① 每个惰性推导式的 `LazyComprehensionCapture`、`VariateManager.Clone()` 生成的 `_fallbackSnapshot` 及全部冻结字典被 `VariateManager` 永久强引用，在解释器存活期间永不 GC；② 后续每次函数返回/块退出执行 `RemoveChildren()` 时，`NotifyFramePopping()` 都执行 `_framePoppingListeners.ToArray()` 并遍历历史上创建过的**全部**捕获对象，复杂度随历史推导式数量线性退化。
- **修复提示（供主控转交）**：① `Scopes[0]` 永不出栈，不应计入「待冻结槽位」（或仅在 `Scopes.Count > 1` 时注册监听器，当 `i >= 1` 的全部局部槽位冻结后立即注销）；② 监听器列表应存 `WeakReference<IFramePoppingListener>` 或在 `OnFramePopping` 清理已失效弱引用，确保丢弃的推导式在 `VariateManager` 存活期间即可被 GC 回收。

---

### [High] R2-5：`LazyComprehensionCapture.Resolve` 跨线程消费时退回创建期快照，破坏函数局部变量的晚绑定契约

- **位置**：`Old8Lang.Interpreter/Visitors/LazyComprehensionCapture.cs:101-121`
- **触发条件**：在函数（或 `async func`）内定义局部变量 `factor <- 2`，创建惰性推导式 `seq <- (x * factor for x in [1, 2])`，修改 `factor <- 10`，然后把 `seq` 交给 `ParallelMap`（其 `pump` 在 ThreadPool 线程消费 `seq`，线程 ID 不同于 `_homeThreadId`）。
- **根因**：`Resolve()` 遍历全部 `_slots`（包括永不冻结的 `_slots[0]`），一旦检测到 `!sameThread` 且存在 `slot.Frozen is null`，立即返回 `_fallbackSnapshot`（创建时的 `manager.Clone()`，其中局部变量 `factor` 仍是旧值 `2`），忽略创建后、消费前的局部赋值 `factor <- 10`。
- **预期 vs 实际**：VM 实测 `r0=10 r1=20`；**解释器实测 `r0=2 r1=4`**，直接违反 `spec.md §3`「外层变量按绑定读取，不自动快照变量」。
- **可复现证据**：
  ```old8
  async func idAsync(v:int) -> int { return v }
  async func run() -> void {
      factor <- 2
      seq <- (x * factor for x in [1, 2])
      factor <- 10
      res <- await (seq |> ParallelMap(idAsync, concurrency: 2, capacity: 4, ordered: true) |> ToListAsync())
      PrintLine("r0=" + res[0].ToStr() + " r1=" + res[1].ToStr())
  }
  await run()
  // 实际：-vm 输出 r0=10 r1=20；-f 输出 r0=2 r1=4
  ```

---

### [Medium] R2-3：VM `ExecuteFinallyBlock`（异常传播路径）中 `OpCode.Return` / `ReturnVoid` 仅 `break` 出 `switch`，导致后续语句继续执行

- **位置**：`Old8Lang.VirtualMachine/VM/VirtualMachine.Exceptions.cs:429-443`
- **触发条件**：`try { throw "orig" } finally { if (flag) { return 2 }; PrintLine("AFTER") }`（`flag` 为运行期真值）。
- **根因**：`case OpCode.Return:` 与 `case OpCode.ReturnVoid:` 在丢弃栈顶值后使用 `break;`（仅跳出 `switch`），未恢复 `frame.IP = savedIP` 并 `return FinallyBodyOutcome.Completed;`，因此 `while` 循环继续执行 `return` 之后的语句。
- **预期 vs 实际**：解释器仅输出 `caught=orig`；**VM 实测打印 `AFTER_RETURN_IN_FINALLY`（两次）后再 `caught=orig`**。

---

### [Medium] R2-6：函数返回后由同帧闭包写回局部变量再消费惰性推导式，解释器与 IL/VM 不一致

- **位置**：`Old8Lang.Interpreter/Visitors/LazyComprehensionCapture.cs:83`
- **触发条件**：`func makePair()` 同时返回修改 `factor` 的闭包 `bump` 和捕获 `factor` 的惰性推导式 `seq`，函数返回后先调用 `bump()` 再 `ToList(seq)`。
- **实测差异**：IL 与 VM 均输出 `after=7 r0=7`（共享捕获单元）；**解释器输出 `after=7 r0=2`**（`OnFramePopping` 拷贝独立字典快照，与解释器闭包各自持有独立克隆作用域的既有模型一致，但三模式行为存在差异，若定位为已知限制需在 `MODE_SUPPORT.md` 明示，否则需与闭包共享同一变量帧/单元）。

---

### [Medium] R2-7：解释器 `PersistentStreamObjects` 在异步生成器提前 `break`/异常退出或 `Reset()` 时未 `DisposeAsync()` 内部枚举器

- **位置**：
  - `Old8Lang.Runtime/Interpreter/AsyncGeneratorStateMachine.cs:27, 259-266`
  - `Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow/AsyncForInStatementRuntimeExtensions.cs:496-535`
- **触发条件**：异步生成器内 `async for item in ParallelMap(...) { yield item }`，外层消费者取 1 项后 `break`（或抛异常/返回），或调用状态机 `Reset()`。
- **根因**：`yield` 返回时 `keepEnumerator = true`，活跃的 `IAsyncEnumerator<object?>` 保存在 `PersistentStreamObjects` 中；外层消费者提前 `break` 退出时不会再次步入生成器，也无析构/关闭回调遍历 `PersistentStreamObjects` 调用 `DisposeAsync()`；`Reset()` 第 264 行也仅 `PersistentStreamObjects.Clear()` 而不释放。导致内部 `ParallelMap` 的在途任务未被取消与等待。
- **可复现证据**（item 1 立即完成，item 2 休眠 200ms，消费者取 item 1 后立即 `break`）：
  - **IL**：`immediate started=2 finished=2`（`Dispose` 已等待在途回调完成）；
  - **解释器**：`immediate started=2 finished=1`，`after300 started=2 finished=2`（`break` 返回时在途任务仍在后台继续运行未回收；注：VM 同期也表现为 `started=2 finished=1`，属 VM 异步生成器既有早退不展开内层 finally 限制）。

---

## 三、P6 性能与内存证据复核结论

- **分档与口径核验**：`Old8Lang.Tests/Performance/LazyPipelineEvidenceTests.cs` 正确标注 `[Collection("Sequential")]` 与 `[Trait("Category", "Performance")]`；使用进程级 `GC.GetTotalAllocatedBytes(true)` 统计跨线程分配（避免线程局部计数失真）；冷/热拆分、编译耗时与外部 Release CLI `/usr/bin/time -l` 峰值 RSS 测量口径真实、未夸大结论。
- **WeakReference 静态根中和评估**：中和 `TypeChecker`（`[ThreadStatic]`）与 `Old8Exception.CurrentSourceContextProvider` 两个既有静态根以验证整机释放**本身合理**；但该用例（`LazySequenceValue_ReleasesAfterInterpreterDrops`）同时释放了 `interpreter.Manager` 与 `seq`，**未能覆盖「宿主管理器持续存活、单个惰性推导式被丢弃」的场景**，因而漏检了 **R2-4** 的 `_framePoppingListeners` 永久强引用泄漏。建议修复 R2-4 后补一条「`interpreter.Manager` 保持存活（`GC.KeepAlive`）但 `seq` 置空后应可被回收」的 WeakReference 用例。

---

## 四、进入最终全量验收的前置清单

1. **必须修复（阻塞项）**：**R2-1**、**R2-2**（VM `finally` 内自捕获 `try/catch` 控制流判定）、**R2-4**（`LazyComprehensionCapture` 监听器永久泄漏与 O(N) 退化）、**R2-5**（`LazyComprehensionCapture` 跨线程局部变量晚绑定）。
2. **建议一并修复**：**R2-3**（VM 异常路径 `finally` 内 `return` 穿透执行）、**R2-7**（解释器异步生成器 `PersistentStreamObjects` 提前关闭/Reset 释放）、**R2-6**（明确文档标注或对齐共享捕获语义）以及补齐「宿主存活时单个推导式可回收」的弱引用验证。

---

# 第三轮独立复审报告（针对 Round 2 R2-1～R2-7 修复）

- **复审日期**：2026-12-07
- **复审范围**：逐项复验第二轮全部阻塞项与中危项（R2-1～R2-7），并针对新增机制做反向检查：`CapturedFrameEnvironment` / `FrameCaptureHandle` 与 `FuncLangValue` 共用捕获（逃逸写回、局部 `del`、作用域池复用、C 风格 `for` 迭代作用域、长寿命宿主可回收、生成器内捕获）、VM `finally` 内自 `catch` 与嵌套外层 `finally` / `return` / `throw` 栈平衡、三端异步生成器 `Close`/`Reset`/`Dispose` 嵌套清理与异常优先，以及独立核查 `fixes.md` R2-5 所称「IL `async func` 局部捕获限制」是否属既有约束。
- **复审方式**：只读代码审查 + 使用既有 `Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll` 在 `/tmp` 执行独立反向探针（未改动任何产品/测试/配置文件，未运行全量套件或性能档）。
- **总体结论**：**通过，可进入最终整体测试与全量门禁验收**。R2-1～R2-7 全部经代码核查与 `/tmp` 独立实测验证通过，未发现新的 Critical/High/Medium 阻塞缺陷；仅记录 2 项非阻塞微瑕疵供后续知悉。

---

## 一、R2-1～R2-7 逐项独立复验结论

| 项 | 复验结论 | 独立代码与 `/tmp` 实测证据 |
|---|---|---|
| **R2-1** | **通过** | `VirtualMachine.Exceptions.cs:416-430`：`TryHandleExceptionInline` 命中后检查 `frame.IP >= finallyStart && frame.IP < finallyEnd`，命中内部 `catch` 时清空 `InlineExecutedFinallyStarts` 并 `continue`，不清除 `PendingReturnState`；仅越出 `finally` 区间才清除待返回值并转派。独立探针（嵌套外层 `finally` + 内层 `finally` 自捕获 `try { throw "ignored" } catch` + `return 1`，连调两次）`-vm` 实测 `f1=2 outer1=2`（外层 `finally` 不漏不重、返回值与栈平衡正确）。 |
| **R2-2** | **通过** | `VirtualMachine.Exceptions.cs:496-508`：异常传播路径 `ExecuteFinallyBlock` 同步补齐 `frame.IP >= finallyStart && frame.IP < finallyEnd` 判定，内部自捕获不再吞掉外层原异常。独立探针（外层 `try/finally` + 内层 `throw "orig"` + 内层 `finally` 自捕获）`-vm` 实测 `c2=orig outer2=1`。 |
| **R2-3** | **通过** | `VirtualMachine.Exceptions.cs:472-489`：异常传播路径遇到 `finally` 内 `OpCode.Return`/`ReturnVoid` 弹出返回值后恢复 `savedIP` 并直接返回 `FinallyBodyOutcome.Completed`，不再穿透执行后续语句。独立探针（运行期 `flag=true`）`-vm` 实测 `c3=orig3 after3=0`。 |
| **R2-4** | **通过** | `CapturedFrameEnvironment.cs:71-109` + `VariateManager.cs:164-183, 1033-1079`：每帧至多一个共享环境；全局作用域（`Scopes.Count == 1`）不注册监听器；局部出栈后标记 `Popped` 且 `RetainsPoppedScope` 阻止清空回池；最后一层局部作用域（`Scopes.Count == 2`）出栈时立即注销监听器并 `ReleaseCapturedFrame`。核查 `LazyPipelineEvidenceTests.cs:214-289`：两项新增用例真实使用 `GC.KeepAlive(manager)` 与反射检查 `_framePoppingListeners.Count == 0` / `_capturedFrame is null`，有效堵住第二轮指出的测试盲区。 |
| **R2-5** | **通过** | `LazyComprehensionCapture.cs:28-41` 正常路径统一走 `manager.CaptureFrame()`，`Resolve()` 返回共享字典视图，不再因跨线程退回创建期快照。独立探针（`async func run()` 内 `factor <- 2; seq <- ...; factor <- 10; await (seq \|> ParallelMap(...))`）实测 `-f` 与 `-vm` 均输出 `r0=10 r1=20`；生成器内创建并修改绑定（`func gen() { k <- 2; s <- ...; k <- 10; yield s }`）实测 `-f` 与 `-vm` 均输出 `gen_r0=10 gen_r1=20`。IL 边界核查见下文第二节。 |
| **R2-6** | **通过** | `FuncLangValue.Main.cs:55`、`FuncLangValue.Execution.cs:664-668`、`InterpreterVisitor.Values.cs:1039`：`FuncLangValue` 与同帧惰性推导式共享同一 `CapturedFrameEnvironment`。独立对抗探针（`makePair()` 返回后连续两次 `bump()` + `ToList(seq)`、50 轮作用域池复用压测、C 风格 `for` 循环迭代捕获、局部 `del` 已捕获变量）三模式完全一致：`-f` / `-il` / `-vm` 均输出 `r1=14 r2=24 pool=142 for=10,11,12 del=true`。 |
| **R2-7** | **通过** | 解释器 `AsyncGeneratorStateMachine.ClosePersistentStreams()`（`:265-321`）释放全部原生 `PersistentStreamObjects` 并递归关闭 `Locals["__stream__*"]` 嵌套生成器/流，`AsyncForInStatementRuntimeExtensions.cs:120-139, 227-246` 在 `catch` 路径保护原异常优先、`break`/`return` 路径正常传播清理异常；VM `VirtualMachine.Async.cs:255-318` 与 `BytecodeAsyncGeneratorLangValue.cs:106-225` 在暂停帧释放迭代器且 `CloseQuietly()` 保证枚举器释放不遮蔽原异常。独立嵌套异步生成器早退探针（`outerGen` → `innerGen` → `ParallelMap`，item 2 休眠 150ms，消费首项即 `break`）三模式完全一致：`-f` / `-il` / `-vm` 均输出 `imm=2/2 after=2/2`（早退即取消并等待在途工作完成，无后台泄漏）。 |

---

## 二、专题核查：`fixes.md` R2-5 所称「IL `async func` 局部捕获限制」

为防止将本次新能力的缺口误推为既有问题，进行了两组独立 `/tmp` 对照实验：

1. **不含任何本 change 新特性的普通 IL lambda 探针**：
   ```old8
   async func run() -> int {
       factor <- 2
       f <- (x:int) -> x * factor
       factor <- 10
       return f(3)
   }
   PrintLine("lambda=" + (await run()).ToStr())
   ```
   `-il` 实测报完全相同的编译错误：`[CompilerException] 变量 'factor' 未声明`（位于 `3:24`）。根因是既有 IL 异步状态机将 `async func` 的局部变量提升为状态机结构体字段，而既有 IL lambda 编译器仅从方法局部槽解析捕获变量，无法捕获异步状态机字段（同理适用于 IL 同步生成器状态机）。
2. **IL 跨线程局部晚绑定（非 `async func` 创建序列 + `ParallelMap` 消费）探针**：
   ```old8
   async func idAsync(v:int) -> int { return v }
   func makeSeq() {
       factor <- 2
       seq <- (x * factor for x in [1, 2])
       factor <- 10
       return seq
   }
   seq <- makeSeq()
   res <- await (seq |> ParallelMap(idAsync, concurrency: 2, capacity: 4, ordered: true) |> ToListAsync())
   PrintLine("sync_r0=" + res[0].ToStr() + " sync_r1=" + res[1].ToStr())
   ```
   `-il` 实测编译通过并输出 `sync_r0=10 sync_r1=20`。

**核查结论**：`fixes.md` R2-5 关于 IL 的说明**属实**——该限制是既有 IL 状态机不支持 lambda 捕获状态机局部字段的通用边界，而非本次惰性推导式引入的回归或新缺口；普通函数创建的惰性推导式在 IL 跨线程 `ParallelMap` 下晚绑定完全正常。

---

## 三、非阻塞微瑕疵记录（不阻塞进入最终整体测试）

1. **`LazyComprehensionCapture.Capture` 冗余克隆**（`Old8Lang.Interpreter/Visitors/LazyComprehensionCapture.cs:36`）：正常路径 `_frame` 非空时仍构造了 `manager.Clone()` 作为 `_fallbackSnapshot`，而 `Resolve()` 在 `_frame is not null` 时永远不读取该字段，属一次多余分配（不影响正确性与内存回收，可择机改为 `null`）。
2. **`AsyncGeneratorResetTests` 性能分档标签**（`Old8Lang.Tests/Runtime/AsyncGeneratorResetTests.cs:12-13`）：用例内脚本包含 `Sleep(200)` 构造在途窗口，虽断言为确定性 `started == finished`（不依赖墙钟竞争）且已标 `[Collection("Sequential")]`，但按 `AGENTS.md` 硬规则 5 建议后续可补标 `[Trait("Category", "PerformanceSmoke")]` 以保持与 `AsyncSequenceRuntimeTests` 口径一致。

---

## 四、最终放行意见

- **审核结论**：**通过**。三轮审核识别的全部阻塞项（首轮 C1 / H1–H5 / M1–M6 / L1–L2 与第二轮 R2-1～R2-7）均已独立复验闭环。
- **下一步**：可交由主控按既定串行顺序执行最终整体测试与全量门禁（`dotnet build Old8Lang.sln`、默认档 xUnit、Architecture、性能档及四套 `TestFiles/run_*.sh` 脚本）并汇总至 `test.md`。
