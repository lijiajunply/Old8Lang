# 实测基线与后续验收

## 2026-12-15 调研实测

初始 HEAD 为 `a3e40dff`，期间工作区更新至 `442edda3`（含图标变更和本次 spec）。本轮未改产品代码。下列为本机 Release 与扩展无头测试，不代表双端 UI 或新方案已验收。

```sh
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter 'FullyQualifiedName~Handlers.Editing|FullyQualifiedName~Handlers.Visualization|FullyQualifiedName~HierarchyHandlerTests|FullyQualifiedName~LspClientServerProcessEndToEndTests'
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --filter 'Category!=Performance&Category!=EnvironmentRequired'
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter 'FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeEnhancementTests'
(cd vscode-old8lang && npm test)
```

- LanguageServer 定向 110/110，常规 608/608。两次有重叠，不累加。
- Integration 桌面相关三组 49/49。VS Code 编译及无头测试通过，包含语法、配置、信任、测试发现、索引、LSP 通信与重启、DAP。
- 未跑全解决方案门禁、真实桌面交互、干净 VSIX 宿主及性能档。

### 真实 stdio 探针

用 Python 子进程启动 `dotnet Old8Lang.LanguageServer/bin/Release/net10.0/Old8Lang.LanguageServer.dll`。临时空根，JSON-RPC initialize 声明 codeActionLiteralSupport、disabledSupport 和 inlayHint，发送 initialized 和 didOpen。URI 指向根下 probe.old8，仅内存传入，语言 old8lang、版本 1、LF、末尾有换行。先用下列内容，再在独立进程将首行改为以 `{ // sum` 结束。

```old8
func add(a: int, b: int) -> int {
    return a + b
}

result <- add(1, 2)
other <- missingName
```

1. 初始化返回全文同步以及 quickfix、refactor、refactor.extract、refactor.inline、source、source.organizeImports。收到未定义 missingName 的诊断，source 为 Old8Lang Semantic，无 code。
2. 对零基范围 (5,9) 到 (5,20)，带回上述诊断，分别将 context.only 设为仅含 source.organizeImports、refactor.inline 或 quickfix 的数组。三个请求均返回定义变量、定义函数、禁用的提取函数、提取变量四项。禁用原因指向必须选择完整语句。修复后前两项请求应为空，第三项只含适用的 quickfix。客户端有可能再过滤，不能据此断言用户界面显示了四项。
3. 请求 inlayHint 范围 (0,0) 到 (6,0)，两次均在 (4,14)、(4,17) 返回 a:、b:。这可用作桌面渲染的正对照。
4. 有注释的版本请求 formatting，tabSize 为 4、insertSpaces 为 true。返回范围 (0,0) 到 (7,0)，实际 EOF 在 (6,0)，第二行 return 前四个空格消失。验收要求合法范围、缩进保留、再次执行无改动。

## 后续验收矩阵（均未执行）

以 [Integration/Ide](../../tests/TestFiles/Integration/Ide/) 的临时副本建双根环境，隔离 IDE 会话和 VS Code user-data。记录系统、宿主、扩展、服务版本和开关。每一行分别记录协议、桌面发布版、干净 VSIX 结果及截图或日志，缺项保留待验。桌面覆盖 macOS、Windows、Linux 的键位、焦点、输入法和主题。

| 编号 | 操作及合格结果 |
|---|---|
| A/B | 重放上述请求，补中文版文案变化、禁用原因、过期版本、CRLF、代理对、字符串内括号、块注释、范围末列零、无尾换行及撤销。拒绝时文件不变 |
| C | 取消保存后无进程，包索引数与根一致。模拟服务重启与连续切页，编辑始终可用。记录第一轮 B/D/E/G 对应结论 |
| D/E | 双根同名、别名、继承与递归调用。点击计数和查引用集合一致，跳转后原位返回，折叠及选择恢复，切页、删除文件、取消请求均无旧装饰 |
| F/G | 成员、同名局部、动态未知、未打开文件含错误。独立切换 A/B 模式、切换 Gui 检查、编辑脏文件、取消扫描、删除文件。无跨根泄漏或重复诊断 |
| H | 行标与测试树运行相同用例，解释模式在可探测 main 内断点命中。另测 VM 普通调试、切帧、继续、取消和失败重跑。IL 不声称可源码单步 |
| I/J | 正例比较修改前后绑定、运行结果及撤销内容。外部写入、未知调用、只读目标、索引缺口和副作用均无写入。桌面模拟部分落盘失败验证回滚 |

