# Old8Lang GUI 类库与桌面项目模板提案

状态为已实现（2026-12-15）：Gui 模块、Avalonia 桌面适配器、官方绑定与 gui 模板已完成，macOS 实机验收通过；Windows/Linux 待各自实机验收，文档暂只声明 macOS 支持。配套材料有[设计](design.md)、[实施计划](plan.md)、[任务](task.md)和[验证记录](test.md)。

## 面向开发者的目标

开发者只写 Old8Lang，用函数组合视图，用修饰符设置样式，用状态驱动刷新。桌面实现采用 Avalonia。第一版优先交付可运行的单窗口应用，支持解释模式。目标平台为 Windows、macOS、Linux 桌面，各自通过实机验收后再声明支持。

最小体验从计数器开始，下面是拟议的完整单文件写法。

```old8
import "Gui"

count <- Gui.State(0)

func Increment() {
    count.Set(count.Get() + 1)
}

func Body() {
    return Gui.VStack([
        Gui.Text("点击次数 " + count.Get().ToStr()).FontSize(24),
        Gui.HStack([
            Gui.Button("加一", Increment),
            Gui.Button("清零", () -> { count.Set(0) })
        ]).Spacing(8)
    ]).Spacing(16).Padding(24)
}

Gui.Run("Counter", Body)
```

这里传入 Body 函数本身。宿主在首帧和状态更新后重新调用它。提取子视图时只需写另一个返回视图的函数。状态在 Body 外创建，每次渲染读取同一份值。

## 模板验收

```sh
old8lang new gui -n Counter --tests
cd Counter
old8lang -f tests/test_main.old8
old8lang -f src/main.old8
```

- 带 GUI 组件的发行版离线生成项目。无需用户创建 C# 工程、编辑 XAML 或执行 NuGet 还原。省略 --tests 时无测试文件和 test 脚本。
- 单元测试在无显示器环境验证计数逻辑。启动后窗口标题为项目名，初值为 0。连续点两次加一显示 2，清零后显示 0。键盘可聚焦并激活按钮。关闭窗口后进程正常退出。
- 第二个验收场景为输入框与文本预览。连续输入中文时，焦点、选区和输入法组合不因刷新而丢失。此场景通过后才发布双向绑定。
- 首版范围外包括新增语法、可视化设计器、移动端、嵌入现有 Avalonia 应用、多窗口、独立安装包生成及 IL/VM 回调支持。项目模板产出源码，运行依赖带 GUI 的 Old8Lang。
