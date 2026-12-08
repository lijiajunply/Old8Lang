# 验证计划与记录

## 1. 本次实测范围

2026-12-07：仅方案与索引文档变更。已完成文件和源码只读检查；没有运行构建、.old8、xUnit 或性能基准，没有新增功能或提速结论。基线提交 `63f27c23`。旧审核报告未读取，支持状态引用当前 MODE_SUPPORT，不能视作本次重新验收。

文档检查：见本文末尾记录。以下为未来实现的测试要求。

## 2. 功能矩阵

| 范围 | 必测内容 |
|---|---|
| 推导式 | 空来源、过滤、嵌套、来源与回调次数、立即消费、捕获、异常与资源释放 |
| 对象解构 | RHS 一次、读取顺序、缺失字段、getter 抛错、弃元、嵌套、部分赋值契约 |
| 范围循环 | 四种端点、升降序、正步长及非法步长、相等端点、字符、int 边界、数量上限、端点副作用、循环变量修改与闭包、break/continue/return/throw |
| 序列融合 | 原路径事件轨迹、Take(0)、Any 短路、空源、无限源有限消费、重复/单次来源、遮蔽函数、捕获写回、异常与清理次数 |
| 结构模式 | 对象缺字段、私有访问、getter 错误、精确长度、尾拷贝与元素别名、.._ 不分配、嵌套、守卫失败、绑定作用域、范围模式歧义、重复变量 |
| 剩余解构 | 单剩余末尾、全捕获、空尾、长度不足且不写入、类型错误、重复名拒绝、.._ 不分配、普通弃元、来源/目标同名、浅拷贝、const/类型写入错误及部分写入规则、旧无尾解构不变 |
| 集合展开 | 空源、多来源、数组/列表交叉、嵌套构造、左到右一次求值、前项快照、引用元素别名、异常阻断、await 顺序、类型约束、容量溢出；拒绝 null/字符串/字典/生成器/异步来源 |
| 新符号兼容 | .. 与 ... 不混用；小数、点链、?.、范围、字典与列表歧义；调用参数展开和中间剩余项首版拒绝 |
| 工具 | LSP 无假阳性、语义高亮、调试读取、错误源位置、字节码往返（如有格式改动） |

## 3. 执行顺序

先构建，再对每项新增语法按下面四级逐级执行，前级不过不进下级。测试文件按模式放置；注释用 //、输出用 PrintLine，失败用例最后一行带 error 标记。运行时预期失败用例应能通过语法检查，语法非法用例单列。

