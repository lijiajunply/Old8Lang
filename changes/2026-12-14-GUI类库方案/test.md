# 验证记录

## 设计阶段记录（2026-12-14，历史）

设计阶段提取 [spec.md](spec.md) 的计数器代码与 [design.md](design.md) 的输入绑定片段，分别写入 tests/TestFiles/Parser/Syntax/ 临时文件，以已有 Debug 构建执行 `-s`，两次退出码均为 0，解析结果包含函数引用、零参 lambda、嵌套数组及链式调用。临时文件已移除。该阶段仅确认语法，尚无 Gui 模块、桌面执行或模板生成结果。

## 实施结果（2026-12-15）

### 必需检查命令

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx` | 通过，0 警告 / 0 错误（Debug 与 Release 均通过） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74/74 通过 |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj` | 1046/1046 通过（Debug） |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 全部通过（runId `20261214T163249Z-6fcb88ae`），明细见下 |

PR 档 Release 各项目结果：

- Parser 1093/1093
- Conformance 1046/1046
- Runtime 285/285
- Backends 2488 总数，2486 通过 / 2 跳过（既有跳过项）
- Libraries 166/166
- LanguageServer 563/563
- Integration 294/294

### GUI 专项用例

| 用例组 | 命令/档位 | 结果 |
|---|---|---|
| `GuiLibTests`（纯视图/状态/绑定/会话/校验/差异复用） | `dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj -c Release --no-build --filter "FullyQualifiedName~GuiLibTests"` | 19/19 通过 |
| `GuiPerformanceTests`（后台线程拒绝、批量写入合并、粗阈值性能） | 同上加 `--settings tests/RunSettings/performance.runsettings --filter "FullyQualifiedName~GuiPerformanceTests"` | 5/5 通过；默认档按 `Category=Performance` 排除 |
| GUI 绑定/模板/IDE 创建（`GuiBindingIntegrationTests`、`GuiTemplateEndToEndTests`、`IdeProjectCreationTests`） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~GuiBindingIntegrationTests|FullyQualifiedName~GuiTemplateEndToEndTests|FullyQualifiedName~IdeProjectCreationTests"` | 17/17 通过 |
| macOS 真实窗口验收（`GuiRealWindowTests`：计数器、中文输入法/选区/焦点/延迟写入、Key 重排、回调异常退出） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~Gui.GuiRealWindowTests"` | 4/4 通过 |
| API 清单与场景覆盖（`ApiGuiModuleConformanceTests`、`GuiSuite_ValidatesAgainstCatalog`） | 包含在全量 Conformance 1046 项中 | 通过；`tests/Catalog/api-catalog.json` 7 个 GUI API 条目与正常/边界/别名/错误 Conformance 用例匹配 |

### 离线发布目录冒烟

执行 `dotnet publish apps/Old8Lang.App/Old8Lang.App.csproj -c Release --no-restore -o /tmp/old8_gui_pub_check`，将发布目录移到空工作目录后以 `dotnet <发布目录>/Old8Lang.App.dll` 执行：

- `new gui -n Counter --tests` 生成纯源码项目（`o8package.json`、`src/main.old8`、`src/counter.old8`、`tests/test_main.old8`、`README.md`、`.gitignore`）。
- `run test` 与 `-f tests/test_main.old8` 均通过，2 个测试全过。
- `-il src/main.old8`、`-vm src/main.old8` 均以退出码 1 拒绝，输出 `MODE_UNSUPPORTED_ERROR`（分别标明 IL/VM 模式不支持 GUI 入口）。
- 以发布目录 DLL 启动 `-f src/main.old8`，由 `macos_ax_helper.swift counter` 驱动真实窗口：标题 `Counter`、初值 `点击次数 0`、点击加一两次得到 1/2、清零回 0、键盘聚焦并激活按钮、窗口缩放到 820x610、关窗后进程退出码 0。

### 本轮修复与收尾

- `apps/Old8Lang.App/Commands/VMCommand.cs`：把字节码编译异常与运行期异常分开捕获，Release 输出 `字节码编译失败: ...`，使 CLI 阶段识别器把 VM 的 `MODE_UNSUPPORTED_ERROR` 归为 Compile 阶段（对应 `StageContractTests`）。
- `Old8Lang.Compiler/Persistence/PersistedIlCompiler.cs`：持久化 DLL 复制依赖时加入 `Old8Lang.GuiLib.dll`，修复 `build-dll` 产物运行期缺少 GuiLib 程序集的失败。
- `libs/Old8Lang.GuiLib.Avalonia/AvaloniaRenderHost.cs`：外部写入在聚焦时延后，用户输入或状态重新对齐时清除过期 `PendingText`，避免失焦时回写陈旧目标值；真实窗口输入法/选区/延迟写入用例复测通过。
- 更新 `tests/TestFiles/resource-index.json` 中新增/修改的 GUI Conformance 文件哈希与条目；`refresh_resource_index.py --check` 仅剩与本次无关的既有漂移（`PackageIntegrationTest/.old8ide/session.json` 未登记及 4 个缺失的旧测试包 DLL），已按硬规则 6 记入 `changes/Todo.md`，未顺手修改。

### 平台范围与未验证项

- 真实窗口自动化只在 macOS 实机执行并通过；Windows、Linux 的桌面会话、缩放、键盘、输入法、关窗与异常退出未在本机验证。
- 因此 `Docs/MODE_SUPPORT.md`、`Docs/CLI_GUIDE.md`、`Docs/API_REFERENCE.md` 只声明 macOS 已验收，Windows/Linux 待各自实机验收；`task.md` 保留对应待办，未将未验证平台写成支持状态。

## 合并到 master 后复验（2026-12-15）

- 解决与 master 的 9 处冲突：保留 master 的 WebAPI 三模式与 IDE 快捷键变更，合并双方的错误桥接、CHANGELOG、Todo 与清单；`API-MOD-305..309` 已由 master 的 `Net.WebApiServer` 占用，GUI 的 7 个 API 条目顺延为 `API-MOD-310..316`，并同步 Conformance 用例与 `scenario-catalog.json`。
- 重新生成 `tests/Catalog/scenario-catalog.json`（861 条）与 `tests/TestFiles/resource-index.json`（1253 个文件）；`refresh_resource_index.py --check` 仅剩既有 4 个缺失旧包 DLL 条目，已在 `changes/Todo.md` 记录。
- 复验命令与结果：
  - `dotnet build Old8Lang.slnx --no-restore`（Debug）：0 警告 / 0 错误。
  - Architecture：74/74 通过；Conformance Debug：1055/1055 通过。
  - `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：全部通过（runId `20261215T002914Z-5599182a`）：Parser 1093/1093、Conformance 1055/1055、Runtime 285/285、Backends 2491 总数（2489 通过 / 2 跳过）、Libraries 170/170、LanguageServer 563/563、Integration 360/360。
  - macOS 真实窗口 `GuiRealWindowTests`（environment.runsettings）：4/4 通过；`GuiPerformanceTests`（performance.runsettings）：5/5 通过。
