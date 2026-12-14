# Release 基线

2026-12-14，670bab13，macOS arm64，SDK 11.0.100，net10.0，Release。

- dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-restore 通过 1057/1057。
- dotnet build Old8Lang.slnx -c Release --no-restore 通过，0 警告 0 错误。
- ParserCoreBenchmark 三个 TestData 文件按同一路径直接调用均报 DocComment，已记入 changes/Todo.md。未纳入耗时。
- 使用 git archive 的 Core、Syntax 和 Directory.Build.props 临时副本，控制台直接引用两项目，DOTNET_TieredCompilation=0，单线程。按文件名排序读取 tests/TestFiles/Parser/Syntax，排除 TrimEnd 后以 error 结尾的文件，剩余 108 份均成功，19807 Token。每批逐文件独立解析，预热 20 批，11 组各 20 批取每批耗时中位数。微样例各重复 1000 行，预热 100ms，9 组取中位数。异常由独立一轮 FirstChanceException 统计，计时前取消监听。分配用 GC.GetAllocatedBytesForCurrentThread。
- 分别测 Tokenize、复用 Token 的 new LangParser(tokens, code).ParseProgram()、两者串联。原版复跑一次与构建重叠（全流程 10.126 ms），排除后空闲重跑。实验仅验证可解析与成本，不证明语义等价。未执行原型回归、后端及全量门禁。

| 108 文件 | 分词 ms | 纯解析 ms | 全流程 ms | 全流程 KiB | 内部异常 |
|---|---:|---:|---:|---:|---:|
| 原版 |1.036|3.521|5.157|6939|311|
| A |1.032|2.825|3.950|6330|159|
| B |1.022|2.282|3.338|5631|53|
| 原版复跑 |1.030|3.588|4.718|6939|311|

B 对两次原版全流程约 1.41–1.54 倍，纯解析 1.54–1.57 倍。未覆盖生产输入，以下保留原始微样例数据，各列依次为分词、纯解析、全流程。

~~~text
run 1
=PrintLine(42) 4000tok 1000exc 0.147ms/322KiB 4.655ms/4375KiB 4.973ms/4698KiB 
=PrintLine(x) 4000tok 0exc 0.132ms/312KiB 0.653ms/1002KiB 0.919ms/1315KiB 
=x <- a + 1 5000tok 0exc 0.207ms/508KiB 0.561ms/627KiB 0.873ms/1136KiB 
=PrintLine(x + 1) 6000tok 1000exc 0.249ms/551KiB 5.467ms/4759KiB 5.378ms/5311KiB 
run 2
=PrintLine(42) 4000tok 0exc 0.161ms/322KiB 0.421ms/510KiB 0.618ms/832KiB 
=PrintLine(x) 4000tok 0exc 0.131ms/312KiB 0.671ms/1002KiB 0.923ms/1315KiB 
=x <- a + 1 5000tok 0exc 0.213ms/508KiB 0.566ms/627KiB 0.938ms/1136KiB 
=PrintLine(x + 1) 6000tok 1000exc 0.199ms/551KiB 5.022ms/4759KiB 5.444ms/5311KiB 
run 3
=PrintLine(42) 4000tok 0exc 0.154ms/322KiB 0.393ms/510KiB 0.619ms/832KiB 
=PrintLine(x) 4000tok 0exc 0.134ms/312KiB 0.340ms/455KiB 0.553ms/768KiB 
=x <- a + 1 5000tok 0exc 0.214ms/508KiB 0.501ms/557KiB 0.790ms/1065KiB 
=PrintLine(x + 1) 6000tok 0exc 0.211ms/551KiB 0.520ms/651KiB 0.830ms/1202KiB 
run 5
=PrintLine(42) 4000tok 1000exc 0.153ms/322KiB 4.739ms/4375KiB 5.277ms/4698KiB 
=PrintLine(x) 4000tok 0exc 0.142ms/312KiB 0.693ms/1002KiB 0.960ms/1315KiB 
=x <- a + 1 5000tok 0exc 0.211ms/508KiB 0.569ms/627KiB 0.882ms/1136KiB 
=PrintLine(x + 1) 6000tok 1000exc 0.206ms/551KiB 5.233ms/4759KiB 5.759ms/5311KiB 
~~~

## 后续实施测试计划（完整门禁待执行）

以下命令从仓库根目录运行。原版与最终候选使用相同配置。每项解析改动先执行差分，再按下列顺序验证，前一级失败则停止。共享文件示例取自 manifest.json 的 FILE-IMPORT-001，实施时还需逐个运行阶段 2 固定的热点样例。

```bash
set -e
dotnet build Old8Lang.slnx -c Release
python3 tests/Tools/run_tests.py --profile default --project Parser --configuration Release --gate pr
python3 - <<'PYTHON'
import json, runpy
from pathlib import Path

root = Path("tests/TestFiles/Conformance").resolve()
runner = runpy.run_path(str(root / "run_conformance_tests.py"))
app = str(Path("apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll").resolve())
entries = json.loads((root / "manifest.json").read_text())["entries"]
entry = next(e for e in entries if e["id"] == "FILE-IMPORT-001")
for mode in ("Interpreter", "Il", "Vm"):
    failures = []
    runner["run_entry"]({**entry, "modes": [mode]}, app, root, failures)
    if failures:
        raise SystemExit(str(failures))
    print(mode, "PASS")
PYTHON
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
```

共享样例复用仓库的 run_entry，逐模式创建临时目录、复制资源、替换 {{TEMP_DIR}} 并核对输出与文件副作用。默认档记录 runId、已知失败与新增失败。涉及时间或内存断言的 xUnit 用例标 Category=Performance。

### 性能测量

当前命令为 `dotnet run -c Release --no-build --project Old8Lang.Benchmarks`。无参数时依次运行 ParserCore、CorpusBatch、Hotspot、LargeValid 四组；带 BenchmarkDotNet 参数（如 `--filter`）时经 `BenchmarkSwitcher` 在四个类型中筛选。检查 BenchmarkDotNet 结果中每项的成功状态和样本数。不得把已有 Parse 方法计作纯解析。

