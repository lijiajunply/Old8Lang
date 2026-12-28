# 设计

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 总体思路

编译期能证明类型的地方生成普通 C#，证明不了的地方退回现有动态形态。两者之间只在明确的边界上做一次校验和转换。

`FunctionCall_8Args` 的目标形态：

```csharp
// 强类型核心：没有 using、没有 Mark、没有数组，JIT 可以内联
private int __fnT_fold8(int a, int b, int c, int d, int e, int f, int g, int h)
    => unchecked(a + b + c + d + e + f + g + h);

// 调用点：sum <- sum + fold8(i, 1, 2, 3, 4, 5, 6, 7)
__l_sum = IlFast.AddChecked(__l_sum, __fnT_fold8(__l_i, 1, 2, 3, 4, 5, 6, 7), 8, 8);
```

原型证明该形态在现有的可回收程序集里能达到 0.03~0.05 ms（[test.md §2](test.md#2-原型上限实验)）。

### 备选方案

| 方案 | 结论 |
|---|---|
| A. 编译期类型化降级（选定） | 类型信息本来就在注解里，产物可读，可用 `--dump-csharp` 检查，持久化 DLL 同样受益 |
| B. 只优化运行时原语（缓存调用点、池化参数数组） | 去不掉装箱和间接调用，原型中仅位置埋点与作用域就占 0.6 ms。只作为动态路径的补充 |
| C. 把 VM 的 Expression Tree JIT 搬到 IL | 后端互不引用，且多一层运行期编译 |
| D. 改用不可回收程序集换取分层 PGO | 原型中两者没有稳定差距，却会失去卸载能力。不做 |

## 2. 类型化降级（R1）

现在每个表达式有两条路：`TryEmitTypedExpressionAny` 失败后再调 `EmitExpression`。两边的规则各写一遍，已经产生分叉，失败时子表达式还会被发射两次。

改为一个入口，返回代码和静态类型：

```csharp
internal readonly record struct Lowered(string Code, StaticType Type, Effects Effects);
```

- `StaticType`：`Int`、`Double`、`Bool`、`Char`、`String`（可空）、`Class(decl)`（可空）、`Object`。
- `Effects`：`Pure`、`MayThrow`、`CallsUnknown`，供 §6 判断是否需要位置和作用域。
- `EmitExpression` 保留签名，内部取 `Lowered.Code`。C# 自动装箱，现有调用方无需改动。

`VariableSlotPlanner` 内的类型推断改为调用同一套规则，不再单独维护。

### 运算规则

除整数溢出按下述裁定改变外，以当前 IL 行为为准，只在能证明等价时使用原生运算。

| 运算 | 静态类型 | 生成 |
|---|---|---|
| `+` `-` `*`、一元 `-`、`++` `--` | int | `IlFast.AddChecked` 等，类型 `Int`，溢出抛 `OVERFLOW_ERROR` |
| `/` `%` | int, int | `IlFast.DivideInt` / `RemainderInt`，除数为 0 或 -1 走冷路径。最小值除以 -1 报溢出，取余得 0 |
| `+ - * /` | 含 double | 原生 double 运算，除数为 0 走冷路径 |
| `+` | string, string | `IlFast.Concat`，`null` 按 `"null"` 拼接 |
| 大小比较 | string, string | `string.CompareOrdinal`，先用测试锁定现有排序规则 |
| 其他 | — | 退回 `IlDynamicIntrinsics` |

**整数溢出（2026-12-23 维护者裁定）**：两个 `int` 运算溢出一律抛 `OVERFLOW_ERROR`，不回绕，也不提升为 `double`，与注解和结果去向无关。强类型路径与 `IlDynamicIntrinsics` 同时采用，开关两侧一致。因此 `int * int` 的静态类型就是 `Int`，原方案的整型推测不再需要。

## 3. 三层函数入口（R2）

| 层 | 签名 | 何时生成 | 用途 |
|---|---|---|---|
| 核心 `__fnT_f` | `int (int, string?)` | 符合条件的函数 | 实参类型全部已知 |
| 定位适配 `__b<形状>__fnT_f` | 逐参为原生类型或 `object?` | 仅当存在需校验实参的调用点，按实参形状各生成一个 | 求值完所有实参后再校验转换 |
| 通用 `__fn_f` | `object? (IlCallArguments)` | 始终 | 函数值、命名参数、展开、模块导出、`build-dll` |

函数体只在核心层出现一次，另外两层只负责绑定后转发。

定位适配层不能省：`f(dyn(), say())` 必须先执行 `say()` 再报 `dyn()` 的类型错误（已实测），所以不能在调用点就地校验。校验失败沿用函数声明位置，与现状一致。

### 参数与返回类型分别判定

- **参数**：注解是标量或可特化的类时使用原生类型，否则该参数为 `object?`。
- **返回值**：只有每条 `return` 都能证明是非空的目标类型时才返回原生类型，否则返回 `object?`，参数仍可特化。

返回值不能只看注解：`func f(x:int):int { return null }` 在 IL 下确实返回 `null`。

判定不另写推断规则，而是把函数体试生成一遍，看每条 `return` 的降级结果，因此与正式生成不会分叉。递归和互相调用用不动点求解：先假定所有带注解的函数都返回原生类型，再反复把证明不了的降为 `object?`，直到稳定。只降不升，必然终止。

### 不生成核心层的情况

异步、生成器、泛型、装饰器、规约、`params`、多重载，以及 `finally` 内含控制转移的函数。
默认值参数允许生成核心层，但只有实参给齐时才直调。函数名被重新赋值时，现有的 `InvokeCallableOr` 分支优先，保持不变。

## 4. 已知类型的变量槽

`LocalSlot` 的类型从字符串改为 `StaticType`，新增可空的类槽：`__cls_Counter? __l_c`。

使用类槽须全部满足：

- 类名在整个模块依赖图中唯一。跨模块同名类能通过按名称的 `ValidateType`，但 CLR 类型不同，直接转换会崩溃（已实测该写法合法）。
- 变量没有 `del`，也没有被 `lock` 包装。
- 类本身符合 §5 的条件。

## 5. 类（R3）

### 5.1 字段存储

| 注解 | 存储 | 原因 |
|---|---|---|
| `bool` `char` | 原生 | 三种模式都拒绝写入其他类型和 `null` |
| `int` | 原生 | 枚举写入 `int` 字段按 2026-12-24 裁定报 `TYPE_ERROR`，不再需要保留枚举身份 |
| `string` | `string?` | — |
| 用户类 | `__cls_X?` | 三种模式都允许写 `null` |
| `double` | `object?` | 写入 `3` 后 `TypeOf` 为 `Int`，且 `3 / 2` 为 `1`。改成 `double` 会改变结果 |
| 别名、联合、可空标量、`any` | `object?` | — |

初值还需能证明类型匹配：`public x:int <- "abc"` 目前三种模式都接受，这样的字段保持 `object?`。

`double` 字段可用“数值 + 是否为整数”的结构体存储，既不装箱也保留现有语义，不进首版。

**立项评估（2026-12-25）：暂不立项。**

| 每轮循环的操作（2 万轮，稳态） | `int` 字段 | `double` 字段 |
|---|---:|---:|
| 读取并累加 | 0.010 ms，无逐次分配 | 2.17 ms，216 B/次 |
| 写入常量 | 0.017 ms，无逐次分配 | 0.070 ms，24 B/次 |
| 方法内读、加、写并返回 | 0.020 ms，无逐次分配 | 7.71 ms，216 B/次 |
| 创建对象 | 0.072 ms，32 B/个 | 0.127 ms，64 B/个 |

- **差距是真实的**：写入只多一次装箱，主要开销在读取之后的动态加法。
- **先定语义再选存储**：结构体只为保留“写入 `3` 仍是 `Int`”。[CMD-009](../../changes/2026-12-23-语言契约测试体系/design.md#6-裁定表) 已裁定 `int` 传给 `double` 变量或形参时转为 `double`，但没有写明字段。若字段采用同一规则，直接用原生 `double` 存储即可，不需要结构体。
- **结构体还有未决问题**：`double` 字段目前能经 `object` 写入 `null` 或其他类型，结构体存不下这些值，同样要先裁定。

下一步是裁定字段是否适用 CMD-009，已记入 [Todo](../../changes/Todo.md)。只有裁定保留整数身份时，才为结构体单独立项。

### 5.2 动态边界

`TryGetField` 读取时装箱。写入有五条入口：`SetProperty`、`CastToClass`、反射写字段、`record` 复制、持久化属性。

对原生存储的字段，`GetConstrainedFieldAnnotation` 返回其注解，`SetProperty` 便会先带位置校验。其余入口补上同样的校验。`TrySetField` 内部再做一次类型判断兜底，不匹配抛 `TYPE_ERROR`，绝不抛 `InvalidCastException`。

### 5.3 方法分派

特化以整棵继承树为单位：树中任一类含 mixin、`invariant`、泛型、跨模块继承或同名类，整棵树保持动态形态。子类重复声明的同名字段不直接访问，因为动态访问会落到子类槽位。

同名方法在整个继承链上只有一种签名时，每个版本生成一个非虚实现；存在覆盖时再加一组 `virtual` / `override` 转发，由 CLR 分派。`super` 与通用入口直接调用非虚实现，否则会回到当前覆盖版本。返回类型按整组判定：任何一个覆盖版本证明不了，整组返回 `object?`。

派生类用不同参数类型声明同名方法时，IL 现在按重载处理（已实测），整组退回动态分派。

实参简单时在调用点内联空检查，否则经过静态转发方法：

```csharp
private static int __callT_Counter_add(__cls_Counter? self, int delta, int line, int col)
    => (self ?? IlFast.ThrowNullReceiver<__cls_Counter>("add", line, col)).__mT_add(delta);
```

这样保持“先求值实参，再报空接收者”的现有顺序。方法返回标量时不可能是任务，省去 `RegisterTaskResult`。

### 5.4 构造

生成 `__newT_Point(int, int)`，直接调用强类型 `init`。

`PropertyInitGuard` 每次构造都操作一次 `ConditionalWeakTable`，原型中单这一项就让 1 万次创建从约 0.03 ms 升到 0.87 ms 以上。处理：

- 继承链上没有 `init` 属性时不发射守卫，没有 `required` 成员时不发射必填检查。
- 其余情况把深度存到 `IlClassInstance` 的字段上。`PropertyInitGuard` 对外接口不变，非 IL 对象仍用弱表。`CloneRecord` 使用 `MemberwiseClone`，克隆后需将深度清零。

## 6. 错误位置与作用域（R4）

### 6.1 位置

`Mark` 每条语句向线程静态区写一个含引用的结构体。改为**谁可能抛错谁带位置**：

| 语句 | 处理 |
|---|---|
| 不会抛错 | 不发射 |
| 只有原生运算可能抛错 | 位置作为常量传给 `IlFast`，冷路径先 `Mark` 再抛出原来的异常 |
| 含动态原语、内建函数或未知调用 | 保留 `Mark` |

冷路径复用现有异常类型和包装流程，因此错误码与消息不变。

可回收程序集直接按完全优化编译，没有 PGO 数据，JIT 不知道哪条分支冷。溢出分支因此必须调用恒抛出、且不标 `NoInlining` 的方法，JIT 才会把它移出循环。改用有返回值的慢路径时，`ArithmeticLoop` 会从 C# 的 1.55 倍升到 2.14 倍。

未选用“从 PDB 反查位置”：优化后的代码会合并抛出点，行号不可靠，持久化 DLL 也可能没有 PDB。

### 6.2 错误处理作用域

`BeginFunctionScope()` 每次调用都读一次 `AsyncLocal`，并引入 `try/finally`。它的作用是让被调函数看不到调用方正在处理的错误，否则新错误会误把它当作原因。

函数体不含 `try`、`throw`、`defer`、`using`，且只调用同样安静的强类型函数时，不发射作用域。冷路径抛出的运行期错误本来就不自动关联外层错误，在 `catch` 内调用时实测原因链不变。

`--perf` 的埋点放在核心层，每次调用仍只计一次。

## 7. 集合、顶层变量与闭包（R5）

- **列表**：槽仍是 `object?`。`Add`、索引读写、`Count` 和 `for-in` 先判断是否为 `List<object?>`，命中则直接处理，否则走现有桥接。`Add` 返回被添加的元素，负索引与越界走冷路径。遍历中修改列表仍抛相同错误。
- **私有列表**：桥接层对 `Add` 加锁以保证并发追加不丢元素，仅加锁就要花 C# 的约 2 倍时间。局部变量只接收列表字面量、且从未逃逸出函数时，其他线程看不到它，槽位声明为 `List<object?>`，追加不加锁。逃逸分析只认白名单内的语法，遇到其他语法就放弃整个函数。
- **顶层变量**：读取现在经 `ReadGlobal(object?)` 装箱。改为按字段类型直接读。顶层直线代码中已赋值的变量省去初始化检查，函数内读取保留检查但不装箱。
- **闭包**：
  - 只赋值一次、从不作为值使用且签名完整的顶层 lambda，复用已有的 `DirectLambda` 机制直接调用，并标注 `AggressiveInlining`：八次带检查加法的 IL 较长，不标注时 JIT 拒绝内联，耗时为 C# 的 2.6 倍。开启 `--perf` 时不启用，以保留 lambda 的调用计数。
  - 作为值传递的闭包，给 `IlCallable` 增加 0~4 个参数的调用入口，省去参数数组和 `IlCallArguments`。

## 8. 对照开关与代码组织

增加内部编译选项 `EnableTypedLowering`，不暴露为 CLI 参数。关闭时生成当前形态，用于差分测试和回滚。缓存键包含生成的源码，开关两侧不会串用缓存。

| 新文件 | 职责 |
|---|---|
| `Old8Lang.Compiler/Roslyn/Lowering/StaticType.cs` | 静态类型、注解解析、可赋值规则 |
| `Old8Lang.Compiler/Roslyn/Lowering/FunctionSignaturePlanner.cs` | 函数资格与返回类型不动点 |
| `Old8Lang.Compiler/Roslyn/Lowering/ClassLayoutPlanner.cs` | 字段存储、方法组、类名唯一性 |
| `Old8Lang.Compiler/Roslyn/Lowering/EffectAnalyzer.cs` | 抛错与安静函数分析 |
| `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.Typed*.cs` | 对应的代码发射 |
| `Old8Lang.Runtime/IlSupport/IlFast*.cs` | 内联原语与冷路径 |

`CSharpTranspiler.cs`、`Classes.Emit.cs`、`Match.cs` 已接近 600 行，新逻辑不写进这些文件。

## 9. 风险

| 风险 | 应对 |
|---|---|
| 原生路径与动态路径结果不同 | 单一降级入口，加上全语料开关差分（A8） |
| 生成代码变多，冷编译变慢 | 定位适配层按需生成，每阶段测冷编译。现为 516~652 ms |
| 省去位置后报错行号变化 | 先锁定现有位置用例。只允许更准确，逐条记录 |
| 其他程序集的同名类实例进入类槽 | 边界处用 `as` 判断，失败抛 `TYPE_ERROR` |
| 核心层栈帧变小，无限递归深度变化 | IL 现在会直接栈溢出崩溃，属存量问题，已登记 Todo |
