# 测试计划与实测记录

状态：Stage 1–4 全部实施并验收通过（2026-12-14）。

[需求](spec.md) · [详细设计](design.md) · [计划](plan.md) · [任务](task.md)

## 1. 自动化测试计划

### 1.1 `Old8Lang.Ide.Core` 新增单元测试（`tests/Old8Lang.Tests.Integration/`）

| 测试类 | 覆盖要点 |
| :--- | :--- |
| `IdeSettingsTests` | 默认值、`Normalize()` 边界夹紧（字号/Tab 宽度/双 Shift 窗口）、`IdeSettingsStore` 原子读写与损坏文件容错回退、从旧 `IdeSessionState` 字段的一次性无损迁移 |
| `SettingsSearchIndexTests` | 中英文关键词命中、按分类聚合、空查询返回全部、无匹配空态 |
| `IdeLayoutPreferencesTests`（扩展） | Standard / Compact 下 `IslandRadius`（10/8）与 `IslandGap`（4/3）、`UseIslandsLayout=false` 回退零间隙、`960×620` 窄窗约束 |
| `IdeCommandAndSearchTests`（扩展） | `app.openSettings` 注册、快捷键提示（macOS `Cmd+,` / 其他 `Ctrl+,`）、`EscapeLayerResolver` 优先消费 `SettingsOverlay` 再消费 `UnifiedSearchOverlay` |
| `IdeMotionAndAccessibilityTests`（扩展） | `HighContrastPalette` 包含 `Surface.Frame` / `Surface.Capsule` / `Border.GlassHighlight` 且对比度达标；减少动画与高对比度下 `ShouldUseTransparency == false` |

### 1.2 必跑回归命令

```bash
# 1. 构建主解决方案与 IDE
dotnet build Old8Lang.slnx
dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release

# 2. 定向 IDE 集成测试
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore \
  --filter "FullyQualifiedName~Ide"

# 3. 全仓库默认档 PR 门禁
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

## 2. 真实桌面窗口验收矩阵（实施后须在真实窗口逐项核验并截图）

| 编号 | 场景 | 验收要点 | 状态 |
| :--- | :--- | :--- | :--- |
| V1 | `1440×900` 深色 + 标准 + Islands | 顶栏三段式胶囊整洁无冗余按钮；四岛屿圆角与间隙清晰；Jump Bar 与 StatusBar 无重复信息 | 通过（`01-v1-dark-standard-islands-1440x900.png`） |
| V2 | `960×620` 窄窗口 | 顶栏 Run Widget、搜索、设置与面板开关无裁切；编辑器宽度 ≥ 480 DIP（实测 692 DIP） | 通过（`02-v2-narrow-960x620.png`） |
| V3 | `Cmd+,` 打开设置中心并搜索 | 输入「字号」「LSP 通信」精准过滤并自动隐藏空卡片；修改编辑器字号为 15 与自动换行实时作用于 `CodeEditor`；关闭后焦点与光标偏移 10 准确恢复 | 通过（`03-v3-settings-search-fontsize.png`） |
| V4 | 配置分层持久化 | 修改全局设置后通过独立 `IdeSettingsStore` 实例重载验证 `fontSize=15 / wordWrap=true / theme=Dark` 跨工作区保留，项目会话按工作区隔离 | 通过 |
| V5 | 浅色 + 紧凑模式 | 岛屿圆角 8 / 间隙 3、工具栏 36、行高 24 协调可读，无控件重叠 | 通过（`04-v5-light-compact-islands.png`） |
| V6 | 高对比度 + 减少动画 + Islands 开关 | 透明降级为 `None`；`reduced-motion` 类生效关闭微缩放与浮层位移；文本与边界清晰可读；Islands 关/开平滑切换 | 通过（`05-v6-high-contrast-reduced-motion.png`、`06-v6-islands-off-flat.png`） |
| V7 | Rider 高频交互闭环 | `Cmd+1~4` 切/收左侧导航、标签页胶囊与右键菜单、面板开关 5 轮零尺寸漂移 | 通过 |

## 3. 实测记录

### 2026-12-14 Stage 1–4 全量实施与验收

1. **构建验证**：
   - `dotnet build Old8Lang.slnx -c Release`：通过，0 警告、0 错误。
   - `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release`：通过，0 警告、0 错误。
2. **定向 IDE 集成测试**：
   - 命令：`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Ide|FullyQualifiedName~SettingsSearchIndex"`
   - 结果：**80 passed / 0 failed / 0 skipped**（覆盖 `IdeSettingsTests`、`SettingsSearchIndexTests`、`IdeLayoutPreferencesTests`、`IdeCommandAndSearchTests`、`IdeMotionAndAccessibilityTests`、`IdeExecutionSessionTests`、`IdeEnhancementTests`、`IdeToolingIntegrationTests`）。
3. **真实桌面窗口验收（macOS，`OLD8LANG_IDE_SETTINGS_PATH` 隔离配置）**：
   - 操作日志：[screenshots/verify-scenario.txt](screenshots/verify-scenario.txt) → 全部 18 项检查 `PASS`，最终 `SCENARIO_OK`。
   - 视觉截图核对：
     - [01-v1-dark-standard-islands-1440x900.png](screenshots/01-v1-dark-standard-islands-1440x900.png)
     - [02-v2-narrow-960x620.png](screenshots/02-v2-narrow-960x620.png)
     - [03-v3-settings-search-fontsize.png](screenshots/03-v3-settings-search-fontsize.png)
     - [04-v5-light-compact-islands.png](screenshots/04-v5-light-compact-islands.png)
     - [05-v6-high-contrast-reduced-motion.png](screenshots/05-v6-high-contrast-reduced-motion.png)
     - [06-v6-islands-off-flat.png](screenshots/06-v6-islands-off-flat.png)
   - 首轮截图复核发现两处视觉瑕疵并当场修复复验：移除 `Devolutions.AvaloniaTheme.MacOS` 默认 `ListBoxItem` 在选中标签左侧渲染的勾选符；在设置中心实时搜索过滤时隐藏所有子项均不可见的空 `Border.ide-card`。
4. **全仓库默认档 PR 门禁**：
   - 命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
   - 运行 ID：`20261214T121058Z-95ce694b`（`darwin-arm64`），Release 构建 0 警告、0 错误。
   - 结果：Parser 1093/1093、Conformance 1035/1035、Runtime 285/285、Backends 2486 passed + 2 skipped、Libraries 144/144、LanguageServer 563/563、Integration 250/250；合计 **5856 passed / 0 failed / 2 skipped**，门禁通过。
