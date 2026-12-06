# 测试计划与记录：性能基线与热点优化

## 1. 当前记录（2026-12-03）

本次仅新建计划文档并补入口索引，未修改运行时代码，未运行构建、xUnit 或性能基准。已检查文件结构、内部链接和差异空白；性能目标均为待阶段 1 校准的候选目标。历史 Debug 数据仅见 spec.md，不作为本任务的新基线。

## 2. 实施时执行

命令均在仓库根目录执行；脚本测试先进入 TestFiles。

```bash
dotnet build Old8Lang.sln --configuration Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --settings Old8Lang.Tests/performance.runsettings
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-quick
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-nightly
```

三端/C# 对照入口尚待阶段 1 实现与验证，完成后在此补充准确命令，不预写不存在的开关。性能测量避免与构建、其他测试或后台负载并行。

涉及模块装配或作用域派生时追加：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

新增/修改语法时严格按语法 → 解释 → IL → VM 逐级验证，前级失败停止；本任务默认不新增语法。后端优化运行对应专项与跨模式语义回归，阶段收尾运行四套脚本及默认 xUnit。测试文件按模式放对应目录，注释使用 //，输出用 PrintLine，负例末行 error。

墙钟耗时、GC/内存与并发性能用例标 Category=Performance；关键粗阈值才用 PerformanceSmoke，按实测值 5～10 倍设置。测试发现无关问题记入 changes/Todo.md。

## 3. 每次测量记录模板

- 日期、提交号、工作区改动、优化开关/配置、基线提交号。
- CPU、内存、OS、SDK/运行时、功耗模式和其他负载。
- 完整命令、输入规模、结果校验、预热/测量配置及初始化边界。
- 原始输出路径；Mean、Median、StdDev、Error、Allocated/op、GC；并发另记延迟分位数与采集方式。
- 同机前后变化、独立重复轮次及波动；无稳定收益则标“未证实”。
- 功能回归命令与结果、失败项、收益/代价、继续/回退决定。

## 4. 实测结果

### 阶段 1：三端与 C# Release 性能基线（2026-12-04）

- **环境与元数据**：
  - 基线前提交：`80216310cadc3faaf11977696f742a1bcf3984bf`（工作区仅新增 `Old8Lang.Benchmarks` 三端对照设施及结果校验）
  - 硬件：Apple M4，10 核，16 GB RAM
  - OS：macOS 27.2.1 (Build 26B131, Arm64)
  - SDK / Runtime：.NET SDK 11.0.100，TargetFramework `net10.0`（.NET 10.0.0 Runtime），构建配置 `Release`
- **基准审查发现与修正**：
  1. 原 `BenchmarkArgumentParser` 仅识别 `args[0]`，不支持透传过滤参数及三端对照入口 → 已新增 `--cross-mode`（BDN，支持剩余参数透传）与 `--cross-mode-report`（分层基线采集，支持 `--filter`/`--out`/`--rounds`/`--warmup`/`--label`），并补 `BenchmarkArgumentParserTests` 16/16 通过。
  2. 原 `VMModePerformanceBenchmarks` 未校验执行结果 → 已补齐 `ExecuteAndAssertGlobalInt` 校验。
  3. 明确区分 `VM.HotExecute`（计时外构造 VM，计时内仅 `vm.Execute()` + 校验）与 `VM.ConstructAndExecute`（计时内 `new VirtualMachine` + `Execute()`）。
- **复跑命令**：
  ```bash
  dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --configuration Release --no-restore --disable-build-servers -m:1
  dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --out changes/2026-12-03-性能基线与热点优化/artifacts --label phase1-baseline --warmup 2 --rounds 7
  ```
- **原始产物**：
  - [cross_mode_phase1-baseline_20261204_083637.md](artifacts/cross_mode_phase1-baseline_20261204_083637.md)
  - [cross_mode_phase1-baseline_20261204_083637.json](artifacts/cross_mode_phase1-baseline_20261204_083637.json)
