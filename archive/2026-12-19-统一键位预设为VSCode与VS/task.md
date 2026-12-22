# 执行任务

- [x] 调研 VS Code 与 Visual Studio 官方默认键位并记录来源/映射（见 `research.md`）。
- [x] `ShortcutPreset` 改为 `VSCode` / `VS`，补全 JSON 迁移与默认值。
- [x] 重写 `ShortcutBindingTable` 两套键位（三平台、序列与 IDE 扩展键位），无冲突（`Validate()` 为空）。
- [x] 更新设置页文案/默认选择、MainViewModel/MainWindow 默认预设、诊断悬停按钮动态快捷键提示。
- [x] 更新相关集成/语言服务/IDE 测试，新增两套键位与迁移断言；将 VS 重命名修正为官方 `Ctrl+R, Ctrl+R`。
- [x] 更新 `Docs/DEVELOPER_TOOLS.md`、`Docs/CHANGELOG.md` 与 change 测试报告（`test.md`），执行构建、专项测试、默认门禁与真实桌面回归。
