# 修复设计与取舍

## 1. G1：类型与 null 契约（R03/R05/R06/R07）

建议采用兼容现有解释器/IL 引用类型行为的契约，不在本轮引入严格非空引用类型制度：

| 注解 | 接受 null | 适用边界 |
|---|---|---|
| int/double/bool/char 等已识别值类型 | 否 | 声明、后续写入、形参、显式返回 |
| T? | 是 | 非 null 时继续校验 T，不因物理槽是 object 放行错误类型 |
| string、已解析用户类及其他已识别引用类型 | 是 | 保留既有兼容性；T? 可显式表达意图，本轮不提供严格引用非空保证 |
| object/any、无注解动态绑定 | 是 | 保留 null，不转成 void 或默认数值 |
| 未解析的类型名 | 不因名字未知而默认当作可空引用 | 保留原有类型解析错误 |

依据：Grammar §5.3.1 明确值类型非空；Runtime `TypeChecker.IsTypeCompatible(expected, actual)` 当前允许引用类型 null，`IlTypeErrors.ConvertReturn` 也显式允许引用类型 null。选择全面禁止引用 null 会改变已有可用脚本，故不选。实施时补明 Grammar 中引用类型的兼容规则。

源码已核对：`Runtime/TypeSystem/TypeChecker.cs` 的 `ValidateAndConvertReturnType` 调用 `IsPolymorphicCompatible(actual, expected)`，但后者回退到参数顺序为 expected/actual 的 `IsTypeCompatible` 时未交换。它是 R03 的明确检查点，尚未实测证明是唯一根因。不可只给 `return null` 添加特判：应核对 annotation manager 存在/缺席两路、联合/交叉/泛型与函数签名兼容性，防止改一个返回值分支扩大错误接受范围。

建议在 Runtime 建立或复用按“声明注解 + 值”检查的共同入口；返回和赋值各保留自己的错误上下文。复用 `IlTypeErrors`、`TypeAnnotationManager` 与 `Interpreter/VariateManager.cs` 现有设施，不引入进程共享注解表。VM 在声明、StoreGlobal/后续写入和参数/返回检查路径对接相同规则。

绑定需保留声明注解，与 CLR 存储类型及表达式临时推断类型分开；赋值顺序为 RHS 单次求值 → 按绑定原注解校验/转换 → 成功提交。失败保持旧槽值；RHS 已发生的副作用不回滚。函数写全局、闭包写回、async 写回不得丢注解，未注解变量仍可动态改变类型。IL 必须在写槽前检查动态 null，不能用 object 槽、拆箱或 CLR 默认值代替语言校验。

## 2. G2：IL 绑定写回（R04/R09）

源码：`Compiler/Visitors/CompilerVisitor.SetValueToIl.cs`。

普通赋值入口 `EmitDefaultSetValueToIl` 已分派 captured/shared captured、实例字段、形参；`EmitOperationSetValueToIl` 在捕获分支后直接做累加优化/局部槽写入，未覆盖普通形参与字段。这为两项提供共同修复入口。

先解析目标绑定再选择优化：保留现有遮蔽顺序，同一个目标的普通 RHS 与 Operation RHS 必须写到同一槽。复用/抽取已有参数 `starg` 和字段 `ldarg.0`/`stfld` 逻辑，完成声明类型校验、类型转换、窄化信息失效；已提升参数按共享单元写入，不误写原参数槽。全局继续走现有全局入口，不把字段或参数变成新局部。仅真实局部可用 `TryEmitIntDynamicAdd`。

不做整个编译器存储层重写。先各补回归，再小范围统一分派；带 G1 注解的目标不得被优化绕过。

## 3. G3：IL 全局对象与同步闭包（R08/R10）

源码入口：`Compiler/GlobalVariableAnalysis.cs`、`Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs`、`Compiler/ClosureDisplayClassFactory.cs`、`Compiler/OperationHelpers/DotOperatorILHelper.cs`。

R08：先对比返回全局、返回参数、返回局部三个版本的类型推断和 IL，追踪全局读取的实际栈类型、声明返回类型、成员访问接收者三者。只在真实错配边界补转换；禁止盲目 cast 或强行把所有全局具体化。全局后续重绑定仍应读取新值，已返回的对象保持原引用。根因尚待复现与反汇编确认，不能把 Todo 对 GlobalVariableAnalysis 的怀疑当作定论。

R10：核对捕获收集是否包含 ArgumentIndices，捕获源装载是否使用真实参数索引，显示类及 object[] 环境是否均注册捕获类型和共享单元。可写参数捕获须与外层后续读取共享绑定；只读路径可沿用既有优化。覆盖具名函数/lambda、多层捕获、参数遮蔽、多闭包与返回后调用，不退回解释器执行。与 G2 的写回目标保持一致。