```bash
dotnet build Old8Lang.sln
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

其中 <case> 为未来具体文件名占位。Architecture 用于作用域派生或装配改动；无相关改动时记录不适用理由。按阶段运行相关回归，完成时再运行必要全量。

## 4. 性能实验

- Release；记录提交、diff、硬件、OS、.NET、后端、参数、数据规模、预热与测量轮次。相同机器比较基线与候选；可优先用临时开关在同版本比较，正式交付移除实验开关。
- 每场景至少三个独立进程样本，报告中位数、离散程度和原始样本；BDN 配置以仓库入口帮助核对后写入实际命令，不猜测自定义参数。
- 规模覆盖 0、1、32、1000、1000000 项；包含纯数值、混合动态值、捕获和有副作用回调。大规模仅在容量和预算允许时运行，边界错误用例不强行分配巨量内存。
- 对照普通循环、立即推导式、惰性推导式和管道，分开冷启动、编译与热执行；消费并校验完整结果，避免测到空壳或未消费序列。
- 报告耗时、分配 B/op、GC、结果校验、实际读取/回调次数；跨线程工作不使用单线程分配计数冒充全量分配；存活量和累计分配分开。
- 首批收益门槛见 spec §5。不能为了通过门槛删除小规模或异常路径样本。
- 性能/并发 xUnit 标 Category=Performance；关键粗阈值只用 PerformanceSmoke，阈值取实测值的 5–10 倍。顺序验证用计数器/TCS/屏障，不用 Sleep 推测。
- 报告及原始证据存本 change 下，不新增 Reports 文件；无关失败只记录 Todo，不顺手修。

## 5. 本次文档检查结果

已通过：五份必需文件齐全；方案文档及两个新增入口共 9 条本地链接目标存在。git diff --check 检查通过。未审计全仓库历史链接，未运行功能或性能测试。

## 6. 语法方案补充记录

2026-12-07：取消局部 let 阶段；写入 `..tail` 剩余解构、`...items` 数组/列表构造展开及调用参数展开的后续边界。本次仍仅修改文档，未运行构建或功能/性能测试。补充后重新检查本地链接及 diff 格式。

## 7. P0 语义基线实测（2026-12-08）

环境：macOS arm64，.NET 10，HEAD `5449a337`，应用 `Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll`。
探针与日志目录：`changes/2026-12-07-语法增强与性能演进方案/artifacts/p0/`（`*.old8`、`*.f.log`、`p0_summary.txt`）。
全部探针以解释模式 `-f` 运行，命令形如 `dotnet Old8Lang.App.dll -f <probe>.old8`。

### 7.1 范围循环

| 探针 | 结果 |
|---|---|
| `range_baseline.old8` | `[0~<5]` → 0..4；`[5~0]` 降序 5..0；`[0~10:3]` → 0,3,6,9；`['a'~'d']` → a..d；端点求值顺序为先起点、后终点（输出 A、B 后再进循环体）。exit 0 |
| `range_capture.old8` | 循环变量是同一绑定：循环中创建的闭包全部读到最终值 2；循环体内给循环变量重新赋值（`j <- j + 10`）不影响下一轮的取值。exit 0 |
| `range_step_zero.old8` | `InvalidOperationError`，消息「范围步长必须大于 0」，位置指向范围字面量；循环体未执行。exit 1 |
| `range_neg_step.old8` | 同上；负步长 `-1` 可被解析，运行期按步长 ≤ 0 拒绝。exit 1 |
| `range_limit.old8` | `[0~2147483647]` 在进入循环体前抛 `OutOfMemoryError`「范围元素数超过数组长度上限」。exit 1 |

结论（P2 约束）：快路径必须保留「步长 ≤ 0 → InvalidOperationError」「元素数 > Array.MaxLength → OutOfMemoryError」且发生在循环体之前；循环变量必须是同一绑定（闭包共享最终值）；循环体内改写循环变量不得改变下一轮取值；端点只求值一次且顺序为先起点后终点。物化本身的内存分配只发生在通过上述校验之后，计数循环不需要再分配数组。

### 7.2 现有解构

| 探针 | 结果 |
|---|---|
| `destruct_missing_element.old8` | `[a, b] <- [1]` 本身不报错，a=1，b 保持未定义（后续读取抛 `NameError`）。exit 1（来自读取 b） |
| `destruct_duplicate.old8` | `[x, x] <- [1, 2]` 允许，后写覆盖前写，最终 x=2。exit 0 |
| `destruct_object_missing.old8` | `{name: n} <- {"age": 1}` 在解构处直接抛 `TypeError`「对象解构赋值右侧必须是对象类型」：既有对象解构不接受字典。exit 1 |
| `destruct_object_nonobject.old8` | `{name: n} <- 5` 同样抛 `TypeError`。exit 1 |
| `match_nomatch.old8` | 无分支命中抛 `InvalidOperationError`「Match 表达式没有匹配的分支，值为: 5」。exit 1 |

结论：既有「无剩余」数组解构对元素不足是宽松的（后续名称未绑定），新增剩余解构按设计收紧为长度不足即抛语言错误；既有重复名允许后者覆盖，新剩余解构按设计拒绝重复普通目标。既有对象解构只接受类实例，P4 对象模式按设计另行接受字符串键字典。

### 7.3 词法与基础表达式

`lex_baseline.old8`：`1.5`、`p.x`（类实例字段）、`d["k"]`、`[1~3]` 均正常输出，exit 0。加入 `..`/`...` 后须回归同一探针及现有范围/点链/`?.` 测试。

### 7.4 既有 test 命令基线

本节探针使用已构建的 Debug 应用直接运行，未重新构建；P1 探针记录见 `artifacts/p0/p1_*.log`。完整回归在后继阶段执行并记录。

## 8. P1 复核（2026-12-08）

P1 由 `changes/2026-12-07-Todo确定性缺口修复方案` 的 G4/G5 交付，本方案只复核不重复实现。

| 命令 | 结果 |
|---|---|
| `dotnet test Old8Lang.Tests --filter "FullyQualifiedName~ListComprehensionTests\|FullyQualifiedName~ObjectDestructuringTests\|FullyQualifiedName~ListComprehensionEagerTests"` | 70/70 通过 |
| `-il TestFiles/CompilerTests/{19_list_comprehensions,list_comprehension_eager,object_destructuring}.old8` | 3/3 exit 0 |
| `-vm TestFiles/VirtualMachine/{list_comprehension_eager,object_destructuring}.old8` | 2/2 exit 0 |
| P1 探针 `artifacts/p0/p1_il_comprehension.old8`、`p1_object_destruct.old8` | `-f`/`-il`/`-vm` 日志均为 exit 0，输出一致 |

## 9. P2：直接范围循环快路径实验（2026-12-08 重做）

旧版证据（`artifacts/bench_runner.py` 整程序计时，含进程启动与范围物化）已被 `review.md` Medium-1 判定方法学不足，本节替换为热路径基准 + 同构建开关 A/B + 固定基线对照。旧数据保留在 `artifacts/p2/` 不再作为结论依据。

### 9.1 方法

- 基准设施：`Old8Lang.Benchmarks --p2p3-report`，场景 `P2RangeDirect_*`（`for i in [0~<n]`，目标）与 `P2RangeBound_*`（`r <- [0~<n]; for i in r`，同版本等价基线），规模 0/1/32/1000/1000000，三后端 + C# 原生对照。每场景 3 预热 + 9 轮进程内循环，`HotExecute` 与 `CompilePhases`（ParseAST/CompileBytecode/CompileIL）分开计时；报告 `MedianMs`、`MedianAllocatedBytes`、Gen0/1/2，每轮校验结果。
- 同构建 A/B：临时环境开关 `O8L_P2_RANGE_DIRECT=0` 关闭快路径（仅当 for 来源是范围字面量时生效），同一 Release 二进制先后采集 off/on 两份报告（`results/p2_ab/`，对照 `results/p2_ab_compare.md`）；开关为实验临时物，交付前已移除，源码已核对无残留。
- 固定基线：HEAD 提交 `5449a337` 在独立 worktree（`/tmp/o8-head-baseline`）以相同参数、相同程序采集（`results/head-baseline2-clean/`，对照见 `results/head2clean_vs_final2.md`）。
- 样本合法性：采集期间不运行其他 dotnet 任务。一次误启的 `dotnet Old8Lang.App` 探针与 `head-baseline2` 采集窗口重叠（14:48:13–14:48:22），该份报告整体标记无效并保留在 `results/head-baseline2-contaminated/`（附 `CONTAMINATED.md`），随后在无其他负载下顺序重采 `head-baseline2-clean/`。未删除任何失败/污染样本，也未按结果筛选样本。

### 9.2 结果

同构建 A/B（off → on，Δ 正 = 开启快路径后更快/更省；解释器目标行加粗说明）：

| 场景 | 后端 | 规模 | off ms | on ms | Δtime | Δalloc |
|---|---|---|---:|---:|---:|---:|
| P2RangeDirect | Interpreter | 1000 | 1.1563 | 1.0895 | +5.8% | +20.9% |
| P2RangeDirect | Interpreter | 1000000 | 238.9241 | 165.2697 | +30.8% | +22.1% |
| P2RangeDirect | IL | 1000 | 0.0260 | 0.0245 | +5.8% | +0.0% |
| P2RangeDirect | IL | 1000000 | 15.2282 | 17.9462 | −17.8% | +0.0% |
| P2RangeDirect | VM | 1000 | 0.2725 | 0.2769 | −1.6% | +0.0% |
| P2RangeDirect | VM | 1000000 | 137.2215 | 135.2897 | +1.4% | +0.0% |

- 解释器目标收益：1e6 耗时 +30.8%、分配 +22.1%（分配值 380,023,6xx → 296,023,272 B，与消除整段范围数组物化一致）；1000 规模分配 +20.9%，耗时 +5.8%（该规模耗时噪声大，见 9.3）。满足「耗时或分配至少改善 15%」。
- IL/VM 不经过解释器快路径（`RunDirectRange` 仅由解释器 for-in 调用），其上两行变化属运行漂移：IL 1e6 的 −17.8% 出现在开关两态完全相同的代码路径上。
- 交付构建默认开启快路径：1e6 解释器直接范围 163–168ms、分配 296MB；HEAD 同场景 234ms、分配 380MB（Δ +28.3% / +22.1%）；0/1/32 规模均输出一致、分配差异随风（0 规模 −0.8%~+0.8%，属分配计数噪声）。

### 9.3 非目标回退与噪声限制

预登记门槛要求「非目标代表场景中位耗时回退不超过 5%」。同构建 A/B 中除 P2RangeDirect 解释器分支外，其余 44 个场景指标（P2RangeBound 与全部 P3 形状）在开关两态执行完全相同的代码、分配逐字节一致（Δalloc 全部 ≤0.1%），但两次顺序运行的中位耗时差仍出现 −54%…+134% 的波动：`P3ManualShort_1000000` 解释器 off 35.1ms → on 82.5ms；`P2RangeBound_1000` IL 0.332→0.500ms；`P2RangeBound_1000` 解释器 1.126→1.454ms。这些场景的 for 来源均为变量或列表（非范围字面量），开关不可能改变其执行路径，差异只能来自 GC 时机、JIT 分层与机器负载。

结论与限制：

1. 该设施无法在 1e6 GC 密集场景上分辨 5% 级差异。本报告不以任何单次运行的中位数宣称非目标「通过 5%」，也不筛选有利样本或删去不利样本。
2. 可支持的结构性证据：快路径只改变 `for i in [范围字面量]` 分支；非目标场景与 HEAD 执行相同的指令路径，分配逐字节一致。
3. HEAD vs 交付对照（`head2clean_vs_final2.md`）同样被漂移支配：`P2RangeBound_1000000` 解释器中位 −47.3%，而同一场景在同构建 A/B 中为 +1.1%（反向）；不支持「存在系统性回退」或「不存在回退」的强结论。严格判定 5% 门槛需要更低噪声设施（如更多独立进程抽样或关闭 GC 服务端模式的专用环境），本次未做。
4. 目标收益不受此限制：关闭与开启两态解释器 1e6 直接范围分别稳定在 234–250ms（对应 HEAD）与 163–168ms（对应交付），分配差 22.1% 与代码路径分析一致。

### 9.4 结论

P2 快路径启用：目标热点 1e6 耗时 +30.8%、分配 +22.1%（1000 规模分配 +20.9%），输出与语义回归一致；非目标在代码与分配层面保持同一路径，5% 耗时门槛受设施噪声限制无法严格取证，已如实记录而不以噪声数据放行或否决。

语义回归：`RangeForInFastPathTests` 3/3 通过（四端点/步长/字符/空/改写/break/continue/超大范围与物化路径对照），三模式输出一致；此次重做后默认档与 Architecture 回归见 §14。

## 10. P3：序列融合实验与不启用结论（2026-12-08 重做）

旧版证据（进程启动+物化的整程序计时、仅解释模式、无分配数据）已被 `review.md` Medium-1 判定方法学不足，本节替换为隔离热路径的正式实验。

### 10.1 方法

- 基准设施：`Old8Lang.Benchmarks --p2p3-report`（`P2P3ScenarioCatalog` 9 形状 × 规模 0/1/32/1000/1000000，三后端 + C# 原生对照）。每场景 2 预热 + 7 轮进程内循环，`HotExecute` 与 `CompilePhases`（ParseAST/CompileBytecode/CompileIL）分开计时；每轮校验结果，报告 `MedianMs`、`MedianAllocatedBytes` 与 Gen0/1/2。
- 候选实现（design.md §4 首批窄范围融合）：Runtime 新增不可变线性序列计划，`Where/Select/Take` 对计划值追加操作而不叠迭代器层，`ToList` 直接执行计划；回调仍逐事件调用，有状态/副作用/异常顺序不变；创建期校验 `Take` 计数与来源类型。
- 等价证据：`artifacts/perf/fusion_take_boundary_probe.old8` 校验 Take 边界不额外拉取上游、`Take(0)` 零触碰、回调逐事件顺序、`Any` 早停。`-f`/`-il`/`-vm` × 开关 on/off 共 6 次运行输出完全一致：`take_result:2,4`、`take_pulled:4`、`take_pulled_values:1;2;3;4;`、`zero_pulled:0`、`chain_order:p1;p2;f2;p3;p4;f4;p5`、`any_found:true`、`any_pulled:5`；启用融合时惰性序列相关 xUnit 201 项通过。交付构建（开关移除后）三模式复跑同样一致，日志见 `results/probe/probe_{f,il,vm}.log`。
- A/B 方式：同一构建以临时环境开关 `O8L_SEQ_PLAN=0/1` 切换逐层迭代器路径与融合路径，消除构建差异；开关与原型为实现实验的临时物，交付前已移除。

### 10.2 结果

单次进程内 A/B（`results/fused/` vs `results/nofuse/`，汇总 `results/fusion_ab_hot.md`）显示分配基本不变、耗时被进程内噪声支配（如 `P3LazyShort_1000` Interpreter 单轮 Δ −56.9%、`P3LazyFull_1000000` VM Δ −18.7%，同形状多次运行方向不一致，CV 最高 36%）。按 `test.md §4` 误差覆盖收益时的规则，对两个融合目标形状追加独立进程抽样：每形状每状态 5 个独立进程（每进程 1 预热 + 5 轮，进程内中位后再跨进程中位），共 20 个样本，聚合见 `results/fusion_ab_multiprocess.md`。

融合目标形状（Δ 正=融合更快/更省，n=5/5）：

| 场景 | 后端 | 规模 | time off→on (ms) | Δtime | Δalloc |
|---|---|---|---|---|---|
| P3LazyFull | IL | 1000 | 0.6651→0.6094 | +8.4% | −0.0% |
| P3LazyFull | Interpreter | 1000 | 3.6459→3.6610 | −0.4% | −0.0% |
| P3LazyFull | VM | 1000 | 0.8818→0.8417 | +4.5% | −0.2% |
| P3LazyFull | IL | 1e6 | 464.46→474.39 | −2.1% | −0.0% |
| P3LazyFull | Interpreter | 1e6 | 797.87→787.21 | +1.3% | −0.0% |
| P3LazyFull | VM | 1e6 | 265.08→275.84 | −4.1% | −0.0% |
| P3LazyShort | IL | 1000 | 0.6900→0.6382 | +7.5% | −0.0% |
| P3LazyShort | Interpreter | 1000 | 3.9045→3.6455 | +6.6% | −0.0% |
| P3LazyShort | VM | 1000 | 0.9060→0.8451 | +6.7% | −0.3% |
| P3LazyShort | IL | 1e6 | 286.66→289.20 | −0.9% | −0.0% |
| P3LazyShort | Interpreter | 1e6 | 31.481→27.760 | +11.8% | −0.0% |
| P3LazyShort | VM | 1e6 | 1.0041→0.9579 | +4.6% | −0.0% |

小规模（0/1）上融合路径因计划对象额外开销出现 −5%~−18% 的耗时/分配回退（绝对值为微秒级），如 `P3LazyFull_0` VM −2.9%/−6.2%、`P3LazyShort_1` IL −11.1%/−4.7%。

### 10.3 决策：不启用，原型已回退

预登记门槛（`test.md §4`、`spec.md §5`）：融合目标形状在规模 1000/1e6 上，每后端需耗时或分配至少改善 15%，且非目标代表场景中位耗时回退不超过 5%。实测：

1. 分配零改善（各规模 Δ 均在 −0.0% 量级，差异仅为计划对象数十字节）；
2. 耗时最大改善 +11.8%（Interpreter LazyShort_1e6），其余 +4.5%~+8.4%，未达 15%；IL/VM 在 1e6 反而回退 −2.1%/−4.1%；
3. 小规模出现超过 5% 的回退（微秒级），进一步不满足门槛。

因此按 `spec.md §5`「不能保证等价或收益不足时允许按设计保留慢路径」不启用融合，并已删除实验原型：`Old8Lang.Runtime/Runtime/LazySequencePlan.cs` 移除，`LazySequenceLangValue.cs`、`LazySequenceFunctions.cs`、`NativeLazySequenceValue.cs` 恢复原实现，交付源码不再含 `O8L_SEQ_PLAN` 开关。基准设施（P2P3 目录/报告命令）与全部原始证据保留在本 change 下。

## 11. P4：结构模式（match 列表/对象模式）

实现：`StructuralListPattern`/`StructuralObjectPattern` 等语法结构；解释器、IL、VM 共用 Runtime 的 `StructuralPatternRuntime`；对象模式接受类实例与字符串键字典，缺成员或子模式失败视为不匹配，`.._` 不分配。

| 层级 | 命令/用例 | 结果 |
|---|---|---|
| 语法 | `SpreadRestAndStructuralPatternSyntaxTests`（列表/对象/guard、范围歧义、`..` 非末尾、重复绑定） | 21/21 通过（含 P5 语法） |
| 解释 | `-f TestFiles/InterpreterTests/structural_match.old8` | exit 0，全部断言通过 |
| IL | `-il TestFiles/CompilerTests/structural_match.old8` | exit 0 |
| VM | `-vm TestFiles/VirtualMachine/structural_match.old8` | exit 0 |

覆盖：空列表、定长、长度不符回落、尾捕获、`.._`、嵌套列表、类实例对象模式、缺成员回落、守卫、字典对象模式、标量不匹配、`[0~3]` 范围模式保持。

补充（2026-12-08）：三模式 `structural_match.old8` 增加私有字段用例——对象模式读取 `private` 字段抛 `AttributeError` 并由 `try/catch` 捕获，公有字段仍可匹配；解释器按 `FieldTable` 可见性、IL 按 `FieldInfo.IsPublic`、VM 按字段元数据 `AccessModifier` 统一执行外部访问控制。`-s`/`-f`/`-il`/`-vm` 均 exit 0。当前字段模型没有 getter 属性，getter 抛错项不适用。

## 12. P5：剩余解构与集合展开

实现：`ArrayDestructuringPattern`（含 `Rest`）、`RestDestructuringRuntime`、`SpreadElementExpression`、`SpreadRuntime`；解释器、IL、VM 均按「校验/求值一次→从左到右写入」执行，IL 增加目标槽迁移与 const 保护，VM 增加注解类型校验。

xUnit：

| 用例 | 结果 |
|---|---|
| `SpreadAndRestDestructuringTests`（剩余解构/展开三模式、类型目标违规、结构模式字节码往返，共 4 项） | 4/4 通过 |
| `SpreadRestAndStructuralPatternSyntaxTests` | 22/22 通过 |
| `RangeForInFastPathTests` | 3/3 通过 |

`.old8` 四级：

| 层级 | 命令 | 结果 |
|---|---|---|
| 语法 | `-s` `TestFiles/SyntaxTests/{rest_destructuring,spread,structural_match}.old8` 及三模式特性文件共 12 个 | 全部 exit 0（3 个 SyntaxTests 文件另以 `-f` 复核 exit 0） |
| 解释 | `-f TestFiles/InterpreterTests/{rest_destructuring,spread,structural_match}.old8` | 3/3 exit 0 |
| IL | `-il TestFiles/CompilerTests/...` | 3/3 exit 0 |
| VM | `-vm TestFiles/VirtualMachine/...` | 3/3 exit 0 |

覆盖与差异：长度不足整体失败不改目标；`.._` 不绑定；同名来源先暂存；`tail` 独立浅拷贝；集合展开左到右一次求值、前项快照、元素引用共享、null/字符串/字典拒绝且后续元素不再求值；结构化 match 与既有元组/范围共存。已知模式差异：IL 对已注解局部变量的后续赋值不做类型校验（既有差异，见 MODE_SUPPORT 已知限制）。

补充（2026-12-08）：`SpreadRuntime` 对每个来源按当前累计数量做增量容量检查，超过 `Array.MaxLength` 抛 `OutOfMemoryError`，且不提前求值后续来源；真实巨量分配不可构造，该分支以代码检查确认，未做实际分配测试。

补充（2026-12-08，const 目标与部分写入）：三个运行时特性文件的 `rest_destructuring.old8` 末尾追加 const 用例并通过三模式：`[ro, ..rt] <- [2, 3]` 抛错且 `ro` 保持原值；`[partialFirst, constSecond, .._] <- [5, 6]` 在 const 处抛错，此前写入的 `partialFirst=5` 不回滚、`constSecond=2` 不变。xUnit 的 `RestDestructuringCode` 同步加入同一部分写入块。验证中发现无剩余捕获的 `[a, b] <- ...` 走 P5 之前的旧解构路径（`array_destruct` Operation）：IL/VM 不检查 const，且 IL 向已定型局部写 object 引用会读出垃圾值；该路径不在 P5 范围，其缺陷与本方案回归分离后记入 `changes/Todo.md`，P5 部分写入用例统一使用 `.._` 保持剩余解构路径。

## 13. P6 文档与回归（2026-12-08）

文档：更新 `Docs/Old8Lang.ebnf`、`Docs/Old8Lang_Grammar.md`（§3.2.1/§3.2.2/§4.9.2/§5.2.2）、`Docs/MODE_SUPPORT.md` 矩阵、`Docs/CHANGELOG.md`、`Docs/LANGUAGE_FEATURES.md`；LSP 语义高亮将 `..`/`...` 归为 Operator。

回归结果：

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln` | 成功（0 error） |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`（默认档，最终版） | 7876 通过 / 0 失败 / 3 跳过，49s |
| `dotnet test --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74/74 通过 |
| 定向：`SpreadAndRestDestructuringTests`、`SpreadRestAndStructuralPatternSyntaxTests`、`RangeForInFastPathTests`、`SemanticTokensHandlerTests` | 37/37 通过 |
| 三组新特性 `.old8` 的 `-s`/`-f`/`-il`/`-vm` | 12 个文件语法检查（含 SyntaxTests 3 个）+ 9 次模式运行全部 exit 0 |

