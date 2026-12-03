# 评审验证记录

日期：2026-12-03。工作目录：仓库根。SDK：`dotnet --version` → `11.0.100`；目标框架仍是 net10.0。未用本机 SDK 版本推断项目语言版本。

## 解决方案构建基线

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -v:minimal
```

结果：退出码 0，0 错误、2 警告，耗时 9.40 秒。显式关闭增量跳过以取得实际编译诊断；`--no-restore` 使用现有依赖，不代表干净机器的还原验证。

| 文件 | 位置 | 诊断 |
| --- | --- | --- |
| Old8Lang.Runtime/Debugging/DebugValueAccess.cs | 211:44 | CS8604，IDictionary.Contains 键可能为 null |
| Old8Lang.Runtime/Debugging/DebugExpressionEvaluator.cs | 735:44 | CS8604，同上 |

## 测试工程 nullable 覆盖探测

```bash
dotnet build Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore --no-incremental -p:Nullable=enable -v:minimal
```

结果：退出码 0，0 错误、240 警告，耗时 9.03 秒。其中 Runtime 原有 2 条，Tests 新增暴露 238 条。命令行覆盖只用于探测，未修改 csproj。日志中编译输出与末尾汇总重复出现的诊断按“文件、行、列、代码、消息”去重。

| 诊断 | Tests 条数 |
| --- | ---: |
| CS8602 可能解引用 null | 106 |
| CS8600 可能为 null 的值转换为非空类型 | 94 |
| CS8604 可能传入 null 参数 | 14 |
| CS8625 null 传入非空引用类型 | 14 |
| CS8605 可能取消装箱 null | 9 |
| CS8601 可能赋值 null | 1 |
| 合计 | 238 |

详表见 [nullable-diagnostics.tsv](nullable-diagnostics.tsv)。这些是编译器诊断，未逐条判定为产品缺陷；故意传 null 的负向测试需另行分类。

## 语言版本与配置

```bash
dotnet msbuild Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj -getProperty:LangVersion,Nullable,TargetFramework
dotnet msbuild Old8Lang.Runtime/Old8Lang.Runtime.csproj -getProperty:LangVersion,Nullable,TargetFramework
```

实测 LSP 为 13 / enable / net10.0；Runtime 为 14.0 / enable / net10.0。全部 22 个 csproj 的静态扫描确认 Tests 为 annotations，其余为 enable。

## 覆盖与限制

使用 `git ls-files '*.cs'` 排除 archive 后分组扫描：生产 1,002 文件、Tests 639 文件、Benchmarks 39 文件，共 1,680 文件。正则统计仅用于寻找候选，人工核查支持 design.md 中的具体结论。

本次仅新增评审文档和诊断清单，未修改实现、未运行 xUnit 或四模式脚本、未运行性能基准。因此不声称功能/性能回归通过，也不将静态风险描述为已复现故障。后续实施按 plan.md 补行为、流分析和兼容性验证。

两条 Runtime 警告属于本次 NRT 评审范围，已在本 change 立项；未发现需另增到 changes/Todo.md 的无关测试故障。期间的外部 HttpWebClient.cs 修改不属于本次交付。


## 未使用变量等专项检查（2026-12-03 追加）

```bash
dotnet format style Old8Lang.sln --no-restore --verify-no-changes --diagnostics IDE0059 IDE0060 IDE0051 IDE0052 IDE0064 --severity hidden --report /tmp/old8-unused-format-report --verbosity minimal
```

退出码 2，表示 verify 检测到可修复诊断，未应用修复。报告包含 245 条诊断，涉及 158 个文件。

随后使用外置 globalconfig/targets 开启同样五条规则：

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -p:EnforceCodeStyleInBuild=true -p:CustomAfterMicrosoftCommonTargets=/tmp/old8-unused-review.targets -v:minimal
```

退出码 0，0 错误、247 警告（245 条指定 IDE 诊断 + 原有 2 条 CS8604），耗时 19.25 秒。IDE 清单与 format 报告按文件、行、列、规则核对完全一致；这比以文本引用计数猜测变量是否使用更可靠。IDE0064 没有命中，不代表反射场景都已证明安全。

外置配置已保存为本目录的 unused-code.globalconfig 和 unused-code.targets。后续可从仓库根复现（下方路径使用本次仓库实际绝对位置）：

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -p:EnforceCodeStyleInBuild=true '-p:CustomAfterMicrosoftCommonTargets=/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-03-CSharp现代化与空值契约评审/unused-code.targets' -v:minimal
```

本次只检查并记录，没有清理实现或运行功能测试。配置不是默认自动加载的项目规则。保留工作区外部修改 HttpWebClient.cs 和 TestFiles/CompilerTests/reflection_test.old8。

## 资源、异步与边界专项检查（2026-12-03 追加）

### 质量分析构建

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -p:CustomAfterMicrosoftCommonTargets=/tmp/old8-quality-review.targets -v:minimal
```

退出码 0，耗时 16.27 秒，0 错误、49 警告。新增 CA 规则诊断 47 条：CA2000 39 条、CA1068 7 条、CA2213 1 条，原有 CS8604 两条。生产代码 44 条、测试 3 条。警告按“文件、行、列、规则、消息”去重，详见 quality-diagnostics.tsv；未命中其余选定规则不等于已证明这些方面无风险。

实际启用的 11 条规则保存在 quality-review.globalconfig，复现导入文件为 quality-review.targets；二者不是默认项目配置。后续从仓库根重跑可将上方临时路径替换为本目录 quality-review.targets 的绝对路径。

### 本地边界复现

先在临时 .NET 10 项目直接 ProjectReference 当前 NetLib 进行探测，再保存并执行同等探针：

```bash
python3 changes/2026-12-03-CSharp现代化与空值契约评审/run-quality-probe.py
```

保存后的探针运行退出码 0，得到四项预期观察：

```text
CONFIRMED WebSocket pending receive disposal: InvalidOperationException
CONFIRMED TCP UTF8 boundary: expected=中 actual=���
OBSERVED TCP EOF state: bytes=0 IsConnected=True
CONFIRMED WebSocket empty text: expected_callbacks=2 actual_callbacks=1
Matched observations: 4/4 (3 defects and 1 EOF contract observation)
```

前三个确定缺陷分别为 runtime-quality.md 的 Q2、Q1、Q3；EOF 是 Q8 待定契约行为，不算第四个确定缺陷。探针退出码 0 表示成功复现当前异常行为，不表示功能正确或缺陷已经修复。

网络仅使用回环 TcpListener/WebSocket，无外部服务；操作等待设置了 5 秒边界，Python 为整体子进程设置 90 秒上限。Q2 使用反射注入未完成接收 Task，完成路径测试后才做最终清理；不是实际网络竞态压力复现。Q1 使用 bufferSize=1 确定性切开 UTF-8，Q3 使用真实握手并发送空文本与非空文本，等待正常关闭以避免依赖 Sleep。

MQTT 多订阅者、ML 对象释放、CLI 命令资源与取消吞没仅完成源码/官方契约核查，没有运行 broker、训练或资源泄漏压力测试；不把分析器所有权转移提示算成确认泄漏。没有修改生产源码或运行全量 xUnit/四模式脚本。

评审期间其他工作区变更（含 Docs/CHANGELOG.md、changes/Todo.md 和其他 change 文件）均保留，未由本轮修改。此轮发现都属于本轮扩展审查范围，记录到本 change；未执行出无关测试故障需要另加全局 Todo。
