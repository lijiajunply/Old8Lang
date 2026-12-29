# VM 性能优化设计方案

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 当前架构与五大根因

当前 VM 热路径由 `Old8Lang.VirtualMachine/VM/Jit/CompiledFunctionCompiler.*.cs` 驱动：函数首次进入时通过 `Expression.Lambda<CompiledFunctionBody>(...).Compile()` 生成委托并挂在 `FunctionMetadata.VmCompiledCache` 上。它虽然消除了字节码解释分派与基础类型堆装箱，但仍停留在**“24 字节标记结构体直译”**层面，存在五大结构性卡点：

1. **24 字节 `VmValue` + 堆数组 `VmValue[] locals` 引发写屏障与冗余检查**：
   - `VmValue`（`Old8Lang.Runtime/Bytecode/Core/VmValue.cs`）含 `Kind`(1B) + `RawBits`(8B) + `ObjectRef`(8B)，占 24 字节且含托管引用字段。
   - 所有局部变量直接读写堆数组 `VmValue[] locals`，每次写整数（`sum <- sum + i`、`i <- i + 1`）都触发 **数组越界检查 + 24B 结构体拷贝 + GC 卡表写屏障**。
   - `LoadConst` 每次调 `ConstantPool.GetConstantValue(idx)` 未直嵌立即数；算术溢出用 `long` 宽化 + 两次范围分支代替 CLR `add.ovf`/`sub.ovf`/`mul.ovf`；`HasUpValueLocals` 为函数级布尔而非槽位掩码，含 `MakeClosure` 的函数里所有未捕获循环变量都走 `CompiledLoadLocal`/`CompiledStoreLocal`。
2. **固定慢 ABI 与逐次帧租借**：
   - 全部编译委托共享 7 参数签名 `CompiledFunctionBody(self, vm, VmValue[] locals, closureEnv, constantPool, definingFile, out VmValue)`。
   - 未内联调用每次都经历 `RentLocalsBuffer` → 逐参写堆数组 → 参数校验 → 栈空间探测 → 间接委托调用 → `finally { Array.Clear; ReturnCompiledLocals; }`。
   - `CompiledInvokeByName` 的 `TryResolveCompiledCallable` 未接入 `Instruction.CachedGlobalSlot`，每次按名调用都查全局字典；局部捕获闭包（`wrapper(i)` → `f(x)`）不在内联范围，导致 `ClosureCapturedDelegate_50k` 慢 21×。
3. **OOP 构造回落、内联字段仍走 IC+屏障、多态无 PIC/VTable**：
   - `Point(i, 1)` 经 `HInvokeByName` 匹配失败，回落 `InvokeCallByNameFallback` 每次 `new CallFrame(...)` 再进字节码构造路径（120.8 B/op）。
   - 已守卫内联的方法（如 `Counter.add`）里 `GetField`/`SetField` 仍调用 `HGetField`/`HSetField` + `FieldAccessInlineCache.Lookup` + 虚方法 `GetSlotUnchecked`/`SetSlotUnchecked` + `Volatile.Read`。
   - `invokeScore(s:Shape, x:int)` 因形参为类类型（`Other`）且含 `CallMethod` 无法内联；`MatchDeclaredParameter` 每次查 `_classByName` 字符串字典；2 态调用点无多态守卫内联（PIC）也无类 VTable。
4. **集合固定装箱 `List<object?>` 与字符串必败分支**：
   - `NewList` 固定 `List<object?>`，`List.Add` 调用 `a0.ToObject()` 对 >4095 整数堆装箱，且 `Add`/`GetIndex` 均走辅助调用并刷新并发标志。
   - `StringConcat_2k` 的 `Add` 先走 `Kind == Int` 分支必败再进 `CompiledAdd` + `Volatile.Read`。
5. **`Expression.Lambda.Compile()` 基础设施天花板**：
   - 编译一个小函数耗时 ~5 ms，IL 冗余且难以高效生成原生多签名入口、零开销 `add.ovf` 异常表、直接字段偏移与低成本二次特化。

---

## 2. 总体演进架构

按已确认的 D1–D3，VM JIT 将从“Expression 直译器”演进为 **以 `DynamicMethod` + `ILGenerator`（`VmIlEmitter`）为统一底座的类型特化编译器**：