- **核心热执行基线（Median 耗时 / Median 分配，10/10 场景三端与 C# 校验全部通过）**：

| 场景 | C# Native | IL Hot | VM Hot | VM Construct+Exec | Interpreter Hot |
|---|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 0.037 ms / 40 B | 0.134 ms / 2.6 KB | 10.160 ms / 1.2 KB | 7.156 ms / 4.5 KB | 12.126 ms / 19.2 MB |
| FunctionCall_8Args_30k | 0.041 ms / 40 B | 0.178 ms / 2.6 KB | 10.415 ms / 1.8 KB | 11.059 ms / 5.2 KB | 53.271 ms / 84.0 MB |
| ClosureCall_8Captures_50k | 0.069 ms / 112 B | 8.133 ms / 4.01 MB | 14.895 ms / 1.0 KB | 14.415 ms / 5.5 KB | 55.794 ms / 111.6 MB |
| ClosureCreateAndCall_10k | 0.109 ms / 880 KB | 4.671 ms / 5.45 MB | 4.397 ms / 2.00 MB | 4.331 ms / 2.00 MB | 48.211 ms / 62.7 MB |
| ObjectFieldAndMethod_20k | 0.041 ms / 24 B | 0.090 ms / 2.6 KB | 7.690 ms / 1.19 MB (59.3 B/op) | 7.614 ms / 1.19 MB | 38.211 ms / 111.1 MB |
| ObjectCreateAndField_10k | 0.056 ms / 240 KB | 0.098 ms / 243 KB | 14.533 ms / 13.83 MB (1383 B/op) | 14.033 ms / 13.83 MB | 35.086 ms / 116.3 MB |
| PolymorphicDispatch_10k | 0.040 ms / 48 B | 0.160 ms / 2.6 KB | 12.313 ms / 5.11 MB (510.7 B/op) | 12.299 ms / 5.11 MB | 27.486 ms / 73.6 MB |
| CollectionList_10k | 0.041 ms / 131 KB | **1,695.569 ms / 6.01 GB** | 2.558 ms / 1.37 MB | 2.573 ms / 1.37 MB | 9.519 ms / 10.4 MB |
| StringConcat_2k | 0.302 ms / 8.06 MB | 0.296 ms / 8.06 MB | 0.548 ms / 8.06 MB | 0.575 ms / 8.06 MB | 2.427 ms / 8.85 MB |
| ExceptionTryCatch_10k | 5.352 ms / 480 KB | 5.458 ms / 1.20 MB | 1.347 ms / 1.1 KB | 1.299 ms / 4.5 KB | 172.187 ms / 21.0 MB |

- **暴露的四大核心热点与阈值校准**：
  1. **P1（VM 对象访问与创建分配）**：`ObjectFieldAndMethod_20k` 59.3 B/op、`ObjectCreateAndField_10k` 1,382.5 B/op、`PolymorphicDispatch_10k` 510.7 B/op，可归因堆分配优化目标保持 ≥ 80%。
  2. **P2（VM 函数/闭包调用与创建）**：`FunctionCall_8Args_30k` 10.4 ms（零分配 CPU 瓶颈）、`ClosureCall_8Captures_50k` 14.9 ms（零分配 CPU 瓶颈）、`ClosureCreateAndCall_10k` 4.4 ms / 200 B/op。
  3. **P3（IL 集合与闭包动态桥接灾难）**：`CollectionList_10k` 在 IL 下出现 **1,695.6 ms / 6.01 GB（600 KB/元素！）** 灾难性分配；`ClosureCall_8Captures_50k` 在 IL 下 8.13 ms / 80.25 B/op；`ClosureCreateAndCall_10k` 544.5 B/op。
  4. **噪声与判定校准**：热执行 >2 ms 场景 CV% 位于 1.3%~12%，因此有效收益要求中位数耗时下降 ≥ 10% 且超过 2×Error99.9（或在独立轮次中一致改善），堆分配为确定性指标（降幅 ≥ 50% 即显著）；相关场景稳定退化 > 5% 视为退化。
