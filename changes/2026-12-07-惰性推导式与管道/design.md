# 方案与取舍

状态：P0–P6 已实现并实测（P0 核对见 §8；验收记录见 [test.md](test.md)）。

## 1. 四层结构

集合/yield/惰性推导式 → 同步序列操作 → 可选异步并发阶段 → 消费。`|>` 只是普通调用组合，可独立用于 Parse/Validate/Format 等函数。方法链、管道和 LINQ 若共享操作，应接入同一语义实现，不维护互相矛盾的执行规则。

## 2. 推导式与迭代契约

拟议形式：`(projection for binding in source [if condition] ...)`。顶层 for 区分括号表达式和元组；调用参数中的推导式保留完整括号。多层循环/多条件顺序与现有列表推导式对照，不凭示意文法改变旧解析。

创建时对最外层 source 求值并保存，不调用 GetEnumerator；遍历时检查可迭代性并创建迭代器。源表达式自身异常立即发生；获取迭代器、读取、过滤和投影异常在消费时发生。绑定/类型错误按各模式既有编译期与运行期边界诊断，不能静默吞掉。

`Sequence<T>`、`Iterator<T>`、`AsyncSequence<T>` 是概念契约，尚未确定语言类型名。每次遍历有独立游标；重复能力由来源传播。对不可重入/单次来源，在遍历器获取时原子标记已占用，重复尝试明确失败。Take(0) 不取得上游游标，所以不消耗单次来源。不将并发遍历安全等同于可重复遍历。

列表来源不快照；结构修改按原集合迭代契约处理，不承诺修改后仍成功。外层变量捕获绑定；推导式持有的数据源和闭包可能延长引用寿命。每个已取得的枚举器在退出时释放，嵌套顺序为先内后外；序列对象仍存活时可继续持有重放所需引用。

IL 对 T/回调签名的表示先对照现有推断系统：可静态推断则保留类型，无法推断时要求明确注解或走既有动态契约，不引入与其他模式不同的元素转换。

## 3. 管道

`a |> F(b)` 降级为 `F(a,b)`；`a |> F` 为 `F(a)`。插入后的调用继续走普通重载/默认参数/命名参数校验，不自动寻找其他参数位置。首版右侧限定函数引用或调用表达式；不支持 `_` 占位、任意表达式、隐式 await。

左结合；优先级低于三元、空值合并、逻辑、比较及算术，高于赋值。先求值左侧一次，再求值右侧调用目标和显式参数，随后调用，必要时通过临时值保序。此顺序是管道契约；右侧目标存在副作用时不能简单文本替换。`await (input |> RunAsync())` 显式等待。换行仅在管道右侧完整表达式规则下延续，具体词法规则须阶段 0 验证。

## 4. 同步操作

| 操作 | 时机与存储 |
|---|---|
| Where / Select | 遍历时逐项筛选/投影，常数状态 |
| SelectMany | 顺序展开，维护当前内层游标并清理 |
| Take / Skip | 逐项计数，不提前收集 |
| ToList | 立即遍历并保存所有结果 |
| Any | 命中即结束并清理 |
| Fold | 按输入顺序累积，空间取决于累积值 |
| ForEach | 按顺序消费并调用动作 |

构建时求值并校验参数，遍历时运行回调。Take/Skip 负数立即报参数错误；Take(0) 不打开上游。Take(n) 不多读第 n+1 个元素。重复遍历重新执行回调。OrderBy/GroupBy 等后续操作必须标注缓冲成本，延迟启动不等于流式常数空间。

## 5. 并发数据流

ParallelMap(source, callback, concurrency, capacity, ordered) 返回异步来源；callback 返回任务。同步 CPU 工作须显式调度适配，不把内联调用伪称为并行。concurrency>0、capacity>0，构建时校验。首版要求显式配置二者，避免隐藏默认预算。

每次消费建立一个运行会话，首次请求元素才启动；重复来源可建立新会话，单次来源不能。单次来源由上游契约保证不会被两个会话同时占用。

并发预算建议：活动回调最多 concurrency；已接收但尚未交付/丢弃的元素（排队、运行、完成待排序）共用最多 capacity 个许可，因此实际活动数至多 min(concurrency, capacity)。完成任务的结果仍占许可，交付或终结清理后归还。避免有序模式慢首项导致无界重排。许可在请求下一输入前取得，不设置额外无界输入队列。

ordered=true 按输入序号输出，false 按内部完成队列顺序输出，不承诺同刻完成的稳定先后。消费者决定何时请求下一项；容量满时上游等待。容量按元素计，不能保证字节级内存上限。Buffer(capacity) 单独建立有界阶段；与 ParallelMap 组合时总预算是各阶段预算之和，并非整条管道共享一个上限。

Buffer/WithCancellation/ToListAsync/ForEachAsync 为后续同层操作；ForEachAsync 首版顺序调用异步动作。与现有 Channel API 通过适配器衔接，不假设现有接收操作天然非阻塞。

