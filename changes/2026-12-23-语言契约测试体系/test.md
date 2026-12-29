# 验证记录

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

当前状态见[§7](#7-主线整合后的门禁核对)。§1–§3 是测试体系的调研数据和验收计划。§4 是 CMD-033、CMD-034 的修复记录，§5 是 P1，§6 是 P1 余项至 P7 的开发自测。

## 1. 基线

| 指标 | 数值 |
|---|---|
| Conformance 测试方法 | 1542，其中 `Migrated` 1033 |
| 最近一次 Conformance 执行（`20261223T133405Z-85c6cbc5`） | 2879 条全部通过 |
| 登记的契约用例 | 705 |
| 语法清单 / 场景清单中的语法 | 88 / 71 |
| 语法场景：报告值 | 303 / 303 |
| 语法场景：计回豁免（32）和漏登记（51） | 303 / 386，78% |
| API 场景 | 已覆盖 2450，仅声明 339，豁免 730 |
| API 豁免中“由文件桥接覆盖” | 183 |
| 已知缺陷登记 | 0 |
| 直接创建后端的 Conformance 文件（不含 `Infrastructure/`） | 25 个，296 个测试方法 |
| CI 默认门禁耗时（最近两次成功的 `push`） | 10 分 30 秒、15 分 18 秒 |

`e8a74698` 缺少 17 项语法的场景登记，CI 仍然通过，说明没有检查覆盖这种情况。

## 2. 探针

环境：macOS Arm64，Release。用 `git archive` 导出 `f23e5b5a` 单独构建，不含工作区未提交的改动。工作区构建的结果相同。

45 个组合程序分别以 `-f`、`-il`、`-vm` 运行：28 个一致，14 个不一致，3 个三端报同类错误（其中 1 个是探针写法错误）。**其中一部分取自 Todo 的已知差异，因此这个比例不代表缺陷率。**

未登记的问题：

| 编号 | 程序 | 解释器 | IL | VM | 裁定 |
|---|---|---|---|---|---|
| N1 | `f <- (a:int) -> a` 后 `f("s")` | TYPE_ERROR | TYPE_ERROR | `s` | CMD-001 |
| N2 | `a:Age <- 1`、`b:Age <- 2` 后 `(a, b) <- (200, 3)`，`Age` 上限 150；数组解构相同 | TYPE_ERROR | `200` | TYPE_ERROR | CMD-003 |
| N3 | 类中定义 `Dispose()`，执行 `using r <- R() { ... }`。小写 `dispose()` 三端正常 | 不调用 | 调用 | 调用 | CMD-004 |
| N4 | 生成器首行 `defer { PrintLine("d") }`，随后两次 `yield` | 不执行 | 编译失败 | 产出首个值前执行 | CMD-005 |
| N5 | `await v(3) < 5`、`await v(3) + 1`、`await v(3) == 3` | 报错 | 报错 | 报错 | CMD-029 |

N2 中普通 `int` 变量的解构三端都会拒绝，只有别名约束漏检。N5 加括号写成 `(await v(3)) < 5` 后正常，原因是 `PrimaryParser.Main.cs:89` 用完整表达式解析 `await` 的操作数。

对已知差异的补充：

| 程序 | 解释器 | IL | VM |
|---|---|---|---|
| `true or false and false` | `false` | `false` | `false` |
| `7.5 / 0.0` | 报错 | 报错 | `Infinity` |
| `[() -> i for i in [1,2,3]]` 首个元素的调用结果 | 不是函数 | 编译失败 | `3`（应为 `1`） |
| 默认参数 `n <- mk()` 连续调用两次，`mk` 每次加一 | `1`、`2` | `1`、`2` | 编译失败 |

### 裁定边界

确定 C4–C8 细则时补测。使用工作区构建，VM 部分包含未提交的改动，P3 须在干净提交上重测。

| 程序 | 解释器 | IL | VM | 裁定 |
|---|---|---|---|---|
| `a <- 2147483647` 后 `a + 1` | `2147483648` | `-2147483648` | `2147483648` | CMD-025 |
| `a:int` 为最大值时 `a++`、`a +<- 1` | TYPE_ERROR | RUNTIME_ERROR | TYPE_ERROR | CMD-025 |
| `a:int` 为最小值时 `-a` | `-2147483648` | `-2147483648` | `-2147483648` | CMD-025 |
| `65536 * 65536` | `4294967296` | `4294967296` | `4294967296` | CMD-025 |
| `2 ^ 40` | `2147483647` | `2147483647` | `2147483647` | CMD-026 |
| `[2147483647, 1].Sum()` | `-2147483648` | `-2147483648` | `-2147483648` | CMD-026 |
| `7 / 0.0` | `0` | ZERO_DIVISION_ERROR | `Infinity` | CMD-027 |
| `7.5 % 0.0` | ZERO_DIVISION_ERROR | ZERO_DIVISION_ERROR | `NaN` | CMD-027 |
| `true or true xor true` | `false` | `false` | `false` | CMD-028，应为 `true` |
| `true xor true and false` | `false` | `false` | `false` | CMD-028，应为 `true` |
| `g <- 10`，`func f(x:int <- g)`，`g <- 20` 后 `f()` | `20` | `20` | 编译失败 | CMD-030 |
| `func f(x:int, y:int <- x + 1)` 后 `f(4)` | NAME_ERROR | `5` | 编译失败 | CMD-031 |
| `0.0 ^ -1` | `Infinity` | `Infinity` | `Infinity` | CMD-032 |
| `7 / 2.0` | `0.2857142857142857` | `3.5` | `3.5` | CMD-033 |
| `7 % 2.5` | `2.5` | `2.5` | INVALID_OPERATION_ERROR | CMD-034 |
| `1.0 / 0.0000001` | ZERO_DIVISION_ERROR | `10000000` | `10000000` | CMD-035 |
| `1.0 % 0.0000001` | ZERO_DIVISION_ERROR | ZERO_DIVISION_ERROR | 约 `4.5E-17` | CMD-035 |

CMD-033、CMD-034 的原因是 `IntLangValue.Divide`、`Mod` 遇到 `double` 时调用 `other.Divide(this)`，操作数顺序颠倒。CMD-035 的原因是 `DoubleLangValue` 把绝对值小于 `0.000001` 的除数当作零。上表是修复前的结果。

## 3. 待执行的验收

| 验收 | 方法 |
|---|---|
| A1、A3 | 临时加入未登记的语法条目，再删除已有登记，确认门禁失败 |
| A2 | 临时新增直接创建后端的测试文件，确认布局门禁失败 |
| A4、A6 | 核对裁定表与登记；用自测适配器模拟“已修复”，确认要求清理 |
| A5 | 只启用矩阵，确认报告出 N1–N4 |
| A7 | 用自测适配器注入错误，确认可按种子复现并缩小 |
| A8 | 比较前后三次 CI 耗时的中位数 |
| A9 | 检查提交范围只含 `tests/`、`tools/`、`Docs/`、`changes/`、`.github/`、`.agents/`、`AGENTS.md`。CMD-033、CMD-034 的修复单独提交，不计入 |

## 4. CMD-033、CMD-034 修复

2026-12-24，分支 `fix/int-double-division`，基于 `f23e5b5a`，不含其他任务的改动。

| 改动 | 内容 |
|---|---|
| `IntLangValue.Divide`、`Mod` | 遇到 `double` 时直接计算，不再把操作数对调。解释器和 IL 的 `%` 共用此处 |
| VM `Mod` | 补 `int % double`、`double % int`。JIT 和解释执行调用同一个函数 |

| 程序 | 解释器 | IL | VM |
|---|---|---|---|
| `7 / 2.0`，含变量、带类型函数、`/<-` | `0.2857` → `3.5` | `3.5` | `3.5` |
| `7 % 2.5`，含带类型函数、`%<-` | `2.5` → `2` | `2.5` → `2` | 报不支持 → `2` |
| `7.5 % 2` | `1.5` | `1.5` | 报不支持 → `1.5` |
| `7 / 0.0` | `0` → ZERO_DIVISION_ERROR | ZERO_DIVISION_ERROR | `Infinity`，未改 |
| `7 % 0.0` | `0` → ZERO_DIVISION_ERROR | `0` → ZERO_DIVISION_ERROR | 报不支持 → ZERO_DIVISION_ERROR |

最后两行属于 C5。新写的分支按裁定报错，VM 的 `/` 和 `double % double` 仍留给 CMD-027。`double` 作被除数时的极小除数问题也未改（CMD-035）。

用例在 `IntDoubleArithmeticConformanceTests`，共 5 条，每条都包含 VM 字节码往返，覆盖两种操作数顺序、负数、有无类型注解、复合赋值、循环 3000 次调用和零除数。修复前 5 条全部失败。

| 检查 | 结果 |
|---|---|
| `python3 tools/dev_check.py` | 通过，零警告，Architecture 77 条通过 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 通过（`20261224T010147Z-1c4ed9c9`）：7 个项目共 8179 条，无失败、无跳过。Parser 1444，Conformance 2885，Runtime 427，Backends 1749，Libraries 170，LanguageServer 932，Integration 572 |

重新生成 `scenario-catalog.json` 时，除本次 5 条用例外，还补入了 `e8a74698` 漏登记的 17 项语法（P1-03 所指），它们显示为“仅声明”，因此报告的映射率从 89.0% 降到 87.6%。这是原先漏算，不是覆盖倒退。

验证时另外发现 VM 的 `/`、`%` 不接受枚举作右操作数，已记入 [Todo](../Todo.md#语言行为虚拟机)。VM 中溢出后得到的 `Int64` 也不能取模，C4 实现后不再出现这种值，归入 CMD-025。

## 5. P1 真实覆盖率

2026-12-24，分支 `feat/contract-coverage`，基于 `f812cf122`。

| 范围 | 原报告 | 现在 | 适用 | 已覆盖 | 缺口 |
|---|---|---|---:|---:|---:|
| 语法 | 303 / 354，85.6% | 74.3% | 439 | 326 | 111 |
| API | 2450 / 2789，87.8% | 76.2% | 3285 | 2503 | 782 |
| 合计 | 2753 / 3143，87.6% | 76.0% | 3724 | 2829 | 893 |

另有 2 项因本机没有 Python 运行时而未执行，不计为缺口。

数字下降来自分母变大：816 项豁免中有 575 项不成立，已移除。其中 227 项写着“由文件桥接覆盖”，其余自称“登记为缺口”“无三模式统一契约”或由其他套件覆盖。保留的 241 项只按理由文字筛查过，没有逐项实测；后来的独立复审证实其中 14 项不成立（见 §5.1、§5.2），剩余 227 项待复核。已执行的用例没有减少。

对账发现的遗漏：

- `nameof` 和原始字符串 `"""` 没有语法条目，格式说明 `{x:F2}` 没有归属维度。三者都有现成的共享文件用例，已登记并关联。
- API 清单中有一批接收者登记错误，例如 `EqualsIgnoreCase` 记在 `List` 下，实际是字符串方法。留给 P1-07。

反向自测各构造一个反例，全部检出：新增语法未登记用例、缺少 `normal` 维度、删除唯一用例、基线过期、手写状态、无效豁免、引用未登记特性、新增 EBNF 规则。

默认 PR 门禁通过（`20261224T025351Z-00a47800`）：7 个项目共 8198 条，无失败、无跳过。

### 5.1 独立验收后的修复

2026-12-24，验收对象为 `ea46a8a1`。三项阻塞均已复现并修复：

| 问题 | 修复 |
|---|---|
| `--write-gaps` 会把新缺口写进基线，输入缺失时甚至写入全部场景 | 所有检查完成后才处理基线，只移除已补上的条目。存在新缺口或任何其他错误时不写入。基线缺失或损坏直接报错，写入为原子替换 |
| `API-MOD-045`、`046` 的边界被误判为不存在 | 撤销豁免。`TIME004-N1` 补上绑定，新增 `TIME006` 5 条：负数、32 位整数两侧、可表示时间的首尾，以及首尾各越界一个单位报 `ARGUMENT_ERROR`。三端与字节码往返一致 |
| 删除维度或写错维度不报错 | 新增维度台账 `scenario-dimensions.json`。删除已登记的维度（包括缺口维度）必须写明理由，用例显式引用未声明的维度会失败 |

原有 275 个额外场景的来源：185 个由用例显式声明，列入台账的 `supplementary`；90 个由 `ScenarioKind` 自动推导，只作附注。两类都不计入覆盖率。

修复后：适用 3726，已覆盖 2831，缺口 893（基线未变），不适用 239，覆盖率 76.0%。Conformance 2896 条全部通过。

反向自测新增 `R-DIMENSION` 与 `R-BASELINE`，后者真实运行 `--write-gaps`。逐个拆除 7 处保护后，自测都能报错。

当时的局限是工具不与历史版本比较，手工编辑几个文件即可绕过，已在 §5.2 修复。

### 5.2 第二次独立复审后的修复

2026-12-24，复审对象为 `29e9e014`，结论为不通过，两类阻塞：

**1. 十二项豁免不成立。** 这些维度都能实测，已撤销豁免并绑定用例：

| 维度 | 用例 | 内容 |
|---|---|---|
| `API-MOD-049`、`054` 边界 | `TIME007` 3 条 | `format` 为空串、`null`、纯字面量、`%K`，以及不完整格式 `%` 报 `ARGUMENT_ERROR` |
| `API-GLB-011` 至 `014` 边界 | `ATOMIC001` 至 `004` | 32 位整数两端、加零、负增量。原子计数器在两端回绕 |
| `API-GLB-023`、`025`、`027` 边界 | `CHANNEL001` 至 `003` | 容量为 1 时的阻塞发送、`null` 消息、关闭后取完缓冲、关闭后收发和重复关闭报错 |
| `API-GLB-039` 边界 | `BARRIER001` | 单方立即通过，两方连续两轮 |
| `SYN-ERR-002:nested_lifo_order` | `LIFO-N1` | 正常结束、提前返回、异常、跳出循环时都由内向外释放 |
| `SYN-CTL-005` 枚举器释放 | 已有的 `SYN-PAT-006-N5` | `break`、`return`、`throw` 都触发生成器的 `finally` |

以上用例都包含解释器、IL、VM 和字节码往返。

**2. 同时修改几个数据文件可以绕过门禁。** 新增 `coverage_history.py`，以 Git 历史对象为准，不再让当前文件互相自证：

| 对象 | 与锚点及其后每个历史状态相比 |
|---|---|
| 缺口基线 | 只减不增 |
| 台账 `registered` | 只增不减 |
| 台账 `retired` | 已有记录不可改删；新记录只接受 `replaced`（同一入口在其后新增且有通过用例的维度）和 `feature_removed`（清单、EBNF 或实现都已删除），纯文字一律拒绝 |
| 豁免 | 只减不增。改写理由须通过文字检查，空理由一律拒绝 |

- **锚点**：首次引入以提交 `29e9e014` 为准，固定 893 项缺口。`master` 在它之前没有这些文件，因此合入 P1 本身不会误报。
- **为什么不单独传入合并基点**：PR 的目标分支和合并基点都是 `HEAD` 的祖先，逐个状态比较已经包含它们，也不依赖 CI 事件类型。先提交坏基线、再以它为基准的两步绕过同样会被拦截。
- **历史不可用时失败**：不是 Git 仓库、浅克隆、锚点缺失、`HEAD` 不含锚点、历史文件缺失或损坏。CI 三处门禁已改为 `fetch-depth: 0`。
- **接入位置**：`run_tests.py` 默认档在构建前运行历史校验和它的单元测试，结束时 `conformance_report.py` 带证据再查一次，并运行反向自测。此前反向自测没有接入任何自动流程。

**验证**

| 检查 | 结果 |
|---|---|
| Conformance | 2910 条通过，无失败、无跳过 |
| 契约报告 | 适用 3738，已覆盖 2843，不适用 227，覆盖率 76.1%。缺口 893，基线文件未改 |
| 反向自测 | 全部检出。新增 `R-HISTORY`：在临时视图中真实运行报告脚本，8 个绕过或历史缺失变体被拦截，3 个合法变体（含未修改对照）放行 |
| `test_coverage_history.py` | 27 条通过，含浅克隆、压缩合并、`git replace`、并行分支合并 |
| 复审的 A、B 改法 | 在克隆中经 `run_tests.py --gate pr` 运行，构建前即失败，退出码 2。B 拆成四项后各自也被拦截 |
| 变异测试 | 逐个拆掉 15 处保护，全部检出 |

七项目完整门禁未在本次提交上运行，留给独立验收。

**边界与剩余风险**

- **门禁代码本身不受保护**：同一次改动若连 `coverage_history.py`、锚点或 CI 配置一起修改，只能靠代码评审发现。
- **语义仍靠人判断**：工具能确认替代维度是新增的、有通过的用例，不能确认用例真的测到了它。复审另发现 42 个已覆盖场景的关联用例源码中没有调用对应 API，已记入 [Todo](../Todo.md)。
- **P1 不能压缩或变基合入**，否则锚点不在历史中，门禁会一直失败。
- **已提交的登记不能直接撤回**：误登记的维度须以 `replaced` 改名，或在合入前改写该提交。
- **现存 227 项豁免未逐项证实**：其中 69 项的理由文字按新标准不合格（例如“由 normal 用例覆盖”）。它们早于锚点，门禁暂时放行，只有改写理由时才检查。
- **不再接受新豁免**：官方模块分支新增的 28 个 API 带有 41 项豁免，合并后须改为补用例或不声明该维度。
- **尚未在 Linux、Windows 的 CI 上实跑**，反向自测也是首次接入 CI。

## 6. P1 余项至 P7

2026-12-24 至 25，分支 `feat/contract-p2-unified-entry`，基于 `aeaf559de`（已含 IL 强类型特化，不含 VM 分层和官方模块修复），macOS Arm64。

**状态：开发自测，未经独立审核，未做全量验收。** 本机按要求只跑定向轻量测试，单条命令不超过 300 秒。
日志与真实退出码在 `~/.local/state/t3-pilots/old8lang-il-vm-20261224/contract-all-2300/dev/`，下表“日志”列是其中的目录名。

### 6.1 执行记录

| 检查 | 结果 | 日志 |
|---|---|---|
| A2 反例：新文件直接创建后端（经 `dev_check` 与 `run_tests`）、改写或删除存量清单、负例缺错误码或行号 | 7 项全部拦截 | `02-p2-demo/a` |
| 真实 VM 缺陷下的 `Staged` 与 `KnownDefect`：逐级阻断、未登记、表现不符、按实测登记、已修复未清理 | 5 项全部符合预期，P1 对账函数对同一份证据的结论一致 | `02-p2-demo/c` |
| `python3 tools/dev_check.py --features SYN-OP-013,SYN-ERR-002`（用户入口） | 通过：零警告，Architecture 77 条，契约 2736 条，1 分 4 秒 | `100-devcheck` |
| Release 构建与新增用例 | 零警告，1880 条通过，49 秒 | `96-relbuild`、`97-release` |
| Conformance 现有用例回归：`Language`（不含 `Migrated`）、`Api`、其余 | 1745、481、1644 条通过；首轮另有 4 条失败：3 条见下文，已修复并复跑；1 条是没有传入参数的临时探针，探针已删除 | `90-lang`、`91-api`、`92-rest`、`93-op` |
| 门禁工具单元测试与反向自测 | 74 条单元测试通过，布局反向注入通过 | `98-tools` |
| 契约报告与反向自测 | 通过，反例全部检出。**输入由多次定向运行的证据拼成，TRX 是合成文件，只说明工具可用** | `99-report-selftest`、`toolcheck` |
| 随机对比，种子 1–25、1000–1024 | 登记 CMD-094 后没有新问题 | `73-rnd-1`、`73-rnd-1000` |

过程中发现并修正的问题：

- 恢复时，P2 原候选已经使 `test_coverage_history.py` 的接线检查失败，默认门禁会在构建前终止。原因是 `run_tests.py` 的脚本列表加长后，检查仍按旧文本匹配。现改为解析列表，并要求 `tests/Tools/` 下的门禁单元测试全部接入。
- 矩阵的全量集合一度是公开属性，被清单收进默认档计划，会造成大量“缺少执行记录”。已改为内部成员，并加了自测。
- `SYN-OP-001-O1`、`SYN-OP-003-P1` 改为正确预期后，`RoslynConformanceGateTests` 不接受带缺陷登记的用例。两条已移到 `AdjudicatedOperatorTests`，编号不变；原套件保留与裁定无关的 `SYN-OP-003-P2`。

### 6.2 豁免复核

227 项按理由和条目逐组判断，存疑的用程序实测。

| 结论 | 数量 | 内容 |
|---|---:|---|
| 不成立，已补用例并撤销 | 43 | 资源句柄的返回值、反射边界、阻塞式获取的边界、可以多传或少传参数的函数、`Thread.Sleep` 的错误行为 |
| 不成立，等待官方模块合入 | 28 | 别名与选择性导入 17、机器学习边界 10、`CreateInMemoryConnection` 多余实参 1 |
| 成立 | 156 | 无返回值、零参或属性入口没有边界、标量没有空值接收者、宿主专用入口等 |

门禁新增一条规则：维度已有通过的用例时，豁免必须移除。

### 6.3 覆盖率与剩余缺口

由定向证据计算，**须以统一验收的完整门禁为准**。

| 范围 | 适用 | 已覆盖 | 仅缺陷 | 缺环境 | 缺口 | 不适用 | 覆盖率 | 原覆盖率 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 语法 | 441 | 437 | 1 | 2 | 1 | 5 | 99.1% | 74.3% |
| API | 3340 | 2822 | 6 | 0 | 512 | 179 | 84.5% | 约 76.2% |
| 合计 | 3781 | 3259 | 7 | 2 | 513 | 184 | 86.2% | 76.1% |

缺口基线由 893 收缩为 555，续作后为 513（见 [§6.7](#67-续作命令行规约导出与其余独立缺口)）：

| 缺口 | 数量 | 原因 |
|---|---:|---|
| 官方模块 | 310 | 清单与实现都在 `fix/official-module-defects` 中改动 |
| 接收者登记错误的 `API-INS-9xx` | 135 | P1-07 |
| 等待 VM 基线 | 62 | 用例已写好，VM 或字节码往返违反契约，多数为宿主异常（CMD-024） |
| 契约不完整 | 6 | `ShowValues` 3 项，`Exec`、`Compiler` 的返回值，`TaskScheduler.Default` 的非法实参。API 文档没有写明正确行为，见 [Todo](../Todo.md#语法与文档契约测试发现未裁定) |

### 6.4 缺陷

共 89 个根因，见 [defects.md](defects.md)。其中 67 个涉及解释器或 IL，已登记 450 条失败表现；VM 与字节码往返有 792 个模式执行等待基线；另有 3 项待裁定。

A5 的四个探针问题都由矩阵独立发现，由 `MatrixDomainTests.Matrix_FindsProbeDefects` 固定。

### 6.5 默认档耗时

| 内容 | 用例 | Debug 耗时 |
|---|---:|---:|
| 类型矩阵 | 466 | 约 10 秒 |
| 语境矩阵（抽样与已登记缺陷） | 467 | 约 14 秒 |
| API 矩阵（抽样与已登记缺陷） | 413 | 约 22 秒 |
| 手写契约用例 | 437 | 约 20 秒 |

本机合计约 1 分钟。A8 要求比较 CI 耗时，尚未实测。

### 6.6 没有验证的内容

- 七项目默认门禁、三平台 CI、严格档。
- 语境矩阵、API 矩阵的全量组合，以及 50 个以外的随机种子。首次运行时，未抽样的组合可能因未登记的缺陷而失败。
- 登记的失败表现只在 macOS 上取得。CMD-023 依赖进程崩溃，Linux、Windows 上的表现需要核对。
- 依赖 Python 运行时的用例，本机没有环境。
- 随机对比的预期由测试自带的求值器给出，它本身只有 7 条规则断言。

### 6.7 续作：命令行、规约导出与其余独立缺口

2026-12-25，同一分支，仍是开发自测，**未经独立审核，未做全量验收**。日志在上述目录旁的 `inherit-0033/dev/`。

关闭 42 项缺口，新增 0 项。其中 41 项有通过的用例；`API-GLB-008:normal` 只有已知缺陷用例，不算覆盖。

| 范围 | 关闭 | 验证方式 |
|---|---:|---|
| 命令行 `API-CLI-001` 至 `004` | 12 | 真实进程，13 个用例，核对退出码、两个输出流和产物 |
| 规约导出 `SYN-FN-007`、`SYN-FN-010` | 2 | 真实进程运行 `check --emit-contracts`，导出的 JSON 按结构比较；存在错误时不覆盖已有文件 |
| 类型值方法的空接收者 | 8 | 四种执行都报 `NULL_REFERENCE_ERROR` |
| Mock 错误行为与命名参数 | 10 | 解释器、VM、字节码往返；IL 按文档不支持 |
| `ReadLine`、`Input`、`Exec`、`Compiler`、`Task` 静态成员 | 10 | 四种执行；`Exec` 在 IL、VM 中按文档不执行 |

新发现两处解释器缺陷：`Compiler(code)` 总是报错（CMD-096）；`await` 由 `Task.FromException` 得到的任务时，错误无法捕获（归入 CMD-086）。
当时另有三个命令行问题未纳入断言，后续参数检查记录见 [§6.18](#618-隔离集成候选cmd-024官方示例与-cli-参数检查)。

| 检查 | 结果 | 日志 |
|---|---|---|
| `python3 tools/dev_check.py --features …`（用户入口） | 通过：零警告，Architecture 77 条，契约 2803 条 | `12-devcheck` |
| Release 构建与新增用例 | 零警告，39 条通过，20 秒 | `13-relbuild`、`14-release` |
| 门禁工具单元测试、历史校验、布局与反向自测 | 通过 | `15-gates` |
| 契约报告与反向自测 | 通过，反例全部检出。输入仍由多次定向证据拼成，TRX 是合成文件 | `09-report-selftest` |
| 反例：删除一条命令行证据；把一条改为失败 | 都被拦截，对应场景重新成为缺口 | `11-neg-nocli`、`11-neg-failcli` |

**修正的门禁问题**：语法缺口少于 3 个入口时，`R-HISTORY` 会跳过 7 个绕过反例，只打印一行提示。缺口减少后正好触发。现改为不足时取 API 缺口，反例全部照常运行。

没有验证的内容：

- 命令行用例只在 macOS 上运行过。Windows 上 `~/.old8lang` 不受环境变量控制，用例可能读到真实用户目录。
- `install`、`publish` 只验证了仓库不可达和本地打包，没有连接包服务器。
- `--dap` 只验证了初始化、断开和参数校验，没有验证 TCP 连接。

### 6.8 与官方模块候选集成

2026-12-25，分支 `prep/contract-integration-20261225`：`aeaf559de` 合并 `d6da63332`（VM 分层、官方模块、覆盖率）后迁入本任务的 107 个文件。
**集成准备，未提交，未经独立审核；该候选的云端验收也未结束，结果不能当作验收结论。** 日志在 `contract-integration-0828/logs/`。

| 检查 | 结果 | 日志 |
|---|---|---|
| Conformance 构建 | 零警告 | `02-build`、`07-build` |
| 契约与矩阵用例 | 1747 条通过，12 条因缺陷已修复而失败，已处理 | `05-contracts` |
| 裁定表、语境矩阵、用例清单（处理后） | 636 条通过 | `08-retire` |
| 候选带来的 GUI、JSON、IL 特化等用例 | 487 条通过 | `06-joint` |
| 行覆盖率三模式用例与 Architecture 等 | 92 条通过 | `11-coverage` |
| 静态门禁 | **未通过**，见下 | `09-gates` |

- **已修复的缺陷**：解释器的 CMD-019（列表形式）、CMD-020、CMD-072。撤销登记 14 条（450 → 436），用例和断言不变。撤销后，CMD-072 的 12 个语境用例中有 10 个不再进入默认档抽样，只在全量档运行。
- **新增 API**：28 项，112 个维度都有对应用例，没有新增缺口。是否通过须以完整门禁为准。
- **VM 等待基线**：候选已包含 VM 分层，本次抽样中没有恢复的用例。登记须等候选合入。

静态门禁剩余两类问题，没有放宽规则或新增豁免：

1. `GuiAsyncAndWindowCrossModeTests.cs` 直接创建后端 3 处，不符合 `R-LAYOUT-10`。
2. 缺陷表中 8 行没有绑定用例。这些行由候选写入，尚无契约用例。

### 6.9 集成门禁收口

2026-12-25，接 §6.8，同一分支，**未提交，未经独立审核**。日志、证据和 TRX 在 `contract-integration-0828/closure-r2/logs/`。

**GUI 用例改用契约入口**（解决 `R-LAYOUT-10`）。`ConformanceCase.GuiStep` 在 `Gui.Run` 打开窗口后执行操作与断言，每种模式使用各自的桌面替身。
原有断言全部保留，并新增字节码往返。步骤断言失败、步骤没有执行、脚本吞掉失败都会使用例失败，由 `GuiScenarioTests` 验证。
原用例不检查行号；按契约入口的要求补上后，发现异步按钮抛出字符串时行号错误（CMD-102）。
为避免该缺陷掩盖其他断言，另有测试核对四种执行都抛出语言错误、保留内容并只关闭一次窗口。

**缺陷表的 5 行**登记为 CMD-097 至 CMD-101。连同 CMD-102，新增 8 条失败表现（436 → 444）。

**复核 §6.8 的两项改动**：

- 撤销的 14 条登记都有通过的执行证据。`SYN-PAT-003` 改为在默认档运行全部 17 种语境，不再只剩抽样。扩展档目前没有接入任何工作流，原来的 10 个组合实际上不会运行。
- `test_cloud_acceptance.py` 恢复为必须接入 `run_tests.py`，仅 Windows 跳过（约多 40 秒）。另外检查云端工作流先通过这项自测再运行候选代码，6 种绕过写法都被拒绝。

| 检查 | 结果 | 日志 |
|---|---|---|
| GUI、裁定表、矩阵、框架自测等 | 1594 条通过 | `12-target` |
| 其余契约、异常基线、序列化、WebApi | 463 条通过 | `16-contracts` |
| 契约入口规则、布局、历史校验、全部工具自测 | 通过 | `13-gates` |
| `mode_support` | **未通过**，3 行未绑定 | `13-gates` |
| `dev_check.py`，用 `--features` 指定 7 项特性 | 通过：零警告，Architecture 77 条，契约 3009 条 | `15-devcheck-features` |
| `dev_check.py`，不带参数 | **未完成**：布局、编译、Architecture 通过，契约用例达到 300 秒上限被终止 | `14-devcheck` |

**仍未通过**：缺陷表中 3 行没有绑定用例，因为正确行为没有书面依据，须由维护者裁定：

| 场景 | 现状 | 相关依据 | 选项 |
|---|---|---|---|
| 异步函数抛出字符串，`await` 后 `catch e` | 解释器、IL 得到字符串；VM 得到 `CustomError` | 语法文档没有说明。CHANGELOG 写明 `throw` 保留原值，但没有提到跨 `await`。现有测试 `ErrorMembers_AcrossAwait_RawPayloadVmWrapsCustomError` 固定了 VM 的包装；API 文档写明 `Task.WhenAny` 会包装，而三个模式实测都得到字符串 | A. 保留字符串，与同步 `throw` 一致；B. 统一包装为 `CustomError`，可读 `Message` |
| `list.Map` 回调抛出字符串 | 解释器、VM 得到 `InvalidOperationError`，消息文字不同；IL 得到字符串 | API 文档只对 `Result`、`ParallelMap` 等写明保留原错误，没有说明 `list.Map` | A. 原样传播；B. 统一包装，并规定消息和 `Cause` |
| 宿主异步方法，如 `client.GetAsync("x")` | 解释器、IL 自动等待，再写 `await` 会报 `TypeError`；VM 返回任务 | 文档没有说明 | A. 返回任务，须写 `await`，会影响现有解释器、IL 脚本；B. 自动等待，会影响现有 VM 脚本；C. 自动等待，同时允许对结果再写 `await` |

裁定前也可以用 `Contract.Undecided` 只记录现状。这样 PR 门禁通过，但不算覆盖，严格档仍失败。是否采用由维护者决定。

### 6.10 接收者登记与官方模块缺口

2026-12-25，接 §6.9，同一分支，**未提交，未经独立审核**。日志、证据和 TRX 在 `contract-integration-0828/closure-api-0925/`。

按本轮证据计算（`16-all`，883 条通过）：513 项缺口中 377 项已有通过的用例，剩余 136 项。**基线文件没有修改**，须以完整门禁为准。

| 范围 | 原缺口 | 已覆盖 | 剩余 |
|---|---:|---:|---:|
| `API-INS-9xx` | 135 | 135 | 0 |
| 官方模块 | 310 | 242 | 68 |
| 等待 VM 基线 | 62 | — | 62 |
| 契约不完整 | 6 | — | 6 |

- **接收者**：45 个条目原来都记在 `List` 下，实际为字符串 32 个、字典 10 个、列表 3 个。编号不变，补上实现类、文件和参数个数。新增测试核对“接收者 + 名称”已真实注册。
- **Net 客户端**：经本机 HTTP、WebSocket、TCP、MQTT 服务真实往返，断言服务端收到的内容。异步方法的返回形式待裁定，用例同时接受两种形式，不对此下结论。
- **豁免**：撤销 26 项，都有通过的用例。§6.2 记录的是 28 项，另外 2 项是 `API-MOD-274`、`API-MOD-275` 的导入形式，合入的官方模块候选（`4fb850941`）已撤销，由 `API-MOD-SER007-N1` 覆盖。28 项至此全部撤销。
- **负例**：无效取值与参数个数分开写。4 个无效取值用例在 VM 中抛出 .NET 异常，记为等待基线（CMD-024）；对应场景由参数个数用例覆盖。

官方模块剩余 68 项：

| 数量 | 内容 | 原因 |
|---:|---|---|
| 32 | `Vector2`、`Vector3`、`Vector4` 的 `ToArray`、`Unit`，`Vector4`、`VectorN` 的 `Cross` | 类中没有这些成员，清单误收。从覆盖登记的锚点提交起就没有。同一文件的其他类有同名成员，现有撤销规则按文件判断，8 个条目逐一试算都被拒绝 |
| 4 | `HttpWebClient.ToString` | 类没有自己的实现，只继承 `object.ToString`。是否属于公共契约待定 |
| 18 | `WebSocketClient` 的 6 个处理函数设置方法 | 语言函数不能转换为 .NET 委托，三个模式都拒绝 |
| 6 | `UploadFilesAsync`、`SendBinaryAsync` 的正常、边界、导入 | 列表不能转换为参数类型，三个模式都拒绝 |
| 6 | `Terminal.BeepWindow`、`ReadKey` | 分别需要 Windows 和交互控制台 |
| 2 | 创建 MySQL、PostgreSQL 连接的边界 | 文档没有说明空连接串的行为 |

门禁：`contract_rules`、`check_layout`、历史校验和工具自测通过；`mode_support` 仍因 3 行待裁定失败。
`dev_check.py` **未完成**（`18-devcheck`）：布局、零警告编译、Architecture 通过，清单改动触发 2993 条契约用例，达到 300 秒上限被终止。

另发现 4 处产品问题，没有修复，已记入 [Todo](../Todo.md)：不可变列表写入 `null` 变为 `0`、CSV 双引号读回丢失、上述宿主参数不能转换、VM 中 lambda 返回的数组找不到外层变量。

### 6.11 三项裁定的实现

2026-12-25，维护者对 §6.9 的 3 行全部选择 A。**未提交，未经独立审核**。日志、探针和 TRX 在 `contract-semantics-0933/`。

| 编号 | 修复前 | 修复后（三模式一致） |
|---|---|---|
| CMD-103 异步函数抛出 `"x"` | VM 得到 `CustomError` | `String`，内容 `x` |
| CMD-104 `Map` 回调抛出 `"x"` | 解释器、VM 得到 `InvalidOperationError` | `String`，内容 `x` |
| CMD-105 `client.GetAsync("x")` | 解释器、IL 自动等待；VM 返回任务，但 `await` 得到 `null` | 返回任务，`await` 得到响应；连接失败得到 `HttpRequestException` |

- **错误对象不变**：`ValueError`、除零等保留类型、错误码、行号和消息。VM 的 `Map` 回调抛出 `ValueError` 时，原来也会变为 `InvalidOperationError`，现已保留。
- **`Task<T>`、`Task` 与 `ValueTask`**：`Task<T>` 得到结果，非泛型 `Task` 得到 `void`。三个模式都不支持等待 `ValueTask`，与修复前相同。
- **调整的旧预期**：`ErrorMembers_AcrossAwait_RawPayloadVmWrapsCustomError` 改为三模式同一预期并改名；`ErrorPropagation_AsyncFunctionInTry_CatchesException` 改读 `e`；`NetLibTests` 的 8 处调用加 `await`；WebApi 往返用例改为固定读取 `Result`。
- **顺带改善**：VM 未捕获的异步字符串错误现在带有 `throw` 所在行，CMD-102 在 VM 中通过。
- **行号与字节码往返**：重新加载的字节码仍没有行号（CMD-036），`CMD-103-LINE`、`CMD-104-LINE` 按此登记，不计为通过。

| 检查 | 结果 | 日志 |
|---|---|---|
| 裁定、异常基线、异步、API 契约 | 1677 条通过 | `11-final/conf.log` |
| 后端测试：VM、网络库、异步 | 903 条通过 | `11-final/backends.log` |
| Architecture 与 WebApi 集成 | 102 条通过 | `10-regress` |
| 静态门禁 12 项 | 通过。首次运行时 `check_layout` 因 `TaskLangValue.cs` 超出上限 1 行而失败，压缩注释后通过 | `12-gates.log`、`14-closeout/gates.log` |
| 带用例清单的 `mode_support` | 通过 | `14-closeout/mode-support-inventory.log` |
| 收尾复核：新契约、异步 GUI、异常基线 | 23 条通过 | `14-closeout/tests.log` |
| `dev_check.py --features SYN-ERR-004,SYN-ERR-001` | **未完成**：布局、编译（零警告）、Architecture 77 条通过；进入 2614 条受影响契约后中断，没有结果 | `13-devcheck.log` |

**没有统一的部分**（不在裁定范围内，已记入 [Todo](../Todo.md)）：`Filter` 等其他带回调的方法、VM 的 `Task.Run` 回调、VM 中宿主任务的类型名，以及 VM 读取失败任务的 `.Result` 得到 `AggregateException`。

### 6.12 统一候选上的复核

2026-12-25，在 `prep/unified-final-20261225` 上合入 WebAPI 就绪修复、Python 返回值、IL P5 与 §6.11 后以 Release 运行。**未提交，未经独立审核**。日志和 TRX 在 `unified-final-1025/logs/`。

- Net 客户端用例的 `Send`、`Wait` 原来同时接受两种返回形式，现按 CMD-105 只接受任务，§6.10 中的相应说明不再适用。
- **缺口仍为 513 项中剩余 136 项**（`06-adjudicated-async`，2134 条通过），基线文件没有修改。

§6.10 的 62 项“等待 VM 基线”已逐项执行，没有一项可以关闭：

| 场景 | 实际结果 |
|---|---|
| 61 项内置函数、实例方法和静态类 | VM 与字节码往返仍违反契约，多数是宿主异常没有 `ErrorCode`（CMD-024），其余为 CMD-087、CMD-093 等；其中 12 项在 IL 或解释器中也有已登记的缺陷。须修复产品，或按规则登记为已知缺陷 |
| `SYN-MOD-004:env_dependency_python_js` | 三种模式通过；含 `extern` 的字节码不能保存（CMD-084），往返仍失败 |

七项目默认档、严格档和 `dev_check.py` 没有在统一候选上运行，留给云端验收。

### 6.13 宿主任务超时与取消（CMD-105 补充）

2026-12-25，独立审核指出：宿主任务自身超时或取消时，解释器把它当作脚本被取消，跳过 `catch` 和后续语句。复现时还发现 VM 能捕获，但错误没有 `ErrorCode`，在异步函数内则变为 `CustomError`。**修复未提交，待独立审核**。日志在 `unified-cmd105-1053/logs/`。

- `await` 宿主任务时，若是任务自身被取消，且脚本的取消令牌没有触发，就转换为带原类型名、消息和位置的普通错误。三种模式都得到 `TaskCanceledException`、`RUNTIME_ERROR`。
- 脚本取消照旧传播，`CMD-105-SCOPE` 核对 `async scope` 取消等待中的请求。
- 任务仍保持取消状态，`Task.WhenAll`、`Task.WhenAny` 的结果与修复前相同。
- 新增 `CMD-105-TIMEOUT`、`CMD-105-CANCEL`、`CMD-105-SCOPE`，都使用本机回环服务。

### 6.14 CMD-024 修复

2026-12-25。**仅定向覆盖，未正式验收**。VM 的宿主异常在原生调用边界转换为语言错误，实现在 `VirtualMachine.Helpers.NativeErrors.cs`。内置函数的五处调用（直接、缓存命中、命名实参等）共用一个入口。

| 场景 | 修复前（VM） | 修复后 |
|---|---|---|
| `GetClassInfo(5)`、`AtomicIntSet("a", 1)` | .NET 异常，没有 `ErrorCode` | `INVALID_OPERATION_ERROR`，与另外两种模式一致 |
| `ParallelMap(1)`，参数个数不符 | 同上 | `ARGUMENT_ERROR`，与解释器一致；IL 仍为 `INVALID_OPERATION_ERROR`，见 [Todo](../Todo.md) |
| `Task.Delay(-5)`、宿主对象方法的非法实参 | 同上 | `ARGUMENT_ERROR` |
| `ForEachAsync([1], 5)` | `RUNTIME_ERROR` | `TYPE_ERROR` |
| 等待已取消的 `ToListAsync` | `RUNTIME_ERROR` | `OPERATION_CANCELLED_ERROR` |
| `Task.Run` 的函数抛出 `ValueError` | `CustomError` | `ValueError` |

- 转换后的错误保留 `InnerException` 和调用位置。语言错误、抛出的原始值、脚本作用域取消原样传播。
- 宿主任务自身的取消和超时仍按 CMD-105 处理；`Task.Run` 抛出字符串的结果未裁定，没有改动。
- 修复前 97 个用例在 VM 和字节码往返中等待 CMD-024，修复后全部移除该登记。其中 `CMD-024-INFO`、`CMD-024-FIELD` 的字节码往返曾因只缺行号改登记为 CMD-036；CMD-036 修复后这两处过时登记已移除，定向复测确认两例的 VM 与字节码往返均按源码第 2 行报 `INVALID_OPERATION_ERROR` 通过（解释器、IL 仍按 CMD-049 登记）。API 矩阵包括扩展档组合，已全部运行。
- **缺口基线与验收边界**：VM 起始树为 513 项；曾按定向证据移除 55 项，未经完整门禁证明，已恢复。合入 combined 候选后保留其已确认撤销的 32 项 Vector 误收成员（见 [§6.16](#616-误收成员撤销never_existed)），当前基线为 481 项，本轮不再手动降低。只有定向执行模式和矩阵用例的证据，未运行完整门禁，也没有合规的全量 `conformance_report.py --write-gaps` 输出；新增覆盖或缺口登记不能作为正式验收通过结论。`API-GLB-003:boundary` 在解释器和 IL 仍有登记的缺陷。
- 新增 `CMD-024-REPEAT`、`-KINDS`、`-TASK`、`-CALLBACK` 四个四方式用例，以及 Backends `VmNativeErrorBoundaryTests`。
- `VMTypeErrorTests` 原来断言抛出 `InvalidOperationException`，即缺陷本身，改为 `InvalidOperationError`，消息断言不变。
- **审核遗留风险（本轮未扩大范围处理）**：
  - 仅定向覆盖，未运行完整 PR 门禁、`dev_check.py` 和零新增编译警告核验；既有 TRX 未绑定冻结树。本修复不能作为正式验收结论。
  - `API-MOD-240-import_alias_and_selective`：原 `runs/13-final/result.trx` 为 1238/1239，唯一失败在 VM 模式第 9 行 `Wait`（`call().Wait()`，非 VM 字节码往返），`InvalidOperationError` 包装 `AggregateException`，内层为 `InvalidOperationException`：WebSocket 状态 `Aborted`。同例解释器、IL、VM 字节码往返均通过，随后 `ApiNetClientContractTests` 连续三次 159/159 通过。根因未查明，不能排除并发/回环时序或宿主反射边界交互回归，保留为未关闭风险，不隐去该失败。
  - 静态只读审核提到的细节点保持原状：命名参数绑定失败仍构造空位置、静态类方法只捕获 `ArgumentException`、`IsHostFailure` 未显式排除被 `AggregateException` 包装的语言错误/控制信号、未全仓核验其余 `ExecuteInVM`/`Task.Run` 调用点、`ConditionalWeakTable` 使用任务自身作值。
- 未运行完整门禁。

### 6.15 CMD-036 字节码中的源位置

2026-12-25。**未提交，未经独立审核，未运行正式全量**。日志、样例脚本和新旧 `.o8c` 在 `bytecode-lines-1035/ev/`。

**根因**：编译器为每条指令记录了行列，但 `Instruction.WriteTo` 只写操作码和操作数。可选的 `DebugInfo` 段没有被编译器填充，而且它以单一偏移为键，不能区分不同函数的指令。

**实现**：在 2.3 格式末尾、类型别名快照之后增加一个可选段，按函数顺序保存每条指令的行列，相邻的相同位置合并。

- **兼容**：格式版本不变。旧文件可以加载执行，错误位置仍为 `0:0`，重新编译后才有行列。增加该段之前的加载器也能执行新文件，会忽略该段。
- **没有位置的文件**：不写该段，字节与原布局相同。
- **不保存源文件路径**：路径属于构建机器，且参与类型别名解析，恢复它会改变执行语义。因此主脚本的错误位置处没有文件名。`-execute` 没有在运行时解析导入模块时，也没有源码片段；解析过模块时会显示片段，但可能取自该模块而不是主脚本，`-vm` 也有同样问题，已记入 [Todo](../Todo.md)。调用栈中的函数声明位置与以前相同。
- **损坏的段**：标记、版本、函数或指令数量、段长度、行列、编码有误或有多余数据时报 `InvalidDataException`，截断时报 `EndOfStreamException`，都不会执行。文件恰好在该段开头处截断时无法识别，按没有位置处理。

§6.11 中等待 CMD-036 的 `CMD-103-LINE`、`CMD-104-LINE` 及其他 32 处登记已去掉，类型矩阵的规则也已删除，这些用例的字节码往返现在必须通过。

| 检查 | 结果 | 日志 |
|---|---|---|
| 真实 CLI：方法、静态方法、Mixin、扩展方法、嵌套函数、lambda、异步、常量折叠 | `-execute` 与 `-vm` 的行列全部一致；修复前为 `0:0` | `01-base-*`、`06-paths-*` |
| 真实 CLI：新加载器读旧文件、旧加载器读新文件 | 都能执行，错误码不变，位置为 `0:0` | `04-*`、`05-*` |
| 字节码序列化测试（含新增的往返、旧文件、损坏用例） | 106 条通过 | `20-unit.log` |
| 后端 VM 测试 | 791 条通过 | `21-vm-backends.log` |
| 裁定、契约、类型别名、异步 GUI、矩阵 | 1937 条通过 | `22-conf.log` |
| Architecture 与 DSL 命令行集成 | 85 条通过 | `23-arch.log` |
| 布局、契约规则、`mode_support`（静态部分） | 通过。`check_layout` 首次因 `BytecodeFile.cs` 超出上限 1 行而失败，已修正 | `14-*`、`24-gate-*` |

**没有验证**：默认档和全量、`dev_check.py`、带用例清单的 `mode_support`、性能、矩阵的 Nightly 组合（`11-matrix-nightly.log` 的筛选没有匹配到用例，退出码 0 不代表通过）。[缺陷清单](defects.md) 中其他缺陷的数字没有复测。

### 6.16 误收成员撤销（never_existed）

维护者于 2026-12-25 确认：新增撤销类别 `never_existed`，只处理 6.10 中 8 个 Vector 条目的 32 项。`HttpWebClient.ToString` 的 4 项不在内，它继承自 `object`，可以调用。
`replaced`、`feature_removed`、缺口基线和豁免的规则没有放宽，锚点没有改动。规则见 [TESTING_GUIDE §3](../../Docs/TESTING_GUIDE.md#3-清单已知缺陷与门禁)。

| 数据 | 之前 | 之后 |
|---|---:|---:|
| API 清单条目 | 935 | 927 |
| 缺口基线 | 513 | 481 |
| 台账 `retired` | 0 | 32 |

移除的缺口与 32 条撤销记录逐项相同，没有新增缺口；`registered`、豁免和其余条目不变。基线由 `scenario_coverage.write_baseline` 写入，没有跑正式门禁的 `--write-gaps`。

- 工具自测 56 项通过。反例包括：真实的 `VectorN.ToArray`、锚点后补标、成员中途存在、类改名、基类提供成员、接收者不符、浅克隆和历史对象缺失、额外注册。
- 独立审查第 1 轮发现两处漏检，已修复并补反例：实现文件内的额外绑定与 `using` 别名扩展，语言侧 `extension` 与类名之间换行。
- 锚点至 HEAD、锚点至联合候选 `d6da63332` 和 `4d1161c49`、当前工作树都核对通过。候选合入后形成的真实历史须再跑一次 `coverage_history.py`。
- Vector 契约 26 项通过。`API-MOD-VECTOR-ABSENT-N1` 在三种模式和字节码往返中确认 8 个成员被拒绝、同名的真实成员可用。
- 没有运行 `dev_check.py`、完整 Conformance 和正式覆盖报告。`mode_support` 仍因原有 3 行待裁定失败。

### 6.17 合并候选上的复核

2026-12-25，在 `prep/combined-final-20261225-1126` 上合入官方模块的语言函数与集合参数、§6.15 和 §6.16 后以 Release 运行。**未提交，待独立审核和正式全量**。日志、TRX 和执行时的树在 `combined-final-1126/logs/`。

- **合并时发现并修复**：`WebSocketClient` 的 `async` 处理函数抛出字符串时，解释器和 IL 的错误处理函数收到 `CustomError`，与 API 文档不符，现为原值。新增 `API-MOD-HOST247-N6`，修复前后的记录在 `06-host-raw-before`、`08-host-final`。
- **缺口**：基线为 481 项。本次证据覆盖其中 401 项，剩余 80 项，即 §6.12 的 136 项减去 32 项误收成员和 Net 模块的 24 项。基线文件没有因此修改，须由正式全量的 `--write-gaps` 移除。

| 检查 | 结果 | 日志 |
|---|---|---|
| 契约：Net、Vector、裁定、异步、命令行、矩阵默认组合等 | 2846 条通过 | `10-conformance` |
| 后端：字节码往返、异步、互操作等 | 628 条通过 | `11-backends` |
| 扩展库、运行时、Architecture 与 WebApi 集成 | 122、104、87 条通过 | `12` 至 `14` |
| 真实 Python 的 VM 返回值 | 16 条通过 | `15-python-vm` |
| IL P5 集合与分配冒烟 | 12 条通过 | `16`、`17` |
| `coverage_history`、`known_defects`、静态 `mode_support` 与各工具自测 | 通过 | `18-gates` |
| `check_layout`、`contract_rules` | **失败**：只有契约规则的历史核对一项。它要求 `aeaf559de` 是 `HEAD` 的祖先，合并提交之前无法满足；静态扫描没有违规 | `18-gates` |
| 带证据的 `mode_support`、`conformance_report` | **失败**：只运行了部分用例，其余没有执行记录，不能作为正式结论 | `18-gates` |

**没有验证**：七项目默认档、严格档、Nightly、性能、`dev_check.py`，以及合并提交形成后的历史核对。

### 6.18 隔离集成候选：CMD-024、官方示例与 CLI 参数检查

2026-12-25。在 `prep/acceptance-all-20261225-1242` 的合并准备树上（`HEAD 4d1161c49`，真实 `MERGE_HEAD aeaf559de`，起始暂存树 `334a33ed0`，未提交、未中止合并）按顺序三方合入三个独立审核补丁：VM CMD-024（树 `06f1be0b3`）、官方示例迁移（树 `090b5ebf9`）、CLI 参数检查（树 `dbb7a3f9f`）。**仅集成准备，不是正式验收**。

- **冲突**：VM 补丁在 `Docs/CHANGELOG.md`、`defects.md`、`test.md` 冲突，保留双方条目并统一编号；CLI 补丁在 `Docs/CHANGELOG.md` 冲突，保留命令行参数检查条目；其余重叠文件自动合并后逐项复核，保留 combined 的宿主异步、原始抛出与 CMD-036/Vector 证据，同时保留 CMD-024 错误分类。
- **文档与缺口**：`CHANGELOG` 合并四条 2026-12-25 API 记录；`Todo` 合并 VM、示例、CLI 改动并保留已有源码片段上下文缺陷；记录 `-s` 不执行 `#define` 预处理（本轮不扩展 CLI）、`API-MOD-240` 单例网络失败未闭环；基线为 combined 的合法 481 项，VM 55 项未经完整门禁证明的移除已恢复且未手动降低。新增覆盖或缺口登记不视为正式验收通过。
- **验证边界**：仅以共享锁运行 Release 相关项目零警告构建、定向 CMD-024/宿主异步/原始抛出、CLI 与官方示例解析用例；命令、退出码、执行时树与日志保存在证据目录 `acceptance-all-1242/`。未运行七项目默认档、严格档、Nightly、性能、`dev_check.py` 或云端验收；真实双父提交形成前的历史核对按原规则失败，不能宣称通过。

## 7. 主线整合后的门禁核对

2026-12-28 复核既有产物。下列运行来自不同候选，早期 §6 中的缺口数字仅供追溯。

| 运行 | 结果 | 核对依据 |
|---|---|---|
| macOS arm64，`20261228T112024Z-790def19` | default/PR 七项目 13,007/13,007，零跳过 | `tests/artifacts/<运行编号>/summary.json`、TRX、`evidence/*.jsonl`，另见 [DSL 复验](../2026-12-23-DSL编辑器集成/test.md#8-2026-12-28-审核修复与当前主线复验) |
| IL P5 候选 `ea06bca57`，`ilp5-ea06bca57-default` | default/strict 未通过。430 条 KnownFailure、394 条 AwaitingBaseline、10 条 Undecided | [P5 证据目录与收据](../../archive/2026-12-23-IL强类型特化达到原生性能/task.md#p5-状态)中的 `default-strict-coverage.json` 及对应运行的 JSONL |

前三类按用例与执行方式的组合计数。严格档报告的 `scenarios.total.gap` 为 24，与[仓库基线](../../tests/Catalog/coverage-gaps.json)相符，实际缺口按场景计数如下。

| 场景 | 数量 | 入口 |
|---|---:|---|
| 官方模块 | 12 | Terminal.BeepWindow、ReadKey、HttpWebClient.ToString、MySQL 和 PostgreSQL 连接 |
| 全局函数 | 6 | Compiler、Exec、ShowValues |
| 元组实例方法 | 4 | Sum、Average、Min、Max 的空值或空集合负例 |
| 静态成员 | 1 | TaskScheduler.Default 非法实参 |
| 语法 | 1 | extern 的 Python / JavaScript 环境依赖 |

默认档中的 `REPLAY-024-01`、`REPLAY-105-01`、`REPLAY-036-01`、`REPLAY-CLOSURE-01` 和复用的 `CMD-025-REPLAY` 均有四种执行方式的通过记录。全量组合、跨平台和重放试点的独立验收仍按[任务清单](task.md)跟踪。

## 8. 2026-12-29 收口：VM 等待项、元数据、缺口与夜间入口

2026-12-29 在主线工作树完成 P3-02b、P4-04/P4-05、P5-01/P5-02/P5-04、P8-05 与 P6-04 的本地开发；产品代码零改动。

### 8.1 改动与证据

- **P3-02b**：复测 77 处 `AwaitVm`/`AwaitRoundTrip` 与矩阵规则生成的 202 个等待用例：9 个用例（`API-INS-254..257-C2`、`CMD-006-ORDER`、`CMD-042-USING`、`CMD-093-NEGATE`、`SYN-ERR-007-CN2`、`CTX-SYN-ERR-002-comprehension`）VM 与往返均已通过，恢复普通断言；其余 193 个用例的 VM/往返共 417 行失败登记入 `known-defects.json`（`conformanceEntries` 430 → 847），`MatrixDefectRules` 的 `ByVm`/`ByRoundTrip` 改用 `KnownDefect`。已删除 `Contract.AwaitVm`、`Contract.AwaitRoundTrip`、`AwaitingByMode` 与文档中的等待基线入口；已修复的 CMD-006/042/093 从缺陷表与 Todo 清理，CMD-057 改为 `ObservedIn` 待裁定。等待基线在最终证据中为 0。
- **P4-04/P4-05**：API 清单 927 项中 907 项有参数个数，20 项标记 property/adjudication/not_applicable 并写明原因；补齐 16 个静态类入口的 `overloads`/来源与 4 个 CLI 条目的说明，新增 `EveryEntry_HasParameterCountsOrExplainedDisposition` 与 `RemainingStaticClasses_HaveCompleteMetadata`；API 适用场景缺口为 0。
- **P5-01/P5-02**：关闭 23 个 API 场景缺口（元组聚合恢复断言；`Compiler`/`Exec` 返回值与非法实参；`ShowValues`、`TaskScheduler.Default` 以 CMD-106/CMD-107 `Contract.Undecided` 记录现状待裁定）。Python extern 场景关联 `SYN-MOD-004-N1`，环境档 Jint 探针新增 Old8Lang JavaScript extern 真实执行。
- **P8-05**：补齐 12 个官方模块场景：Terminal `BeepWindow`/`ReadKey` 各 normal、import、boundary；`HttpWebClient.ToString` 四个维度；MySQL/PostgreSQL 空连接串边界。平台/交互控制台行为写入 `API_REFERENCE`，`MODE_SUPPORT` 与 bindings 同步。
- **P5-04**：正式默认档产物运行 `conformance_report.py --write-gaps`，`coverage-gaps.json` 由 24 项收缩为 0。
- **P6-04**：新增 `.github/workflows/contract-nightly.yml`，夜间与手动按 `extended` 档运行并上传证据与缩小程序。

### 8.2 默认档全量门禁

运行 `20261228T180427Z-e0968c7e`（macOS arm64，Release，`run_tests.py --profile default --gate pr --no-build`）：

| 检查 | 结果 |
|---|---|
| 布局与历史校验 | 通过；缺口基线 893 → 0 |
| 七项目测试 | 13,075 / 13,075 通过，零跳过；Parser 1493、Conformance 6428、Runtime 464、Backends 2254、Libraries 297、LanguageServer 1012、Integration 1127 |
| Conformance 报告 | 6428/6428 通过，`PASS: 全部门禁通过`；门禁自检 R-COVERAGE / R-DIMENSION / R-BASELINE / R-HISTORY / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-STAGE 反例全部检出 |
| 场景覆盖 | 适用 3893，已覆盖 3878（99.61%），仅缺陷 9，待裁定 4，缺环境 2，缺口 0，不适用 152；语法 441 项（437/99.09%），API 3452 项（3441/99.68%） |
| 证据与基线 | Conformance 证据 14,378 行（计划 3823 用例 / 14357 模式）；KnownFailure 869、Undecided 24、KnownDefectRecovered 0；`coverage-gaps.json` 为空 |
| 门禁耗时（本机） | 18:04:27–18:14:15，约 9 分 48 秒（含构建外全流程；A8 云端中位数未重测） |
| A9 代码范围 | `git diff --name-only` 无 `Old8Lang.*`、`libs/`、`apps/` 产品代码改动；仅 Docs/tests/tools/Catalog/changes/.github |
| `dev_check.py`（Release，--features 覆盖新增/修改特性） | 通过：布局、零警告构建、Architecture 79 条、受影响契约 3377 条通过（已知缺陷 416、待裁定 6、缺环境 1），见日志记录；完整门禁以默认档上表为准 |

### 8.3 扩展档全量矩阵与随机对比

首次全量扩展运行 `20261228T172924Z-0eb74a8c`（`--profile extended --project Conformance`，`O8_RANDOM_SEED=20261228`、`O8_RANDOM_COUNT=300`）共 8040 条：8022 通过、18 失败；全部按根因归类后处理：

- 5 条 API 矩阵解释器对 `Array`/`Tuple` 的 `Get`/`Slice` 错误实参抛出宿主 `TargetParameterCountException`：归入 CMD-086，扩展 `ApiMatrixDefects` 规则并登记 5 行 KnownFailure。
- 1 条模块函数内的异步生成器在 VM 抛出 `常量池索引越界`：归入 CMD-082，扩展规则并登记 2 行（VM + 往返）。
- 8 个全量组合新根因登记为 CMD-108 至 CMD-115：IL 的 `del` 在 `defer`/方法/静态方法编译失败、`finally` 内循环 `continue`/`break` 报错、`finally` 内嵌套 `try`/`finally` IL 校验失败；解释器的模块 `Task` 未定义、生成器 `select` 发送分支输出缺失、异步函数联合类型变量误报 `TYPE_ERROR`；VM 推导式元素为函数调用时结果为空；导入模块中的预编译指令未被处理（三模式）。已写入 `known-defects.json`（847 → 869 行）、`MODE_SUPPORT`、`design.md` 与 `Todo`。
- `CTX-SYN-ERR-004-defer` 为语法明确禁止的组合（`defer` 内 `await` 解析期报 `SYNTAX_ERROR`）：矩阵改为生成负例（`RejectsDeferred`），不再作为成功用例。
- 随机对比 `20261263`、`20261420` 的失败来自 `ProgramEvaluator` 把负索引当作越界；按 `MODE_SUPPORT` 数组/列表负索引语义修正求值器并补充自测。

复跑扩展矩阵筛选（`SyntaxContextMatrixTests`、`ApiArgumentMatrixTests`、`RandomDifferentialTests`）2519 条全部通过；更新默认档指纹为 433 后，全量扩展复跑 `20261228T175422Z-d17e8251` 共 8040 / 8040 通过，无跳过、无未登记失败、无缺陷恢复，运行时长 17:54:06–18:02:12。

### 8.4 P9 规则驱动重放 60 模式证据复核

在 Release 构建上以三个独立进程、固定种子 20261225 重放五条既有路径（`REPLAY-024-01`、`REPLAY-105-01`、`REPLAY-036-01`、`REPLAY-CLOSURE-01`、`CMD-025-REPLAY`），筛选
`FullyQualifiedName~Replay024ConformanceTests|...|FullyQualifiedName~AdjudicatedOperatorTests`，三进程各 54 条测试通过；提取五条用例 × 四模式各得 20 行证据，共 60 条模式结果，全部 `Passed` 且三轮状态完全一致（无跳过、无待裁定、无环境缺失）。证据文件见 `tests/artifacts/replay-pilot/run1.jsonl`、`run2.jsonl`、`run3.jsonl`。独立预期与确定性生成由 `DirectedReplayPilotEvidenceTests` 的 manifest 自测覆盖；二次审核与费用/预算记录仍需外部验收确认。


### 8.5 云端三平台验收与合入后干净提交门禁

- 候选 `ed58f2891cede94aa7cd8aaa7ccd49cf6312ae1b`（分支 `acceptance/contract-closeout/ed58f28`，基线 `bc0f074a807611c67dbb9a8b8d1012c56abd5866`）经 GitHub `cloud-acceptance.yml` platform 档运行 [52421122539](https://github.com/lijiajunply/Old8Lang/actions/runs/52421122539)：validate、platform-linux、platform-windows、platform-macos、verify 全部 success；`verdict.json` 为 `accepted`，problems 为空。首次运行 `52415140798` 暴露两个测试稳定性问题，已仅修改测试修复（`LanguageServerLifetimeTests` 取消断言改查 token、Linux `VmRecursionTests` 栈预算）后通过。
- 候选已快进合入并推送到 `master`（`ed58f2891`）。合入后干净提交本地完整默认档门禁 `20261229T014609Z-c36f35cc`：Parser 1493、Conformance 6428、Runtime 464、Backends 2254、Libraries 297、LanguageServer 1012、Integration 1127，共 **13,075 / 13,075 通过**，零跳过、零失败；覆盖报告 PASS，缺口 0，基线为空。GitHub push 门禁由该提交自动触发（[run 52427441444](https://github.com/lijiajunply/Old8Lang/actions/runs/52427441444)）：gate 在 21 分 9 秒内 success，full 按事件跳过。