- 同机、同一 .NET 运行时、默认分层 JIT、无并行构建。每版至少三次独立进程，交替运行，交换先后顺序。每次保存原始报告，避免覆盖。
- 取各进程整批耗时中位数的中位数，另列最小与最大值。各组波动范围重叠时追加配对复测，收益方向仍不稳定则标记为未证实。若结果接近十倍边界，报告各轮比值，不凭四舍五入认定达标。
- 记录每批分配字节、每文件延迟与异常次数。成功、负例、不同规模分开列示。检查输入翻倍时的耗时增长，出现持续超线性趋势则定位回溯或重复扫描。
- 后续每步追加版本、输入清单哈希、复跑命令、门禁 runId、差异摘要、分词/纯解析/全流程耗时、相对原版及上一步的倍数、保留或撤回理由。

## 计划命令核验

2026-12-14，使用现有 Release 产物单独执行上方 Python 片段。FILE-IMPORT-001 在 Interpreter、Il、Vm 依次通过。仅验证共享样例执行入口，尚未进行优化后回归。

## 阶段 1a：固定语料与哈希

- 差分语料清单 `tests/TestFiles/Parser/Differential/manifest.json`（`parser-differential-manifest v1`，基线 670bab13）：133 个文件、108 个成功、108 份成功文件共 19,807 Token、25 个预期失败，每文件记录 SHA-256。
- 基准输入清单 `tests/TestFiles/Performance/Parser/manifest.json`（`parser-benchmark-inputs v1`）：27 个文件，覆盖 calls-number、calls-expr、assignments、declarations、deep-expression、chain、comments-dense、doc-comments、large-valid，规模 20–5000，每文件记录 SHA-256 与换行数。
- `ParserBenchmarkInputTests` 校验清单格式、27 项哈希、行数与全流程可解析性；27 份输入另用 `dotnet run --project apps/Old8Lang.App -- -s` 逐份通过。
- 清单文件 SHA-256：差分 `ec8871815a99a8ed207468e088682e599c7d527852f749ba608dcbba46f5019e`，基准输入 `3caba05b9394624a20113d637c530145ad9d01dc242ef3ffb672e7b7b75b5971`；按文件名+内容哈希排序后的语料内容哈希分别为 `461dd6fe…f346dc` 与 `1bd5b4cc…979ffb`。
- 基线复现三份失效大文件：`Old8Lang.Benchmarks/TestData/small_script_500.old8`（63:4）、`medium_project_3000.old8`（313:4）、`large_script_5000.old8`（513:4），均报 `DocComment ' 函数 1 的文档注释'` 无法识别；`vm_large_10000.old8` 正常。未修复，按 changes/Todo.md「Parser 性能评估发现」独立跟踪，不纳入耗时。

## 阶段 2a：功能差分保护

- `ParserRecordDumper` 逐文件生成确定性 `parser-record v1`：Token 类型/文本/顺序/行列、文件头指令、文档注释归属、解析后 Token 快照、AST 节点类型/子树顺序/字面量/位置（反射写出并按名称排序）、诊断的阶段/错误码/行/列/Token/消息/源码上下文。
- 基线记录写入 `tests/TestFiles/Parser/Differential/records/` 共 133 份；`ParserDifferentialTests` 在独立进程重放并与记录逐字段比对，成功/失败数量、Token 数与清单一致，原版自比零差异。
- 扰动验证：在磁盘记录中分别修改一处位置字段与一处 `error-code`，测试均检出并定位到首个差异字段；还原后 133 份记录无残留扰动，清单哈希未变。
- 记录只在 `O8_PARSER_GOLDEN_REGEN=1` 时重建，默认测试不会自动覆盖预期。

## 阶段 2b：三模式共享样例与基线门禁

- 共享样例固定为 `tests/TestFiles/Conformance/manifest.json` 的 FILE-IMPORT-001（成功，含文件副作用）与 FILE-ERROR-001（Parse 阶段 SyntaxError，第 4 行）；两者均声明 Interpreter、Il、Vm 三模式。
- 用 670bab13 的 Release 产物执行 `run_conformance_tests.run_entry`：FILE-IMPORT-001 三模式通过（2026-12-14 08:xx 记录）；FILE-ERROR-001 三模式均以非零退出并报 `[SYNTAX_ERROR]`、位置 `(4:16)`，但脚本按文本提取 `exceptionType` 得到 None，与清单 `SyntaxError` 不匹配。CLI 文本不含异常类型名，xUnit FileBridge 通过执行结果对象断言，二者口径不同；以 FileBridge 与七项目默认档为准，脚本这一项不作为门禁。
- 基线 xUnit 档：`Old8Lang.Tests.Parser` 1057/1057 通过（见文首 Release 基线）。
- FileBridge 基线（原版产物，`-c Release --no-build`，2026-12-14 09:03）：`FileConformanceBridgeTests` 7/7 通过，0 失败。

## 阶段 1b：干净基线与十倍预算

**基线修正**　首轮三轮 BDN（原 `artifacts/baseline`，已改名 `artifacts/baseline-mixed-overlap`）与原版/候选源码编辑时间重叠：run2/run3 已包含 3A/3B 改动（`calls-expr-1000` 分配从 5322.62 KiB 降至 1799.84 KiB 即为内部分配差异的旁证），不能作为原版基线。以下为隔离重测：临时把 Syntax 两个文件还原为 HEAD 版本，基准程序、语料、JIT 默认档与 BDN 参数不变；三轮结束后恢复候选源码。

- 版本：524837ef；`git diff 670bab13 HEAD` 仅含 Docs 与 changes，解析器源码与 670bab13 相同。
- 产物：`artifacts/baseline-clean/run{1,2,3}/`（三组各三份报告、CSV 与日志）。
- 命令：三轮独立进程依次运行 `dotnet run -c Release --no-build --project Old8Lang.Benchmarks -- --filter *Parser{CorpusBatch|Hotspot|LargeValid}Benchmark*`；构建、文件读取与哈希核对不计时。

| 108 成功文件 | run1 | run2 | run3 | 中位数 | 最小–最大 | 分配（中位） |
|---|---:|---:|---:|---:|---:|---:|
| 分词 | 577.4 | 573.3 | 580.6 | **577.4 μs** | 573.3–580.6 | 2.61 MB |
| 预分词解析 | 2,334.5 | 2,745.3 | 2,478.6 | **2,478.6 μs** | 2,334.5–2,745.3 | 4.1 MB |
| 全流程 | 3,116.6 | 3,198.1 | 4,135.5 | **3,198.1 μs** | 3,116.6–4,135.5 | 6.71 MB |

