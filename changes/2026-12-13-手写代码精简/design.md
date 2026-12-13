# 设计与取舍

[目标](spec.md) · [阶段与退出条件](plan.md)

## 从小范围等价替换开始

| 顺序 | 证据与入口 | 最小改动 | 必须保留 |
|---|---|---|---|
| 1 | [ClassParser](../../Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs#L826) 与 [FunctionParser](../../Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs#L494) 的泛型参数解析前 110 行仅访问级别不同 | 在 Syntax 内共用参数解析，先保留各自的 where 入口。检查解析器是否共用游标和诊断上下文 | 类、接口、函数的 AST、约束顺序、源位置和出错时消耗的 token。类与函数的报错文字不同 |
| 2 | [实例方法](../../Old8Lang.Runtime/InstanceMethods) 20,328 行，[全局函数](../../Old8Lang.Runtime/GlobalFunctions) 7,934 行。两者合计也小于项目目标 | 从 [AtomicIntFunctions](../../Old8Lang.Runtime/GlobalFunctions/Implementations/Concurrency/AtomicIntFunctions.cs) 中同签名的简单操作试验公共参数检查和 IL 调用辅助方法，逐族推广 | 公开类型、名称和别名、参数数量、命名参数、求值次数与顺序、异常位置、返回类型及 IL 调用目标 |
| 3 | [实例方法初始化](../../Old8Lang.Runtime/InstanceMethods/Core/InstanceMethodInitializer.cs) 有 300 次显式注册 | 对照注册清单，复用已有元数据。仅当可真正删除两处以上规则且收益覆盖维护成本时再考虑生成 | 顺序、重名处理、宿主隔离、冷启动。避免运行时扫描程序集 |
| 4 | [循环执行](../../Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow) 中多处处理控制流标志 | 只提取无资源所有权的相同判断。保留同步、异步、生成器各自的退出与释放路径 | break、continue、return、异常、取消、finally 的次数与顺序 |
| 5 | [IL 成员访问](../../Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs)、[字节码编译](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs)、[语义分析](../../Old8Lang.LanguageServer/Services/SemanticAnalyzer.cs) 文件较大 | 分别建立重复分支清单，先验证局部规则，再决定是否抽取。文件长度不构成删除依据 | IL 栈与类型、VM 指令和序列化、LSP 诊断与补全结果 |

## 边界与风险控制

- 遵循[程序集约束](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)。解析规则归 Syntax，运行时值与共享契约归 Runtime，后端内部优化留在各自程序集。后端互不引用，官方模块仍由 Hosting 装配。
- 优先用已有辅助方法。若复用需要大量模式标志、反射、动态分派或额外分配，先保留独立实现。避免把差异藏进通用解释框架。
- 候选删除项先查静态调用、反射和字符串绑定、生成代码、序列化、插件与外部公开入口，再用对应测试验证。无引用或覆盖率为零单独都不足以删除。
- 首轮避开 [Todo](../Todo.md) 中的 IL 异步状态机问题，以及 [Rider 治理](../2026-12-13-Rider代码质量治理方案/spec.md) 正在处理的 IDE 生命周期。重叠改动先重测基线。
