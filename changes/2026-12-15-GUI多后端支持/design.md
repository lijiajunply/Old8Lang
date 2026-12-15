# 设计与决策依据

## 现状和风险

[复现记录](test.md) 证明两个编译器当前在导入处拒绝执行。以下根据源码区分已知约束和打开导入后需要实测的行为。

| 位置（仓库根相对路径） | 观察与影响 |
|---|---|
| Old8Lang.Modules.Official/OfficialModules.cs | Gui 描述符显式设置 InterpreterOnly。CompilerVisitor.Statements2.cs、BytecodeVisitor.Statements.ImportAndNative.cs 及 VirtualMachine.Helpers.ModuleAndObject.cs 都检查这一标志。保留通用保护，最终仅调整 Gui 描述符 |
| Old8Lang.Modules.Official/GuiBinding.cs | Button 和 Run 校验 FuncLangValue、读取 CurrentNativeCallManager，执行时保存并恢复 IsReturn / Result。直接交给它们 IL 委托或 VM 闭包会被类型检查拒绝 |
| Old8Lang.Hosting/Old8Host.cs、libs/Old8Lang.GuiLib/GuiDesktopRegistry.cs | 桌面按 StandardLibraryCatalog 对象身份注册。即使两个目录内容一致，复制目录也会丢失桌面绑定 |
| templates/gui/content/src/counter.old8 | NextCount(value) 未标注参数类型。需单独验证 IL 类型推断、跨文件导入和 State.Get() 的 object 返回值，不能把模板失败全部归因于 GUI |
| apps/Old8Lang.App/Program.cs | Main 有 STAThread 并注册 AvaloniaGuiDesktop。仍需追踪编译后真正执行入口的线程，检查 CLI 是否经过线程池 |

## 共同调用路径

脚本调用 Gui.Run → 官方绑定校验并绑定 Body → 按调用宿主目录取桌面 → GuiSession.Start 渲染 → Button 保存可重复调用的动作 → DispatchAction 执行 → 状态变更驱动原有刷新 → 关闭后 Run 返回或重抛。GuiSession 继续负责事件、刷新与关闭，Avalonia 只处理视图和桌面生命周期。

建议在 Runtime 定义最小的同步原生调用上下文，名称暂定 NativeCallContext。优先复用现有调用作用域和执行实例，不让 GuiLib 依赖语言后端。

| 成员 | 责任 |
|---|---|
| StandardLibraries | 当前执行宿主的原始目录，供 Run 查找桌面 |
| BindCallback(raw) | 由后端识别原始函数值，返回带声明参数数目、异步标志、同步 Invoke() 的已绑定对象。无法识别时返回失败，由官方绑定生成对应参数错误 |
| Invoke() | 持有真实执行实例和捕获环境，返回统一 CLR 值。动作返回值丢弃，Body 结果必须是 GuiView。异常保留原始语言错误和位置 |

1. 在原生调用边界建立上下文，优先显式传递。为保持现有静态导出签名，可用线程局部的可嵌套作用域，进入时保存前值，finally 恢复。解释器可从现有 PushNativeCallManager 桥接。IL 在生成的执行入口包裹作用域，VM 在实际执行入口绑定当前 VM，禁止在编译时缓存当前宿主。避免每次普通函数调用分配新上下文。
2. 在 Button 构造时完成绑定，允许在 Run 前创建。保存已绑定对象，调用时重新进入原上下文，嵌套创建按钮仍能找到正确宿主。绑定对象跟随脚本值或视图生命周期，禁止全局静态持有 VM、委托或窗口。关闭后由会话过滤迟到事件，避免旧视图延长执行实例寿命。
3. 在 Modules.Official 统一检查参数顺序、声明零参和同步性。拒绝异步函数时不执行函数体。沿用 GuiErrors、GuiView 检查以及 ExceptionDispatchInfo 重抛。无上下文与缺桌面分别诊断，纯视图方法无需桌面。后台写入/派发继续由现有会话线程检查处理。
4. 仅在边界转换值。保留 GuiState、GuiBinding、GuiView 引用身份，数组/列表逐项拆箱并报告错误子项索引。保持数值、布尔和字符串区别，检查小数、非有限数、空集合与 null。不得把视图转字符串或把状态复制成普通字典。

## 各后端落点

### 解释模式

在 Runtime 已有 FuncLangValue 执行路径适配同步调用，保留 AsyncFuncLangValue 拒绝、参数检查、原 manager、返回标志恢复及原生值解包。先让现有解释模式正负例全部通过，再切换其他后端。不要通过 FuncLangValue.Run 执行编译后端的用户函数。

### IL

- 沿 CompilerVisitor.Statements2、DotOperatorILHelper 和 ClosureInvoker 跟踪实际发射代码。分别验证静态导出、选择导入、点调用、属性访问。七个导出使用 object 参数，六个返回 object，Run 返回 void。检查装箱、数组元素、链式调用的运行时类型分派和 void 栈平衡。优先修正通用原生互操作路径，避免在编译器硬编码控件名称。
- 具名函数作为值传递时生成可调用委托，捕获闭包保留 display class 和共享变量。优先使用强类型零参调用或生成包装委托，把 void 归一为空、返回值装箱。按脚本声明判断参数和异步性，不能把隐藏环境参数算入；若现有值转换抹掉元数据，在函数转原生参数时保留描述。反射兜底仅解开调用包装异常。
- 编译结果执行时绑定编译所用宿主目录，覆盖 CLI 和直接 Compiler.Compile(... )() 两条入口。连续执行两个宿主的编译结果验证隔离。开启 IL 验证，禁止退回 AST 执行 Body 或动作。

### VM

- 追踪原生静态方法调用与实参转换，确保 FunctionMetadata、ClosureValue 在进入绑定前不被字符串化。复用 VirtualMachine.Helpers.StaticClasses.cs 中 InvokeCallable 的分派，闭包携带 CapturedVariables 和 ConstantPool，具名函数使用原 VM 全局环境。
- 同步重入时记录求值栈深度和调用帧边界，在原 VM 调用。只读取高于快照的返回值，finally 清掉额外槽位并校验帧、指令位置和异常处理边界。栈低于快照按内部错误处理。现有 CallCallableSafely 会丢弃结果，CallCallableAndGetResult 假设独占 worker，均不能原样承担 Body。验证异常不会被外层脚本提前捕获，先关窗再从 Run 抛出。
- 同一线程复用执行实例，保留全局写回。字节码只保存函数和常量等程序信息，加载时从当前宿主重建上下文。验证跨模块函数、常量池和闭包往返。默认不变更字节码格式。

## 取舍与扩展

只解除导入限制无法满足回调类型检查。为两个后端复制 GuiSession 会形成三套刷新和错误处理逻辑。统一绑定配合后端适配可把差异限制在函数调用和原生值转换处。

独立 IL 需另查 PersistedIlCompiler 的依赖收集、生成入口、目录重建、Avalonia 及平台原生资产。已有 Old8Lang.GuiLib.dll 条目不足以证明支持。先测试无桌面逻辑与 Run 缺适配器诊断，再在干净目录验证启动、点击与关窗。未通过前明确记录此路径的限制，不能用源码 -il 成功代替发行物验收。
