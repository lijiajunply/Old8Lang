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

当前命令为 `dotnet run -c Release --no-build --project Old8Lang.Benchmarks`。默认入口运行 ParserCoreBenchmark 整组，检查 BenchmarkDotNet 结果中每项的成功状态和样本数。阶段 1 补齐整批基准后再用该入口正式对比。不得把已有 Parse 方法计作纯解析。

- 同机、同一 .NET 运行时、默认分层 JIT、无并行构建。每版至少三次独立进程，交替运行，交换先后顺序。每次保存原始报告，避免覆盖。
- 取各进程整批耗时中位数的中位数，另列最小与最大值。各组波动范围重叠时追加配对复测，收益方向仍不稳定则标记为未证实。若结果接近十倍边界，报告各轮比值，不凭四舍五入认定达标。
- 记录每批分配字节、每文件延迟与异常次数。成功、负例、不同规模分开列示。检查输入翻倍时的耗时增长，出现持续超线性趋势则定位回溯或重复扫描。
- 后续每步追加版本、输入清单哈希、复跑命令、门禁 runId、差异摘要、分词/纯解析/全流程耗时、相对原版及上一步的倍数、保留或撤回理由。

## 计划命令核验

2026-12-14，使用现有 Release 产物单独执行上方 Python 片段。FILE-IMPORT-001 在 Interpreter、Il、Vm 依次通过。仅验证共享样例执行入口，尚未进行优化后回归。
