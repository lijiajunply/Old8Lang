# 优先恢复带类型检查的指令融合

## 1. 先优化局部整数赋值

[赋值生成](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs#L240) 在带注解变量重赋值时发出 `LoadAnnotationCleared → JumpIfTrue → AssertType → StoreLocal`。[现有指令融合](../../Old8Lang.VirtualMachine/Bytecode/Optimization/BytecodeOptimizer.cs#L525) 要求算术和写回相邻。[主循环](../../Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs#L620) 已内联常用算术，注解状态查询和类型断言仍会进入通用分派。实测算术循环每轮两次写回，正常路径共 14 条指令。无局部注解的诊断输入只需 6 条，耗时仍高于正式目标。

首选在 VM 内部识别带检查的完整写回序列，保持原始指令和偏移不变。只在跳转目标对应同一写回槽、无外部入口或异常边界、局部槽未被捕获且操作数均为直接整数时尝试融合。先用宽整数求和，结果仍为 Int32 时，无论注解是否已清除都可通过 int 校验。溢出、动态值、共享单元等情况在改栈和写槽前回原指令，保留提升、类型错误、源位置和捕获效果。显式声明与重新激活注解继续走原路径。调试或分析开启时逐条执行。

不能直接删掉检查。[注解契约](../../Docs/Old8Lang_Grammar.md#L1064) 要求后续写入持续校验，`del` 又能解除约束。[栈操作](../../Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Stack.cs#L148) 还会在共享单元传播清除状态。

## 2. 让可证明唯一的覆盖方法复用分派结果

现有[方法缓存](../../Old8Lang.VirtualMachine/VM/InlineCaches.cs#L119) 有四个槽。示例只有两种接收者，诊断发现缓存为空。[候选计数](../../Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs#L962) 沿继承链按方法名和可接受参数数量累加，子类和基类的 score 各计一次。[回填条件](../../Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs#L1230) 要求计数至多为一，导致每次都回到常规解析与参数数组构造。改大缓存容量不能解决回填受阻。

先沿用完整解析确认目标，限定公开、固定位置参数、无默认值、无泛型、同步、同签名覆盖，排除隐式 this 后比较签名。仅在按现有解析顺序能证明目标唯一时缓存，校验宿主、定义模块、接收者元数据和参数类型，绑定变化时失效。存在真实重载、同名跨模块、访问权或参数形态不确定时走原解析。不要取消多候选保护。

## 3. 单项仍未达标时才试热点编译

[调用快路径](../../Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs#L53) 已池化调用帧与局部数组，仍要搬运参数、执行类型检查、进入并清理帧。八参和捕获委托整批仅分配 1,120 B 和 880 B。优先测调用边界与分派成本，继续扩大对象池缺少依据。

先在 Old8Lang.VirtualMachine 内试验有类型保护的整数循环和固定小函数内联。若仍有差距，再按回跳热度为重复运行的字节码块生成专用委托。禁止依赖 Old8Lang.Compiler。缓存按函数和字节码版本管理，限制容量与生命周期，运行态值从当前帧取得。禁止把某个宿主的变量值固化进共享代码。无动态代码能力、开启工具、涉及异常区、defer、异步、生成器或跨线程共享的路径沿用原 VM。

退出专用路径必须能恢复原始 IP、求值栈和局部槽，已完成的副作用不能重放。首次生成成本为 C、每次节省 Δt 时，至少需要 C / Δt 次命中才能摊平。单次运行的长循环也要测首次命中和切换成本。
