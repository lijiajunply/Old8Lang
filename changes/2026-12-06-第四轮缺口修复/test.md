# 第四轮缺口修复：测试报告

日期：2026-12-06。范围：`changes/Todo.md` 的「第二轮性能收尾后的候选」与
「第三轮性能与确定性验证发现的其他问题」两节全部条目。

## 1. 构建

```bash
dotnet build Old8Lang.sln --no-incremental
```

结果：0 Error，6 Warning（均为既有 `VSTHRD002`/`VSTHRD200`/`xUnit1031`
测试分析器告警；本轮新增的 `ChannelResourceManagerTests` 已用文件级
`#pragma warning disable VSTHRD002, xUnit1031` 标注其阻塞等待为测试手段）。
全量重建后再次运行 `dotnet build` 为 0 Warning / 0 Error。

## 2. 完整默认档

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build
```

结果：**7,635 通过 / 0 失败 / 3 跳过**，51 s。日志：`artifacts/default-suite.txt`。
§12 补审新增 6 项用例后的复跑为 **7,641 通过 / 0 失败 / 3 跳过**，46 s。

## 3. 架构边界

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build \
  --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

结果：**73/73 通过**。

## 4. 针对性 xUnit

| 用例 | 结果 |
|------|------|
| `Compiler.Threading.ListAddConcurrencyIlTests`（typed `list` / `object` 全局列表，10 轮 × 3 线程 × 200 次） | 2/2 通过 |
| `Concurrency.NativeCollectionWriteTests`（4×2000 并发 Add；Clear/Add、RemoveAt/Add 交叉；§12 新增 Insert/Pop、Remove/Add、AddList、字典四项） | 7/7 通过 |
| `Concurrency.ChannelResourceManagerTests`（Dispose 唤醒、阻塞发送、顺序/背压） | 4/4 通过 |
| `VirtualMachine.Concurrency.VMConcurrencyCyclicBarrierTests`（含改造后的两个固定等待用例） | 12/12 通过 |

## 5. `.old8` 回归

| 文件 | 模式 | 结果 |
|------|------|------|
| `TestFiles/CompilerTests/ListAddConcurrencyTest.old8`（3 线程 × 200 次 × 20 轮） | `-il` | 输出 `il list add concurrency ok` |
| `TestFiles/VirtualMachine/ListWriteConcurrencyTest.old8`（下标赋值 + Add 交错，10 轮，Count=401） | `-vm` | 输出 `vm list write concurrency ok` |
| `TestFiles/VirtualMachine/ChannelDisposeWakesReceiverTest.old8` | `-vm` | 输出 `channel dispose wakes receiver` |
| `TestFiles/VirtualMachine/ChannelBoundedOrderTest.old8`（有界 4，50 条保序） | `-vm` | 输出 `bounded channel order preserved` |

## 6. IL 并发 Add 修复与定位

修复前：`ListAddConcurrencyIlTests` typed `list` 10 轮中 6 轮丢写、`object` 3 轮丢写；
`.old8` 探针单轮只得到 533/578 等偏少计数，3×20000 次探针稳定少 8 条（Join 确实等待）。

根因：`list` 注解在 IL 映射为 `List<object>`，`results.Add(id)` 命中
`DotOperatorILHelper.TryEmitFastNativeCollectionHelper` 的
`("Add", 1) => IlFastCollectionHelper.ListAddAndReturn` 快路径，而该 helper
直接 `list.Add(item)` 未加锁；`InvokeDynamicObjectMethod1` 与
`EmitNativeListAdd`（`NativeCollectionWriteHelper.Add`）此前已有锁，未覆盖此路径。

修复：

- `IlFastCollectionHelper.ListAdd/ListAddAndReturn/ListPop/ListClear` 统一 `lock(list)`。
- `ListAddMethod.GenerateIlInternal` 的 `ListLangValue` 静态类型回退分支（如非流式
  LINQ 结果）改走 `NativeCollectionWriteHelper.AddLangValue`，按解释器/VM 约定持
  `GetSyncRoot()`。
- 修复后 2/2、20 轮 `.old8` 全绿（见 §4、§5）。

## 7. 语义复跑（项目符号：`-f` / `-il` / `-vm` 三模式）

源文件：`changes/2026-12-05-第三轮性能与确定性验证/artifacts/c2/recheck/semantics/`。
新日志：`artifacts/semantics/semantics.txt`。

| 文件 | 三模式输出（完全一致） |
|------|------------------------|
| `c2-writeback.old8` | 11 / 21 / 21 / 53 |
| `o8-c2-nested.old8` | 1110 |
| `o8-c2-this.old8` | 7 |
| `o8-c2-display.old8` | 53 / 1110 / 21 / 7 |

§12 的锁改动完成后再次三模式复跑，四份探针输出与上表完全一致。

## 8. 声明类型中间赋值（条目 105）

新探针 `artifacts/semantics/mismatch-void.old8`：
`func bad() -> void { x:int <- 1; x <- "bad"; PrintLine(x) }`。

- `-f`：`TYPE_ERROR`「变量 'x' 赋值类型不匹配」（3:5）。
- `-vm`：`VmException`「变量 'x' 类型不匹配: 期望 int」。
- `-il`：输出 `bad`（不校验中间赋值；已作为模式差异写入
  `Docs/MODE_SUPPORT.md` §15 与 `Docs/CHANGELOG.md`）。

C1 既有探针（`artifacts/semantics/typecheck.txt`）：

- `c1-mismatch2`：`-f` 在赋值处报错；`-vm` 在赋值处报 `VmException`；
  `-il` 不校验赋值，但在 `return x` 的返回值转换处报
  「函数 '<IL>' 返回值类型不匹配」。
- `c1-guard-ok`：三模式输出一致
  `4950 / 100 / 2 / no-error / 0 / 2 / 1 / 8`（顶层脚本不在声明类型校验范围内）。

## 9. 共享 Channel 锁栈归因与决策（条目 75）

工具：`changes/2026-12-05-第三轮性能与确定性验证/diagnostics`，
`channel-trace <outdir> <layer> 4 8 0`（EventPipe Contention + 采样 + 栈）、
`trace-stacks`。产物：`artifacts/channel-trace/`。

| 层 | 争用事件（8 s） | 主要叶子帧 | 未采样吞吐（8 s，4 worker，wait=0，零丢弃） |
|----|-----------------|------------|------------------------------------------|
| native | 165,486 | worker 内联 `TryRead` 92,938；`BoundedChannel.TryWrite` 68,296 | 37,712,677 |
| RM | 101,763 | `BoundedChannel.TryRead/TryWrite` 合计 98,155（96.3%）；`ResourceManager.Try*Channel` 叶子 3,563（3.5%） | 19,078,798 |
| VM | 18,127 | `BoundedChannel.TryRead/TryWrite` 合计 15,378（84.8%）；包装层叶子约 5%；`GlobalFunctionRegistry` 锁可忽略 | 12,800,000 |

结论：共享有界通道的竞争主要来自 BCL `BoundedChannel` 的单一内部锁，
原生基线同样存在；包装层按操作查找/时间戳造成的争用占比很小。
按句柄缓存或减少查找不会降低主锁竞争，且会破坏 Dispose 后 ID 失效语义，
因此**不做共享通道引擎优化**；扩展路径仍是分片，VM 分片收益不能透明迁移。
证据：`channel-{native,rm,vm}-w4-t0.nettrace`、`*-stacks.json`、
`channel-*/w4-t0.json`、`load-{native,rm}-w4-t0.txt`。原始 `.nettrace`/`.etlx`
抓包与既有 change 一样不入库（体积大且可由 diagnostics 复采），
`*-stacks.json`、`*.json` 与 `load-*.txt` 分析输出随提交。

## 10. Channel Dispose 与 AllowSynchronousContinuations（条目 109/110）

- Dispose：`DisposeChannel` 移除条目后 `Writer.TryComplete()`；阻塞接收者以
  `ChannelClosed` 返回，后续同 ID 操作抛 `ArgumentException`。RM 探针 3/3、
  `ChannelResourceManagerTests` 4/4、VM `.old8` 通过。
- 有界通道选项：`AllowSynchronousContinuations = false`。RM 持续负载 3/3
  （12.3M 次零丢弃）、VM 2/2（8M 次）、语义/顺序/背压/超时 3/3。
  D1 的 `ValueTaskSourceAsTask` 崩溃未能在当前提交树复现（日志来自中间版本），
  已在第三轮 `test.md` 记录；选项保持关闭以免复发。

## 11. 相关性能档

本次未运行完整 `performance.runsettings` 档；相关并发用例均为
`PerformanceSmoke`（随完整默认档执行，见 §2）或默认档无 Category 用例
（barrier 12/12，见 §4）。`CountDownLatch_MultipleWaiters` 的 B1 归因
与 10/10 复跑证据保留在第三轮 change。

## 12. 条目 98 的完整性补审（2026-12-06 追加）

初次修复只覆盖了有证据的 `SetIndex`、`Clear`、`RemoveAt` 与桥接快路径。补审把
「原生集合写入一律持接收者锁」的约定扩展到其余 VM 分支与 IL 桥接慢路径：

| 文件 | 补锁点 |
|------|--------|
| `ListInsertMethod` | VM 分支的 `Count` 夹取 + `Insert` |
| `ListRemoveMethod` | VM 分支的查找 + `RemoveAt` |
| `ListPopMethod` | VM 分支的空检查 + 读取 + `RemoveAt` |
| `ListAddListMethod` | VM 分支的 `AddRange`（未加锁时新用例复现 `ArgumentOutOfRangeException: Source array was not long enough`） |
| `DictAddMethod` / `DictRemoveMethod` / `DictClearMethod` / `DictUpdateMethod` | VM 分支的赋值 / 移除 / 清空 / 批量更新 |
| `IlNativeCollectionBridge.TryInvokeFastNative` | 原生字典的 `Clear`、`Remove/Delete`（此前只有列表快路径加锁） |
| `IlNativeCollectionBridge.TryInvoke` | 原生 `IList`/`IDictionary` 的慢路径整段持接收者锁 |

桥接慢路径必须整段加锁：`SyncBack` 对列表/字典是「清空 + 重写」，只锁写回阶段会让
并发调用的过期快照互相覆盖（丢更新）。数组接收者保持不加锁（定长元素写入，且慢路径
不重写数组结构）。`ArraySortVmSupport.Normalize` 对 `object?[]`/`List<object?>`/
`ILangList` 均返回副本，`SortToListDefault` 等排序不改原集合，因此排序方法无需加锁。

新增/扩展回归：

| 用例 | 结果 |
|------|------|
| `NativeCollectionWriteTests`（新增 Insert+Pop、Remove+Add、AddList、字典 Add/Remove/Update 四项） | 7/7 通过 |
| `IlNativeCollectionBridgeConcurrencyTests`（桥接字典 Add、桥接列表 Insert 各 4×250） | 2/2 通过 |
| `TestFiles/VirtualMachine/NativeCollectionMutateConcurrencyTest.old8`（5 轮，列表与字典各 6/8 线程） | 输出 `vm collection mutate concurrency ok`，连续 5 次复跑通过 |
| `ListAddConcurrencyIlTests`、`ChannelResourceManagerTests` | 随目标集 15/15 通过 |
| 既有 `.old8`：IL ListAdd、VM ListWrite、Channel Dispose、Channel 有界保序 | 4/4 通过 |

全量回归：默认档 **7,641 通过 / 0 失败 / 3 跳过**（46 s，较上轮多出的 6 项即上述
新增用例），Architecture **73/73**，`dotnet build` 0 Error / 6 个既有分析器 Warning。

未扩展的范围：解释器 `ListLangValue` 除 Add 外的分支与 `DictionaryLangValue` 写入仍
未持锁（B1 只覆盖 Add，本轮条目限定 VM 原生集合）；如后续出现共享解释器集合的
并发证据，再按同一约定评估。

## 13. 残留说明

- `CyclicBarrier` 两个用例改为有界轮询后未再单独做 100 次重复矩阵；
  默认档多轮执行均通过。
- IL 对已注解局部变量的中间赋值仍不校验，属既有后端口径差异，已写入
  `MODE_SUPPORT`/`CHANGELOG`，未纳入本轮修复。
- `changes/Todo.md` 第 61 项（默认档 await 条件分支偶发空字符串）属于更早
  小节，不在本目标范围内，保持未勾选。