性能先复用首轮 1k/2k/5k 行样本，另测双根 100/1000 文件和截断索引。固定机器、版本、语料，冷启动和预热分列。热路径各采集至少 50 次，记录输入至候选可见、末次编辑至诊断可见、跳转、首屏装饰的 p50/p95，另记峰值内存和取消后过期结果数。初拟热补全与本地跳转 p95 各不超过 200 ms，诊断含防抖不超过 750 ms，过期展示为零。数值待基线校准，不能将旧服务端均值当作 UI 延迟。

新增计时或并发测试标 Performance，仅在性能档运行。默认档只收经过实测放宽 5–10 倍的 PerformanceSmoke。实施时按 [测试指南](../../Docs/TESTING_GUIDE.md) 补 LanguageServer、Integration、扩展与对应用户文档，按批跑默认门禁。

## 补充实测 · 桌面 Core 端到端

2026-12-15，HEAD `442edda3`。临时 .NET 10 控制台引用本地 Release 的 Old8Lang.Ide.Core.dll，以 CustomLspPath 指定同一仓库的 Old8Lang.LanguageServer.dll。调用真实 LspClient，未加载 Avalonia 窗口。每个样例使用不同内存文档 URI，DidOpenAsync 版本为 1，等待该 URI 的诊断，调用 RequestFormattingAsync 和 TextEditApplier.TryApplyEdits 后关闭。

| 样本 | UTF-16 长度 | 实际 EOF | 格式化返回终点 | Core 应用 |
|---|---:|---|---|---|
| 第一个探针，函数头含行尾注释 | 102 | (6,0) | (7,0) | 拒绝 |
| `x <- 1` 无换行 | 6 | (0,6) | (1,0) | 拒绝 |
| `x <- 1` 后跟 CRLF | 8 | (1,0) | (2,0) | 拒绝 |
| 空字符串 | 0 | (0,0) | (1,0) | 拒绝 |
| add 声明加 205 个调用，每行 LF | 4658 | (208,0) | (209,0) | 拒绝 |

五组均返回一条替换，应用器均报告“编辑 #1 范围无效：位置越界（行号超过文档末尾）”。第一组同时收到 a:、b: 两个提示，以及两个快速修复和两个提取动作，其中提取函数没有编辑。当前 Core 模型未保留禁止原因。此次只验证 Core 接收和应用行为，未验证桌面界面如何呈现错误。

### 最小复现片段

在引用 Ide.Core 的临时 .NET 10 控制台中使用以下等价片段，传入 Release 语言服务 DLL 的绝对路径。只在内存发送文档。后续转为 Integration 测试时，以专用临时目录和现有工具解析夹具代替命令行参数。

```csharp
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;

var root = Directory.CreateTempSubdirectory();
try
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var ct = timeout.Token;
    await using var client = new LspClient(new ToolPathsResolver { CustomLspPath = args[0] });
    await client.StartAsync(root.FullName, ct);
    var file = Path.Combine(root.FullName, "probe.old8");
    var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.DiagnosticsReceived += d =>
    {
        if (d.Uri == LspClient.ToDocumentUri(file) && d.Version == 1)
            ready.TrySetResult(true);
    };
    const string source = "x <- 1\r\n";
    await client.DidOpenAsync(file, source, 1, ct);
    await ready.Task.WaitAsync(ct);
    var edits = await client.RequestFormattingAsync(file, ct: ct);
    var ok = TextEditApplier.TryApplyEdits(source, edits, out var result, out var error);
    Console.WriteLine($"count={edits.Count}, ok={ok}, same={result == source}, error={error}");
    await client.DidCloseAsync(file, ct);
}
finally
{
    root.Delete(true);
}
```

以上最小片段已单独编译运行，得到 `count=1, ok=False, same=True`，范围错误时原文未变。修复后该输入应无编辑、应用成功、结果逐字符相同。另用错误缩进的函数证明格式化仍能产生有效修改，防止通过始终返回空数组绕过测试。

## 补充实测 · 引用计数与截断边界

另用独立 JSON-RPC stdio 客户端逐个打开文档，每个文档声明一个函数 addN，N 为下表的调用次数。函数内容同首个探针，后面逐行追加 `PrintLine(addN(k, 2))`，k 从零到 N−1。各文档均无诊断。分别请求 textDocument/codeLens 和 textDocument/references，引用请求的光标放在第 0 行第 6 列，改变 includeDeclaration 比较结果。

| 调用次数 | 镜头标题数字 | arguments[2] 长度 | 含声明 | 排除声明 | 目标标题与点击后数量 |
|---:|---:|---:|---:|---:|---:|
| 0 | 1 | 1 | 1 | 0 | 0 |
| 1 | 2 | 2 | 2 | 1 | 1 |
| 199 | 200 | 200 | 200 | 199 | 199 |
| 200 | 201 | 200 | 201 | 200 | 200 |
| 205 | 206 | 200 | 206 | 205 | 205 |