```text
BytecodeFile (.o8c 二进制格式兼容不变)
        │
        ▼
[前端静态分析]  CapturedLocalMask + VmLocalTypeAnalyzer + ClassInstanceLayout(CompactKind / VTable / AssignableMetadata)
        │
        ▼
[VmIlEmitter (DynamicMethod + ILGenerator + CompiledCodeContext)]
        ├── 通用入口 (CompiledFunctionBody，兼容动态/反射/字节码帧回退)
        └── 强类型原生入口 (TypedEntry，0~8 参原生签名直调，零 VmValue[] 租借)
                 ├── CLR 寄存器原生局部 (int / double / bool / string / ExactClass / ExactVmList)
                 ├── 原生 add.ovf / sub.ovf / mul.ovf + 零热路径开销异常表精准定位行号
                 ├── 守卫内联：直接调用 + 局部/全局闭包链式内联 + 紧凑对象直构/直访
                 ├── 2~4 态 PIC 守卫内联 + >4 态 VTable O(1) 直调
                 └── VmList 同构 int[]/double[] 内联读写 + 异构自动降级 object?[]
```

---

## 3. 分模块详细设计

### 3.1 P0：现有路径热路径止血与差分护栏

在动发射后端前先建好安全网，并清理现有路径里确定性的高成本浪费：

1. **差分护栏**：建立 VM 特化开/关对比测试器，在全量 Conformance 与 VM 回归语料上比对默认 JIT 与 `VmJitPolicy.Off` 的标准输出、返回值、错误码、错误类型与行列号。
2. **精确收缩 `Volatile.Read`**：`CompiledGetField`/`CompiledSetField`（普通公开槽位命中）、`CompiledCallMethod2`（`List.Add` / `Dictionary.ContainsKey`）、`CompiledGetIndex`（内置容器命中）、`string.Concat` 不会执行用户代码或开启并发，把 `BuildRefreshConcurrencyFlag()` 挪进各自慢路径。
3. **类构造 JIT 快速路径**：`EmitCallInstruction` 对无法解析为顶层函数的 `Call(className, argCount)`，优先匹配主文件非抽象且无 `RequiresPropertyInitGuard`/非公开 `init` 的 `ClassMetadata`（或运行期命中 `ClassConstructorInlineCache`），直接分配对象并调用/内联 `init`，彻底消灭 `InvokeCallByNameFallback` 的 `new CallFrame`。
4. **`CompiledInvokeByName` 接入 `Instruction.CachedGlobalSlot`**：`TryResolveCompiledCallable` 在非闭包路径先读 `instruction.CachedGlobalSlot`（校验 `Owner == _globalsOwnerId`），消灭按名全局调用的字符串哈希查找。
5. **槽位级 `CapturedLocalMask`**：扫描 `MakeClosure` / `RefreshLocalBinding` 计算被捕获槽位集合（≤64 槽用 `ulong` 位掩码，超限回退 `bool[]`），未捕获的循环变量直访，不走 `CompiledLoadLocal`/`CompiledStoreLocal`。
6. **常量直嵌 + 已知接收者字段直读写 + 字符串拼接快路径 + `MatchDeclaredParameter` 预解析**：
   - `LoadConst` 直接嵌入标量/字符串常量；
   - `TryEmitGuardedInlineMethod` 验证接收者类后，对公开普通槽位字段直接强转 `Inline1/Inline2BytecodeObjectInstance` 读写槽位；
   - `Add` 一侧已知为 `string` 时直走 `string.Concat`；
   - `CompiledFunction` 预解析参数声明的 `ClassMetadata?[]`，`ClassInstanceLayout` 保存预解析 `ClassMetadata[] AssignableClasses`，消除热路径 `_classByName` 字典查字符串。

### 3.2 P1：`DynamicMethod` + `ILGenerator` 发射底座（`VmIlEmitter`，依 D3）

将发射后端提前切换为直接 IL 生成，避免后续 P2–P5 在两套发射器上重复开发。