## 4. G4：lambda 内 await 边界（R01）

入口：`Compiler/AsyncGeneration/AsyncExpressionAwaitLowerer.cs`、`AsyncStateMachineGenerator.cs`、函数编译入口和 `Old8Lang.Tests/Compiler/Async/AsyncLambdaAndDecoratorTests.cs`。

先区分“外层 async 中调用同步 lambda，lambda 内 await”和“真正 async lambda”：await 扫描不得越过函数定义边界，把内层 await 当作外层挂起点；函数调用本身及其前后副作用必须完整保留。同步 lambda 的 await 以当前解释器/VM 可复现行为为对照，优先复用 IL 已有同步执行 await 能力；真正 async lambda 归自己的状态机。若现有能力不能复用，单独补生成策略，不能把静默跳过替换成永久不支持就宣称完成。

验证同步完成、受控挂起、异常、重复调用、捕获写回和 lambda 作为实参。禁止通过 Sleep 时序猜测恢复完成；用宿主 TCS 协调。V01 只保留复检，不因修 R01 顺手重写状态机字段提升。

## 5. G5：VM 推导式栈与局部生命周期（R11/R12）

入口：`VirtualMachine/Visitors/BytecodeVisitor.Values.cs` 的 `VisitListComprehension` / `EmitComprehensionLevel`、`VM/Helpers/VirtualMachine.Helpers.FunctionCall.cs` 的 `__list_append`，以及实际 CallNative 执行路径与局部分配器。

源码确认追加调用后没有 Pop，helper 返回 null；是否每次 CallNative 都压回结果须在 P0 追踪，不能只据 helper 返回值定因。建立栈契约：表达式净增 1，循环体净增 0；循环正常退出/过滤/嵌套都恢复入栈高度；推导式不得消耗调用前已压入的实参。确认调用会压回 null 后，在追加语句处平衡返回值，保留通用 CallNative 的既有约定。

R11 同时核对 result/iterator 临时槽分配、FreeLocal 的使用期、嵌套投影与后续 for 子句的 AST 区别。外层列表和迭代器必须在内层编译期间仍有效；不要把投影推导式展开成同一结果列表的追加层。允许先修栈泄漏再复测 R11；若同时消失仍为 R11 保留独立回归，不强行制造第二处修复。

## 6. G6：锁包装器能力（R02）

入口：`Runtime/AST/Expression/Value/Special/LockedVariableLangValue.cs`、`Compiler/OperationHelpers/DotOperatorILHelper.cs`、VM 成员派发。已核对 IL 仅映射 Get/Set/Add，Value 走属性分支。

以解释器现有成员语义为基线，先记录各成员实参数量、返回值、类型错误、回调异常与锁释放。把原子操作提取/复用为 Runtime 的后端无关方法，IL 和 VM 做薄适配，不能拆为 Get+Set。Update 的回调执行通过已有运行时调用契约调用所属后端函数值，Runtime 不引用后端。参数从左到右只求值一次，异常后锁可继续使用；作用域/捕获保留宿主模块目录。

`API_REFERENCE §2.5` 只提到 Lock，未列此包装器成员签名；实施先补签名与返回约定，避免把源码支持误写为已有文档承诺。功能回归与并发压力分档执行。

## 7. G7：字符串迭代（R13）

入口：`Compiler/Visitors/CompilerVisitor.Statements.cs` 的 `EmitForInElementConversion`，对照同编译器 `ExpressionsAndValues.cs` 的推导式元素转换。

当前 for-in 转换只有 int 数组/泛型 int 分支，无字符串转换。复用推导式现有装箱 char → 单字符 string 转换，保留变量绑定、弃元、break/continue、Dispose 和 async 分支。只转换字符串迭代产生的 char，不把语言独立 char 值全部改为 string。动态 object 持有字符串的情况须运行时识别来源，不能只修静态 typeof(string)。Unicode 行为对照三端现状，本轮不改变字符枚举单位。

## 8. 程序集与验证边界

Runtime 放类型契约、包装器原子能力；IL 生成与闭包在 Compiler；VM 字节码与成员执行在 VirtualMachine；解释器接入共享校验时留在 Interpreter。遵守 DEVELOPMENT_WORKFLOW §4.1，不允许后端互引。修改绑定或闭包作用域派生后必跑 Architecture。

不新增 AST，预期不需要 CodeGen；若复现后确实需要语法变更，先补设计，再按语法→解释→IL→VM 逐级验证并更新 EBNF。尚未实测的支持矩阵不提前改成 ✅。