五次命令的第一个位置均为 (0,5)，即声明起点。标题按包含声明计数，附带位置上限为 200。[扩展入口](../../vscode-old8lang/src/extension.ts) 直接向 editor.action.showReferences 转发，不会自行补齐剩余位置。上述数字来自协议，未把数组长度当作 GUI 实际展示行数。修复后除数量外必须比较 URI 和范围的集合，尤其检查最后一次调用可达、声明不在普通列表中。

## 测试迁移清单

| 现有测试或建议位置 | 现有断言的局限 | 本轮实施时如何补 |
|---|---|---|
| [CodeActionHandlerTests](../../tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/CodeActionHandlerTests.cs) | TestRegistrationOptions 校验若干正项，TestQuickFix_BothVariableAndFunction 预期两个占位同时出现 | A1 先补不应注册的类别和 only 矩阵。A2 拆成值读取、调用、未知签名和旧诊断，不提前改变 A1 的占位行为 |
| [DocumentFormattingHandlerTests](../../tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/DocumentFormattingHandlerTests.cs) | 部分完整及范围用例主要打印返回结果 | 逐项检查原始范围、应用结果、保留字符和幂等性，服务测试不引入桌面依赖 |
| [IdeToolingIntegrationTests](../../tests/Old8Lang.Tests.Integration/IdeToolingIntegrationTests.cs) | 仅处理器响应无法证明桌面可以应用 | 加入上面的真实进程样本和延迟返回的模拟客户端，断言错误目标零改动 |
| [CodeLensHandlerTests](../../tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/CodeLensHandlerTests.cs) | 两次调用的 greet 目前预期 3 处，包含声明 | 显式改用排除声明的契约，单测保留含声明查询，边界覆盖上表。类构造和方法分别验证绑定 |
| [扩展无头测试](../../vscode-old8lang/test/run-tests.js) | 协议通信成功无法说明命令点击结果完整 | 模拟命令参数截断、旧版缺元数据、请求取消和过期 URI，捕获实际转发的位置集合 |
| [IdeWorkspaceEditSafetyTests](../../tests/Old8Lang.Tests.Integration/IdeWorkspaceEditSafetyTests.cs) | 协调器成功不代表所有差异都可见 | 保留原冲突和回滚测试，另在发布版检查第九个文件、滚动和取消 |

## 交互验收脚本

以下场景待实施后执行。每次使用隔离副本，保存前后比较文件内容和编辑器脏状态。

| 编号 | 操作顺序 | 通过条件 |
|---|---|---|
| A1-01 | 选中半行，打开操作框，用键盘和双击尝试执行禁用项，再按 Esc | 显示原因，无编辑，原选区保留 |
| A2-01 | 打开修复菜单，在确认前替换标识符或切换标签 | 旧操作失效，其他标签没有变脏 |
| B2-01 | A 触发格式化，阻塞响应，切 B 后放行 A 的结果 | B 文本、光标和历史不变。手动请求不自动切回 A |
| B2-02 | 保存时格式化等待期间修改同一文件，再放行旧结果 | 不保存旧快照，保留新输入，能重新保存 |
| D1-01 | 打开 add 样例，滚动出可视区再回来，复制整行并关闭提示 | 标签无重复，剪贴板无装饰文字，无撤销记录 |
| E1-01 | 打开 205 次调用样例，从镜头进入最后一个调用 | 可定位第 205 个调用，排除声明后无重复 |
| E2-01 | A→B→C，后退至 B，跳到 D，再尝试前进 | C 不再属于前进分支，回到 B 时恢复原选区 |
| F1-01 | 接受需附加导入的成员候选，撤销一次 | 主替换与导入同时恢复，无残留片段占位符 |
| G2-01 | 扫描 A，切换模式后再次启动，再交付上次扫描的最后一批结果 | 只显示新一轮结果，B 的模式和问题不变 |
| G2-02 | 扫描发现未打开文件错误，打开该文件修复但不保存，关闭并丢弃草稿 | 修复时无重复提示，丢弃后磁盘错误重新出现 |
| H1-01 | 同名测试分属两根，选择 A 的测试，取消保存后再正常启动 | 第一次不启动进程，第二次只执行 A 的目标用例 |
| H2-01 | 在两个源文件间切帧，继续执行后再交付旧 variables 响应 | 暂停值随帧变化，继续后不再出现 |
| I1-01 | 预览九文件修改，检查第九个差异，外部修改该文件后确认 | 提交前发现冲突，前八个文件也没有改变 |
| J1-01 | 让目标函数通过变量传递，再打开签名影响列表 | 动态候选可查看，应用被阻止 |

记录格式建议为“用例编号、提交、平台、宿主版本、服务版本、工作区、前置设置、结果、证据、失败原因”。按端分别标记通过、失败、未执行或不适用。协议测试与 GUI 测试不能互相代签。