1. **目录与模块拆分**（严格保证新增单文件 ≤ 600 行）：
   - `Old8Lang.VirtualMachine/VM/Jit/Emit/CompiledCodeContext.cs`：不可变元数据承载对象。
   - `Old8Lang.VirtualMachine/VM/Jit/Emit/VmIlEmitter.cs`：`DynamicMethod` 创建、序言/尾声、委托绑定与入口调度。
   - `Old8Lang.VirtualMachine/VM/Jit/Emit/VmIlEmitter.LocalsAndTypes.cs`：局部声明、常量加载、全局/闭包读写与边界转换。
   - `Old8Lang.VirtualMachine/VM/Jit/Emit/VmIlEmitter.ArithmeticAndBranches.cs`：算术、溢出处理、比较与跳转。
   - `Old8Lang.VirtualMachine/VM/Jit/Emit/VmIlEmitter.CallsAndInlining.cs`：直调、动态调、方法调与内联框架。
   - `Old8Lang.VirtualMachine/VM/Jit/Emit/VmIlEmitter.ObjectsAndCollections.cs`：对象构造/字段、PIC/VTable 与集合快路径。
2. **跨 VM 共享与生命周期安全（`CompiledCodeContext`）**：
   - 每个 `DynamicMethod` 以 `CompiledCodeContext` 为闭环上下文（以首参绑定创建封闭委托，或通过 `CompiledFunction.Context` 传入），其中**只允许存放不可变元数据**：`Instruction[]`、`ClassMetadata[]`、`ClassInstanceLayout[]`、`FunctionMetadata[]`、`string[]`、`CompiledFunction[]`（仅同文件或间接按槽读取）。
   - **严禁**把 `VirtualMachine`、`GlobalSlot`、`ClosureEnvironment` 或任何运行态对象放进 `CompiledCodeContext`，保持既有 `EmbedsOnlyMetadata` 与 `SharedTier1Cache` 跨 VM 复用契约不变。
   - `DynamicMethod` 属于可回收托管方法，随 `FunctionMetadata` / 弱键缓存自动被 GC 回收，无 Assembly 泄漏。
3. **验证与切换策略**：
   - 借助 `VmJitPolicy.UseIlEmitter` 开关，P1 先与 P0 后的 `CompiledFunctionCompiler` 做到全指令功能等价；
   - 全量开关差分零差异且单函数编译耗时验证达标（≤ 1.0 ms，较 ~5 ms 降 ≥ 70%）后切为默认，后续 P2–P5 全部直接构建在 `VmIlEmitter` 之上。

### 3.3 P2：局部变量与求值栈原生拆箱 + 零热路径开销溢出检查

1. **`VmLocalTypeAnalyzer`（单函数不动点类型流分析）**：
   - 在字节码 CFG 上计算每个局部槽位和每个指令入口栈槽的静态类型格：
     `Bottom` → `{ Int, Double, Bool, String, ExactClass(ClassMetadata), ExactVmList }` → `Any(VmValue)`。
   - 提升为原生 CLR 局部变量的必要条件：
     - 该槽位不在 `CapturedLocalMask` 中（未被 `MakeClosure` 捕获）；
     - 该槽位在函数内无 `del` 清除注解路径（或所有写入路径均保证同一标量类型）；
     - 汇合点类型一致（若发生不同类型汇合，立即回退 `Any(VmValue)`）。
   - 入口从 `VmValue[] locals` 解包一次进入原生局部（在 P3 原生签名入口中则直接以 CLR 参数进入）；慢路径/回退路径按需封箱写回。
2. **CLR 原生溢出检查与精确源码定位**：
   - 两端均为 `Int` 时直接发射 `OpCodes.Add_Ovf` / `OpCodes.Sub_Ovf` / `OpCodes.Mul_Ovf`（在 Arm64 上由 RyuJIT 编译为单条 `adds`/`subs` + `b.vs`）。
   - **精确行号零热路径开销方案**：利用 CLR 异常表纯元数据、不抛异常零指令的特性，按行号（或指令段）为 `*_Ovf` 区间建 `BeginExceptionBlock` / `BeginCatchBlock(typeof(OverflowException))`；捕获后在冷路径调用 `vm.ThrowCompiledOverflow(context.Instructions[insIdx])` 抛出带精确行列号与 `OVERFLOW_ERROR` 的 `OverflowError`。若同一循环内有多个同行/邻行溢出点，冷路径可按当前局部变量值复算精确定位，热循环体**零额外指令**。