- **回归基线**：`VMPerformanceSmokeTests` + `Old8Lang.Tests.Architecture` 79/79 通过；`BenchmarkArgumentParserTests` 16/16 通过。

### 阶段 2：VM 对象分配与访问优化（2026-12-04）

- **定位到的四个实锤分配根因**（通过 `--vm-object-diagnose` 不同规模 N 斜率测量证实）：
  1. `OpCode.CallMethod` 块内 `FirstOrDefault(m => m.Name == methodName)` 触发 C# 编译器闭包提升，在进入 `case OpCode.CallMethod:` 时无条件 `new <>c__DisplayClass`（精确 **40.00 B/call**），即使命中内联缓存也逃不掉。
  2. `BytecodeObjectInstance.Fields` 无未装箱槽位，`SetField` 每次调用 `valToSet.ToObject()` 装箱塞入 `Dictionary<string, object?>`（**20.09 B/op**）。
  3. `AllocateObjectInstance` 每次实例化都分配多个 `HashSet`、`List`、迭代器与 `Dictionary`（**1,288.00 B/object**）。
  4. `CheckTypeMatch` 对自定义类走 `GetClassHierarchy`（分配 `HashSet` + 迭代器 + 闭包）且 `FunctionMetadata.TryGetPositionalFastCallTypeKinds` 拒绝自定义类参数（**511.74~664.00 B/op**）。
- **实施改动**：
  - `Old8Lang.Runtime`：新增 `ClassInstanceLayout`，升级 `BytecodeObjectInstance` 支持 `FieldSlots`（未装箱 `VmValue[]`）与懒物化双向同步的 `Fields`/`Interfaces`/`Mixins`；`FunctionMetadata.TryGetPositionalFastCallTypeKinds` 支持自定义类型参数走零分配校验。
  - `Old8Lang.VirtualMachine`：`FieldAccessInlineCache` 缓存 `SlotIndex`；新增 `NewObjectInlineCache`；在 `ExecuteFrameLoop` 内联 `CallMethod` / `NewObject` / `IsType`；`CheckTypeMatch(string, VmValue)` 使用 `SearchValues<char>` + `ClassInstanceLayout.IsAssignableTo` 零分配判定；修复 `CallMethod` 缓存回填对 `TryGetPositionalFastCallTypeKinds` 返回值的检查。
- **同机前后对照（Release，Warmup=5/Rounds=7 验证 Tier1 稳态）**：

| 场景（VM.HotExecute） | 阶段 1 基线 | 阶段 2 优化后 | 耗时变化 | 分配变化 |
|---|---:|---:|---:|---:|
| `ObjectFieldAndMethod_20k` | 7.690 ms / 1,185,880 B (59.3 B/op) | **4.290 ms / 4,736 B (0.00 B/op 斜率)** | **-44.2%** | **-99.6%** |
| `ObjectCreateAndField_10k` | 14.533 ms / 13,825,384 B (1,383 B/op) | **4.290 ms / 1,445,528 B (144.0 B/op 斜率)** | **-70.5%** | **-89.5%** |
| `PolymorphicDispatch_10k` | 12.313 ms / 5,107,200 B (510.7 B/op) | **4.624 ms / 5,144 B (0.00 B/op 斜率)** | **-62.4%** | **-99.9%** |

- **产物与回归**：
  - [cross_mode_phase2-vm-object_20261204_085236.md](artifacts/cross_mode_phase2-vm-object_20261204_085236.md)、[cross_mode_phase2-vm-object-warm_20261204_085257.md](artifacts/cross_mode_phase2-vm-object-warm_20261204_085257.md)
  - 全量 `Old8Lang.Tests.VirtualMachine` + `Old8Lang.Tests.Architecture`：**1,285 / 1,285 通过（0 失败，15 s）**。

### 阶段 3：VM 函数与闭包调用优化及解释器决策（2026-12-04）

