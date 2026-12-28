# 规则驱动重放试点：设计与证据边界

> 2026-12-28 主线说明：下文保留 12 月 25 日方案阶段的授权与状态。后续重放用例已随 `d501caa06` 进入主线，见[试点证据测试](../../tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/DirectedReplayPilotEvidenceTests.cs)。后续开发在 `master` 进行。

状态：仅方案，待二审；本文没有代码实现或本轮测试通过结论。

## 1. 参考对象与现有入口

只读规划时主仓库为干净的 `master@aeaf559de8f1374c9b591067de0d692247ea95bb`。组合冻结参考 tree 为 `334a33ed0eefbf435e7e75336fbe659036c5db26`；参考工作树 `prep-combined-final-20261225-1126` 的 HEAD 为 `4d1161c49`、提交 tree 为 `ed13f6bfe84f796c7a00eb89baa63566e12bbfc4`，不能以工作树 HEAD 替代指定冻结对象。相关候选内容按 Git tree 读取。

CMD-024 独立冻结参考 tree 为 `06f1be0b3a5d60d8d68ee5ac04e42f5a7e735a03`。交接说明其冻结复审通过；其树内 `changes/2026-12-23-语言契约测试体系/test.md` §6.14 仍注明“仅定向覆盖，未正式验收”。两者均不是已合并 master 或当前统一验收完成的证明。

下表路径相对仓库根。候选新增能力必须在未来实际新 master 中重新确认；不为本试点单独移植尚未合入的基础设施。

| 能力 | 文件或入口 | 已合并与候选差异/限制 |
|---|---|---|
| 四模式适配器 | `tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceRunner.cs` 的 `CreateDefaultAdapters()` | 已有 Interpreter、Il、Vm、VmRoundTrip |
| 契约入口 | 候选 `Infrastructure/Contract.cs`，`Contract.Ok/Error` → `ConformanceHarness.Verify` | 当前文档基线尚无此入口；候选默认四模式，负例要求码、行号、阶段 |
| 定向交互 | `Combinatorial/HighRiskInteractionConformanceTests.cs` | 已有闭包写回、循环捕获和 try/finally 交互 |
| 固定种子性质 | `Combinatorial/Properties/PropertyBasedConformanceTests.cs` | 已有独立预期、确定性生成、缩小证据 |
| 随机程序 | 候选 `Combinatorial/Random/ProgramModel.cs`、`ProgramGenerator.cs`、`ProgramEvaluator.cs`、`ProgramShrinker.cs`、`RandomDifferential.cs`、`RandomDifferentialTests.cs` | 独立求值器已有整数与有限闭包动作；真实随机运行标 Nightly，不属于默认档 |
| 证据 | `Infrastructure/EvidenceRecorder.cs` | 可记录 CaseId、模式、阶段、断言、目录版本与耗时；试点元数据单独关联 |

RandomDifferential 的 hazard/模式归类不能替代精确失败指纹门禁。正式验收继续使用 Contract 和现有 known-defects 规则，不借随机入口宽泛放行。

