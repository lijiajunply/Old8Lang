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