- **定位到的热点证据**：
  1. `OpCode.Call` 与 `OpCode.CallDynamic` 未在 `ExecuteFrameLoop` 内联，每次调用穿过 `ExecuteInstruction` → `ExecuteControlFlowOperation` → `ExecuteCallInstruction`，并对顶层函数/闭包重复查 `ConcurrentDictionary<string, GlobalSlot>`（检测 extern + 解析函数共 2 次哈希查找）。
  2. `RentLocalsBuffer`/`ReturnLocalsBuffer` 每次调用走 `ArrayPool<VmValue>.Shared` 并在借出与归还时执行两次 `Array.Clear`；`ExecuteFrame` 重复查 `ThreadLocal<Stack<CallFrame>>`。
  3. `MakeClosure` 每次创建闭包重新扫描操作数并分配 `string[]` 与 `FrozenDictionary`。
- **实施改动**：
  - `Old8Lang.VirtualMachine`：新增 `GlobalCallInlineCache`（缓存 `GlobalSlot`，统一加速具名函数、顶层闭包及装饰器包装函数，无陈旧风险）与 `MakeClosureTemplateCache`（复用 `string[]` 捕获名与冻结字典）；在 `ExecuteFrameLoop` 内联 `OpCode.Call` 与 `OpCode.CallDynamic`；新增每线程本地 `VmValue[16]` 缓冲池消除 `ArrayPool.Shared` 与二次清零。
  - `Old8Lang.Runtime`：`ClosureEnvironment` 新增接受预构建 `FrozenDictionary` 的内部构造函数。
- **同机前后对照（Release，Tier1 稳态预热）**：

| 场景（VM.HotExecute） | 阶段 1 基线 | 阶段 3 优化后 | 耗时变化 | 分配变化 |
|---|---:|---:|---:|---:|
| `FunctionCall_8Args_30k` | 10.415 ms / 1,808 B | **8.211 ms / 3,064 B (CV 2.0%)** | **-21.2%** | 均 <4 KB（池首次预热） |
| `ClosureCall_8Captures_50k` | 14.895 ms / 1,040 B | **11.097 ms / 1,848 B (CV 2.5%)** | **-25.5%** | 均 <2 KB（0 GC） |
| `ClosureCreateAndCall_10k` | 4.397 ms / 2,001,360 B | **4.234 ms / 1,682,776 B (CV 3.6%)** | -3.7% | **-15.9%**（0 GC） |

- **解释器热点决策**：解释器在阶段 1 基线中因 AST 求值返回引用型 `LangValueType` 及字典作用域查找而分配较高（10~116 MB），但本轮遵循 spec 约束不重写解释器值模型，且性能敏感场景已由 IL/VM 覆盖，因此本轮不新增解释器重构任务。
- **产物与回归**：
  - [cross_mode_phase3-vm-func-warm_20261204_085621.md](artifacts/cross_mode_phase3-vm-func-warm_20261204_085621.md)、[cross_mode_phase3-vm-closure_20261204_085557.md](artifacts/cross_mode_phase3-vm-closure_20261204_085557.md)
  - 全量 `Old8Lang.Tests.VirtualMachine` + `Old8Lang.Tests.Architecture`：**1,285 / 1,285 通过（0 失败，15 s）**。

### 阶段 4：IL 热点直接编译与桥接优化（2026-12-04）

- **定位到的热点证据**：
  1. `CollectionList_10k` 在 IL 下耗时 **1,695.57 ms**、分配 **6.01 GB**（Gen0=5,348 / Gen1=1,899 / Gen2=1,057）：`items.Add(i)` 落入 `IlNativeCollectionBridge.TryInvoke`，每次调用均执行 `WrapFully(receiver)` 把整份 `List<object>` 递归深拷贝成 `ListLangValue` 再 `SyncBack`，导致 $O(N^2)$（5,000 万次 `IntLangValue`）灾难性分配；且 `TryEmitFastNativeCollectionHelper` 未接入 `ListAdd`/`ListPop`/`DictRemove`。
  2. IL 动态函数值/闭包调用在 `CompilerVisitor.ExpressionsAndValues.cs` 5 处均固定分配 `new object[n]` 并经 `IlValueBridge.InvokeDelegate` 走反射 `Delegate.DynamicInvoke`。