思想参考：[Beyond Code Generation / BG-100](https://arxiv.org/abs/2612.34655)，提交于 2026-12-21。仅借鉴“规则前提→定向历史→确定性重放”的方法；不移植游戏框架，不把论文的覆盖提升作为本试点承诺。

## 2. 首轮五条序列

每行是一条有界序列，不拆成额外种子或变体。输入、动作、oracle 固定；P0先锁定源码、精确行号和规则版本。任何语义不明确项停止在P0，不从后端结果反推。

| 序列 | 固定输入与动作 | 独立预期/负例/判据 | 现有证据与待证明增量 |
|---|---|---|---|
| `REPLAY-024-01` | 构造字段值为7的合法对象并成功读取；依次调用 `GetClassInfo(5)`、`GetField(5,"x")`，每次独立捕获并计数；finally后再次读取合法对象字段 | 两次均为 `INVALID_OPERATION_ERROR`，失败计数2，恢复读取仍为7；精确输出含错误码、计数、finally和after标记。不用仅“捕获到了”断言。宿主原因保留仍由现有Backends断言证明 | `Language/Adjudicated/AdjudicatedResourceTests.cs` 的 INFO/FIELD；独立CMD-024树另有 REPEAT/KINDS/TASK/CALLBACK 和 `Backends/VirtualMachine/Exceptions/VmNativeErrorBoundaryTests.cs`。仅当“不同非法调用→finally→合法宿主调用恢复”未被新master直接覆盖时算增量 |
| `REPLAY-105-01` | 真实宿主对象返回未完成的 `Task<int>`；脚本打印called，显式完成为7后await；随后返回已失败的真实任务，先打印fault-called再await捕获，执行finally和after | 输出顺序固定为called、7、fault-called、固定失败类型/码/消息、finally、after。夹具失败为 `HttpRequestException("pilot-fault")`，按CMD-105已确认规则预期类型保留、`RUNTIME_ERROR`、固定消息。首次调用不能隐式等待；失败在await处传播 | `Language/Adjudicated/AdjudicatedAsyncAndCallbackTests.cs` 的 HostCases RESULT/VOID/FAULT/TIMEOUT/CANCEL/SCOPE 依赖回环网络，部分用延时。增量候选为无网络、显式完成的成功后失败恢复历史；不声称覆盖本轮未测的void、取消或超时 |
| `REPLAY-036-01` | 固定函数内以实参0执行整数除零，函数内错误行前保留一行注释；第一次调用捕获并打印错误码和来源行，随后在另一调用点再次调用而不捕获 | 两次错误均指向函数内除法所在源码行L，预期 `ZERO_DIVISION_ERROR`、Execute阶段；捕获部分stdout精确，最终未捕获诊断码/行号精确。L由固定源码计算并锁定，不只比较VM和roundtrip是否相等 | `Backends/VirtualMachine/BytecodeSerialization/InstructionPositionRoundTripTests.cs` 已覆盖多类函数体和旧无位置格式；`Api/ApiCliContractTests.cs` 的 `API-CLI-002-C2` 有CLI往返。增量候选为四模式同一序列中的“捕获→换调用点再次未捕获”；旧格式位置未知仍合法 |
| `REPLAY-CLOSURE-01` | 同一外层函数内建立整数绑定x=1和两个读写闭包；直接重绑定x=10，读闭包读10；写闭包加2，读闭包读12；返回这些闭包，外层结束后写闭包再加3并读取 | 精确值序列10、12、15，两个闭包共享同一绑定而非创建时值快照；oracle用绑定身份状态表，不执行Old8Lang AST。本轮的负向检测为任一步错误值/丢失绑定均失败，不额外扩到del、const或异步组合 | `Language/Functions/ClosureWriteBackConformanceTests.cs` 已有双返回、三层、全局/字段、遮蔽、const负例；`Combinatorial/HighRiskInteractionConformanceTests.cs` 和 Random 的Accumulate也覆盖部分。只有返回前重绑定与返回后共享写回的完整历史未被直接断言时算增量 |
| `REPLAY-025-01` | x设为2147483646，合法加1得2147483647；尝试x+1并在独立try中捕获，finally记标记；随后读取x并执行安全减1 | 精确数学oracle检查Int32范围：合法结果2147483647；负例 `OVERFLOW_ERROR`；x仍为2147483647，最后2147483646，finally和after均执行。不扩展到幂/Sum或混合double；已知失败保留正确预期 | `Language/Adjudicated/AdjudicatedOperatorTests.cs` 的 ADD/CATCH/KEEP 等，`Language/TypedLowering/IlIntegerOverflowTests.cs` 及 Random/ProgramEvaluator。增量候选为合法边界→溢出捕获→原绑定读取→安全后续运算 |

CMD-024的包装行为、CMD-049的位置问题、CMD-036的字节码位置分别归因。新master尚有缺陷时，不整条序列笼统归给CMD-024。首轮5条上限内若不足3类真实且通过的增量义务，报告收益不足，不自动加例。

## 3. Oracle与真实路径

规则来源按 [AGENTS索引](../../AGENTS.md#文档索引与按需阅读) 定位：语言契约裁定表 `changes/2026-12-23-语言契约测试体系/design.md` §6 的CMD-024/025/036/105；[MODE_SUPPORT](../../Docs/MODE_SUPPORT.md#已登记缺陷)；闭包函数部分及Grammar相关作用域规则；API签名以 [API_REFERENCE](../../Docs/API_REFERENCE.md) 为准。P0记录实际新master中的准确锚点和blob版本，冲突交还用户裁定。

数值oracle使用精确整数及Int32范围；闭包oracle使用独立绑定状态表；Task使用夹具声明的状态转换；位置oracle使用源码坐标。预期不能调用生产解释器、编译器、VM或由其生成快照。

Task夹具只存在测试程序集，返回真实C# Task/Task<T>，经过现有原生对象/方法反射边界。完成由脚本显式调用触发，不使用网络、Sleep、随机线程调度或进程默认注册。超时只防死锁，不是成功判据。若只能用语言任务、假后端、其他互操作边界或生产修改实现，停止，不偷换覆盖对象。

## 4. 最小候选文件范围

未来开发预算上限为新增不超过6个C#文件、修改不超过2个现有C#文件；不是当前写入授权。

- `tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/`：5条公开静态Cases、执行/重放自检、有限序列和独立oracle。
- `tests/Old8Lang.Tests.Conformance/Infrastructure/`：仅需时新增离线Task夹具与单用例配置；从BackendAdapters提取IsolatedHostFactory。候选BackendAdapters已有886行，必须净减，不能继续增大；新文件不超过600行。
- 所有宿主创建点（语法预检、执行、IL校验）使用一致的显式配置；不设置进程默认目录或全局可变开关。若注入必须改生产代码立即停止。
- 数值子集可复用现有Random模型和缩小能力，不把它扩成通用异步oracle。非数值序列仅做保持前提的动作删除，最多16次候选；缩小证据与原始失败同时保留。
- 仅在新master实测需要时修改精确已知缺陷或场景补充证据登记；不新增豁免，不手工削减coverage-gaps，不改全局门禁工具。

五份方案文档是本次唯一落盘内容；其余均等待二审及开发授权。