- 十倍预算 = 3,198.1 / 10 = **319.8 μs**。单独分词中位数 577.4 μs，已是预算的 1.81 倍；即使解析耗时降为零，全流程上限也只有 **5.54 倍**。这与计划 §4 决策点一致：分词是结构性下限，阶段 3/4 的局部改造无法单独补足十倍差距，必须如实记录剩余差距。
- 有效大文件全流程（三轮中位数）：500 行 122.0 μs（115.5–132.2）；3000 行 779.8 μs（776.1–785.9）；5000 行 1,417.3 μs（1,416.9–1,419.9）。
- 关键热点（三轮中位数）：`calls-number-1000` 4,182.31 μs / 4.69 MB；`calls-expr-1000` 4,539.58 μs / 5.32 MB；`assignments-1000` 507.45 μs / 1.29 MB；`declarations-100` 81.06 μs；`doc-comments-100` 237.91 μs / 646.09 KiB；`chain-500` 42.58 μs。调用类输入的高分配与首轮观察到的 1000 次内部异常一致。
- run3 全流程 4,135.5 μs 明显偏离其余两轮；按计划取三轮中位数的中位数，并在 5a 用原版/候选交替复测核对。完整逐文件数据见报告 CSV 与日志中的 `benchmarkName`。

## 阶段 3A：普通赋值快速路径

- 源码状态：524837ef 加 `StatementParser.Main` 一处分支（`Identifier` 后紧跟 `Assignment` 直接 `ParseSet()`）；`StatementParser.SimpleStatements` 已还原为 HEAD，未含 3B。产物在 `artifacts/stage3a/run{1,2,3}/`，三轮各按 CorpusBatch、Hotspot、LargeValid 三个独立进程执行，命令与 1b 相同（`--filter "*Parser${group}Benchmark*"`）。
- 定向测试：差分 133 份记录零差异，`ParserDifferentialTests` 与 `DocCommentMergeTests` 12/12 通过；Parser 项目除 `CallPathExceptionTests` 的 2 个例外计数用例外 1070/1070 通过。类型注解、解构、成员/索引赋值路径均由差分语料覆盖且未变。
- 测试修正（不改解析行为）：`ExtractTokenSection` 原先保留 `token:`/`token-after:` 前缀，导致 `SuccessfulParses_DoNotMutateTokens` 永远不可能相等；改为剥离前缀后通过。新增的 `DocCommentMergeTests` 期望值改为词法器现有的前导空格值（`" a"`、`" b"` 等），未改词法输出。

| 108 成功文件（三轮中位数） | 原版 | 3A | 变化 | 分配 原版→3A |
|---|---:|---:|---:|---:|
| 分词 | 577.4 μs（573.3–580.6） | 616.7 μs（565.9–633.2） | +6.8%（代码未改，判为环境漂移） | 2.61→2.61 MB |
| 预分词解析 | 2,478.6 μs（2334.5–2745.3） | 2,349.2 μs（2307.3–2478.5） | −5.2%，区间重叠 | 4.10→4.04 MB |
| 全流程 | 3,198.1 μs（3116.6–4135.5） | 3,386.9 μs（3014.5–3625.9） | +5.9%，被分词漂移主导 | 6.71→6.66 MB |

- 关键热点（三轮中位数）：`assignments-100` 51.14→45.64 μs（−10.8%，分配 124.1→117.0 KiB）；`assignments-500` 283.11→250.46 μs（−11.5%，667.8→632.6 KiB）；`calls-expr-100/500/1000` 与 `chain-500` 均在 ±2% 内，符合该改动只影响简单赋值的预期。
- 结论：**保留 3A**。定向收益在独立三轮中方向一致且超出波动，分配稳定下降约 5%；全流程时间因未改动的分词在同一时段漂移 +6.8% 而不能归因于 3A，按计划不作达标依据。有效大文件中位数 779.8→795.2 μs，同样处于环境波动内。
- 共享样例：用 3A 的 Release App 执行 FILE-IMPORT-001，Interpreter、Il、Vm 三模式均 PASS。

## 阶段 3B：调用与声明分流

- 源码状态：524837ef 加 3A、3B；`ParseIdentifierLeftParen` 先扫描配对右括号，仅当其后紧跟 `->` 或 `{`（或括号不配对）才进入原声明试探，其余直接 `ParseFuncRunStatement()`；声明诊断与歧义回退语义不变。产物在 `artifacts/stage3b/run{1,2,3}/`，三轮各按 CorpusBatch、Hotspot、LargeValid 三个独立进程执行，命令与 1b 相同。
- 定向测试：差分 133 份记录零差异；边界 `CallDeclarationBoundaryTests` 9/9（调用语句仍为 FuncRunStatement、无函数体块声明仍为 FuncInit、`f().x <- 1` 与 `f()[0] <- 2` 仍为 SetStatement、调用后跨行块不被吞、跨行声明仍为 FuncInit、缺右括号仍报 SyntaxError）；`DocCommentMergeTests` 12/12；Parser 项目 1081/1081 通过。
- 异常指标：`CallPathExceptionTests` 对 1000 次 `PrintLine(42)` 与 1000 次 `PrintLine(x + 1)` 各统计 FirstChanceException，计数均为 0（原版为 1000/1000）。
- 共享样例：FILE-IMPORT-001 三模式均 PASS。

| 108 成功文件（三轮中位数） | 原版 | 3B | 相对原版 | 分配 原版→3B |
|---|---:|---:|---:|---:|
| 分词 | 577.4 μs（573.3–580.6） | 594.4 μs（576.0–622.4） | +2.9%，区间重叠 | 2.61→2.61 MB |
| 预分词解析 | 2,478.6 μs（2334.5–2745.3） | 1,135.8 μs（1082.4–1373.2） | **2.18×** | 4.10→2.90 MB（−29.3%） |
| 全流程 | 3,198.1 μs（3116.6–4135.5） | 1,905.1 μs（1894.3–1937.3） | **1.68×** | 6.71→5.51 MB（−17.9%） |

