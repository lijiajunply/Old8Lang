# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [验证](test.md)

当前进度：P0~P4 完成，P4 已合入本地 `master`（`aeaf559de`），远端未合。P5 的用例与文档已完成并进入 `6e1cd6925`；**P5-01 已完成**，正式候选 `ea06bca57` 的 A1~A7 与 A9 通过、A8 结构性未决项经维护者书面接受，见 [P5 状态](#p5-状态)。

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
- [x] P1-03 顶层槽与降级共用字面量和算术类型规则，混合数值比较推断为 bool，浮点取余保留动态槽。函数返回类型仍从试生成函数体得出。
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

- [x] P5-01 完整门禁与 11 个场景结果写入 `test.md`（候选 `ea06bca57` 正式验收完成；A8 未决项经维护者书面接受，见 [P5 状态](#p5-状态)）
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
| ObjectCreateAndField_10k | C# 的 1.18、1.15、1.18 倍 | 402,064 | P4 历史接受固定开销；按后续严格 40 B 裁定，此值不达标 |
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
- D1（动态写入报 `TYPE_ERROR`）只对原生存储的字段生效。用 12 个短脚本在三种模式下实测：初值为整数字面量的普通类正确，其余 10 种情形 IL 仍接受错误类型，解释器和 VM 全部报错。情形与依据见 [IL 字段写入校验](../../Docs/MODE_SUPPORT.md#il-字段写入校验)，已记入 [Todo](../../changes/Todo.md)，P5 不改产品。

### 含 P5 改动的提交 `6e1cd6925`（2026-12-26）

GitHub 运行 `51941683886`，Linux x64，Release，artifact 已独立核验。以下结果只属于该提交，之后的改动须重新取证。

| 检查 | 结果 |
|---|---|
| 默认档普通门禁（`--gate pr`） | 11,746 / 11,746 |
| P5 分配用例（`CollectionPerformanceSmokeTests`、`IlTypedAllocationSmokeTests`） | 6 / 6、6 / 6，含在上项 |
| 持久化 DLL 与 `build-dll` | 10 / 10，含在上项 |

### 正式候选 `ea06bca57`（2026-12-28，P5-01 完成）

- 候选 `ea06bca579c039f46c1321814284ee1b1f7920ff`（tree `7b42c544081ac4795a2bd7a662fb6662f454ba02`）；同机 SDK 11.0.100、原样 P0 `e635ab28a`、.NET 10；维护者 2026-12-28 书面授权（仓库外 `il-p5-pr-20261228-1842/formal.json`，SHA-256 `c399a53938b71420be9121cf5a93de0d3175cc1bb6c49a0e25d450356dba3200`）。
- `verify`：`overall=NEEDS_DECISION`，`mainGates` 为 A1~A7 `PASS`、A8 `NEEDS_DECISION`（INCOMPLETE，`rejected=[]`）、A9 `PASS`，`globalProblems=[]`。按维护者 2026-12-28 裁定，A9 以默认 PR 档判定，`A9.default-strict` 单列为 `FAIL`（已知缺陷 430、等待 VM 清洁基线 394、待裁定 10、既有覆盖缺口 24；较基线的变化来自修复/清理的已登记项，未改基线）。A8 结构性未决项由维护者同日书面接受为已知排除项，故 P5-01 按[验收协议](acceptance.md) §4 完成。
- A1~A7 全部 `PASS`（`perf-report.json`，SHA-256 `dbe792659defa1afad8f1be963df2f81eb3ffc9653120412dfe2ea0ae231aa3e`）：

  | 标准 | 场景 | 正式结果 |
  |---|---|---|
  | A1 | ArithmeticLoop_50k | 1.02、0.97、1.01 倍；2,000 B |
  | A1 | FunctionCall_8Args_30k | 1.02、1.03、0.63 倍；2,000 B |
  | A1 | ObjectFieldAndMethod_20k | 0.61、0.51、0.61 倍；2,096 B |
  | A1 | PolymorphicDispatch_10k | 0.47、0.57、0.58 倍；2,128 B |
  | A2 | ObjectCreateAndField_10k | 1.13、1.13、1.07 倍；322,064 B（≤400,000） |
  | A3 | CollectionList_10k | 1.08、1.14、1.23 倍；504,456 B（1.004 倍对照） |
  | A4 | ClosureCall_8Captures_50k | 1.10、1.08、1.07 倍；3,560 B |
  | A4 | ClosureCapturedDelegate_50k | 0.96、0.94、0.93 倍；2,000 B |
  | A5 | ClosureCreateAndCall_10k | 0.46、0.46、0.41 倍（VM）；1,762,000 B（176 B/次） |
  | A6 | StringConcat_2k | 中位比 0.986；8,058,960 B |
  | A6 | ExceptionTryCatch_10k | 中位比 0.975；4,862,624 B |
  | A7 | 冷编译（`--no-cache`） | 中位比 1.033 |

- A8：5,723 条审计记录、5,048 个用例；5,386 `same`、334 `excluded`、2 `different`（D1 批准）、1 `nondeterministic`；`rejected=[]`。未决项：`nondeterministic` 1、`position` 7、`uncompared` 15、`cli_contract` 17、`direct_entry` 177、`unobserved_entry` 27；维护者接受为已知排除项（`a8-report.json`，SHA-256 `5e177b2315a4593a76ee782adc23b85e302a730b730c584dd0e319db200cbebb`）。
- A9：默认 PR 档 12,964 / 12,964 全部通过；性能档 516 / 516（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79）；ILVerify 与 build-dll 10 / 10；`dev_check.py` Release 零警告、Debug 从无产物 `-warnaserror` 通过；文件规模门禁通过。
- 收据 SHA-256：build `60bcbd4540978a007f8afec41b51ecaf01811cf7c3694631422d899a32c83cf2`；default-strict `8000393b5ed3d8fa423bbe6d3d5523feda2a6867906cdebd0a17f5c05e823278`；default-pr-report `135dae010b80be3b129d4dae1f15b90c834c2b125521625a53f6b9ee6213fb0d`；a8-differential `75ee247e5ccc678eb3718c3ca8b8ed527c9ef29f11d848a674de154ef139dd81`；performance-strict `19ab0277784da022f97b10dce4608ff97d10bbe1575dd6e99062cc8526f25075`；dev-check `acd466b472399709ea0f033b6dd00f718e2c33626e8a893197a0f5e2b504652f`；perf-measure `04b0eb46fe0604ddf06581293c1bc312d652ae1d88d0c48c10fdc0485559a2b5`。`acceptance.json` SHA-256 `3450f2bd1660a885af5f76588379c8e59a4ea24664229c116d90d52550a914a8`。原始证据目录：`/Users/luckyfish/.local/state/t3-pilots/old8lang-il-vm-20261224/il-p5-pr-20261228-1842/evidence`。
- 归档前审查加固（2026-12-28）：见 [验收协议 §5](acceptance.md#5-归档前审核加固记录)。加固只作用于后续候选与当前工作区门禁，不改变候选 `ea06bca57` 的证据与上述结论。

### 历史记录

历史正式候选 `88a26ab5`（tree `b9d2f0fb`）采用同机 SDK 11.0.100 和原样 P0，报告 SHA-256 `e1f4bf65ed703860759fb5fecf3173ce3e5c781db32bfc359563a67b2c777451`：A1、A3~A7 通过；A2 原始分配三次均为 402,064 B，超过严格 400,000 B，未通过。候选 `f6e99b5f1` 的 `default-strict` 因会话中断成为 `UNKNOWN`；后续候选（`48f11055c`、`994f5aa09`、`c2b0e3fb8`）的失败记录保留在仓库外对应证据目录，不作为本候选证据。P4 数据和 `5cce800ee` 的定向结果均为历史记录。
