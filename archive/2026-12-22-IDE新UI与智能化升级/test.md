# 测试报告：Old8Lang IDE JetBrains New UI 改版与智能化升级

- **Change 目录**：`changes/2026-12-22-IDE新UI与智能化升级/`
- **测试日期**：2026-12-22
- **关联文档**：[spec.md](spec.md) · [design.md](design.md) · [plan.md](plan.md) · [task.md](task.md)

---

## 1. 构建与静态约束验证

| 检查项 | 命令 / 方法 | 结果 | 说明 |
|---|---|---|---|
| IDE 及关联项目 Debug / Release 构建 | `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore` | ✅ 通过 | 0 警告，0 错误 |
| 裸 `new Window` 弹窗清零扫描 | `grep -rn "new Window" apps/Old8Lang.Ide/ --include='*.cs'` | ✅ 通过 | 0 处代码调用（仅 1 条注释），全部迁移至 `IdeModalService` |
| 新增 `.cs` 文件行数门禁（≤ 600 行） | `wc -l` 扫描全部 19 个新增 `.cs` 文件 | ✅ 通过 | 最大单文件 252 行（`SafeDeleteAndMoveSymbolPlanner.cs`） |
| 程序集架构边界测试 | `dotnet test tests/Old8Lang.Tests.Integration/... --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` | ✅ 通过 | 77/77 通过，IDE 仍零引用后端/Syntax/Runtime/LSP/Worker |

> **选型偏差记录**：`Semi.Avalonia.TreeDataGrid` 传递依赖商业版 `Avalonia.Controls.TreeDataGrid` 12.x（编译期触发 `AVLIC0001` 商业许可校验），已及时移除并改用 100% 开源 MIT 的 `Semi.Avalonia.DataGrid` + `TreeView` 完成所有多列表格与树形视图。

---

## 2. 自动化测试实测记录

### 2.1 语言服务器全量与跨文件重构测试（`Old8Lang.Tests.LanguageServer`）
- **命令**：`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --no-restore`
- **结果**：**929/929 通过（失败 0，跳过 0，耗时 6 s；含新增 `CrossFileRefactorEngineTests` 4 项）**
- **覆盖点**：
  - `MoveFilesRefactorPlanner_RewritesImportsInCallerAndMovedFile`：验证文件移动后同时重算调用方与被移文件内部相对 `import`；
  - `MoveFilesRefactorPlanner_BlocksReadOnlyPackagesDirectory`：验证只读 `packages/` 目录移动被硬阻断；
  - `SafeDeleteAndMoveSymbolPlanner_SeparatesProvenAndDynamicUncertain`：验证安全删除区分显式导入 `Proven` 与动态调用 `DynamicUncertain`，以及跨文件移动声明；
  - `ChangeSignatureV2Planner_ReordersAndAddsDefaultArgAndFlagsDynamicMember`：验证参数重排、新增带默认实参及动态接收者分级。

### 2.2 IDE 与架构全量集成测试（`Old8Lang.Tests.Integration`）
- **命令**：`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --no-restore --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture|FullyQualifiedName~Old8Lang.Tests.Integration.Ide"`
- **结果**：**389/389 通过（失败 0，跳过 0，耗时 9 s）**
- **新增专项测试集**：
  - `IdeDebugWorkbenchTests`（5 项）：`DebugValueDiffTracker` 同帧变更检测与跨帧重置、`RunToCursorTracker` 保留用户断点与清理临时断点、`DebugReplHistory` 上下历史导航、`IlExceptionStackParser` Portable PDB 与 `[Old8Lang]` 帧解析、`DebugViewModel` 持久 Watch 与断点图标；
  - `IdeProfilerWorkbenchTests`（4 项，含 `[Trait("Category", "PerformanceSmoke")]`）：`CallStackAggregator` Total/Self 耗时计算与 v2 JSON 往返、v1 向后兼容、`ProfilerSnapshotHistory` Diff 与三模式加速比、5,000 帧聚合性能冒烟；
  - `IdeRefactorTransactionTests`（1 项）：跨打开文档与磁盘文件的 SHA-256 哈希校验原子撤销与外部修改冲突安全中止；
  - 更新 `IdeLayoutPreferencesTests` 与 `IdeMotionAndAccessibilityTests`：覆盖 JetBrains New UI 密度指标与扩展后的 `HighContrastPalette` WCAG AAA 对比度校验。

---

## 3. 已知无关项记录

运行 `python3 tools/dev_check.py` 时，`tests/Tools/check_layout.py` 报告仓库既有 3 处与本任务无关的 `Docs/` 历史失效链接（`Docs/DEVELOPER_TOOLS.md:342`、`Docs/README.md:60-61`），遵循硬规则 6 未顺手修改。

---

## 4. 结论

P0（Semi.Avalonia + Ursa + JetBrains New UI 视觉与布局收口）、P1（悬浮调试条与三栏调试工作台）、P2（Profile v2 与主区火焰图/时间轴工作台）及 P3（统一跨文件重构协议与哈希校验原子撤销）全部完成，Debug/Release 构建零警告，1,318 项自动化测试（929 LSP + 389 IDE/架构）100% 通过。