- 关键热点（三轮中位数）：`calls-number-1000` 4,182.31→551.62 μs（7.58×），分配 4.69 MB→1275.1 KiB（−73.4%）；`calls-expr-1000` 4,539.58→713.78 μs（6.36×），分配 5.32 MB→1799.8 KiB（−67.0%）；`declarations-100` 81.06→80.80 μs；`chain-500` 42.58→42.70 μs。`assignments-100` 51.14（原版）→45.64（3A）→56.59 μs（45.28–59.42 波动），`assignments-500` 250.46→252.02 μs，分配 117.0/632.6 KiB 与 3A 完全相同，该路径未被 3B 触及，判为环境漂移。`doc-comments-100` 237.91→212.09 μs（169.15–236.21），分配 646.1 KiB 不变，列为阶段 4 候选。
- 有效大文件全流程（三轮中位数）：500 行 122.0→110.9 μs；3000 行 779.8→773.8 μs；5000 行 1417.3→1446.1 μs（波动内）。
- 结论：**保留 3B**。异常回退消除带来 1.7–2.2× 的语料收益和 6–8× 的调用热点收益，方向在三个独立进程、两个规模维度上一致，分配同步下降，且差分与边界零回归。
- 3C 决策（依据上述剖析）：`calls-expr-1000` 与 `calls-number-1000` 仍是绝对耗时最高的热点；源码核对确认 `Identifier(...)` 语句先在左值推测中被 `ParsePrimary`/`ParseDotExpr` 完整解析一次，未发现赋值后又回到 `ParseIdentifierLeftParen` 重新解析。符合计划「剖析仍显示明显重复」的条件，进入 3C：先按调用直派，若调用尾部仍残留 `<-` 或类型注解冒号则回退 `ParseSet`。

## 阶段 3C：调用语句消除重复构树

- 源码改动：`StatementParser.Main` 在左值推测前加 `Identifier + LeftParen` 直派；`ParseIdentifierLeftParen` 返回 `FuncRunStatement` 后若尾部残留 `Assignment` 或 `Colon`，回退到保存索引并走 `ParseSet`，其余情况直接返回。声明、`f().x <- 1`、`f()[0] <- 2`、`f().x: int <- 1`、调用后跨行块与缺右括号仍走原路径或等价路径。
- 定向测试：差分 133 份零差异；边界 `CallDeclarationBoundaryTests` 10/10（新增调用结果带类型注解赋值仍为 SetStatement）；Parser 项目 1082/1082 通过；FILE-IMPORT-001 三模式均 PASS。
- 产物：`artifacts/stage3c/run{1,2,3}/`，命令同 1b。

| 108 成功文件（三轮中位数） | 3B | 3C | 相对 3B | 相对原版 | 分配 3B→3C |
|---|---:|---:|---:|---:|---:|
| 分词 | 594.4 μs | 589.4 μs（573.2–593.2） | 代码未改 | 代码未改 | 2.61→2.61 MB |
| 预分词解析 | 1,135.8 μs | 1,004.7 μs（984.2–1004.9） | **−11.5%** | **2.47×** | 2.90→2.62 MB |
| 全流程 | 1,905.1 μs | 1,774.9 μs（1740.3–1894.2） | **−6.8%** | **1.80×** | 5.51→5.23 MB |

- 关键热点（三轮中位数）：`calls-number-1000` 551.62→396.40 μs（−28.1%），分配 1275.1→900.1 KiB；`calls-expr-1000` 713.78→515.11 μs（−27.8%），分配 1799.8→1292.0 KiB；`calls-expr-500` 351.33→260.10 μs；`calls-number-500` 219.27→146.94 μs。相对原版，两个 1000 规模调用热点分别为 10.55× 与 8.81×（仅热点，不代表整体）。
- 未触及路径：`assignments-100/500/1000` 45.43/249.41/482.06 μs 与 3A/3B 一致；`chain-500` 42.50 μs；`declarations-100` 78.90 μs。`doc-comments-100` 155.96 μs（154.30–221.76），分配 646.1 KiB 三轮完全相同，波动大且分配未变。
- 结论：**保留 3C**。调用热点稳定下降约 28%，预分词语料 −11.5%，分配 −9.7%，方向在三个独立进程一致；差分、边界、全项目与三模式零回归。

## 阶段 4a：重新采集热点并按成本排序

2026-12-14，基于 3C 三轮中位数（同机默认 JIT）。整批 108 文件：分词 589.4 μs（占全流程 1,774.9 μs 的 33%）、纯解析约 1,004.7 μs（57%）、预分词解析中的分配 2.62 MB、全流程 5.23 MB。分段中位数相加比全流程低约 11%，来自三轮独立进程的温漂，不作为加和口径。

| 排序 | 热点（规模） | 全流程 μs | 分配 KiB | 单位成本 |
|---:|---|---:|---:|---|
| 1 | calls-expr-1000 | 515.11 | 1292.0 | 0.52 μs/调用 |
| 2 | assignments-1000 | 482.06 | 1221.8 | 0.48 μs/赋值 |
| 3 | calls-number-1000 | 396.40 | 900.1 | 0.40 μs/调用 |
| 4 | calls-expr-500 | 260.10 | 667.7 | 0.52 μs/调用 |
| 5 | assignments-500 | 249.41 | 632.6 | 0.50 μs/赋值 |
| 6 | declarations-200 | 187.67 | 602.0 | 0.23 μs/声明 |
| 7 | doc-comments-100 | 155.96 | 646.1 | 1.56 μs/行、6.3 KiB/行 |
| 8 | calls-number-500 | 146.94 | 455.8 | 0.29 μs/调用 |
| 9 | comments-dense-200 | 107.37 | 254.2 | — |
| 10 | doc-comments-50 | 94.82 | 327.8 | 1.90 μs/行、6.6 KiB/行 |

- 结论：解析时间集中在调用与赋值两类语句，分配上 `doc-comments` 的每行成本最高（6.3–6.6 KiB/行，远高于调用的 1.2–1.3 KiB/行），且其分配在 3B/3C 中完全未变，列为 4b 第一项。`SourceLines` 目前由构造函数立即 `Split('\n')`，只在错误路径被读取（`LangParser`、`ParserBase`），成功路径的分配占比待独立测量；按计划保留为 4b 第三项。Token 列表扩容列为第二项，小文件与长字符串需分开核对。

## 阶段 4b：注释合并、列表容量、源码行切分