访问控制与容量检查修正后重跑（2026-12-08）：定向 26/26 通过；默认档 7872 通过 / 0 失败 / 3 跳过；Architecture 74/74 通过；更新后的 `structural_match.old8` 三模式 `-s`/`-f`/`-il`/`-vm` 均 exit 0；新增 `SyntaxTests` 三文件 `-s` 与 `-f` 均 exit 0。

最终版（2026-12-08，const 目标/部分写入用例并入后）：三个运行时特性文件 `rest_destructuring.old8` 的 `-f`/`-il`/`-vm` 全部 exit 0 且输出断言尾部；`SpreadAndRestDestructuringTests` 4/4、解析 22 项、定向合计 37/37；完整默认档 7876 通过 / 0 失败 / 3 跳过（日志 `artifacts/final/default-suite.log`）；Architecture 74/74。

未在本次开发阶段执行：`TestFiles/run_*_tests.sh` 全量脚本与完整性能档；按 execution.md 由控制代理在审核通过后的最终门槛执行并记录。无关缺口（`error` 标记、`[` 续行歧义、IL 注解赋值宽松、IL 异步闭包捕获）已记入 `changes/Todo.md`。

## 14. 审核修复收尾回归（2026-12-08）

首轮审核 8 项修复全部落地后的最终状态回归（计数取代 §13 的历史快照）：

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release`（移除实验开关后重建） | 成功，0 warning / 0 error |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`（默认档） | 7891 通过 / 0 失败 / 3 跳过（56s） |
| 同上 `--filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74/74 通过 |
| 实验开关残留检查（`O8L_P2_RANGE_DIRECT`/`DirectRangeFastPathEnabled`/`O8L_SEQ_PLAN`/`LazySequencePlan`，`*.cs` 全仓） | 0 处匹配 |
| `fusion_take_boundary_probe.old8`（交付构建 `-f`/`-il`/`-vm`） | 三模式 exit 0；9 行语义输出逐行一致（`take_result:2,4`/`take_pulled:4`/`zero_pulled:0`/`chain_order:p1;p2;f2;p3;p4;f4;p5`/`any_found:true`/`any_pulled:5`），仅各模式编译与耗时信息行不同；日志 `artifacts/perf/results/probe/probe_{f,il,vm}.log` |

说明：默认档计数较 §13 增加，来自本次审核修复新增的回归（LSP 6 项、调试器 1 项、async spread/rest 与结构模式隔离等 xUnit 用例）。性能证据索引见 `artifacts/perf/results/README.md`（权威/污染/历史数据分级）。

残留风险核查（对应 `review.md` §4，2026-12-08 交付构建探针）：

| 风险项 | 探针结果 | 结论 |
|---|---|---|
| IL 异步状态机与 `match`/结构模式守卫的兼容边界 | `match await five() { ... }` 三模式均输出 `50`；`case n:int if await gt(n, 3)` 与 `case [x, .._] if await gt(x, 10)` 在 `-f`/`-vm` 正常、`-il` 报既有 `CompilerException: IL 模式暂不支持表达式内部的 await（挂起时求值栈非空）` | match 主体 await 正常；守卫 await 是既有 IL 异步降级限制（type 模式同样如此），非 P4/P5 引入，记 `changes/Todo.md` |
| TuplePattern 是否存在同类外层遮蔽泄漏 | `case (a, b)` 后返回外层 `a`：`-f`/`-il` = `100`，`-vm` = `1`；HEAD `5449a337` 已有 `GenerateTupleMatchCode` 按名分配局部，本次 diff 未触碰 | 既有 VM 缺陷，记 `changes/Todo.md`，不扩大修改范围 |
| 强类型容器在 `[...x]` 与 `{...x}` 中的互操作 | `SpreadCode` 覆盖 `[0, ...[1~3], 4]`（IL/VM 的 `Int32[]`）、`{0, ...['a'~'c']}`（`Char[]`）、`{8, 9}` 列表来源、多范围与浅拷贝，三模式通过（`Spread_ThreeModes_BehaveConsistently`） | 已覆盖 |

## 15. 第二轮 R2-High-1 修复回归（2026-12-08）

针对第二轮复审唯一新增项：IL 结构模式绑定遮蔽带注解形参后槽位与类型元数据恢复耦合。

复现（修复前，`artifacts/fixes/r2high1_repro.old8`，`-il` 抛 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`；`-f`/`-vm` 输出 `50,50`）：