## 实施后自动化验证（2026-12-16）

以下只记录当前工作区实际跑过的命令与结果；上面的「后续验收矩阵（均未执行）」和「交互验收脚本」仍指真实宿主与人工交互，整节未执行项不因本节自动化通过而代签。

### 最终默认档门禁

在 `dotnet build-server shutdown` 后执行：

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

- 结果：通过。运行号 `20261215T180221Z-4c67de4c`，`profile=default`，`gate=pr`，`platform=darwin-arm64`，构建 0 警告、0 错误。
- 分项目：Parser 1102/1102，Conformance 1071/1071，Runtime 287/287，Backends 2522/2524（2 skipped），Libraries 170/170，LanguageServer 684/684，Integration 456/456；无登记失败或基础设施错误。

### 定向回归与实现期修正

- 共享调用解析的可选参数回归：`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~InlayHintHandlerTests|FullyQualifiedName~SignatureHelpHandlerTests"` → 21/21 通过（含 `Handle_AnnotatesOptionalArgumentsAndAllowsOmittedDefaults`、`TestDefaultParameterSignature_ShowsDefaultMarkerAndKeepsOptionalCallable`）。
  - 实测发现 `SymbolTableBuilder` 未把 `LangId.DefaultValue` / `IsParams` 写入参数符号的 `HasDefaultValue` / `IsParams`，导致可选参数被当成必填、签名不显示 `= ...`，`CallResolutionService` 的共享映射无法生效。已对函数、方法、lambda 与 extern 参数统一补全元数据，并通过门禁全量回归。
- 保存格式化状态机回归：`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~IdeFormattingAndCodeActionTests"` → 8/8 通过。其中 `MainViewModel_SaveWithFormat_StopsWhenTargetClosedOrSavedAsDuringWait` 覆盖等待格式化期间关闭标签与另存为；该用例和同类的 3 个 `MainViewModel` 用例统一置于单线程 `SynchronizationContext` 中运行，避免全量运行时 xUnit 切换线程触发 `AvaloniaEdit.Document.TextDocument` 所有线程校验（`Call from invalid thread`）的偶发失败。此前一次全量门禁曾分别暴露新增用例及既有两个保存用例的该线程亲和性问题，修正后连续定向与全量均通过。
- 场景六（J1/J2）：`IdeChangeSignatureImpactTests` 在最终门禁中通过，包含 `SignatureImpactPresenter_ScenarioSixCountsFirstAndBlocksApplyWithReason`（计数优先、禁用应用并显示“仍有 1 个调用无法确认”、无可提交编辑）、`SignatureImpactPresenter_AllowedPreviewBuildsVersionedMultiFileWorkspaceEdit`（多文件版本化预览与可写性重校验）、`MainViewModel_ChangeSignatureImpact_*`（打开文件与磁盘文件应用、预览后目标变化整组失效并说明冲突文件、阻塞结果零写入）。
- 其他已落地的自动化证据见 `task.md` 各项括号内的测试类名；本次门禁中 LanguageServer、Integration、扩展无头测试均覆盖对应协议、Core 与桌面 ViewModel 路径。

### 性能档（仅 LanguageServer）

```bash
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate pr --project LanguageServer --no-build
```

- 结果：通过。运行号 `20261215T180519Z-0776e6ea`，LanguageServer 4/4（`LspPerformanceBaselineTests` 的 `Performance` 与 `PerformanceSmoke` 用例），无失败/跳过。
- 未执行：其他后端性能档、真实桌面/扩展 UI 延迟采样、50 次热路径 p50/p95、双根 100/1000 文件与峰值内存/取消后过期结果计数。

### VS Code 扩展无头测试

```bash
cd vscode-old8lang && npm test
```

- 结果：通过。`tsc -p ./ && node test/run-tests.js` 全部通过，包含语法高亮校验、设置/信任范围、测试发现协议、签名影响与受限参数改名预览协议、工作区索引状态协议、Language Client ↔ Language Server stdio E2E、服务重启与重复关闭、DAP `Old8Lang.App --dap` E2E。
- 未执行：干净已安装 VSIX 宿主中的命令菜单、webview 视觉与键鼠操作。

### 仍未执行的宿主/人工项

- 真实 Avalonia 桌面发布版的键盘/鼠标/焦点/输入法/高对比主题与 D1/D2 编辑器交互，macOS/Windows/Linux 平台矩阵。
- 干净已安装 VS Code 扩展宿主、实际测试树运行/调试命中/取消与多根设置隔离（协议与 ViewModel 自动化已覆盖，不等同真实宿主验收）。
- 首轮 B/D/E/G 真实宿主复核、H1/H2 各模式平台实测、I/J 人工落盘失败回滚演练。
- 性能采样与基线校准、真实 UI 延迟与峰值内存数据。