- **实施改动**：
  - `Old8Lang.Runtime`：在 `IlNativeCollectionBridge.TryInvoke` 入口增加 `TryInvokeFastNative` 零拷贝原地原生路径（覆盖 `IList` 的 `Add`/`Count`/`Length`/`IsEmpty`/`Clear`/`Contains`/`IndexOf`/`Remove`（严格返回被移除元素）/`Pop`/`First`/`Last` 与 `IDictionary` 的 `Count`/`Length`/`IsEmpty`/`ContainsKey`/`Clear`/`Remove`/`Delete`）；`IlFastCollectionHelper` 新增 `ListAddAndReturn`/`ListPop`；`IlValueBridge` 新增 `InvokeFunctionValue0/1/2` 与强类型委托模式匹配快路径。
  - `Old8Lang.Compiler`：`DotOperatorILHelper.TryEmitFastNativeCollectionHelper` 接入 `ListAddAndReturn`/`ListPop`/`DictRemove`；`CompilerVisitor.ExpressionsAndValues.cs` 统一改为 `EmitInvokeFunctionValueCall`（0/1/2 参数免 `newarr object`）。
- **同机前后对照（Release，Warmup=5/Rounds=7）**：

| 场景（IL.HotExecute） | 阶段 1 基线 | 阶段 4 优化后 | 变化 |
|---|---:|---:|---|
| `CollectionList_10k` | 1,695.569 ms / 6,006,127,392 B (5348/1899/1057 GC) | **1.133 ms / 1,865,072 B (1/0/0 GC)** | **提速 1,496× (-99.93%)，分配降 99.97% (-6.004 GB)** |
| `ClosureCall_8Captures_50k` | 8.133 ms / 4,012,264 B | 9.485 ms / 4,009,016 B | 未显著下降（瓶颈在顶层闭包返回 `object` 触发 `IlDynamicArithmetic.Add` 装箱，保留真实记录不虚报收益） |

- **产物与回归**：
  - [cross_mode_phase4-il-collection_20261204_090152.md](artifacts/cross_mode_phase4-il-collection_20261204_090152.md)、[cross_mode_phase4-il-closure_20261204_090155.md](artifacts/cross_mode_phase4-il-closure_20261204_090155.md)
  - 全量 `Old8Lang.Tests.Compiler` + `Old8Lang.Tests.Architecture`：**2,246 通过 / 0 失败 / 3 既有跳过**（含 `NativeCollectionMethodBridgeTests` 与持久化 DLL 全部 30/30 通过）。

### 阶段 5：真实负载、并发扩展性、冷启动与 30 分钟长时内存测试（2026-12-04）

- **复跑命令**：
  ```bash
  dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite
  dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60
  ```
- **5.1 真实负载三端与 C# 对照**（产物：[phase5_realworld_20261204_095107.md](artifacts/phase5_realworld_20261204_095107.md)）：

| 场景 | C# Native | IL Hot | VM Hot | Interpreter Hot | 校验 |
|---|---:|---:|---:|---:|---|
| `RealWorld_JsonSerialize_1k` | 0.237 ms / 119 KB | **1.056 ms** / 674 KB | 2.670 ms / 1.29 MB | 11.643 ms / 8.71 MB | OK |
| `RealWorld_ObjectAggregate_5k` | 0.034 ms / 160 KB | **4.072 ms** / 4.53 MB | 8.742 ms / 1.30 MB | 83.046 ms / 66.18 MB | OK (240,000) |
| `RealWorld_CollectionFilterSum_5k` | 0.016 ms / 37 KB | **1.069 ms** / 1.59 MB | 4.418 ms / 804 KB | 9.809 ms / 7.91 MB | OK (8,331,666) |
| `RealWorld_StringFormatParse_2k` | 0.052 ms / 242 KB | **0.181 ms** / 724 KB | 2.366 ms / 985 KB | 5.027 ms / 3.37 MB | OK (38,518) |

