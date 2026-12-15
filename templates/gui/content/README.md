# {{ProjectName}}

{{Description}}

> 运行要求：桌面 GUI 仅支持 Old8Lang **解释模式**（`-f`），且需要图形桌面环境；生成项目与纯逻辑测试无需打开窗口。

## 运行

```bash
old8lang run start
```

等价于：

```bash
old8lang -f src/main.old8
```

关闭窗口即退出程序。

## 说明

- 界面由 `src/main.old8` 中的 `Body` 函数描述，`Gui.State` 保存状态，按钮回调更新状态后自动刷新。
- 计数逻辑位于 `src/counter.old8`，不依赖 `Gui` 模块，便于无桌面环境测试。
- IL 与 VM 模式不支持 GUI，会明确报错而不会静默切换后端。

## 常见错误

- 用 `-il` / `-vm` 启动时报告 `MODE_UNSUPPORTED_ERROR`：GUI 仅支持解释模式，请改用 `old8lang -f src/main.old8` 或 `old8lang run start`。
- 启动时提示缺少桌面适配器或无法初始化图形平台：请在带 GUI 组件且包含桌面适配器的 Old8Lang 发行版桌面会话中运行；无桌面环境可运行不打开窗口的逻辑测试 `old8lang -f tests/test_main.old8`。

## License

{{License}}
