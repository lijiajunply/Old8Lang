# 验证记录与计划

## 2026-12-15 现状实测（实施前基线）

使用工作区已有 Release/net10.0 产物，未重新构建。按顺序执行下列命令，两个编译模式分别复现已知限制。

```sh
app=apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll
src=tests/TestFiles/Conformance/gui/headless_api.old8
dotnet "$app" -s "$src"
dotnet "$app" -f "$src"
dotnet "$app" -il "$src"
dotnet "$app" -vm "$src"
```

| 模式 | 退出码 | 实测 |
|---|---:|---|
| -s | 0 | 解析成功 |
| -f | 0 | 依次输出 count=2、text=点击次数 2、font=24、name=小明、box=24、done |
| -il | 1 | 2:1 导入时报 MODE_UNSUPPORTED_ERROR，IL 模式不支持 GUI 入口 |
| -vm | 1 | 2:1 导入时报 MODE_UNSUPPORTED_ERROR，VM 模式不支持 GUI 入口 |

---

## 2026-12-15 实施后实测报告

- **平台与工作树**：macOS (`darwin-arm64`)，.NET 10.0，分支 `feat/gui-multi-backend`，工作树 `.worktrees/gui-multi-backend`
- **构建配置**：`dotnet build Old8Lang.slnx -c Release --disable-build-servers -m:1` — **36 个项目全部通过（0 警告，0 错误）**

### 1. CLI 基线脚本（Release 产物）

```sh
app=apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll
src=tests/TestFiles/Conformance/gui/headless_api.old8
for flag in -s -f -il -c -vm; do dotnet "$app" "$flag" "$src"; done
```

| 模式 | 退出码 | 实测输出 |
|---|---:|---|
| `-s` | 0 | 解析成功 |
| `-f` | 0 | `count=2`、`text=点击次数 2`、`font=24`、`name=小明`、`box=24`、`done` |
| `-il` | 0 | 与 `-f` 六行完全一致 |
| `-c` | 0 | 与 `-f` 六行完全一致 |
| `-vm` | 0 | 与 `-f` 六行完全一致 |

### 2. 定向测试套件

| 套件 | 命令/过滤 | 结果 | 说明 |
|---|---|---|---|
| Conformance API + FileBridge | `ApiGuiModuleConformanceTests\|FileConformanceBridgeTests` | **42/42 通过** | 覆盖 API-MOD-310..316 三模式 + `VmRoundTrip`、`FILE-GUI-001` 与 `FILE-GUI-002`（第 3 行 `Gui.Text` 参数错误） |
| Backends（IL + VM） | `GuiIlBackendTests\|GuiVmBackendTests` | **15/15 通过** | IL 开启 `IlVerificationEnabled=true`，覆盖成员拓宽、闭包、异步/带参拒绝、异常解包、双宿主隔离、模板跨文件导入；VM 覆盖栈哨兵、外层 catch、跨宿主 `.o8c` 序列化往返 |
| Integration（GUI + 模板 + 架构） | `GuiTemplateEndToEndTests\|GuiBindingIntegrationTests\|Old8Lang.Tests.Architecture` | **87/87 通过** | 覆盖模板生成、`-f/-il/-c/-vm` 无桌面探针、双宿主隔离、缺桌面延迟到 `Gui.Run`、单动作多写单刷新、程序集边界 |
| Libraries（GuiLib + 性能） | `GuiLibTests` / `GuiPerformanceTests`（`performance.runsettings`） | **19/19 通过** / **5/5 通过** | 无窗口状态与渲染性能基准全部通过 |

### 3. 七项目 Release PR 默认门禁

```sh
MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build
```

- `runId`: `20261215T161658Z-8844a5ff` (`darwin-arm64`)

| 项目 | Total | Passed | Failed | Skipped | 备注 |
|---|---:|---:|---:|---:|---|
| Parser | 1102 | 1102 | 0 | 0 | 全通过 |
| Conformance | 1071 | 1071 | 0 | 0 | 全通过 |
| Runtime | 287 | 287 | 0 | 0 | 全通过 |
| Backends | 2539 | 2536 | 1 | 2 | `Semaphore_ZeroInitialCount_BlocksAcquire` 并行负载抖动；单独复跑 1/1 通过（394 ms） |
| Libraries | 170 | 170 | 0 | 0 | 全通过 |
| LanguageServer | 608 | 608 | 0 | 0 | 全通过 |
| Integration | 435 | 434 | 1 | 0 | `CompileChurnAcceptanceTests` 并行负载抖动；单独复跑 1/1 通过（259 ms） |

### 4. macOS 真实窗口测试（`EnvironmentRequired`）

```sh
dotnet test --no-build tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~GuiRealWindowTests"
```

- 结果：**13/13 失败（环境权限受限，未计为通过）**
- 原因：全部 13 个用例（覆盖 `-f`、`-il`、`-c`、`-vm`）均报告 `AX_TRUSTED=0`——当前非交互代理终端会话未授予 macOS 辅助功能（Accessibility）权限，Swift 辅助脚本无法读取窗口 AX 树（连原有 `-f` 基线同样报 `AX_TRUSTED=0`）。需在已授予辅助功能权限的 macOS 交互桌面终端中复测。

### 5. 未纳入本次验收的扩展项（P5）

- 独立持久化 IL 发行物（`PersistedIlCompiler`）与 Windows / Linux 真实桌面窗口尚未验收，已在 `MODE_SUPPORT.md`、`API_REFERENCE.md`、`CLI_GUIDE.md` 中明确标注限制。