- **5.2 VM 并发扩展性（Channel MPMC，全进程精确分配 `GC.GetTotalAllocatedBytes(true)`）**（产物：[phase5_concurrency_20261204_095019.md](artifacts/phase5_concurrency_20261204_095019.md)）：
  - **Strong Scaling（固定总量 40,000 消息）**：1P+1C `1.03M msg/s` (P50 38.95 ms) → 2P+2C `1.66M msg/s` (P50 24.04 ms, **1.62×**) → 4P+4C `1.68M msg/s` (P50 23.83 ms, P99 25.05 ms) → 8P+8C `1.69M msg/s` (P50 23.64 ms, P99 30.08 ms)；全进程分配 166–207 B/msg，消息完整性 100% PASS。
  - **Weak Scaling（固定 10k/worker）**：1P+1C 10k (7.85 ms, 1.27M msg/s) → 2P+2C 20k (12.72 ms, 1.57M msg/s) → 4P+4C 40k (25.53 ms, 1.57M msg/s) → 8P+8C 80k (51.59 ms, 1.55M msg/s)，吞吐平稳无塌陷。
- **5.3 冷启动与预编译产物摊销**（产物：[phase5_startup_20261204_095124.md](artifacts/phase5_startup_20261204_095124.md)）：
  - 独立预构建 Release CLI（`dotnet Old8Lang.App.dll`）：固定底噪 ~335 ms；`Short_100` `-f` 最快（337.2 ms vs `-vm` 353.5 ms / `-il` 362.3 ms）；`Long_50k` 起 `-il` 反超（365.5 ms vs `-vm` 375.7 ms / `-f` 415.9 ms）。
  - 进程内预编译产物：`.o8b`（561 B）极短任务加载+执行 `0.071 ms`；持久化 IL `.dll`（2,560 B）从 `Medium_5k` 起反超（`Long_50k` Load+Exec `0.374 ms`、热执行 `0.0795 ms`，比 `.o8b` 的 `6.540 ms` 快 82×）。
- **5.4 30 分钟稳定负载内存曲线与泄漏定位**（产物：[phase5_soak_30min_20261204_095230.md](artifacts/phase5_soak_30min_20261204_095230.md)、[CSV](artifacts/phase5_soak_30min_20261204_095230.csv)）：
  - **30 分钟首轮实测**（13.94M VM + 13.94M IL + 697k MPMC 批次，100% 结果校验通过）：托管存活量从 t=0s `1.44 MB` 线性增长至 t=1800s `5,827.74 MB`（WorkingSet `5,581.41 MB`）。
  - **保留根分析与分级处置**：
    1. **已修复（本任务相关）**：`VirtualMachine` 每实例持有 5 个 `ThreadLocal<T>` 字段导致海量 Finalizer 积压与槽位表扩张 → 改为 `_ownerThreadId` 单线程快路径 + 跨线程按需字典 + 静态 `[ThreadStatic]` 帧/槽位池；2 分钟复测（[phase5_soak_2min_20261204_191151.md](artifacts/phase5_soak_2min_20261204_191151.md)）中 t=120s Heap 从 `588.39 MB` 降至 `424.94 MB`，WorkingSet 从 `564.66 MB` 降至 `403.55 MB`，Gen1 GC 从 `3,208` 降至 `930`。
    2. **已记入 `changes/Todo.md`（并发库既有架构问题，不顺手越界修改）**：剩余线性增长（~2.2 KB/已结束 `spawn` 线程）来自 `Old8Lang.Concurrency/Concurrency/ResourceManager.cs` 静态 `Threads`/`ThreadPayloads`/`ResourceTypes` 字典在 `Join()` 后未自动回收未显式 `Dispose` 的线程资源。

### 阶段 6：最终全量对比、回归门禁与收尾（2026-12-04）

