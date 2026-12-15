# Gui 设计草案

[计数器与验收场景](spec.md) · [实施顺序](plan.md)

## 1. SwiftUI 风格如何落到 Old8Lang

采用视图函数、值式修饰符、单向状态更新和显式绑定。数组表达子视图顺序，普通函数负责组合，条件分支返回不同视图。这样可以沿用解析器、格式化和调试工具。直接暴露 Avalonia 控件会让脚本负责线程和事件解绑。自定义尾随闭包、属性包装器和 ViewBuilder 会扩大到语法和三个后端，等积累真实页面后再判断收益。

| 拟议 API | 行为 | Avalonia 映射 |
|---|---|---|
| Gui.Run(title, body) | 同步进入事件循环，body 为零参函数，必须返回一个 View，关窗后返回 | Application、主 Window |
| Gui.Text(text)、Gui.Button(label, action) | 文本为字符串，按钮接受零参同步动作 | TextBlock、Button |
| Gui.VStack(children)、Gui.HStack(children) | 数组元素必须是 View，允许空数组 | 纵向、横向 StackPanel |
| .Spacing(n)、.FontSize(n) | 分别用于栈和文本，同名属性后写覆盖，有限数值，间距非负、字号为正 | Spacing、FontSize |
| .Padding(n) | 每次调用包一层，边距非负且有限，使用设备无关单位 | Border.Padding |
| Gui.State(value)、.Get()、.Set(value) | 首版限字符串、布尔、数值，同类赋值，等值跳过 | 由会话持有状态引用 |
| .Bind()、Gui.TextField(hint, binding) | 第二阶段只接受字符串状态的可读写引用 | TextBox 与 Watermark |
| .Key(id) | 第二阶段提供同级唯一的非空字符串标识 | 由渲染器维护，不写入控件名称 |

修饰符返回新描述，原视图可安全复用。Padding 形成外层容器，所以示例先设 Spacing 再包 Padding。参数错误带上函数名、参数位置和源码位置。模板的计数逻辑拆成纯函数 NextCount(value)，Increment 调用它，便于无窗口测试。

第二阶段绑定示例，输入和预览共用一个状态，传给子组件时可只传 Bind() 的结果。

```old8
name <- Gui.State("")

func Editor() {
    return Gui.VStack([
        Gui.TextField("姓名", name.Bind()).Key("name"),
        Gui.Text("你好，" + name.Get())
    ])
}
```

## 2. 从点击到刷新

1. 脚本顶层创建状态。Run 在当前解释器宿主建立唯一会话，首次执行 Body，校验整棵不可变描述树后挂载控件。禁止在渲染期间创建或写入状态，避免反复重置和递归刷新。
2. 点击触发一次 Old8Lang 回调。Set 立即更新读值并标记会话需要刷新。一次事件内多次写入只向 UI 队列提交一次刷新。首版重算整个 Body，暂不维护属性级依赖图。
3. 渲染器按父节点、控件种类和同级位置复用控件。引入 Key 后，有键节点按键匹配，换类型重建，重复键在更新前报错。删除子树时解绑并释放回调。复用按钮只替换回调引用，避免一个点击执行多次。
4. 输入框仅在文本实际变化时写回。控件到状态、状态到控件分别设置重入保护，输入法正在组合时延后外部写入，提交后再对齐。先用真实输入法验证，再决定是否开放该控件。
5. 动作或渲染抛错时停止接收事件，记录原始脚本堆栈，清理窗口，在 Run 边界重新抛出。正常退出同样撤销队列任务、事件订阅和捕获作用域。会话关闭后拒绝旧回调。

## 3. 宿主和发布

| 位置 | 职责与约束 |
|---|---|
| libs/Old8Lang.GuiLib（新增） | 纯 C# 视图描述、状态、校验和差异计算。回调以委托表示，可脱离桌面测试 |
| libs/Old8Lang.GuiLib.Avalonia（新增） | 引用 GuiLib，创建桌面应用、控件、主题和事件适配器。以现有 IDE 项目的 Avalonia.Desktop 12.2.1 为首次验证基线，不依赖 IDE |
| Old8Lang.Modules.Official | 将 Gui 模块、View、State、Binding 映射到语言值，校验可调用对象并捕获当前作用域。通过运行时契约调用，禁止创建新解释器 |
| Old8Lang.Hosting 与 CLI | 组合根按宿主注册模块并传入桌面实现。CLI 持有 Avalonia 实现依赖，Official 只依赖纯库抽象。Runtime、其他后端及 ProjectSystem 不引入 Avalonia |
| templates/gui | 复用 ProjectSystem 的内嵌资源和模板描述协议。IDE 使用同一模板目录，以子进程启动项目 |

建议首版完整 CLI 随附桌面依赖，允许安装体积增加，换取离线运行。只在 Run 初始化图形平台。普通脚本、模板枚举和测试不能尝试打开显示器。发布前比较各平台产物大小与普通脚本冷启动，若体积不可接受，可将适配器改为可选桌面发行组件，保留相同的脚本 API。缺失适配器时明确提示所需发行组件。

CLI 入口已有 STAThread 标记，仍须追踪实际脚本执行线程。原型要求从进程主线程进入 Run，解释器与 UI 同线程串行执行，窗口关闭前保持解释器作用域有效。先验证阻塞 Run 期间能安全调用语言函数并恢复原帧。若失败，优先调整宿主执行入口或增加最小回调契约。禁止后台线程直接操作状态和控件。首版拒绝异步动作、嵌套 Run、同进程第二次启动及已有桌面循环的宿主。长耗时工作会阻塞 UI，异步调度另立里程碑。

参考 [Avalonia 线程模型](https://docs.avaloniaui.net/docs/app-development/threading)、[仓库装配边界](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)和[模板命令](../../Docs/CLI_GUIDE.md#原生项目模板命令-new)。语言支持闭包不能证明桌面回调可用，IL、VM 在独立验证前应明确拒绝 GUI 入口，禁止静默切换后端。