首个被运行会话观测的故障停止接收新项、触发内部取消、清理上游并等待已启动工作结束。已交付结果不撤回；待交付缓冲丢弃。故障优先于随后引发的取消；仅外部取消时报告取消。其他故障保留诊断，清理错误不得覆盖原故障；无原故障时清理错误正常传播。

WithCancellation 链接外部 token 与内部取消；break/异常退出也取消并等待工作清理。协作取消不强制终止忽略 token 的代码，清理可能等待该工作完成。只关闭自己创建的 Channel/队列；外部来源释放当前接收适配器，不擅自关闭外部 Channel。不自动重试，也不包装锁范围：惰性回调必须实际在受保护区域执行才算持锁。

## 6. 集合容量 API

```old8
// 拟议 API；返回普通动态列表，初始元素数量为 0
items <- ListWithCapacityHint(expected: 1000000, min: 4)
items <- ListWithCapacity(1000000)
```

ListWithCapacity(n)：构造时立即预留至少 n 个位置；n=0 不分配元素数组，超过 n 仍可扩容。实际底层容量可因实现取整，不能以请求数作为硬上限。

ListWithCapacityHint(expected, min:4)：expected 为预期最终数量，min 为首次追加的容量下界，不是永久最小容量。空集合不分配元素数组；首次追加分配 max(1,min)，不因 expected 很大一次分配到它。expected>=0、min>=0，均须为受支持范围内整数；expected<min 合法，实际首次分配仍遵循 min。显式 min 很大等于用户主动允许较大首次分配。

渐进增长推荐实验策略：首次分配后 C 为当前容量、R 为本次所需容量、E 为 expected；基础增长 B=max(R,2C)，若 E>B 则候选 N=max(B,min(E,4C))，否则 N=B。100 万提示、min=4、逐项追加的示意为 4→16→64→…；首次仍为 4，后续增长受到倍数约束。实际增长不小于 R，整数运算必须溢出保护；批量追加可能因 R 大而超过倍数界限。超过 E 后继续正常增长，不自动缩容。

该增长公式为待基准验证的内部策略，不是永久公开容量序列；公开承诺仅为延迟首次分配、尊重 min、参考 expected、正常追加无一次性跳到巨大提示值。若无稳定收益或峰值浪费过大，改回更保守策略并记录；不能声称提示一定加速。

ToList 不自动把未验证的 hint 当成准确长度；只有不执行用户回调、不会消费单次来源的可信长度元数据才可用于预分配，且不能改变求值顺序。不把数据流队列容量、列表预期数量和并发度混为一个参数。

## 7. 架构与优化

Syntax 放新 AST/解析和手写 Visitor 方法；CodeGen 重生成 Runtime Visitor。Runtime 放序列值、最小迭代/回调契约与共享生命周期规则；各后端实现自己的执行适配，不互相引用。并发调度资源在 Concurrency，不能引用后端；语言值/错误适配在 Runtime。官方模块绑定仅由 Hosting 组合根注册；派生作用域和捕获传递宿主目录。

先测手写循环、现有列表推导式、yield 和新序列；正确后再做 Where/Select/Take 融合。管道降级不创建运行时管道对象。融合必须保持次数、顺序、异常位置、闭包读写和清理；并发不承诺一定快于同步。分别记录启动、构建/编译、热执行、分配、峰值与释放后存活。

## 8. P0 核对结论（2026-12-07，代码核对）

### 8.1 解析现状与结论

- `(` 由 `PrimaryParser.LambdaAndTuple` 处理：先试 Lambda，再按表达式列表解析元组；空括号报语法错误；单表达式无逗号返回表达式本身；`(e,)` 是单元素元组。结论：惰性推导式必须在「首表达式解析完、检查逗号之前」检测 `For` 关键字，语法固定为 `(projection for id in source [if cond] (for ...)*)`；Lambda 试探优先于推导式，推导式优先于元组。换行在词法层无 token，括号内跨行天然可解析。
- 调用实参 `ParseArgList` 已支持命名参数（位置参数不得出现在命名参数之后）；全局函数的命名参数经 `ParameterNames` + `ReorderGlobalFunctionArguments` 生效。管道右侧插入首参后仍走同一套重载/默认值/命名参数校验。
- 词法 `|` 只有 `LangTokenType.Pipe`，表达式解析从不消费；`|>` 当前会被拆成 `Pipe` + `GreaterThan`。结论：在词法器新增 `Pipeline` token（`|>`），在 `ParseExpression` 最外层新增 `ParsePipeline`：左结合，优先级低于三元/`??`/逻辑/比较/算术（即表达式最低优先级），右侧仅接受标识符、点链或调用表达式；不支持 `_`、lambda、任意表达式。
- 表达式语句白名单当前只接受调用/`await` 等；结论：白名单加入 `PipelineExpression`，使 `xs |> ForEach(f)` 可作语句。
- `await` 的操作数取完整表达式，`await (x |> RunAsync())` 是显式等待写法，管道本身不隐式 await。

