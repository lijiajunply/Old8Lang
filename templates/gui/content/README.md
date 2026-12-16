# {{ProjectName}}

{{Description}}

> 运行要求：桌面 GUI 默认使用 Old8Lang **解释模式**（`-f`），同时支持 **IL 模式**（`-il` / `-c`）与 **VM 模式**（`-vm`），且需要图形桌面环境；生成项目与纯逻辑测试无需打开窗口。

## 运行

```bash
old8lang run start
```

等价于（解释模式）：

```bash
old8lang -f src/main.old8
```

也可以使用 IL 或 VM 模式运行同一份代码：

```bash
old8lang -il src/main.old8
old8lang -vm src/main.old8
```

关闭窗口即退出程序。

## 说明

- 界面由 `src/main.old8` 中的 `Body` 函数描述，`Gui.State` 保存状态，按钮回调更新状态后自动刷新。
- 计数逻辑位于 `src/counter.old8`，不依赖 `Gui` 模块，便于无桌面环境测试。
- 三个执行模式均使用当前后端同步执行 `Body` 与按钮动作，无需在脚本中指定回调后端。

## 常见错误

- 启动时提示缺少桌面适配器或无法初始化图形平台：请在带 GUI 组件且包含桌面适配器的 Old8Lang 发行版桌面会话中运行；无桌面环境可运行不打开窗口的逻辑测试 `old8lang -f tests/test_main.old8`。

## License

{{License}}