每项先跑差分与定向测试；分配数据在独立进程间可复现到字节，作为筛选主证据，时间只作方向参考，最终复测留到审核修复后的 5a。

### 4b-1 文档注释合并

- 改动：`MergeDocCommentsWithTokens` 仅在 Token 上一行确有文档注释时才分配临时列表，避免为每个 Token 创建空 `List`；绑定顺序不变。计划要求的同行多 Token、断开注释组、文件尾分别由 `DocCommentMergeTests` 的对应用例覆盖，差分 133 份与 Parser 1082/1082 通过。
- 筛选（`artifacts/stage4b-docmerge/run1`）：`doc-comments-100` 分配 646.1→630.5 KiB（−2.4%），50/25 规模 327.8→320.0、168.7→164.8 KiB；时间在 154–222 μs 区间内摆动；语料 108 文件分配与 3C 相同（语料内文档注释很少）。
- 结论：**保留**。严格减少分配、零行为变化，但对整体不是主要杠杆。

### 4b-2 Token 列表扩容

- 探针（引用 `Old8Lang.Core` 的 Release 控制台，直接对 108 份成功文件分词）：字符 97,339、Token 19,807；默认倍增扩容总分配 **1,406.6 KiB**，按精确数量一次性预分配为 464.2 KiB；字符/Token 比最小 2.33、p10 3.40、中位 4.82、最大 14.78。
- 按 `code.Length / 4` 预分配在本语料为 582.6 KiB、超出精确值 118.4 KiB，但该启发式在长字符串或大段注释文件上会无界过度分配（一个 1 MB 单字符串文件会预留约 6 MB 引用数组）；精确预分配需要预扫描，CPU 成本大于节省的分配；`TokenListPool` 不能用于此路径，因为 Token 列表在解析结束后仍被记录与测试读取。
- 结论：**放弃**，保留默认扩容。符合计划「拒绝为短输入/不确定输入过度预分配」。

### 4b-3 SourceLines 延迟切分

- 探针：108 份成功文件 `Split('\n')` 共分配 **334.4 KiB**；访问方仅为 `LangParser` 与 `ParserBase` 的错误上下文构造。
- 改动：`ParserContext` 构造函数不再立即切分，`SourceLines` 改为首次访问时计算；空源码仍返回空数组。
- 验证：差分 133 份零差异（其中 25 份错误用例覆盖源码上下文行），Parser 1082/1082。
- 筛选（`artifacts/stage4b-sourceLines/run1`，含 4b-1）：预分词解析分配 2682.9→**2345.0 KiB**（−337.9 KiB，−12.6%，与探针 334.4 KiB 吻合），全流程 5355.5→5017.6 KiB（−6.3%）；大文件 5000 行 3346.8→3092.3 KiB；热点节省随行数增长（`assignments-1000` −70.5 KiB、`doc-comments-100` −39.0 KiB 含 4b-1）。筛选轮时间 975.2/1748.6 μs，方向有利但为单进程，不作结论。
- 结论：**保留**。唯一风险是错误路径行为，已由差分与全项目测试覆盖。

## 阶段 5a/5b：审核前状态（历史，2026-12-14）

按用户要求，七项目默认档门禁、性能档门禁与最终原版/候选交替复测推迟到 agy 审核与修复循环之后，本轮不执行。审核前已完成：

| 项目 | 状态 |
|---|---|
| Release 解决方案构建 | 通过（0 警告 0 错误） |
| 差分记录 133 份 | 零差异 |
| Parser 项目 | 1082/1082 |
| Conformance FILE-IMPORT-001 | Interpreter / Il / Vm 三模式 PASS（最终候选产物） |
| FileBridge（含 FILE-ERROR-001） | Conformance 项目内 7/7 通过 |
| 定向边界 `CallDeclarationBoundaryTests` | 10/10 |
| `BenchmarkArgumentParserTests`（基准 CLI 参数） | 21/21 |
| 资源索引 `refresh_resource_index.py --check` | 通过（1241 文件；仅登记本次新增 Parser/Performance 资源，15 处既有条目被整文件重写误翻的 `New→Migrated` 已撤回） |

- 累计（最终候选单轮筛选对比 1b 原版三轮中位数；待审核后正式交替复测）：全流程 3,198.1→1,748.6 μs（**1.83×**），预分词解析 2,478.6→975.2 μs（2.54×），全流程分配 6.71→5.02 MB（−25.2%）。调用热点相对原版 8.81–10.55×，仅作热点证据。
- 十倍差距：十倍预算 319.8 μs；分母词单独 577.4 μs，即使解析降为零也只能到约 **5.54×**。当前全流程 1,748.6 μs 约为原版 1.83×，未达十倍，后续需另行设计分词与表达式解析改造，并沿用本计划功能门槛。

### 补充边界核验（审核前，2026-12-14）

- 差分语料未覆盖的 36 个调用/括号/文档注释与词法边界片段，用同一 `parser-record v1` dumper 在候选与 524837ef 原版 worktree（解析器源码与 670bab13 相同）上分别生成记录：**36/36 逐字节一致**（23 成功 / 13 失败），错误类型、错误码、行列、Token、消息与源码上下文全同。
- 覆盖：不平衡调用括号（`foo(`、`foo(1`、`foo(bar(1)`、尾逗号）、`foo(1) <- 2`、`foo(1): int <- 2`、`foo(1) -> 2`、`foo(1) + 2`、`foo(1) |>`、调用结果成员/索引/带注解赋值、`foo()()`、调用后跨行块、文档注释夹在 `)` 与 `{`/`->` 之间及参数列表内、`x <-` 缺右值、单标识符；另补计划 §2 要求的 CRLF（普通/文档注释/错误位置）、Unicode 字符串与注释、Unicode 标识符报错、连续空行、文件尾孤立文档注释、分号与文档注释混排。
- 片段与候选记录存于 `artifacts/edge-probe/`，复跑说明见其 README。

### 交接状态（2026-12-14）

- 工作树 12 个修改 + 9 组未跟踪文件，源码改动 Parser 57 行、Core 51 行、Benchmarks 78 行；`git diff --check` 干净。未提交。
- 新测试/基准设施的路径解析均为向上查找 `Old8Lang.slnx`（`ResourceLocator.RepositoryRoot`、`ParserBenchmarkCorpus.FindRepositoryRoot`），不依赖测试宿主当前目录，可安全用于 `run_tests.py` 门禁。
- 七项目默认档、性能档与交替复测按约定在 agy 审核修复后执行，届时补勾 task.md 5a/5b 并更新本节数据。