3. **内联后常量传播与折叠**：
   - 内联 `fold8(i, 1, 2, 3, 4, 5, 6, 7)` 等全 `Int` 表达式后，在轻量级求值栈抽象层对相邻 `Int` 常量执行带溢出检查的静态折叠，将多次加法压缩为单次 `i + 28`，避免多余溢出检查分支。

### 3.4 P3：强类型原生签名入口与闭包/方法链式内联

1. **强类型原生签名直调入口（Typed Fast Entrypoint）**：
   - 在 `CompiledFunction` 上除保留通用 `CompiledFunctionBody Body` 外，新增：
     - `public Delegate? TypedBody;`
     - `public TypedSignatureDescriptor? TypedSignature;`（记录参数类型列表 `Int`/`Double`/`Bool`/`String`/`Object`/`VmValue`、返回值类型及是否携带 `ClosureEnvironment` 参数）。
   - 针对高频签名（0～8 参标量/对象组合，例如 `(VirtualMachine, int) -> int`、`(VirtualMachine, BytecodeObjectInstance, int) -> int`、`(VirtualMachine, ClosureEnvironment, int) -> int`）直接用 `DynamicMethod` 生成对应 `Func<...>`，函数内所有局部变量都在 CLR 托管栈上，**彻底绕开 `RentLocalsBuffer`、`Array.Clear` 与 `ReturnCompiledLocals`**。
   - 通用入口 `CompiledFunctionBody` 可自动生成薄包装（从 `locals[]` 解包后调 `TypedBody`），避免维护两份函数体逻辑。
2. **放宽内联策略与闭包链式内联**：
   - `CanInlineFunction` 放宽允许主文件类形参（用 `ReferenceEquals(obj._layout, expectedLayout)` 守卫）与体内的 `CallMethod`/`CallDynamic`（内联深度上限 3，单根指令预算上限 256）。
   - **局部闭包定值追踪与二级守卫内联**（攻克 `ClosureCapturedDelegate_50k`）：
     - 分析同函数内 `MakeClosure(funcIdx)` → `StoreLocal(slot)` → 后续循环无重赋值的 `LoadLocal(slot)` + `CallDynamic`；
     - 发射守卫：`if (val is ClosureValue c && ReferenceEquals(c.Function, expectedFunc))` → 将 `c.CapturedVariables` 绑定为内联闭包环境，直接内联 `wrapper` 体；
     - 在内联 `wrapper` 体中识别捕获槽 `f`（通过 `UpValueCell.Value` 读出并守卫 `ReferenceEquals(inner.Function, fMeta)`），继续二级内联 `f(x)` → 循环体最终退化为寄存器级的 `sum = checked(sum + checked(i + 1))`。
   - **顶层循环全局闭包守卫内联**（攻克 `ClosureCall_8Captures_50k`）：
     - 在顶层 `<main>` 循环外预取只读 `GlobalSlot`（如 `adder` 及 `a..h`），循环内检查槽位值引用未变（`ReferenceEquals(adderSlot._value.ObjectRef, expectedFunc)` 且 `!isConcurrent`），直接内联 `adder` 体并复用已缓存的 `a..h` 全局槽位。

### 3.5 P4：2～4 态多态内联缓存（PIC）与类方法 VTable

1. **2～4 态多态内联缓存（PIC）**：
   - 扩展 `CallSiteFeedback`：除单态外，记录最多 4 种观测到的接收者 `ClassInstanceLayout`（超过 4 种则标为 `Megamorphic`）。
   - 热点多态调用点（如经 P3 内联 `invokeScore` 后的 `s.score(x)`，稳定观测到 `Circle` 与 `Square`）触发轻量级二次特化（借助 P1 的 `VmIlEmitter`，重编耗时 ≤ 0.5 ms），生成紧凑的多态守卫链：
     ```csharp
     var layout = obj._layout;
     if (ReferenceEquals(layout, circleLayout)) { /* 内联 Circle.score 或原生直调 */ }
     else if (ReferenceEquals(layout, squareLayout)) { /* 内联 Square.score 或原生直调 */ }
     else { /* 慢路径回退 */ }
     ```
