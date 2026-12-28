# P5-01 验收协议

2026-12-27 · 基线 `6e1cd6925`（tree `b9813e077`） · **本文只说明怎样取得证据，不是验收结果**

标准以 [spec.md §3](spec.md#3-验收标准) 为准，没有调整任何阈值；允许的行为差异只有 [spec.md §4](spec.md#4-已确认的行为变化)。

## 1. 现状

最终结果已取得（候选 `ea06bca57`）：A1~A7、A9 全部 `PASS`；A8 为 `INCOMPLETE` 结构性未决项，经维护者 2026-12-28 书面接受为已知排除项；`A9.default-strict` 如实记录另有既有登记项。结论、场景数据与证据摘要见 [task.md 的 P5 状态](task.md#p5-状态)。

| 标准 | 状态 | 已有证据 |
|---|---|---|
| A1、A3~A7 | PASS | 候选 `ea06bca57` 的 `perf-report.json`（见 task.md） |
| A2 | PASS | 三次 322,064 B，≤ 400,000 B，原始分配不扣减 |
| A8 | NEEDS_DECISION（未决项已书面接受） | `a8-report.json`；`rejected=[]`，结构性未决项已登记 |
| A9 默认档 PR | PASS | 12,964 / 12,964 |
| A9 性能档 | PASS | 516 / 516 |
| A9 ILVerify、`build-dll` | PASS | 10 / 10 |
| A9 `dev_check.py` 与文件规模 | PASS | Release 零警告；Debug `-warnaserror` 通过 |

普通门禁来自 GitHub 运行 `51941683886`（Linux x64，`--gate pr`），artifact 的 SHA-256 为
`8c92d6230aacec642ac53cf9f953286a2f3824db80191d155ebc976e24b0db35`，其中 P5 的 12 条分配用例全部通过。
它只证明基线提交。本次候选改了测试框架，须在自己的提交上重新取证。

## 2. 执行

### 2.1 先决定正式配置

**历史正式比较已获维护者裁定：同机 SDK 11.0.100、原样 P0、目标及运行时仍为 .NET 10。** 此决定不改变项目默认 SDK 或全局设置；当前候选须另行冻结实际工具链、身份和合法低负载窗口。 工具要求一份维护者决定的配置（`--formal-config`），没有配置、
配置未决定或与实际不符时，在写入执行意图之前就阻断。入库的 [`il_p5_formal_config.json`](../../tests/Tools/il_p5_formal_config.json)
只是空模板，不含任何建议值；填好的配置放在仓库外。

已知事实，供裁定参考：

- 仓库与 P0 都没有 `global.json`，本机装有 10.0.100 和 11.0.100，不加约束时会选 11.0.100；CI 使用 10.0.100。
- SDK 10.0.100 下，原样 P0 的 `AstLegacyExtensions.cs` 报 `CA1708`，无法零警告构建。P0 不能改、警告不能屏蔽，因此工具直接拒绝这一组合。
- SDK 11.0.100 下，历史候选 `88a26ab5` 与 P0 已完成严格构建；此证据不自动覆盖后续候选。
- 改用其他 P0 策略须先书面决定，再修改工具；目前只实现“源码逐 blob 相同且零警告”。

配置写明候选、运行标识、证据目录、共享锁、SDK 版本与摘要、`global.json`、`dotnet` 与 `python3` 的路径和摘要、离线 NuGet 配置、
包目录（必须以斜杠结尾）和完整的环境变量。`il_p5_config.py probe` 可在指定目录查询这些事实，但不给建议。

- 版本由工具在候选和 P0 的**构建目录**中分别执行 `dotnet --version` 得到，与调用者所在目录无关；两侧须完全相同。
- 子进程环境只来自配置，不读取调用者的环境变量。直接执行的工具使用绝对路径；嵌套脚本按 `PATH` 查找，命中的文件也须与配置相同。
- 构建后从实际生成的 `nuget.g.props` 与 `project.assets.json` 核对包目录、配置文件和来源。
- 一份配置只对一个证据目录有效。配置中的决定人与依据由填写者提供，工具无法核实。

### 2.2 命令

前提：候选已提交；使用**全新检出**，其中没有任何 `bin/obj`；既有共享锁空闲；整机 CPU 合计低于 125%（与 P4 相同）。
工具不等待锁、不新建锁、不结束进程、不清理目录，也不覆盖已有证据；不带 `--execute` 一律不执行。

```bash
T=tests/Tools; SHA=<候选提交>; TREE=<候选 tree>; RUN=<运行标识>; OUT=<仓库外的证据目录>; LOCK=<既有 shared-test.lock>; CFG=<已决定的正式配置>

# 预期清单：由基线 artifact 生成，可重复
python3 $T/il_p5_a8_audit.py prepare --artifact <artifact.zip> \
  --artifact-sha256 8c92d6230aacec642ac53cf9f953286a2f3824db80191d155ebc976e24b0db35 \
  --prefix tests/artifacts/51941683886-1 --out <预期清单.json>
python3 $T/il_p5_entries.py check --root . --expected <预期清单.json>

# A8、A9：依次执行 build、default-strict、default-pr-report、a8-differential、performance-strict、dev-check
python3 $T/il_p5_acceptance.py exec --step <步骤> --execute --run-id $RUN --root . \
  --candidate-sha $SHA --candidate-tree $TREE --out $OUT --lock $LOCK --formal-config $CFG

# A1~A7：P0 从 git 对象导出到仓库外的全新目录，在同一台机器上完整构建
python3 $T/il_p5_build.py export-p0 --repository . --out <P0 目录>
python3 $T/il_p5_perf.py run --execute --candidate-root . --p0-root <P0 目录> --acceptance-out $OUT --run-id $RUN \
  --candidate-sha $SHA --candidate-tree $TREE --lock $LOCK --formal-config $CFG

# 汇总：没有证据的项目保持 PENDING
python3 $T/il_p5_acceptance.py verify --run-id $RUN --root . --candidate-sha $SHA --candidate-tree $TREE \
  --out $OUT --expected <预期清单.json> --formal-config $CFG
```

`il_p5_acceptance.py plan` 与 `il_p5_perf.py plan` 打印全部精确命令。返回码：0 通过，1 失败，2 证据无效或被阻断，3 未执行或待裁定。

- **唯一构建**：`build` 必须最先执行，用 `--no-incremental -warnaserror` 完整构建，并记录九个输出目录中全部可载入文件的
  SHA-256 和本仓程序集的 MVID。之后每步执行前后都重新核对；性能测量也使用这份产物，因此 A1~A9 须在同一台机器、同一检出中完成。
- **证据冻结**：每步先写意图，结束后仍持锁时冻结全部原始输出并写入收据。收据依次引用此前收据的摘要。
  执行时输出的 `receiptSha256` 应另行保存：收据能发现误改和部分替换，不能防止有人同时改写全部文件。
- **重入**：已有收据的步骤只重新核对，不重跑。只有意图没有收据时为 `UNKNOWN`，须人工查明，不能覆盖。
- **性能只测一次**：性能是同一收据链中的一个阶段，结果固定写入 `$OUT/perf`。失败、中断和不理想的结果都会保留并计入结论，
  不能重测替换，也不能换目录重来。重新测量须有新的书面决定和新的配置。
- **预期清单**：SHA-256 固定为 `41849490cf48136d627aefc44d093aa954ec62dc6e565447d55025b7a48fe5cc`，缩减测试数量或换用其他
  artifact 都会被拒绝，A8、A9 共用。
- **P0**：此前保留的 `p4-local-integration/metrics/p0` 源码与 `e635ab28a` 一致，但含旧 `bin/obj`，不能证明产物由它构建，须重新导出。

## 3. 判定

`verify` 的 `mainGates` 是 A1~A9 九个主项，`gates` 是明细；A9 取各子项中最差的状态。工具自测单列，不属于九项。

### A1~A7

- `--il-steady` 完整运行 3 次，**每次**都须满足上限；倍数用同一次运行的 C#、VM 或 `CSharpDynamic`。
- A6 与 P0 交替各 3 次，A7 与 P0 交替各 5 次（独立进程，`--no-cache`），取中位数，慢于 P0 超过 10% 即未达标。
- P0 逐文件与 `e635ab28a` 的 git 对象比对，包括符号链接目标与可执行位。构建前有 `bin/obj`、两侧 MVID 相同、
  测量前后产物不同，都使结果无效。
- **A2 严格判据已裁定**：40 B/对象 × 10,000 = 400,000 B，原始分配量逐次不超过该值，不扣固定开销。P4 历史曾接受 402,064 B；工具对任何超出均判定失败，不得签署 PASS。

### A8

设 `O8_TEST_IL_DIFF_AUDIT=<文件>` 后，经 `IlAdapter` 与 `OutOfProcessCliAdapter` 的每次 IL 执行都写一条记录，
包含测试方法、实际载入的程序集及其 MVID。未设置时不写文件，执行次数与断言不变。

| 情形 | 处理 |
|---|---|
| 两侧相同 | 计为真实比较 |
| 稳定不同 | 只有 D1 的 2 条用例可以不同，且两侧输出须与登记的完全一致；其余拒绝 |
| 自身不可重复、超时、标准错误不同、清理失败、新的位置变化 | 列出 CaseId，不算通过；不可重复的用例保留四次执行的全文 |
| 子进程用例、统计外部副作用的用例 | 列出原因，没有其他真实比较时不算通过 |
| 序号缺口、重复、缺失用例、其他模式、未知原因、零发现、MVID 或载入路径不符 | 拒绝 |

**绕过审计的入口**：部分测试直接调用编译器、持久化 DLL 或启动真实命令行进程，没有逐次记录，也没有另一侧结果。
[`il_p5_entries.json`](../../tests/Tools/il_p5_entries.json) 由源码静态扫描得出，逐个登记：

- 181 个测试方法，在基线默认档中共 238 行；另有 27 条命令行契约，其中 17 条可能执行 IL。扫描按名称匹配，宁多勿漏；
  方法组写法 `Compiler.Compile` 同样登记，审计类型名出现在模式变量等不确定位置时按直接入口处理。
- 核验时重新扫描源码。未登记的入口、消失的入口、测试行数不同、命令行契约没有恰好执行一次，都拒绝。
- 登记只说明这些执行**没有比较**，全部列为未决，不能通过接受清单消除。要真正比较，须改动现有测试或给 CLI 增加特化开关，超出本次范围。

其他限制：

- 原执行器遇到不可重复的用例会直接放过，P4 的 3,309 / 3,309 没有统计放过了多少，因此不能当作逐条证据。
- D1 用例关闭特化时的输出由“静默接受”推出，尚未实测；不符时会被拒绝，不会放宽。
- 测试方法由调用栈得出。栈帧被 JIT 优化掉时记为未归属，不算通过。
- `--a8-accepted` 只改变显示，结论为 `ACCEPTED_WITH_EXCLUSIONS`，门禁仍是待裁定、返回码非 0。其中的决定人与依据由调用者填写，工具无法核实。
- 范围与 P4 相同，只含 Conformance 项目；Backends 等项目的直接编译用例由默认档覆盖，没有开关比较。

### A9

- **2026-12-28 维护者重新裁定**：A9 按默认 PR 档（与 P4 口径相同，`--gate pr`）判定；严格档仍照常执行并如实记录。严格档中的既有登记项不阻断 A9 的条件是：错误全部属于已登记类别，登记集合摘要等于 `APPROVED_STRICT_SHA256`，且仓库覆盖缺口清单摘要等于 `APPROVED_GAPS_SHA256`；任一不符（含真实失败、`PENDING` 或 `INVALID`）都阻断 `mainGates.A9`。
- **严格档结果单列**：基线证据中有 434 个模式的已知缺陷、396 个等待 VM 清洁基线、10 个待裁定，另有 24 个覆盖缺口，
  都不是 P5 引入的，且清零需要修改解释器和 VM，超出本方案范围。工具把它们与真实失败分开，记录为 `A9.default-strict` 失败并提示数量变化；只有经上述摘要核对的 `registeredOnly` 登记项不阻断，`mainGates.A9` 仍取 PR 档、性能档、ILVerify/build-dll、dev-check 与文件规模中的最差状态。
- **已批准摘要的来源与口径**：`APPROVED_STRICT_SHA256 = f9392db5345c7e157f23558b5f81f497ea5077b5e11b1dcd70bd04e939e62342` 来自 2026-12-28 候选 `ea06bca57` 正式验收冻结的 `default-strict-coverage.json`（对应 `default-strict` 收据 `8000393b5ed3d8fa423bbe6d3d5523feda2a6867906cdebd0a17f5c05e823278`）中的 `errors`：`classify_strict` 逐条去掉末尾 ` (文件:行号)`，按字典序排序、以换行连接后取 UTF-8 SHA-256，保留类别、用例、模式与缺口数。`APPROVED_GAPS_SHA256 = 25e4bd254c4acfb2d4addd58b8fae7b427ceb14f432d06fde179ff9319aa88f8` 是批准时点 `tests/Catalog/coverage-gaps.json`（24 个缺口）的字节摘要。
- `SYN-MOD-004-N1` 需要 `PYTHONNET_PYDLL`。基线没有执行它；缺少时记为环境缺失，不算通过。
- 每个测试方法的数量不得少于基线 TRX；性能档少于 P4 的数量时须说明原因。
- `dev_check.py` 的 Debug 构建是增量的，因此执行前不得有任何 Debug 产物。
- 文件规模分两层检查：布局台账要求新增 `.cs` 文件不超过 600 行，存量超过 600 行的 `.cs` 文件相对 `legacy-large-files.json` 基线增长不超过 5%；同时要求存量 ≥800 行的文件相对检查起点只减不增。起点默认为候选提交的第一父提交（合并提交即合并前的主线一侧），也可用 `--size-base` 显式指定；仅比较起点中存在的修改文件（`git diff --diff-filter=M`），新增或重命名文件不会按不存在于起点的旧 blob 读取。两种检查都在干净的候选检出上执行。

## 4. 完成条件

`verify` 的 A1~A9 全部为 `PASS`，或待裁定项有维护者的书面决定，才能勾选 P5-01。

`test.md` 被 `.gitignore` 排除。最终结论写入 [task.md 的 P5 状态](task.md#p5-状态)，并附 `acceptance.json` 与各收据的 SHA-256；
原始证据留在仓库外的证据目录。

## 5. 归档前审核加固记录

`ea06bca57` 的正式验收结果、`acceptance.json` 与各收据保持冻结，不因本节改动重写。合入主线前的审查对核验工具、布局扫描和回调并发压力测试做了以下加固，只保护后续候选与当前工作区门禁，不构成对新候选的验收：

- A8 易变 stderr 规范化从宽泛的时间/GUID 正则收紧为只匹配 `ErrorException` 实际输出的完整两行诊断（支持 LF/CRLF），不再抹掉业务输出中的时间戳和请求 ID；对应 [TypedLoweringDifferential.cs](../../tests/Old8Lang.Tests.Conformance/Infrastructure/TypedLoweringDifferential.cs) 与 [il_p5_a8_audit.py](../../tests/Tools/il_p5_a8_audit.py)，并在 [OutputIsolationSelfTests.cs](../../tests/Old8Lang.Tests.Conformance/Infrastructure/OutputIsolationSelfTests.cs) 中补了保留业务时间戳/ID 的回归用例。
- A9 严格档不再无条件单列豁免：按 §3 A9 的批准摘要规则，只有登记集合与覆盖缺口清单都与批准版本一致时才以 `registeredOnly` 记录并不阻断；真实失败、`PENDING`、`INVALID` 或登记变化仍阻断 A9。
- A9 文件规模新增存量 ≥800 行文件只减不增检查；检查起点默认取候选提交第一父提交，可用 `--size-base` 显式指定，并限定 `--diff-filter=M`。这样合入后的主线不再把第一父提交侧的历史增长算作候选增量，也不会因新增或重命名文件读取不存在的起点 blob 而把结果变成 `INVALID`。
- [check_layout.py](../../tests/Tools/check_layout.py) 的排除目录改为只检查仓库相对路径的父目录，修复检出目录本身位于 `artifacts/`、`archive/` 或 `Generated/` 下时跳过全部 `.cs` 文件的问题，并补了回归测试。
- [CallbackConcurrencyStressTests.cs](../../tests/Old8Lang.Tests.Backends/Infrastructure/CallbackConcurrencyStressTests.cs) 改为把每个阶段的计算调度到线程池：异步函数按阶段等待 `TaskCompletionSource` 门，在每个 `tick` 回调内打开门并等待 8 个 worker 完成前半段后通过 8 方 `CyclicBarrier`，同时校验 worker 不在 GUI 线程，失败路径释放全部 latch/barrier。`TaskCompletionSourceLangValue` 启用 `RunContinuationsAsynchronously`，避免 IL 模式在 `SetResult` 内联执行续体导致退化为单线程串行；现在三种模式都验证 worker 在后台线程并行推进且与同步回调重叠。
