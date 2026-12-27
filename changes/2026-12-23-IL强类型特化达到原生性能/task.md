# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [验证](test.md)

当前进度：P0~P4 完成，P4 已合入本地 `master`（`aeaf559de`），远端未合。P5 的用例与文档已完成并进入 `6e1cd6925`，该提交的普通门禁已通过。**P5-01 仍未完成**：A1~A8、性能档和 `dev_check.py` 没有当前提交的结果，见 [P5 状态](#p5-状态)。

## 评审

- [x] 确认 [spec.md §4](spec.md#4-已确认的行为变化) 的 D1、D2、D3（2026-12-23 用户接受）
- [x] 确认验收标准 A1~A9（不下调）

## P0 语义护栏

- [x] P0-01 将语义探测脚本转成三模式 Conformance 用例
- [x] P0-02 加入 `EnableTypedLowering` 与全语料差分执行器
- [x] P0-03 修复 `r:bool <- a < b`（string）编译失败，锁定字符串排序规则
- [x] P0-04 修复 `c:string <- a + b` 遇 `null` 时结果错误
- [x] P0-05 增加固定预热的 IL 稳态测量，重录基线
- [x] P0-06 梳理断言错误行列号的现有用例，作为位置回归集

## P1 类型化降级与冷路径

- [x] P1-01 `StaticType` 与注解解析
- [x] P1-02 `Lowered` 单一入口。`TryEmitTypedExpressionAny` 只留给关闭特化时的形态与纯标量判定
- [ ] P1-03 `VariableSlotPlanner` 复用同一套推断（未做：P2 的返回类型改为试生成函数体得出，不需要另一套推断；顶层变量槽仍用规划器自己的规则，留待 P4-02 一并处理）
- [x] P1-04 `IlFast` 算术、比较、拼接及冷路径，整数溢出统一抛 `OVERFLOW_ERROR`
- [x] P1-05 `int * int` 总是原生乘法，静态类型为 `Int`（取代整型推测）
- [x] P1-06 按需发射 `Mark`（在降级时直接记录，未单独建 `EffectAnalyzer`）
- [x] P1-07 安静函数省去 `BeginFunctionScope`，验证错误原因链不变
- [x] P1-08 差分、位置回归、ArithmeticLoop 验收

## P2 函数直调

- [x] P2-01 `FunctionSignaturePlanner`：资格判定与返回类型不动点
- [x] P2-02 核心层与通用层发射，函数体只生成一次
- [x] P2-03 按需生成定位适配层，保持实参求值与校验顺序
- [x] P2-04 覆盖局部函数与静态方法
- [x] P2-05 递归、互递归、`return null`、无返回落空、函数名重新赋值用例
- [x] P2-06 `--perf`、`--disasm`、`build-dll` 回归
- [x] P2-07 差分、FunctionCall_8Args、冷编译验收（对照改用 `checked` 后为 1.03 倍）

## P3 类与对象

- [x] P3-01 `ClassLayoutPlanner`：字段资格、模块图类名唯一性
- [x] P3-02 字段原生存储，五条动态写入边界统一校验
- [x] P3-03 类槽与已知接收者的字段直接访问
- [x] P3-04 虚方法组与空接收者转发方法
- [x] P3-05 强类型构造，按需发射必填检查与初始化守卫
- [x] P3-06 `PropertyInitGuard` 对 IL 对象改用实例字段，处理 `CloneRecord`
- [x] P3-07 跨模块同名类、异签名覆盖、`null` 接收者、反射写入用例
- [x] P3-08 差分、ILVerify、三个对象场景验收

## P4 集合、顶层变量与闭包

- [x] P4-01 `List<object?>` 的 `Add`、索引、`Count`、`for-in` 快速路径
- [x] P4-02 顶层变量按类型读写，省去可证明的初始化检查
- [x] P4-03 顶层 lambda 直调
- [x] P4-04 `IlCallable` 0~4 参数入口
- [x] P4-05 差分、集合与闭包场景验收

## P5 收口

- [ ] P5-01 完整门禁与 11 个场景结果写入 `test.md`（P4 的结果已写入，可入库的结论见 [P5 状态](#p5-状态)；含 P5 改动的普通门禁已通过，其余待按[验收协议](acceptance.md)执行）
- [x] P5-02 更新 IL 分配预算，补六个核心场景的粗阈值用例
- [x] P5-03 更新 CHANGELOG、MODE_SUPPORT、PERFORMANCE_GUIDE
- [x] P5-04 关闭对应 Todo，评估 `double` 字段结构体存储是否立项（结论：暂不立项，见 [design.md §5.1](design.md#51-字段存储)）

## P5 状态

`test.md` 按 `.gitignore` 的性能报告规则不入库，这里保留验收所需的结论。

### 已验证：P4 合入点 `aeaf559de`

Release，macOS Arm64，.NET 10，2026-12-24。每一步运行前都核对了提交号，且工作区没有改动。

| 检查 | 结果 |
|---|---|
| 默认档门禁（`--gate pr`） | 8,616 / 8,616 |
| 性能档门禁（`--gate strict`） | 451 / 451 |
| Conformance 开关差分（A8） | 3,309 / 3,309，错误位置变化仍是 P1 的 2 处 |
| 持久化 DLL 与 `build-dll` 定向回归 | 10 / 10 |
| `tools/dev_check.py` | 通过，零警告，Architecture 77 / 77 |
| 冷编译（A7，与 P0 交替各 5 次） | P0 中位数 553.8 ms，P4 为 567.0 ms，慢 2.371%，达标 |

11 个场景，`--il-steady` 连续运行 3 次；A6 两项另与 P0 交替各 3 次，取中位数：

| 场景 | IL / 对照（三次） | IL 分配 (B) | 标准 |
|---|---|---:|---|
| ArithmeticLoop_50k | C# 的 1.04、1.11、1.24 倍 | 2,000 | A1 达标 |
| FunctionCall_8Args_30k | C# 的 1.01、1.02、1.01 倍 | 2,000 | A1 达标 |
| ObjectFieldAndMethod_20k | C# 的 0.60、0.56、0.51 倍 | 2,096 | A1 达标 |
| PolymorphicDispatch_10k | C# 的 1.53、1.53、1.55 倍 | 2,144 | A1 达标 |
| ObjectCreateAndField_10k | C# 的 1.18、1.15、1.18 倍 | 402,064 | A2 达标：每个对象 40 B，另有约 2 KB 固定开销 |
| CollectionList_10k | `CSharpDynamic` 的 1.08、1.07、1.14 倍 | 504,456 | A3 达标：分配为对照的 1.004 倍 |
| ClosureCall_8Captures_50k | C# 的 1.10、1.10、1.10 倍 | 3,560 | A4 达标 |
| ClosureCapturedDelegate_50k | C# 的 0.92、0.96、0.90 倍 | 2,000 | A4 达标 |
| ClosureCreateAndCall_10k | VM 的 0.44、0.44、0.47 倍 | 1,762,000 | A5 达标：176 B/次 |
| StringConcat_2k | 较 P0 −4.3% | 8,058,960 | A6 达标：P0 为 8,060,880 B |
| ExceptionTryCatch_10k | 较 P0 −1.8% | 4,862,624 | A6 达标：P0 为 6,064,568 B |

### P5 改动只做了定向验证

- 六个核心场景的分配预算用例 6 / 6 通过，集合分配用例 6 / 6 通过。
- 临时关闭特化后，三条 IL 集合用例全部失败，说明新预算能发现退回动态形态。
- 六个核心场景没有实际跑过失败的情形。按同一用例测得的动态分配推算，五个会超出预算；ArithmeticLoop 的动态形态只有 1,800 B，低于预算 16,000 B，**发现不了退回动态分派**，只能发现新增的逐次装箱。
- 2026-12-23 的 IL 集合分配异常值（List 5,625,680 B、ObjectAggregate 21,121,216 B）没有复现，**原因未查明**。现在稳定为 504,024 B 和 332,992 B，预算据此收紧，对应 Todo 已删除；若再次出现须重新登记。
- D1（动态写入报 `TYPE_ERROR`）只对原生存储的字段生效。用 12 个短脚本在三种模式下实测：初值为整数字面量的普通类正确，其余 10 种情形 IL 仍接受错误类型，解释器和 VM 全部报错。情形与依据见 [IL 字段写入校验](../../Docs/MODE_SUPPORT.md#il-字段写入校验)，已记入 [Todo](../Todo.md)，P5 不改产品。

### 含 P5 改动的提交 `6e1cd6925`（2026-12-26）

GitHub 运行 `51941683886`，Linux x64，Release，artifact 已独立核验。以下结果只属于该提交，之后的改动须重新取证。

| 检查 | 结果 |
|---|---|
| 默认档普通门禁（`--gate pr`） | 11,746 / 11,746 |
| P5 分配用例（`CollectionPerformanceSmokeTests`、`IlTypedAllocationSmokeTests`） | 6 / 6、6 / 6，含在上项 |
| 持久化 DLL 与 `build-dll` | 10 / 10，含在上项 |

**P5-01 尚缺**：A1~A7 的正式测量、A8 全量差分、性能档、`dev_check.py`，以及最终候选自己的默认档。
P4 的数据和 `5cce800ee` 上的 28 条定向结果是历史记录，不能代替。取证命令、判定规则与待裁定项见[验收协议](acceptance.md)；最终结论写回本节，因为 `test.md` 不入库。