2. **类方法 VTable（>4 态及动态多态兜底）**：
   - 为继承体系中同名同参虚方法分配连续 `int MethodSlot`，在 `ClassInstanceLayout` 上预构建 `CompiledFunction?[] VTable`（及其对应 `Delegate?[] TypedVTable`）。
   - 超 4 态或未稳定调用点直接执行 `obj._layout.VTable[slot]` O(1) 索引直调，避免 `MethodCallInlineCache` 线性扫描与回退开销。

### 3.6 P5：存储层特化（无 GC 写屏障紧凑对象、只读闭包扁平化、`VmList` 同构存储）

#### 3.6.1 无 GC 写屏障标量紧凑对象（依 D2 选 A）

1. **基类瘦身**（`Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs`）：
   - 当前基类有 4 个引用字段（`_extra`, `Metadata`, `Layout`, `FieldSlots` = 48B 含对象头）。
   - 优化后：
     - 将 `FieldSlots` 下沉至 `ArraySlotsBytecodeObjectInstance : BytecodeObjectInstance`（仅 ≥3 非标量字段对象使用）；
     - `Metadata` 直接从 `Layout?.Class ?? _extra?.MetadataFallback` 读取（省去冗余 `Metadata` 字段）；
     - 基类仅剩 **2 个引用字段**（`internal readonly ClassInstanceLayout? Layout` + `private ExtraState? _extra`），基础大小从 48B 降至 **32B**。
2. **纯 `int` 紧凑子类**（新建 `Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.Compact.cs`，≤ 600 行）：
   - `InlineInt1BytecodeObjectInstance`：`internal int _f0;` → 总大小 **40B**（头 16B + 2 ref 16B + 4B + 4B 对齐）；
   - `InlineInt2BytecodeObjectInstance`：`internal int _f0; internal int _f1;` → 总大小 **40B**（恰好贴合 8B 对齐，满足 **A3 ≤ 40 B/对象**！）；
   - `InlineInt3BytecodeObjectInstance` / `InlineInt4BytecodeObjectInstance` → 总大小 **48B**。
   - 所有字段读写为纯 `int` 寄存器/内存访问，**零 GC 卡表写屏障**。
3. **静态准入条件**（在 `ClassInstanceLayout` 构图时一次性计算 `CompactStorageKind`）：
   - 非静态字段数 ∈ [1, 4]，且**全部**满足：显式 `:int` 类型注解、初值为整数常量、无属性 getter/setter/init 访问器、无 `required` 标记、无 `invariant`、无 `DeferredFieldDefaultsPlan`、非 `union`（`record` 若支持则同步覆盖 `CloneForRecord`）。
   - 因为 Old8Lang 对 `:int` 字段写入非 `int` 本就抛出 `TYPE_ERROR`，`SetSlotUnchecked(idx, vmValue)` 仅在 `vmValue.Kind == Int` 时写入（否则走类型报错慢路径），**语义 100% 等价，绝无非法写入**。
   - `Fields` 惰性字典视图通过重写 `GetSlotUnchecked`/`SetSlotUnchecked` 自动兼容。
4. **JIT 直构与字段直访**：
   - `Point(i, 1)` 且 `init(px:int, py:int)` 仅给字段赋值无副作用时，`VmIlEmitter` 直接发射 `newobj InlineInt2BytecodeObjectInstance(layout, i, 1)`，一次 40B 分配完成对象创建与初始化；
   - 已知精确类时字段访问直接 `castclass InlineInt2BytecodeObjectInstance` + `ldfld _f0` / `stfld _f0`。

#### 3.6.2 只读捕获闭包扁平化

- 编译期对每个 lambda 做捕获写回扫描（判断捕获变量在闭包内外是否被 `StoreGlobal`/`StoreLocal` 写入）。
- 若全部捕获变量均为只读（如 `ClosureCreateAndCall_10k` 中的 `makeAdder(baseVal)`），不再分配 `UpValueCell` 和 `ClosureEnvironment`，直接构造单一紧凑对象：
  - `SingleIntClosureValue(FunctionMetadata func, ConstantPool pool, int captured0)` → 仅 **40B**（对比当前 `UpValueCell` + `ClosureEnvironment` + `ClosureValue` = 160B，降低 75%，且低于 C# 88B！）。
- `ClosureValue` 保留兼容入口（`CapturedVariables` 惰性物化），确保调试器与慢路径完全无感。

#### 3.6.3 同构存储列表 `VmList`（依 D1 选 A）