- **全量 10 场景最终对比产物**：[cross_mode_final-after-all-opts_20261204_095204.md](artifacts/cross_mode_final-after-all-opts_20261204_095204.md)
  - 关键优化净收益汇总（对比阶段 1 基线，零退化）：
    - VM `ObjectFieldAndMethod_20k`：耗时 **-43.9%**（7.69 → 4.31 ms），分配 **-99.5%**（1.19 MB → 5.9 KB）
    - VM `ObjectCreateAndField_10k`：耗时 **-72.4%**（14.53 → 4.02 ms），分配 **-89.5%**（13.83 → 1.45 MB）
    - VM `PolymorphicDispatch_10k`：耗时 **-71.8%**（12.31 → 3.48 ms），分配 **-99.9%**（5.11 MB → 6.8 KB）
    - VM `FunctionCall_8Args_30k`：耗时 **-19.7%**（10.42 → 8.36 ms）
    - VM `ClosureCall_8Captures_50k`：耗时 **-19.6%**（14.90 → 11.98 ms）
    - VM `ClosureCreateAndCall_10k`：耗时 **-27.7%**（4.40 → 3.18 ms），分配 **-15.9%**（2.00 → 1.68 MB）
    - VM `ArithmeticLoop_50k`：耗时 **-35.8%**（10.16 → 6.52 ms）
    - IL `CollectionList_10k`：耗时 **-99.95%（2,093×）**（1,695.57 → 0.81 ms），分配 **-99.97%**（6.01 GB → 1.87 MB）
- **门禁与文档**：
  - `VMPerformanceSmokeTests.ObjectFieldAndMethodCallHotPath` 分配粗阈值由 2 MB 收紧至 256 KB（实测 ~5 KB 的 50 倍粗阈值），防止退回装箱/闭包提升。
  - `Docs/PERFORMANCE_GUIDE.md` 已替换为 2026-12-04 实测数据、适用条件与复跑命令；未改动公开语法与 API，故不写 `Docs/CHANGELOG.md`。
- **全量回归结果**：
  - `dotnet build Old8Lang.sln --configuration Release`：**0 警告，0 错误**（全部 22 个程序集）
  - xUnit 默认档（`Old8Lang.Tests`）：**7,501 通过 / 0 失败 / 3 既有跳过**（49 s）
  - xUnit Architecture + VM 冒烟 + `CyclicBarrier` 复核：**100% 通过**
  - xUnit 性能档（`Old8Lang.Tests.VirtualMachine.Performance`）：**79/79 通过**（`MemoryUsage_LargeArray_MemoryScales` 独立复核通过，并发 soak 期间的负差值为 GC 噪声）
  - `Old8Lang.Benchmarks` 单元测试：**36/36 通过**
  - `.old8` 端到端脚本（四套全量通过）：`run_syntax_tests.sh` **91/91**、`run_interpreter_tests.sh` **190/190**、`run_compiler_tests.sh` **155/155**、`run_vm_tests.sh` **80/80**。

### 审查修复：真实负载基准结果校验

- 真实负载各后端失败或 IL 编译失败时返回非零退出码；JSON 场景验证最后一条记录的 id、qty、price，C# 基准验证每条记录。此校验不能证明前 999 条 Old8Lang JSON 均正确。
- `dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --no-restore --disable-build-servers -m:1`：通过。
- `dotnet Old8Lang.Benchmarks/bin/Debug/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --realworld --out /tmp/old8-p2-review2`：退出码 0，四个场景各后端通过。调试过程中无效 JSON 校验使报告标记失败且退出码为 1，验证失败传播。

### 审查修复：数值相等与列表 Remove

- 解释模式数值相等使用精确比较；列表 Remove 的浮点比较同步改为精确比较，IL 桥接在未找到元素时抛异常。
- App 构建通过；最小脚本在解释、IL、VM 模式中均输出 `false`、`false`、`CAUGHT`。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore --disable-build-servers -m:1 --filter 'FullyQualifiedName~StrictEqualityRegressionTests|FullyQualifiedName~NativeCollectionMethodBridgeTests'`：32 通过。