```text
func f(v:object, px:int) -> string {
    r3 <- match v {
        case [px, .._] if px > 10 -> px
        case _ -> px
    }
    return r3.ToStr() + "," + px.ToStr()
}
PrintLine(f([50, 1], 50))
```

修复后构建与回归：

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 error；14 条既有 xUnit/VSThreading 分析器警告（均在测试项目既有文件，本次新增文件无警告） |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~SpreadAndRestDestructuringTests"` | 10/10 通过（含新增 2 项，耗时 246ms） |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`（默认档） | 7893 通过 / 0 失败 / 3 跳过（57s，较 §14 的 7891 增加 2 项新回归） |
| 同上 `--filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74/74 通过 |

四级验证（`TestFiles/*/param_shadow.old8`，同一文件复制到四个目录）：

| 级别 | 命令 | 结果 |
|---|---|---|
| 语法 | `-s TestFiles/SyntaxTests/param_shadow.old8` | exit 0，AST 打印完整 |
| 解释 | `-f TestFiles/InterpreterTests/param_shadow.old8` | exit 0，输出下 12 行 |
| IL | `-il TestFiles/CompilerTests/param_shadow.old8` | exit 0，输出下 12 行 |
| VM | `-vm TestFiles/VirtualMachine/param_shadow.old8` | exit 0，输出下 12 行 |

三模式输出逐行一致：

```text
-1,50,50
500,500,50
2.5,7.5,7.5
0,7.5,7.5
a,orig
orig,orig
99,7
7,7
9,300
300,300
3,60,60
-1,60,60
```

覆盖点：`int`/`double`/`string` 形参遮蔽（`case [px, .._]`、`case {y: py}`、守卫命中与失败、后续 case 与 match 后读取）、对象内嵌列表模式 `{items: [px, .._]}`、const 同名恢复（`300`）、闭包捕获形参 `get <- () -> px`（绑定名改用 `q`，避开既有捕获优先查找缺陷）。

补充 IL 元数据恢复探针（`artifacts/fixes/r2high1_vb_type_arms.old8`）：纯变量绑定 `case px -> px` 与类型绑定 `case px:int` 遮蔽形参后，`-f`/`-il` 均为 `70,5`、`70,5`、`5,5`；`-vm` 为 `70,70`（既有 VM 绑定不恢复形参，记 `changes/Todo.md`）。

关联检查与不纳入本项的既有缺陷：

- `ReadonlyNames` / `ArgumentIndices` 未被遮蔽/恢复路径修改（`AddLocalVar`/`RemoveLocalVar` 仅动 `LocalVar`）；const 同名回归与形参后续读取均通过。
- 同名闭包捕获 + 结构/变量绑定在 `-il` 抛 NPE（`r2high1_closure_iso.old8`、`r2high1_closure_vb.old8`）：`VisitLangId` 捕获优先于局部，HEAD 即存在且本次 diff 未触碰，记 Todo；回归改用重命名绑定。
- 类型模式守卫在不匹配值时 `-vm` 报 `STATE_ERROR: 求值栈为空：指令 JumpIfTrue`；`git show HEAD` 同一生成代码，记 Todo。
- match 结果类型统一在绑定注册前计算导致动态 payload 强制转换失败（IL），属既有类型统一限制，记 Todo。
- 同名闭包矩阵文件 `artifacts/fixes/r2high1_matrix_same_name_closure.old8` 仅作既有缺陷证据保留，不作为三模式断言。

## 16. 第三轮 R3-High-1/R3-High-2 修复回归（2026-12-08）

针对 review.md 第三轮两项 High：IL 结构模式绑定未屏蔽同名闭包捕获单元；match 结果类型推断未遮蔽结构模式绑定。

修复前复现（review 原样探针，`artifacts/fixes/r3high1_closure_capture.old8`、`r3high2_result_type.old8`）：

| 探针 | `-f` / `-vm` | `-il`（修复前） |
|---|---|---|
| `closureShadow([99,4],60)` / `([5,4],60)` | `99,60,60` / `-1,60,60` | `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.` |
| `closureLocalShadow({"x":99})` / `({"x":5})` | `99,60,60` / `-1,60,60` | 同一 `InvalidProgramException` |
| `listStr([1,2],"orig")` | `1,orig` | `Unable to cast object of type 'System.Int32' to type 'System.String'.` |

根因与修复见 `fixes.md`「R3-High-1」「R3-High-2」两节：`CompilerVisitor.VisitMatchExpression` 结构模式分支在 try/finally 内摘下并恢复同名 `SharedCapturedLocals`/`CapturedLocals`；`TypeInferenceVisitor.VisitMatchExpression` 逐 case 临时遮蔽同名 `LocalVar`/`NarrowedVarTypes`/`LocalVarTypes(=object)`，推断后完整恢复。

修复后构建与回归：

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 error；14 条既有测试项目分析器警告 |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~SpreadAndRestDestructuringTests"` | 11/11 通过（新增 1 项 R3 回归、R2 用例改为同名闭包） |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`（默认档） | 7894 通过 / 0 失败 / 3 跳过（49s，较 §15 的 7893 增加 1 项新回归） |
| 同上 `--filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74/74 通过 |

归档探针三模式复核（`artifacts/fixes/`）：

```text
r3high1_closure_capture:  99,60,60 / -1,60,60 / 99,60,60 / -1,60,60（-f/-il/-vm 各 4 行一致）
r3high2_result_type:      1,orig（三模式一致）
r3_shadow_matrix:         13 行三模式逐行一致：
99,60,60 / -1,60,60 / 99,70,70 / -1,70,70 / 6,60,60 / 10,60,60 / -1,60,60 /
1,orig / orig,orig / 7,orig / orig,orig / 3 / none
```

新增/更新 xUnit（`Old8Lang.Tests/Language/SpreadAndRestDestructuringTests.cs`）：

- 新增 `StructuralPattern_ShadowedCapturedSymbols_RestoreCaptureMetadata_ThreeModes`：形参/局部被闭包捕获且绑定同名（对象/列表）、守卫命中/失败、失败后回退读外层、match 后读取原值与闭包继续读写（`set(70)` 后 `x`/`get()` 均为 70）、嵌套 match 双层同名、string 外层被 int payload 遮蔽（列表/对象）、无返回注解动态结果。
- `StructuralPattern_ShadowedTypedParams_RestoresSlotAndTypeMetadata_ThreeModes` 的闭包形参由规避名 `q` 恢复为同名 `px`，移除规避注释；未放宽任何断言。

四级验证（`TestFiles/*/param_shadow.old8`，四目录同文件）：

| 级别 | 命令 | 结果 |
|---|---|---|
| 语法 | `-s TestFiles/SyntaxTests/param_shadow.old8` | exit 0，AST 打印完整（含新增 `closureLocalShadow`/`closureLocalRW`/`listStr`） |
| 解释 | `-f TestFiles/InterpreterTests/param_shadow.old8` | exit 0，输出下 18 行 |
| IL | `-il TestFiles/CompilerTests/param_shadow.old8` | exit 0，输出下 18 行 |
| VM | `-vm TestFiles/VirtualMachine/param_shadow.old8` | exit 0，输出下 18 行 |

三模式输出逐行一致：

```text
-1,50,50
500,500,50
2.5,7.5,7.5
0,7.5,7.5
a,orig
orig,orig
99,7
7,7
9,300
300,300
3,60,60
-1,60,60
99,60,60
-1,60,60
99,70,70
-1,70,70
1,orig
orig,orig
```

分类更正：`changes/Todo.md` 中「IL VisitLangId 捕获优先导致 NPE」「match 结果类型绑定注册前计算」两项原先记为无关既有缺陷/局限，现更正为 R3-High-1/R3-High-2 已修复并附验证入口；VM 纯变量/类型绑定不恢复、VM 类型守卫空栈等其余项仍保留 Todo。

## 17. 第四轮 R4-High-1 修复回归（2026-12-08）

修复范围：`CompilerVisitor` 分支绑定遮蔽补齐 `NarrowedVarTypes` 的独立保存/移除/恢复；`VisitLangId` 全部名称解析元数据审计后的关联路径（捕获映射推广、异步提升字段遮蔽、删除检查跳过）；`TypeInferenceVisitor` 分支结果类型遮蔽推广到变量/类型/元组绑定。

探针三模式结果（Release `Old8Lang.App.dll`）：

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `r4high1_repro.old8`（review 原样） | `hello,42` | `hello,42`（修复前 InvalidCast） | `hello,42` |
| `r4high1_narrowed_shadow.old8`（矩阵，9 行） | 9 行 | 同 `-f` | 同 `-f` |
| `r4high1_async_capture.old8` | `99,60,60` / `5,60,60` | 同 `-f`（修复前 NPE） | 同 `-f` |
| `r4high1_async_global.old8` | `5,100` / `100,100` 等 | 同 `-f`（修复前 NPE） | 同 `-f` |
| `r4high1_vb_capture.old8` | `70,5,5` | `70,5,5`（修复前 NPE） | `70,70,70`（既有 Todo） |
| `r4high1_vb_dyn.old8` | `hello,5` | `hello,5`（修复前 InvalidCast） | `hello,hello`（既有 Todo） |

定向 xUnit（`SpreadAndRestDestructuringTests`）：13/13 通过。新增：
- `StructuralPattern_NarrowedOuterSymbols_ShadowAndRestore_ThreeModes`：原样 `narrowedShadow(42, ["hello"])`/空列表回退、`is` 窄化后列表/对象同名 string/int payload、守卫命中/失败、match 后原窄化读取、嵌套 match、闭包捕获；
- `StructuralPattern_AsyncPromotedParams_ShadowedAndRestored_ThreeModes`：异步提升形参被同名结构模式遮蔽后，结果、事后读取与闭包捕获三模式一致；并覆盖异步函数内结构模式绑定与顶层全局同名（分支读绑定、事后读全局）。
- `MatchBinding_ShadowedTypedParams_VariableAndTypeArms_RestoreInInterpreterAndIl` 增加同名闭包捕获与 `aliasDyn` 动态 payload（VM 纯变量绑定不恢复仍按 Todo 排除）。

四级验证（`TestFiles/*/param_shadow.old8`，四目录同文件，29 行输出）：

| 级别 | 命令 | 结果 |
|---|---|---|
| 语法 | `-s TestFiles/SyntaxTests/param_shadow.old8` | exit 0 |
| 解释 | `-f TestFiles/InterpreterTests/param_shadow.old8` | exit 0，29 行 |
| IL | `-il TestFiles/CompilerTests/param_shadow.old8` | exit 0，29 行 |
| VM | `-vm TestFiles/VirtualMachine/param_shadow.old8` | exit 0，29 行 |

四份输出去掉解释器启动前缀后 MD5 完全相同（`8af3631825810a5ccc05c405b0993629`）。新增 11 行：

```text
hello,42
42,42
hello,42,42
9,42,42
42,42,42
hi,42
7,42
42,42
6,42
10,42
-1,42
```

回归档：

- 默认档 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`：7896 通过、0 失败、3 跳过（7899 总数）。
- Architecture：`--filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` 74/74 通过。

已知未扩大范围（均保留在 `changes/Todo.md`）：VM 纯变量/类型绑定遮蔽形参后不恢复原值、VM 类型守卫不匹配时求值栈为空、异步守卫内 `await` 的 IL 限制。

## 18. 控制代理最终整体测试与提交验收（2026-12-08）

第五轮agy终审后冻结源码与正式测试，输入指纹见本地 `artifacts/final-verification/frozen-input.sha256`；截至下列确认结束指纹无变化。Debug与Release构建成功，Release有14条分析器警告，不声称零警告。最后仅整理本节、任务状态和CHANGELOG（去除内部优化/已由其他change交付内容），未修改实现或正式测试。

| 最终命令/套件 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln --nologo -v minimal` | exit0 |
| 同上 `-c Release` | exit0，14 warning / 0 error |
| `bash run_syntax_tests.sh --no-build`（TestFiles目录） | 126/126，exit0 |
| `bash run_interpreter_tests.sh --no-build` | 318/318，exit0 |
| `bash run_compiler_tests.sh --no-build` | 285/285，exit0 |
| `bash run_vm_tests.sh --no-build` | 209/209，exit0 |
| `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build` | 7896通过 / 0失败 / 3跳过，共7899，exit0 |
| 同上 `--filter FullyQualifiedName~Old8Lang.Tests.Architecture` | 74/74，exit0 |
| 同上 `--settings Old8Lang.Tests/performance.runsettings` 首次 | 209通过 / 1失败，共210，exit1，保留失败 |
| 同上完整性能档固定确认批次 | 210通过 / 0失败 / 0跳过，exit0，未过滤/未放宽断言 |
| `dotnet run --no-build -c Release --project Old8Lang.Benchmarks -- --p2p3-report --warmup 3 --rounds 9 --out <本change>/artifacts/final-verification/p2p3` | 45场景，3预热/9轮，三后端+C#对照；HasFailures=false / FailedMetricCount=0，exit0 |

四套官方脚本按语法→解释→IL→VM顺序执行。完整实际参数、时间、退出码存 `artifacts/final-verification/status.json`；主批次状态为failed，原因是首次完整性能档失败，原记录不覆盖为passed。单独确认及诊断存 `diagnosis.json`。

首次失败为 `VMMemoryUsageTests.MemoryUsage_ObjectRelease_MemoryReclaimed`：全进程GC净内存断言peak21320、afterGC41696，见performance-full.log。预先固定诊断次数后执行：当前版本该项3个独立进程3/3通过；固定HEAD5449a337基线1次通过；当前版本完整性能档确认1次210/210通过。未循环直到绿，未修改测试、阈值或产品代码；首次失败根因仍未确认，记录于Todo，不能据重跑通过宣称该问题已修复。最新完整档通过满足本次执行门槛，但不构成性能测试稳定性保证。

所有原始日志、TRX、JSON、污染样本均保留在本地本change下；按仓库.gitignore不将性能原始产物入库。复跑脚本、探针源码、审核/修复报告及本测试报告随本次提交保留。test.md被已有性能报告忽略规则命中，本次按用户要求保留验收报告并显式纳入提交，不更改全局忽略规则。

性能结论沿用§9–§10：解释器直接范围快路径有目标场景收益，非目标5%耗时门槛受测量噪声影响无法严格证明；同步序列融合原型未达门槛，已回退。不能把45场景结果校验通过等同于全部优化门槛被证明。

审核累计5轮，12项问题全部关闭，终审见review.md §19。保留未解决的无关Todo（包括首次性能档波动），未顺手修改。用户已授权在最终测试通过后做一次本地提交，不推送。