1. **数据结构**（新建 `Old8Lang.Runtime/Bytecode/Core/VmList.cs`，≤ 600 行，实现 `IList<object?>`, `IList`, `IReadOnlyList<object?>`）：
   ```csharp
   internal enum VmListStorageKind : byte { Empty = 0, Int = 1, Double = 2, Object = 3 }

   public sealed class VmList : IList<object?>, IList, IReadOnlyList<object?>
   {
       internal VmListStorageKind _kind;
       internal int _count;
       internal int[]? _intItems;
       internal double[]? _doubleItems;
       internal object?[]? _objectItems;
       // AddInt / GetInt / SetInt / AddDouble / AddVmValue / GetVmValue / SetVmValue / PromoteToObject ...
   }
   ```
2. **状态迁移与动态语义保证**：
   - `Empty` 首次 `AddInt(v)` → 切入 `Int`（分配 `int[4]`，倍增扩容，零装箱）；
   - `Empty` 首次 `AddDouble(v)` → 切入 `Double`（分配 `double[4]`，零装箱）；
   - `Int` 收到非 `int`（如 `string`、`double`、`null`、对象）或 `Double` 收到非 `double` → 一次性单向 `PromoteToObject()`，将已有元素迁入 `object?[]`，**完整保留向 `list<int>` 动态混入任意元素的既有语义**；
   - 支持 `VmValue` 无装箱读写接口（`AddVmValue`/`GetVmValue`/`SetVmValue`），供字节码解释器与 JIT 慢路径共用。
3. **JIT 内联数组直访（攻克 `CollectionList_10k` 对标 `List<int>` 0.75×）**：
   - 当局部变量经 `VmLocalTypeAnalyzer` 推导为 `ExactVmList`（如 `items:list <- {}` 且无重赋值）：
     - `items.Add(intExpr)` 内联发射：
       ```csharp
       if (items._kind == VmListStorageKind.Int && (uint)items._count < (uint)items._intItems!.Length)
           items._intItems[items._count++] = intExpr;
       else
           items.AddIntSlow(intExpr); // 处理首次从 Empty 升 Int、扩容、或已降级为 Object 的情况
       ```
     - `items[intIdx]`（在 `Int` 语境下）内联发射：
       ```csharp
       if (items._kind == VmListStorageKind.Int && (uint)intIdx < (uint)items._count)
           val = items._intItems![intIdx];
       else
           val = items.GetIntSlow(intIdx, ...); // 处理负索引、越界报错、或 Object 模式拆箱
       ```
     - `items.Count` / `Length` / `IsEmpty` 直接读取 `items._count`。
   - 快路径在热循环内与 C# `List<int>` 生成的机器码几乎同构（单次数组边界检查 + `int[]` 读写，零装箱、零 `Volatile.Read`）。
4. **全仓 `List<object?>` 兼容与互操作适配清单**（基于源码核查，共约 72 处）：
   - **VM 热路径与指令**：`NewList`（`VirtualMachine.Instructions.Container.cs` 与 JIT）改创建 `VmList`；`FrameLoopAndBuffers.cs`、`CompiledCallTargets.cs`、`CompiledFieldAccess.cs`、`Container.cs` 优先匹配 `VmList` 并保留 `List<object?>` 兼容分支（用于宿主传入的外部 `List<object?>`）；
   - **类型校验与集合运算**：`TypeMatchingAndValidation.cs`、`FunctionTypeCompatibility.cs`、`Arithmetic.SlowPaths.cs`（列表 `+` 拼接）、`Iterator.cs`（切片/分组/迭代）、`AssertionHelpers.cs`、`NativeNullableListTypeStore`（以实例引用为弱键，天然兼容 `VmList`）；
   - **值转换与宿主互操作边界**：`ValueConversion.cs`（`VmList → ListLangValue`）、`NativeFunctionCalls.cs`（内置列表函数）、宿主 .NET 方法反射调用边界（若宿主形参精确声明为 `List<object?>`，在反射参数编组层通过 `ToObjectList()` 按需转换；若为 `IList`/`IList<object?>`/`IEnumerable`，`VmList` 直接零拷贝传入）。

---

## 4. 备选方案与取舍

