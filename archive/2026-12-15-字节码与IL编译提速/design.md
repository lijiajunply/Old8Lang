# 编译路径与取舍

## 现有计时边界

- [VMCommand](../../apps/Old8Lang.App/Commands/VMCommand.cs#L129) 在解析后重启计时器，包含创建 BytecodeCompiler、绑定解释器和设置选项。[Compile](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs#L231) 做删除分析、类型注册、全局及导入预处理、锁定名收集、类/函数/扩展预处理、主函数发射和默认优化。PerformTypeChecking 已跳过无消费者的推断，保留注册及警告语义。
- [CompilerCommand](../../apps/Old8Lang.App/Commands/CompilerCommand.cs#L104) 计量 [Compiler.Compile](../../Old8Lang.Compiler/Compiler.cs#L330) 整个调用，含上下文安装与恢复、删除分析、顶层 await 检测、全局及锁定分析、会话初始化、导入、声明预执行、按配置推断、IL 发射、槽位收尾、按配置验证与委托创建。委托首次调用另计。
- [VM 大文件基准](../../Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs#L47) 可用于规模趋势。两端 CLI 新进程仍须单独测量。运行时循环次数不会等比例增加编译工作量。

## 优先路线

1. 对默认构建与 ReadyToRun 做配对试验。预编译 .NET 编译器自身可以减少首次进入方法的成本，脚本仍逐次完整编译。比较普通、仅核心程序集、完整预编译三种发布包的耗时、体积及平台可用性。保留普通发布开关，不要求开发者在每次 build 后发布。
2. 在普通和候选产物上分别做阶段计时与 JIT 事件采集，核对进程内第二次编译（新 AST、新宿主）。分离首次方法编译、静态初始化、反射与随节点数增长的成本。采样和插桩仅作归因，正式结果关闭追踪。每次以剩余耗时重新排序。
3. 只优化有实测占比的阶段。若当前耗时为 T，目标为 B/5，则即使完全消去候选阶段也要覆盖至少 1−B/(5T) 的当前耗时。低于此值时扩大调查范围，禁止简单相乘局部倍数。

## 后端候选及保护条件

| 位置 | 试验 | 必须守住的行为 |
|---|---|---|
| Old8Lang.Compiler | [ContainsAwait](../../Old8Lang.Compiler/Compiler.cs#L173) 当前创建临时 DynamicMethod、LocalManager 和状态机生成器，再反射读取 AwaitInfos。抽取共用的纯检测逻辑，旧新结果先双跑比对 | 顶层、嵌套函数、异步 lambda 的边界和错误位置一致，不能把内部 await 当成顶层 |
| Old8Lang.Compiler | 对类方法分别计量声明执行、符号解析、类型构建、方法发射和委托创建。若重复反射显著，仅复用稳定 CLR 成员信息，按完整签名区分重载 | 不共享动态类型、LocalManager、槽位、调试映射或解释器引用，保留装饰器及导入执行次序 |
| Old8Lang.VirtualMachine | 对声明预处理分段计时。先按原有遍历范围和源序收集分类索引，仍按原阶段消费。无相关节点时仅跳过已证实无副作用的空扫描 | 保留前向引用、继承、扩展、同名遮蔽和警告顺序，核对函数及常量索引、跳转与行号 |
| Old8Lang.Runtime | 两端各自做一次 DeletionAnalysis。若大文件扫描显著，评估一次编译内复用只读语法信息，先验证所有嵌套作用域 | 不跨编译复用可变 AST，不引入后端依赖，锁定及删除诊断不变 |

不优先做脚本磁盘缓存或常驻进程。它们无法覆盖新进程首次编译，且 import、声明执行与宿主状态会影响结果。若预编译体积或平台成本不可接受，单独报告纯源码路线与目标差距。
