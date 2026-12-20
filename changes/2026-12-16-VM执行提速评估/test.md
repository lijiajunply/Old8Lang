# VM 执行基线与诊断实验

2026-12-16，提交 `e215f99f8acac2f681e2e5f83be8f754086cf121`，基准采样时工作区干净。macOS 27.2.1 Arm64，10 核，SDK 11.0.100，运行时 .NET 10.0.0，Release。全部时间单位为 ms，分配单位为 B。这里记录的 10 倍目标均为预算，尚无候选实现。

## 核心场景

[测量入口](../../Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeBaselineRunner.cs#L331) 复用字节码，每轮创建新 VM，热执行计时含执行、读取结果与校验，构造另列。编译使用已解析 AST。每个独立进程预热 10 轮、测量 15 轮，先取各进程中位数，再取三个中位数的中位数。三次均正常退出，11 个场景结果校验通过。IL 列仅用于判断相同算法的耗时量级。

| 场景 | VM 三次热执行 | VM 中位 | 10 倍目标 | VM 热分配 | VM 构造并执行 | IL 热执行 | 字节码编译 |
|---|---|---:|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 7.3957 / 7.2976 / 7.2636 | 7.2976 | 0.72976 | 632 | 7.5213 | 0.1023 | 0.0230 |
| FunctionCall_8Args_30k | 9.9297 / 10.1776 / 9.7752 | 9.9297 | 0.99297 | 1,120 | 9.7603 | 0.1417 | 0.0422 |
| ClosureCall_8Captures_50k | 15.9877 / 15.7887 / 16.1425 | 15.9877 | 1.59877 | 1,568 | 15.7242 | 4.1926 | 0.0377 |
| ClosureCapturedDelegate_50k | 19.9906 / 19.2925 / 19.6401 | 19.6401 | 1.96401 | 880 | 19.3669 | 0.4441 | 0.0176 |
| ClosureCreateAndCall_10k | 3.9674 / 4.2365 / 4.1681 | 4.1681 | 0.41681 | 1,600,864 | 4.3848 | 0.1832 | 0.0127 |
| ObjectFieldAndMethod_20k | 4.7702 / 4.8177 / 4.7890 | 4.7890 | 0.47890 | 6,112 | 4.7806 | 0.0747 | 0.0084 |
| ObjectCreateAndField_10k | 4.3848 / 4.4469 / 4.3456 | 4.3848 | 0.43848 | 967,368 | 4.3720 | 0.1244 | 0.0110 |
| PolymorphicDispatch_10k | 15.5581 / 15.6442 / 15.6240 | 15.6240 | 1.56240 | 8,466,224 | 15.5118 | 0.0740 | 0.0177 |
| CollectionList_10k | 2.6138 / 2.6598 / 2.6288 | 2.6288 | 0.26288 | 404,744 | 2.7595 | 0.2118 | 0.0083 |
| StringConcat_2k | 0.7470 / 0.7682 / 0.7495 | 0.7495 | 0.07495 | 8,056,512 | 0.7735 | 0.3203 | 0.0052 |
| ExceptionTryCatch_10k | 1.6107 / 1.5428 / 1.8298 | 1.6107 | 0.16107 | 632 | 1.7919 | 5.5563 | 0.0106 |

构造并执行与热执行独立采样，两列不能直接相减估算构造成本。算术首进程热执行变异系数 58.7%，跨进程中位数较接近。建议候选实现额外用长预热和独立进程交替复核。历史性能指南采用不同版本，本次全部目标按当前提交计算。

## 组合负载

[组合基准](../../Old8Lang.Benchmarks/Benchmarks/CrossMode/Phase5WorkloadRunner.cs#L428) 在计时内创建 VM，各进程预热 3 轮、测量 5 轮。初测与核心套件结尾短暂重叠，为避免干扰，以下只使用随后独立串行复跑的三个进程。四项均通过，包括计时外的千条 JSON 语义校验。

| 场景 | VM 三次中位数 | 中位 | 分配 |
|---|---|---:|---:|
| JSON 序列化 1k | 3.030 / 2.977 / 3.020 | 3.020 | 1,212,208 |
| 对象聚合 5k | 11.312 / 11.664 / 11.438 | 11.438 | 625,664 |
| 集合过滤求和 5k | 3.052 / 1.399 / 1.377 | 1.399 | 215,184 |
| 字符串格式化 2k | 2.516 / 1.986 / 2.088 | 2.088 | 650,448 |

对象聚合单进程内标准差达到 8.5–10.6 ms，集合过滤跨进程波动明显。以上用于寻找热点，待增加采样后再定验收线。未测用户生产脚本、进程冷启动和长期存活量。

## 成对诊断

临时 C# 驱动读取 [CrossModeScenarioCatalog](../../Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs) 的源码，每个变体只做下列替换。编译一次，计时外每轮新建 VM，交替正序与逆序运行六个样本。每进程预热 50 轮、测量 21 轮，三个进程取中位数。使用 Stopwatch.GetTimestamp，测量当前线程分配，所有结果与原场景期望相同。计时工具和预热与上表不同，只在各行内部比较。

| 原场景与唯一修改 | 原版 → 变体 | 耗时比 | 原版 → 变体分配 |
|---|---:|---:|---:|
| ArithmeticLoop 把 sum:int 和 i:int 改为无注解局部变量 | 7.5691 → 0.9752 | 7.76× | 568 → 568 |
| FunctionCall 把 fold8 调用原地展开为同序加法表达式 | 9.9087 → 5.4917 | 1.80× | 1,120 → 672 |
| PolymorphicDispatch 仅把 Shape.score 改名为 unused，保留子类与调用点 | 14.7306 → 4.0805 | 3.61× | 8,466,224 → 6,320 |

变体改变了源代码契约，不能计入优化成果，也不能把三行倍率相乘。算术正常循环从 14 条指令变成 6 条，原有两组注解状态查询、条件跳转、断言和存储，变体出现 LoadLocalAddStore 和 IncLocal。多态原调用点的 InlineCache 为空，变体为 MethodCallInlineCache。另用仓库的对象诊断按 1k 与 10k 次求分配斜率，有无包装函数都是 847.74 B/次，单态空方法为 0 B/次。

## 复跑与功能基线

```bash
dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-restore --disable-build-servers -m:1 -v:q
bench=Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll
out=$(mktemp -d)
for run in 1 2 3; do
  dotnet "$bench" --cross-mode-report --warmup 10 --rounds 15 --out "$out" --label "core$run"
done
for run in 1 2 3; do
  dotnet "$bench" --phase5-suite --realworld --out "$out/rw$run"
done
dotnet "$bench" --vm-object-diagnose
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter 'FullyQualifiedName~Old8Lang.Tests.VirtualMachine.' -v:q
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-restore --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter 'FullyQualifiedName~DiscardAndDeleteTests|FullyQualifiedName~OverloadResolutionTests|FullyQualifiedName~InstanceMethodOverloadIntegrationTests' -v:q
```

构建通过，0 警告、0 错误。Backends 的 VM 命名空间筛选 647/647，Conformance 指定类 74/74，均零跳过。两项目使用的 VM DLL 与基准 DLL 的 SHA-1 相同。未运行七项目全量门禁、Nightly 和长期压力测试。本次结果只描述原版。

## 候选优化实现与复测（2026-12-20）

本轮在 `changes/2026-12-16-VM执行提速评估/` 的方案范围内完成三阶段实现；工作区基于 `ea8c6938`（未提交）。所有 10 倍对照均按原脚本、同机（macOS Arm64、10 核、.NET 10.0.0、Release）复测；原始冻结基线仍为上文 `e215f99f` 的数据，本轮另外记录开工前在 HEAD 上测得的基线，避免把历史差异混入收益。

### 1. 实现摘要

- **阶段 1：带注解检查的整数写回融合**（`Old8Lang.VirtualMachine/VM/VirtualMachine.IntegerWriteBackFusion.cs`、`VirtualMachine.Core.cs`）
  - 仅在原始指令不变的前提下，通过 `Instruction.VmFusionHint` 缓存 `AddLocals/SubLocals/MulLocals/AddLocalConst/SubLocalConst + LoadAnnotationCleared + JumpIfTrue + AssertType + StoreLocal` 的结构分析结果。
  - 正常路径以宽整数计算并确认落回 Int32，跳过 4 条守卫/写回指令；溢出、共享 UpValue 捕获单元、动态值、外部跳入、异常边界、`_toolingEnabled` 均回落原指令序列。显式 `del`/重新声明通过原 `AssertType` 与 `LoadAnnotationCleared` 语义处理。
- **阶段 2：唯一覆盖方法缓存**（`InlineCaches.cs`、`VirtualMachine.Instructions.Main.cs`、`VirtualMachine.Instructions.Exception.cs`）
  - 保留完整解析，只有公开、固定位置参数、无默认值、无泛型、同步、无装饰器/闭包环境且不存在真实重载的调用点才回填；同签名覆盖沿继承链折叠，排除 Mixin、接口、联合、跨文件继承、定义模块不一致和参数类型不匹配。
  - 缓存条目校验宿主 `_globalsOwnerId`、接收者类、声明类、模块常驻对象；模块重载/卸载后旧条目失效。
- **阶段 3：热点函数专用执行与受保护内联**（`Old8Lang.VirtualMachine/VM/Jit/CompiledFunctionCompiler.cs`、`VirtualMachine.CompiledRuntime.cs`、`VirtualMachine.CompiledCalls.cs`）
  - 在 `Old8Lang.VirtualMachine` 内使用 `Reflection.Emit` 生成专用委托，不依赖 `Old8Lang.Compiler`；按 `FunctionMetadata` 缓存，键校验指令列表引用、指令数量与指令数组快照，字节码往返后重建，运行态变量一律从当前帧/闭包环境/全局槽位取得。
  - 支持整数/布尔/基础算术、全局槽位按 VM owner 校验的读写缓存、非并发快路径与并发标志刷新、字段读写内联缓存、公开方法位置参数调用的零分配参数传递、直接小函数/方法守卫内联、单捕获闭包创建内联，以及当前帧返回类型/参数类型校验。
  - 对固定全局 `MakeFunction` 目标的 `CallDynamic` 增加运行时函数对象守卫内联；被调值被重新绑定或非目标函数时走原 `CallDynamic`。内联函数中的全局读取共享调用方循环的全局槽位缓存（按变量名），但仍每次读取当前槽位值并检查并发模式。
  - 反射访问检查、属性初始化守卫（`begin`/`end`/异常展开回收）、闭包环境在字节码往返后（`CapturedVariables` 不序列化）以及“可能被 `MakeClosure` 目标”的结构判定均已处理；无法证明安全的函数不进入编译路径，接受访问校验的特殊函数走原 VM 帧路径。
  - 工具开启（调试器/分析器）、共享并发全局、异常表、异步/生成器、装饰器、`defer`、不支持的指令、生成/执行失败均保持原 VM 行为，并缓存“不可编译”结果避免反复尝试。

### 2. 新增回归与差分测试

`tests/Old8Lang.Tests.Backends/VirtualMachine/Optimization/VMCompiledHotPathTests.cs`（12 项，均通过）：

- 编译整数循环、溢出后 `TypeError`、`del` 后重绑定与重新声明注解恢复校验；
- 闭包写回捕获局部变量、单捕获创建、直接调用与内联方法；
- 唯一覆盖/多态接收者、同名异参重载、命名实参、私有方法访问回落；
- 同一共享字节码在多次 VM 实例/不同 host 全局状态下的缓存隔离与 `ExecuteFunction` 复用；
- 全局变量重绑定后 `CallDynamic` 守卫内联回落；
- 分析器开启时走逐指令路径、异常路径原 VM 语义；
- 字节码序列化往返后的结果一致性与访问检查/初始化守卫/闭包捕获恢复。

既有全量门禁额外覆盖模块重载、访问权限、属性初始化守卫、跨模式语义与 7 项目回归。

### 3. 核心场景复测（3 个独立进程，各预热 10 轮、测量 15 轮）

复测命令：

```bash
bench=Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll
for run in 1 2 3; do
  dotnet "$bench" --cross-mode-report --warmup 10 --rounds 15 --out "$out/$run" --label "core$run"
done
```

下表 VM 热执行为三个独立进程中位数的中位数；历史基线为上文冻结值，HEAD 基线为开工前在 `ea8c6938` 上同配置测量的值。目标列为历史基线的 10%。

| 场景 | 历史基线 | HEAD 基线 | VM 三次中位 | 10 倍目标(历史) | 相对历史 | 相对 HEAD | 热分配 B | 构造并执行 | 编译字节码 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 7.2976 | 4.2532 | 0.1204 | 0.7298 | 60.61× | 35.33× | 1,224 | 0.1334 | 0.0263 |
| FunctionCall_8Args_30k | 9.9297 | 9.9298 | 0.5397 | 0.9930 | 18.40× | 18.40× | 1,288 | 0.5487 | 0.0466 |
| ClosureCall_8Captures_50k | 15.9877 | 14.7190 | 1.3012 | 1.5988 | 12.29× | 11.31× | 2,200 | 1.3073 | 0.0384 |
| ClosureCapturedDelegate_50k | 19.6401 | 22.2137 | 1.7750 | 1.9640 | 11.06× | 12.51× | 1,600 | 1.7879 | 0.0184 |
| ClosureCreateAndCall_10k | 4.1681 | 5.0035 | 0.3381 | 0.4168 | 12.33× | 14.80× | 1,601,544 | 0.3467 | 0.0134 |
| ObjectFieldAndMethod_20k | 4.7890 | 4.5016 | 0.2829 | 0.4789 | 16.93× | 15.91× | 6,144 | 0.2903 | 0.0095 |
| ObjectCreateAndField_10k | 4.3848 | 5.5220 | 0.4308 | 0.4385 | 10.18× | 12.82× | 966,688 | 0.4398 | 0.0127 |
| PolymorphicDispatch_10k | 15.6240 | 16.5026 | 0.5753 | 1.5624 | 27.16× | 28.69× | 247,248 | 0.5829 | 0.0209 |
| CollectionList_10k | 2.6288 | 1.6433 | 0.1477 | 0.2629 | 17.80× | 11.13× | 405,312 | 0.1580 | 0.0091 |
| StringConcat_2k | 0.7495 | 0.7252 | 0.4950 | 0.0750 | 1.51× | 1.47× | 8,057,104 | 0.5069 | 0.0059 |
| ExceptionTryCatch_10k | 1.6107 | 1.1725 | 0.9259 | 0.1611 | 1.74× | 1.27× | 1,264 | 0.9347 | 0.0122 |

**结论：** 11 个核心场景中 9 个达到历史 10 倍目标（同时达到 HEAD 10 倍目标），包含题目明确要求的算术循环（60.6×）、八参调用（18.4×）、捕获委托（11.1×）和多态分派（27.2×）。`StringConcat_2k` 与 `ExceptionTryCatch_10k` 未达到 10 倍，原因如下（未改语义或统计口径）：

- `StringConcat_2k` 每次运行固定分配约 8.06 MB（不可变字符串连接的真实分配，历史/HEAD 基线一致），耗时 0.4950 ms 已接近 C# 同算法 0.32 ms 与 GC 分配成本；仅靠指令分派优化无法把该分配压力降到 0.075 ms，10 倍时间目标在本语义下不可达。
- `ExceptionTryCatch_10k` 含异常表与 `Throw`，按设计不进入专用编译路径，仍走原 VM 逐指令/异常处理；异常构造、栈回溯与展开成本占主导，0.926 ms 相对基线已有 1.74× 改善，但 0.161 ms 目标与异常语义实现绑定。

### 4. 组合负载（3 个独立进程，各预热 3 轮、测量 5 轮）

| 场景 | 历史基线 | 本轮 VM 中位 | 变化 | 热分配 B |
|---|---:|---:|---:|---:|
| RealWorld_JsonSerialize_1k | 3.020 | 2.612 | 1.16× | 2,164,384 |
| RealWorld_ObjectAggregate_5k | 11.438 | 1.470 | 7.78× | 625,600 |
| RealWorld_CollectionFilterSum_5k | 1.399 | 0.229 | 6.11× | 215,800 |
| RealWorld_StringFormatParse_2k | 2.088 | 1.804 | 1.16× | 651,112 |

JSON 场景当前 HEAD 的分配口径为 2.16 MB（历史表为 1.21 MB）；该场景未命中本轮新增内联/方法缓存热点，时间仍改善 14%，分配差异不作为本轮收益宣传。所有场景结果值校验通过。

### 5. 冷启动、首次执行、持续执行与存活量

#### 5.1 独立 CLI 冷启动与持久化产物

```bash
dotnet "$bench" --phase5-suite --startup --out "$out/startup"
```

| Scale | CLI `-f` ms | CLI `-il` ms | CLI `-vm` ms | 输出校验 |
|---|---:|---:|---:|---|
| Short_100 | 258.48 | 286.71 | 287.77 | OK (4950) |
| Medium_5k | 273.38 | 282.89 | 286.87 | OK (12497500) |
| Long_50k | 395.78 | 283.24 | 285.75 | OK (1249975000) |

进程启动约 0.28 s 由 .NET/宿主/模块装配决定；同批 `.o8b` 预编译字节码加载+首次执行（每次新字节码对象，触发专用代码生成）5 次中位为 Short 6.808 ms / Medium 6.689 ms / Long 6.792 ms（文件 477 B），说明单进程冷启动下首次编译成本约 6–7 ms，不能把热执行 0.12–1.3 ms 直接当作单次冷运行时间。

#### 5.2 首次执行 vs 复用执行与保留量

独立临时驱动的测量口径：每个场景重新解析/编译字节码，先测 `FirstExecute`（首次生成/缓存填充），再在同一字节码上新建 VM 测 `SecondExecute`（复用专用委托缓存）；保留量为强制 GC 后的托管堆，20 次重复新建 VM 执行后再测。单位 ms / B。

| 场景 | 首次执行 C | 复用执行 H | 首次分配 | 复用分配 | 保留量(首次后) | 保留量(20 次复用后) |
|---|---:|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 6.6409 | 0.1144 | 20,688 | 1,032 | 1,348,504 | 1,476,632 |
| FunctionCall_8Args_30k | 15.6999 | 0.6570 | 47,824 | 1,136 | 1,468,616 | 1,357,736 |
| ClosureCall_8Captures_50k | 17.5120 | 2.5583 | 79,792 | 2,072 | 1,617,424 | 1,418,472 |
| ClosureCapturedDelegate_50k | 15.0201 | 2.9752 | 31,544 | 1,472 | 1,449,008 | 1,349,392 |
| ClosureCreateAndCall_10k | 9.9744 | 0.5535 | 1,635,144 | 1,601,416 | 1,592,952 | 1,370,976 |
| ObjectFieldAndMethod_20k | 12.3335 | 0.4338 | 28,840 | 6,016 | 1,430,368 | 1,371,008 |
| ObjectCreateAndField_10k | 19.3025 | 0.8916 | 995,200 | 966,688 | 1,412,536 | 1,388,816 |
| PolymorphicDispatch_10k | 18.8571 | 1.0542 | 289,488 | 247,120 | 1,525,632 | 1,430,336 |
| CollectionList_10k | 12.8685 | 0.1610 | 429,160 | 405,184 | 1,433,488 | 1,365,496 |
| StringConcat_2k | 8.7137 | 0.5040 | 8,076,840 | 8,057,000 | 1,361,784 | 1,351,576 |
| ExceptionTryCatch_10k | 2.9533 | 2.8863 | 3,680 | 1,136 | 1,350,608 | 1,480,808 |

- 首次执行包含 `DynamicMethod` 生成、委托创建与首次 JIT，约 2–20 ms/场景；复用后热执行回到上表 0.12–1.8 ms（`ExceptionTryCatch` 不走编译，保持原 VM）。粗略的摊销平衡点（以历史基线 B 计算，需总运行次数 N 满足 `(C-H)/(B-H) ≲ N`）为：Arithmetic ≈1 次、FunctionCall ≈1.6 次、ClosureCall ≈1.1 次、ClosureCaptured ≈1 次、ClosureCreate ≈2.5 次、ObjectField ≈2.7 次、ObjectCreate ≈4.8 次、Polymorphic ≈1.2 次、Collection ≈5.1 次；若要求“含首次编译的平均单次耗时也 ≤ B/10”，所需复用次数更高（主场景约 11–122 次，接近目标线的 ObjectCreate/Collection 更高）。这解释了为什么本轮 10 倍结论限定在基准的复用热执行口径，并要求单独披露单次冷运行成本。
- 强制 GC 后保留量在首次执行与 20 次新建 VM 复用之间无随轮次增长趋势（约 ±0.1–0.2 MB 为 GC/运行时波动）；`VmCompiledCache`/`VmMayHaveClosureEnvironment`/内联缓存均挂在共享字节码元数据或指令上，不持有任何单 VM 的全局值；字节码序列化不写出运行期缓存，加载后按需重建。

### 6. 测试与门禁结果

- **默认档（7 项目）**：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
  - 结果：通过，exit 0；runId `20261219T173137Z-1dced3d4`；共 7,507 项（通过 7,505，跳过 2，失败 0）：
    - Parser 1370/1370、Conformance 1279/1279、Runtime 409/409、Backends 2803/2803（跳过 2）、Libraries 170/170、LanguageServer 920/920、Integration 554/554。
  - 其中新增 `VMCompiledHotPathTests` 12/12 通过（含静态访存权限、初始化守卫、闭包往返、共享字节码多 VM 隔离、`CallDynamic` 重绑定守卫与 `del` 注解恢复）。
- **性能档（strict）**：`python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict`
  - 结果：exit 1；共 223 项，通过 222，失败 1：`Old8Lang.Tests.Compiler.Modules.Extern.PythonProcessExitTests.PythonExternCli_ExitsAfterExecution`。
  - 唯一失败与本轮 VM 改动无关，是本机 `/usr/bin/python3` 为 3.9.6、Python.NET 不支持该 ABI 的既有环境问题（直接运行 `Old8Lang.App.dll -f tests/TestFiles/Backends/Interpreter/test_python_simple.old8` 报 `Python ABI v3.9.6 is not supported`；已记录在 `changes/Todo.md`，未跳过/放宽该用例）。其余 222 项全部通过（Parser 4/4、Conformance 9/9、Runtime 34/34、Backends 164/165、Libraries 5/5、LanguageServer 4/4、Integration 2/2）。
- **默认档首次回归中曾出现的 1 项既有偶发**：`Integration.CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero` 在第一次全量运行中因 GC/动态程序集弱引用回收时机失败，单跑及随后两次全量默认档均通过；不涉及 VM 语义。
- **VM Nightly**：`dotnet run --project Old8Lang.Benchmarks -c Release -- --vm-report-nightly`
  - 命令退出码 1；BenchmarkDotNet 完成 16 个可执行基准中的 15 个有效测量，生成报告到 `Reports/VM_Nightly_Performance_Report_20261220_014524.{md,json}`（`Reports/` 为基准输出目录，文件被 `.gitignore` 忽略）。
  - 唯一失败场景：`VMXN_Concurrency_Semaphore_Contention`，BenchmarkDotNet 标记 NA。日志显示 `Old8Lang.Error.InvalidOperationError: 调用全局函数 SemaphoreCreate 时发生错误: SemaphoreCreate 函数需要至少 2 个参数，但只提供了 1 个`，原因是 `Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMNightlyPerformanceBenchmarks.cs` 中的基准脚本仍调用旧签名 `SemaphoreCreate(4)`，与当前 `SemaphoreCreate(maxCount, initialCount)` API 不一致（既有基准维护问题，与本次 VM 实现无关；未顺手修改，已记录 `changes/Todo.md`）。
  - 其余有效 Nightly 结果（Mean）：`VMXN_LargeFile_CompileAndExecute_10k` 1.69883 ms、`_50k` 17.51685 ms、`_100k` 34.27213 ms、`ModuleStyle_ImportLike` 31.14052 ms、`Edge_DeepRecursion` 24.41 us、`Edge_HighArgCount` 11.37516 ms、`Edge_HighThrowRate` 8.91185 ms、`Edge_LargeClosureCapture` 18.79407 ms、`Channel_MPMC_2/4/8Workers` 37.177/109.914/239.940 ms、`MutexAtomicCounter_2/4/8Workers` 213.971/443.538/940.465 ms、`SpawnJoin_Throughput` 632.496 ms；未出现其他失败场景。