| 备选方案 | 评估与取舍理由 |
|---|---|
| 仅优化字节码解释循环 (`ExecuteFrameLoop`) | C# 缺乏 computed goto，纯解释分派极限在 0.05×～0.15× C#，不可能接近 0.75× |
| 让 VM 直接复用 `Old8Lang.Compiler`（Roslyn） | 违反三后端互不引用边界；`.o8c` 无 AST 且 Roslyn 编译耗时数十至数百 ms，背离 VM 轻量分发定位 |
| 把 `VmValue` 压成 8 字节 NaN-boxing | .NET 精确移动式 GC 禁止把托管对象指针藏进 `ulong`，CLR 无法安全实现；必须通过 JIT 局部拆箱解决 |
| 先在 `Expression` 树做完 P2–P4 再迁 `ILGenerator` | 会把拆箱、原生签名、PIC 和紧凑对象/列表发射全部重写两遍；因此按 D3 把 `VmIlEmitter` 提前至 P1，一次到位 |
| 运行期用 `TypeBuilder` 为每个 Old8Lang 类动态生成 CLR 类型 | 复杂度与冷启动成本远高于固定紧凑子类；`InlineInt1..4BytecodeObjectInstance` 已实现 40B 无写屏障，足以达成 A3，仅当未来有多字段混合标量需求时再评估 |

---

## 5. 受影响的程序集与工程边界

严格遵守 [DEVELOPMENT_WORKFLOW §4.1](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)：

- **`Old8Lang.Runtime`**（不引用任何后端）：
  - `Bytecode/Core/VmList.cs`（新增，≤ 600 行）：同构存储列表；
  - `Bytecode/Metadata/ClassInstanceLayout.cs`：新增 `AssignableClasses`、`VTable`、`CompactStorageKind`；
  - `Bytecode/Metadata/BytecodeObjectInstance.cs` & `BytecodeObjectInstance.Compact.cs`（新增，≤ 600 行）：基类瘦身 + 无写屏障纯标量紧凑子类；
  - `Bytecode/Closures/FlatClosureValue.cs`（新增，≤ 600 行）：只读捕获扁平闭包。
- **`Old8Lang.VirtualMachine`**：
  - `VM/Jit/Emit/*.cs`（新增目录，每个文件 ≤ 600 行）：`VmIlEmitter` 与 `VmLocalTypeAnalyzer`；
  - `VM/Jit/CompiledFunctionCompiler*.cs`、`VM/VirtualMachine.CompiledCalls*.cs`、`VM/VirtualMachine.CompiledRuntime*.cs`、`VM/InlineCaches.cs`：P0 止血与原生入口/PIC 桥接；
  - `VM/Instructions/` 与 `VM/Helpers/`：`VmList` 与紧凑对象慢路径兼容。
- **`Old8Lang.Benchmarks`** & **`tests/Old8Lang.Tests.Backends/`**：
  - VM 开关差分测试、溢出/行号/`del`/并发/多态/异构降级回归与稳态分配冒烟用例。
- **不碰**：`Old8Lang.Syntax`、`Old8Lang.Interpreter`、`Old8Lang.Compiler`、`.o8c` 序列化格式与公开语法/CLI。

---

## 6. 正确性、并发与工具护栏

1. **执行资格与平台降级不变**：`_jitAllowed && !_toolingEnabled && !_globalsState.IsConcurrent && CurrentManagedThreadId == _ownerThreadId` 仍为唯一入口门禁；WASM / Playground 无动态代码能力时自动走纯字节码解释（且同样受益于 `VmList` 与紧凑对象的低分配）。
2. **慢路径 100% 保底**：类型守卫失败、整数溢出、`del` 清除注解、访问权限不足、属性 getter/setter、运算符重载、`VmList` 异构降级，全部无缝跳转慢路径或抛出与字节码模式完全一致的 `Old8Exception`（含 `ErrorCode`、行号、列号、源码片段）。
3. **跨 VM 共享隔离**：`CompiledCodeContext` 只存只读元数据引用，不捕获 `VirtualMachine` 或 `GlobalSlot`，满足现有多 VM 复用与内存回收要求。
4. **开关差分**：通过 `VmJitPolicy` 内部开关支持“新路径 vs 旧 `Expression` 路径 vs `VmJitPolicy.Off`”三方对照，确保每阶段可独立验证与零风险回滚。