### 8.2 冻结的 API/类型/错误契约

- 新增 Runtime 值类型两枚：解释器侧 `LazySequenceLangValue`，IL/VM 共用的原生值序列 `NativeLazySequenceValue`（同一 Runtime 程序集，不跨后端引用），概念类型 `Sequence<T>`，不新增用户可见类型注解拼写。IL 静态类型推断为 `NativeLazySequenceValue`，无法静态确定元素类型时按 `object`/既有动态对象桥接，不引入元素转换。IL 顶层变量回写不得枚举惰性序列（否则副作用重复、单次来源在程序退出时误报已消费）。
- 新增 AST：`LazyComprehension`（`Expression`/`Variable`/`Iterable`/`Condition`/`NestedLoops`，与 `ListComprehension` 命名对应）与 `PipelineExpression`（`Left` + 右侧 `LangId` 或调用表达式）。管道三端都先求值左一次，再求值右侧目标与显式参数，最后把左作为首参调用（保序，不做文本替换）。
- 同步操作是**全局函数**（当前全局名未被占用）：`Where/Select/SelectMany/Take/Skip/ToList/Any/Fold/ForEach`，首参 `source`，回调为语言函数值；惰性操作返回 `LazySequenceLangValue`，`ToList/Any/Fold/ForEach` 调用时立即消费。`Take/Skip` 负数在调用时（序列构建时）报参数错误；`Take(0)` 不获取上游遍历器。既有实例方法（`Where/Map/Take/...`）保持立即求值不动，内部共享同一套迭代/回调语义助手，不改变旧行为。
- 容量 API 为全局函数：`ListWithCapacity(n)` 构造时立即预留至少 n 个位置；`ListWithCapacityHint(expected, min:4)` 空时不分配元素数组、首次追加分配 `max(1,min)`、其后按 §6 公式渐进。`expected/min/n` 为负或非整数报参数错误；超出 expected 继续正常增长，不缩容。`min` 是命名参数，`expected` 可位置或命名传入。
- 并发 API（P5）冻结名称：`ParallelMap(source, callback, concurrency, capacity, ordered)`、`Buffer(source, capacity)`、`WithCancellation(source, token)`、`ToListAsync(source)`、`ForEachAsync(source, action)`。`concurrency>0`、`capacity>0` 构建时校验；返回 Runtime 异步序列值，`async for` 在三端消费。`ParallelMap` 的 callback 返回任务；同步 CPU 工作不内联伪称并行。
- 单次来源（生成器等）在**遍历器获取时**原子标记占用，第二次获取抛 `InvalidOperationError`；可重复来源每次遍历重新计算；`Take(0)` 与构建阶段不占用。

### 8.3 既有实现冲突（记录，不夹带修复）

- IL 的既有列表推导式 `VisitListComprehension` 只生成空 `List<object>`，是空壳；`Docs/MODE_SUPPORT.md` 标为支持，与实际不符。新惰性推导式必须真实实现 IL，不复用该空壳；旧列表推导式的 IL 缺口记入 `changes/Todo.md`。
- 解释器 `GeneratorLangValue.GetItems()` 返回空枚举，生成器只能经 for-in 专用路径消费（`VisitGeneratorLangValue` 需要活动 manager）。结论：序列枚举不能只靠 `ILangList`；解释器后端需自己的来源枚举适配，IL/VM 分别用 `IEnumerable<object?>`（`IlSyncGenerator`，位于 Runtime 程序集）与 `IEnumerable<LangValueType>`（`BytecodeGeneratorLangValue`）契约。
- 解释器与 VM 的 for-in/推导式不 Dispose 枚举器；新惰性序列的驱动统一用 `foreach`/`try-finally` 释放已取得的遍历器，嵌套先内后外，提前 `break`、异常与正常结束都要清理。
- 并发 Channel 现有接收是同步阻塞（`ReadAsync().AsTask().Result`）；新异步流水线的内部背压不复用该阻塞接收，直接在 Runtime 用有界 `Channel<LangValueType>` 实现，并只关闭自建队列，不关闭外部 Channel。
- 解释器 `async for` 目前只识别 `TaskLangValue/AsyncStreamLangValue/AsyncGeneratorLangValue/GeneratorLangValue/ILangList`；P5 的异步序列值需要在该 Runtime 扩展中增加通用异步序列分支，IL/VM 分别经 `IlAsyncLoopEnumerator` 的 `IAsyncEnumerable` 分支与同步 `IEnumerable` 桥接消费。
- `Docs/MODE_SUPPORT.md` 的既有矩阵在 P6 按实测修订；本 change 新增行只按实测勾选。