## agy 审核修复（2026-12-14，已复审通过）

逐项核实结果与采纳/拒绝理由如下；六项均采纳，其中第 3、4 项按仓库行为收紧了 agy 建议。

| 项 | 结论 | 处理与依据 |
|---|---|---|
| 1 高：基准每迭代读盘 | 采纳 | `ParserCorpusBatchBenchmark` 早已用 `CorpusFile.Source`；`ParserHotspotBenchmark` / `ParserLargeValidBenchmark` 原先在 `FullPipeline` 内 `ReadInput`。两者加 `[GlobalSetup]` 缓存 `_source`，计时与分配不再含磁盘 I/O。`--filter "*ParserHotspotBenchmark*" --job Dry` 冒烟退出码 0。 |
| 2 高：金标准黑盒与版本硬编码 | 采纳 | 确认 v1 记录含 `<System.Collections.Generic.KeyValuePair\`2[[Old8Lang.AST.LangExpression, Old8Lang.Syntax, Version=1.0.0.0, …]]>` 与 `System.ValueTuple` 占位，133 份中 24 份带程序集版本。`ParserRecordDumper` 升为 `parser-record v2`：`ITuple` 递归展开、`KeyValuePair` 输出 `Key=/Value=`、其余类型用不含版本的类型名。v2 记录中 `KeyValuePair(` 56 处、`ValueTuple(` 37 处；剩余 `Version=` 仅是文档注释 AST 字段 `Version=null`（2 份），非类型名。 |
| 2 继续：金标准重生成 | 采纳 | 用 v2 dumper 在 670bab13 基线 worktree 与候选分别生成 133 份记录，**133/133 字节一致**；仓库金标准取基线产物，manifest 未变（语料未变）。36 个补充边界片段同样 v2 重生成，**36/36 字节一致**，`artifacts/edge-probe/records` 与 README 已同步。`resource-index.json` 仅更新这 133 条记录的 `sha256/bytes/lastLine`，保留 `oldPath/candidateOwner/role/reviewState` 与 summary；`refresh_resource_index.py --check` 通过（1241 文件）。 |
| 3 中：3C 回退过宽/死代码 | 采纳并收紧 | 预审版「先按调用解析、尾部残留 `<-`/`:` 再回退」在 `foo(1) \|> bar() <- 2`、`foo().x \|> bar <- 2`、`foo(1): 2 <- 3`、`foo(1):` 上产生与基线不同的诊断。改为左值推测前的配对括号扫描：仅当 `)` 后不是 `<-`、`:`、`.`、`[`、`->`、`{` 时直派 `ParseFuncRunStatement`；命中任后缀回到原左值/声明路径。基线探针的 `<-` 列 16/15 与 `:` 列 6 诊断已由新增用例锁定。原「尾部残留回退」块已删除；后置 `Identifier && LeftParen` 分派保留且重新可达（歧义输入必经），不存在遗留死代码。 |
| 4 中：调用解析仍在 try 内 | 采纳（防御性） | `isAfterAssignment` 与 `CouldBeFunctionDeclaration` 判断移到 `try` 之前，`ParseFuncRunStatement` 不再位于声明试探的捕获范围。自行探针未能构造出旧代码真正「吞掉调用解析异常再重解析」的可达输入：`foo(,)`、`foo(1,)`、`x <- foo(,)` 在基线与候选都是原始异常抛出一次；基线多出的异常来自合法调用的声明试探。改动保留为结构性收紧，新增用例锁定「非法调用只抛一次、无被吞后重解析」。 |
| 5 低：基准退出码 | 采纳 | `RunDefaultParserBenchmarks` 收集 `BenchmarkSwitcher.Run` 返回的 Summary；无匹配与 `HasCriticalValidationErrors` 均返回 1。实测 `--filter "FullyQualifiedName~NoSuchBenchmark"` 退出码 1 并输出「没有匹配的基准用例」；匹配的 Dry 运行退出码 0。`BenchmarkArgumentParserTests` 21/21。 |
| 6 低：测试静态状态与换行 | 采纳 | `CallPathExceptionTests` 计数改为局部 `events`/`unique`，用 `ReferenceEqualityComparer` 按对象去重（FirstChance 事件会把 rethrow 重复计入），并用局部 `collecting` + 当前线程 ID 过滤并行噪声，无静态状态。新增 `.gitattributes` 将 `tests/TestFiles/Parser/Syntax/**`、`Parser/Differential/**`、`Performance/Parser/**` 固定为 `text eol=lf`；检查三组现有文件（records 133、Performance/Parser 28、Syntax 135）均无 CRLF。 |

### 修复后定向验证（未跑七项目/性能门禁）

| 检查 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx -c Release` | 通过，0 警告 0 错误 |
| 差分套件（`FullyQualifiedName~Differential`） | 29/29 |
| `CallDeclarationBoundaryTests` | 16/16（新增调用管道语句、`foo(): int <- 2`、冒号 2 例、管道后赋值 2 例） |
| `CallPathExceptionTests` | 4/4（合法调用 0 事件；非法调用按对象去重 1 次） |
| Parser 项目 | 1090/1090 |
| `BenchmarkArgumentParserTests` | 21/21 |
| 零匹配基准冒烟 | 退出码 1，提示无匹配用例 |
| Hotspot 基准 Dry 冒烟 | 退出码 0，`GlobalSetup` 缓存生效 |
| 资源索引 `--check` | 通过（1241 文件） |
| `git diff --check` | 干净 |

### 复审交接状态（2026-12-14）

- 按用户要求，本轮仍不执行七项目默认档、性能档与最终交替复测，也不提交；六项修复、补测试与文档更新已就绪，等待复审。
- 性能结论不变：审核前最终候选单轮筛选全流程 1,748.6 μs（原版 3,198.1 μs，1.83×）；十倍预算 319.8 μs 与分词下限 577.4 μs 的结构性差距需另行设计词法与表达式解析改造。

## agy 第二轮复审修复（2026-12-14，已复审通过）

本轮只处理复审遗留的 2 项，第一轮已通过的其余 4 项未改动。

### 遗留 1：调用直派排除列表漏 `QuestionDot` / `LeftParen`

- 复现（`v2` 记录，基线 670bab13 vs 候选）：`getObj()(1).x <- 1`、`getArr()(1)[0] <- 2` 基线均成功解析为赋值，候选误派调用后在 `<-` 报“无法识别的主表达式类型 'Assignment'”（列 14/15）；`foo()?.bar <- 1` 基线在 `?.` 列 5 报专门诊断“安全成员访问 '?.' 不能作为赋值目标；它只用于读取，赋值请使用普通成员访问 '.'”，候选退化为 `<-` 列 11 的通用错误。
- 修复：直派条件在 `<-`、`:`、`.`、`[`、`->`、`{` 之外补 `?.` 与 `(`，与 `ParseDotExpr` 实际消费的后缀（`.`、`?.`、`[`、`(`）及声明延续对齐；命中后缀仍走原左值推测/声明路径。
- 验证：三个片段修复后与基线 **3/3 字节一致**（两例 `result: ok` 为 SetStatement，一例保留专门诊断）；36 个补充边界片段重跑 **36/36 字节一致**；差分套件 32/32；`CallDeclarationBoundaryTests` 19/19（新增调用结果再调用后的成员/索引赋值 2 例、安全成员赋值诊断 1 例）；Parser 项目 1093/1093。

### 遗留 2：`--help`/`--list` 被误判零匹配

- 修复：`BenchmarkArgumentParser.IsInformationRequest` 识别 `--help`、`-h`、`--list`（大小写不敏感）；`RunDefaultParserBenchmarks` 在摘要为空时，信息类参数返回 0，其余零匹配仍输出“没有匹配的基准用例”并返回 1。未扩展识别 `--version` 等未在复审范围内的参数。
- 回归测试：`BenchmarkArgumentParserTests` 新增 6 个 `IsInformationRequest` 用例（help、-h、--list flat/tree 为真；filter、空参数为假），集成项目 27/27。
- 实际 CLI 验证（Release，逐个顺序执行）：`--help` 退出 0、`-h` 退出 0、`--list flat` 退出 0、`--list tree` 退出 0，四者输出均不含“没有匹配”错误；`--filter "FullyQualifiedName~NoSuchBenchmark"` 退出 1 且给出该错误。

### 第二轮验证汇总

| 检查 | 结果 |
|---|---|
| Release 构建 | 通过，0 警告 0 错误 |
| 新后缀片段基线对照 | 3/3 字节一致 |
| 36 个边界片段基线对照 | 36/36 字节一致 |
| 差分套件 | 32/32 |
| `CallDeclarationBoundaryTests` | 19/19 |
| Parser 项目 | 1093/1093 |
| `BenchmarkArgumentParserTests` | 27/27 |
| CLI `--help`/`-h`/`--list flat`/`--list tree` | 均退出 0，无零匹配报错 |
| CLI 零匹配 `--filter` | 退出 1，提示无匹配用例 |
| `git diff --check` | 干净 |

- 按约定仍未执行七项目默认档、性能档与最终交替复测，未提交；等待复审。

## 阶段 5a/5b：最终交替复测与结论（2026-12-14）

前置门禁：agy 最终复审通过；七项目默认档与性能严格档已由用户执行通过，runId `20261214T024430Z-605d4689`（默认档）、`20261214T024603Z-f7a451d5`（性能档）。

### 测量设置与一致性

- 机器与运行时：Apple M4 / macOS 27.2.1（Darwin 27.2.0）/ .NET 10.0.0 / BenchmarkDotNet 0.15.8，默认分层 JIT，无并行构建。18 份报告头与 Job 完全一致：`MinIterationTime=200ms, IterationCount=8, WarmupCount=3, LaunchCount=1`。
- 原版：`/private/tmp/o8-parser-baseline-670bab13` worktree。worktree HEAD 为 524837ef，`git diff --stat 670bab13 524837ef -- Old8Lang.Core Old8Lang.Syntax Old8Lang.Benchmarks` 为空，即解析器/基准工程源码与 670bab13 逐文件一致；两个 commit 的差异只有 `changes/` 文档与 `changes/Todo.md`。基线 worktree 的 Core/Syntax `git status` 为空。
- harness 对齐：基线 worktree 的 `ParserCorpusBenchmark.cs` 原先缺少 `[GlobalSetup]` 缓存（每迭代读盘），已同步为与候选相同的测量代码；`ParserBenchmarkCorpus.cs`、`BenchmarkProgram.cs`、`BenchmarkArgumentParser.cs` 同步后逐字节一致。同步只改基准设施，不改解析器。
- 输入一致：`tests/TestFiles/Parser/Syntax` 135 个文件、`tests/TestFiles/Performance/Parser` 28 个文件逐文件 SHA-256 相同，`tests/TestFiles/Parser/Differential/manifest.json` 相同。133 份 golden record 文本只因 v1/v2 dumper 格式不同而不同，基准运行不读取这些文件（运行时只校验 Syntax 哈希、Performance 清单和差分 manifest）。
- 构建注意：基线 worktree 必须用规范路径 `/private/tmp/...` 构建；经 `/tmp` 符号链接调用时 NuGet 会静默丢弃 ProjectReference，导致基准工程无法编译。两版最终构建均 0 错误。
- 命令：每版每组一个独立进程，共 18 个进程；`<tree>` 分别为两棵树根，`-a` 为每个进程独立的原始产物目录：

```bash
dotnet run -c Release --no-build --project <tree>/Old8Lang.Benchmarks -- \
  --filter "*ParserCorpusBatchBenchmark*" -a <process-artifacts>
# 另两组把 filter 换成 "*ParserHotspotBenchmark*"、"*ParserLargeValidBenchmark*"
```

- 顺序：run1 原版→候选，run2 候选→原版，run3 原版→候选；每次进程的 CSV、Markdown 与 BDN 日志单独保存，未覆盖。
- 产物：`artifacts/final-5a/{run1,run2,run3}/{baseline,candidate}/`（每进程一份报告与日志），汇总见 `manifest.csv`、`summary.json`、`environment.txt`。

### 成功状态与样本数

| 检查 | 结果 |
|---|---|
| 进程退出码 | 18/18 = 0 |
| 数据行数 | CorpusBatch 3/3、Hotspot 24/24、LargeValid 3/3（每版每轮均齐） |
| BDN `NA` / `Benchmarks with issues` | 0 / 0 |
| 迭代与预热 | 全部 8 次迭代、3 次预热、LaunchCount 1 |
| 报告文件 | 18 份 CSV、18 份 Markdown、18 份 HTML、18 份 BDN 日志，运行时均为 `.NET 10.0` |

### 108 文件语料（三轮中位数）

| 指标 | 原版（最小–最大） | 候选（最小–最大） | 中位倍率 | 同 run 号逐对比率 |
|---|---:|---:|---:|---|
| 分词 | **592.2 μs**（568.8–615.9） | **597.5 μs**（578.6–621.0） | 0.99× | 1.03 / 0.92 / 1.02 |
| 预分词解析 | **2,365.5 μs**（2,351.5–2,375.1） | **968.2 μs**（934.9–1,513.2） | **2.44×** | 2.43 / 1.57 / 2.53 |
| 全流程 | **3,223.3 μs**（3,046.7–3,870.9） | **1,719.2 μs**（1,684.4–2,905.9） | **1.87×** | 1.77 / 1.91 / 1.33 |

| 分配（三轮中位） | 原版 | 候选 | 变化 |
|---|---:|---:|---:|
| 分词 | 2.61 MB | 2.60 MB | −0.4% |
| 预分词解析 | 4.10 MB | 2.29 MB | **−44.1%** |
| 全流程 | 6.71 MB | 4.90 MB | **−27.0%** |

- 分词未改代码，两版中位数差 0.9%，属噪声范围；这同时说明全流程收益来自解析路径，而非测量口径变化。

### 热点输入（三轮中位数，24 项）

| 输入 | 原版 | 候选 | 倍率 | 分配 原版→候选 |
|---|---:|---:|---:|---:|
| calls-expr-100 | 394.0 μs | 33.2 μs | 11.86× | 0.52→0.12 MB |
| calls-expr-500 | 2,154.3 μs | 209.6 μs | 10.28× | 2.56→0.57 MB |
| calls-expr-1000 | 4,318.6 μs | 479.9 μs | 9.00× | 5.11→1.11 MB |
| calls-number-100 | 379.0 μs | 25.4 μs | 14.95× | 0.46→0.08 MB |
| calls-number-500 | 1,925.0 μs | 122.5 μs | 15.72× | 2.26→0.38 MB |
| calls-number-1000 | 4,089.3 μs | 326.0 μs | 12.54× | 4.51→0.76 MB |
| assignments-1000 | 476.7 μs | 397.5 μs | 1.20× | 1.17→1.03 MB |
| doc-comments-100 | 136.9 μs | 115.5 μs | 1.19× | 0.60→0.56 MB |
| chain-500 | 30.4 μs | 30.3 μs | 1.01× | 0.13→0.13 MB |
| deep-expression-25 | 4.1 μs | 4.2 μs | 0.98× | 0.01→0.01 MB |

- 调用类 6 个规模点全部落在 **9.00–15.72×**，逐轮比值方向一致（例如 calls-expr-1000 为 8.88/8.94/9.12×，calls-expr-500 为 10.25/10.05/10.30×）。
- 24 项求和 14,701.8→2,475.3 μs（5.94×，被两个 1000 规模调用主导，不能当作整体收益）；逐项倍率中位数 1.10×，范围 0.98–15.72×。非调用路径在 0.98–1.20× 内，均为噪声或小幅分配收益，未见回退。

### 有效大文件（三轮中位数）

| 输入 | 原版 | 候选 | 倍率 | 分配 原版→候选 |
|---|---:|---:|---:|---:|
| large-valid-500 | 99.7 μs | 92.5 μs | 1.08× | 0.33→0.29 MB |
| large-valid-3000 | 699.2 μs | 643.0 μs | 1.09× | 2.14→1.94 MB |
| large-valid-5000 | 1,321.8 μs | 1,068.6 μs | 1.24× | 3.07→2.75 MB |
| 合计 | 2,124.2 μs | 1,803.8 μs | 1.18× | — |

### 波动与异常迭代

- 三轮全流程均值分别是原版 3,046.7 / 3,223.3 / 3,870.9 μs，候选 1,719.2 / 1,684.4 / 2,905.9 μs；逐对比率 1.77 / 1.91 / 1.33×。总体倍率按计划取三轮中位数的中位数，为 **1.87×**。
- 三处高波动来自进程内个别慢迭代（BDN StdDev 高，但 8 次迭代齐全、无验证错误）：候选 run2 预分词解析 1,513.2 μs（±485.2；其余两轮 968.2±70.6、934.9±57.0），候选 run3 全流程 2,905.9 μs（±728.6），原版 run3 全流程 3,870.9 μs（±891.9）。同轮的分词均无异常，且中位数不受单轮离群影响。
- 若按逐轮比值报告，全流程范围为 **1.33–1.91×**；无论取中位还是逐轮值，都远低于十倍，结论不受噪声影响。

### 5b 结论

- **兼容性零回归**：agy 最终复审通过；七项目默认档与性能严格档通过（runId 见上）；最终候选的差分 133 份零差异、36 个补充边界片段逐字节一致、`CallDeclarationBoundaryTests` 19/19、Parser 项目 1093/1093、`BenchmarkArgumentParserTests` 27/27。5a 只做测量，未改源码。
- **累计加速比**：全流程 **1.87×**（3,223.3→1,719.2 μs），纯解析 **2.44×**（2,365.5→968.2 μs），全流程分配 **−27.0%**，预分词解析分配 **−44.1%**；调用热点局部 **9.00–15.72×**。
- **未达标项**：十倍目标未达到。按原版全流程中位数，十倍预算为 **322.3 μs**；分词单独为 592.2 μs，即使解析降为零，全流程上限也只有 **5.44×**。因此 10× 不可能靠继续优化解析路径补足，必须另行设计分词与整体构树方案。
- **后续决策**：保留 3A、3B、3C、4b-1、4b-3；本 change 以 1.87× 的真实结果收尾，不把调用热点的 9–15× 当作整体十倍。若继续追十倍，另立 change 先解决 tokenizer 的结构性成本与表达式解析的数据结构，再沿用本计划的差分与门禁流程。
