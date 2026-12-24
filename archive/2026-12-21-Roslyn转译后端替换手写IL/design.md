# Old8Lang 基于 C# 14 转译与 Roslyn 编译的新一代 `-il` 后端方案 — 架构设计与技术细则（Design）

[需求与验收规约](spec.md) · [分阶段计划](plan.md) · [任务清单](task.md) · [测试与对标验收](test.md)

---

## 1. 总体编译管线架构

新后端将 `-il`（内存执行）与 `build-dll`（持久化程序集输出）彻底统一为**同一条四段式流水线**，分叉仅发生在最后一步“PE/PDB 字节流写往内存可回收加载上下文还是写往磁盘文件”：

```mermaid
flowchart LR
    A["Old8Lang 源码 / AST"] --> B["Stage 1: 语义绑定与变量槽规划<br/>(StaticSemanticFrontend + SlotPlanner)"]
    B --> C["Stage 2: 结构化 C# 14 代码发射<br/>(CSharpTranspilerVisitor + #line 映射)"]
    C --> D["Stage 3: Roslyn 内存编译<br/>(CSharpCompilation + RoslynReferenceCache)"]
    D --> E1["内存模式 (-il / -c)<br/>CollectibleAssemblyLoadContext<br/>+ L1/L2 SHA256 缓存"]
    D --> E2["持久化模式 (build-dll)<br/>输出 .dll + Portable .pdb<br/>+ runtimeconfig / deps.json"]
    E1 --> F["IlExecutionContext 运行<br/>& ExportGlobals 写回 VariateManager"]
```

### 1.1 生成代码输出方式选型：格式化 C# 源码文本（`CSharpSourceWriter`） vs Roslyn `SyntaxFactory`

| 对比项 | 方案 A（选定）：结构化 `CSharpSourceWriter` 文本生成 + Roslyn 解析编译 | 方案 B：直接拼装 Roslyn `SyntaxFactory` 语法树节点 |
|--------|------------------------------------------------------------------------|---------------------------------------------------|
| 代码量与 AI 可维护性 | **极高**。发射一段 `async` 方法或 `try/finally` 只需几行直观的模板化写入代码，单文件极易控制在 300~500 行内 | **低**。`SyntaxFactory` 极度冗长（一行 C# 往往需要 20~40 行嵌套节点构造），阅读与 AI 修改成本接近手写 `Emit` |
| `#line` 映射与 `--dump-csharp` | **天然一体**。生成的文本直接带 `#line 42 "foo.old8"`，既是 `--dump-csharp` 的人类可读输出，又直接产出精确的 Portable PDB SequencePoints | 需额外构造 `LineDirectiveTrivia` 再跑 `NormalizeWhitespace()`（耗时反而更高） |
| 编译耗时差异 | Roslyn C# 词法/语法解析速度达百万行/秒级，单模块几百行生成的 C# 源码解析耗时 `< 0.3ms`，占比可忽略不计 | 省去 `< 0.3ms` 解析，但树构造对象分配更多 |

**选定结论**：采用 **`CSharpSourceWriter` 结构化源码生成**（配备严格标识符转义器 `CSharpIdentifierEscaper` 与字面量编码器 `SymbolDisplay.FormatLiteral`，杜绝任何标识符冲突或拼接注入），再送入 `CSharpSyntaxTree.ParseText` 与 `CSharpCompilation`。

---

## 2. 核心设计一：静态类型与动态变量的双轨映射机制

### 2.1 先验变量槽分类器（`VariableSlotPlanner`）

与旧 `CompilerVisitor`“边单遍遍历 AST 边临时猜槽位、遇到循环和闭包再狼狈换槽”不同，新后端在生成 C# 前先对每个函数/脚本作用域执行一次只读 AST 扫描（复用 `StaticSemanticFrontend`、`ControlFlowTypeAnalyzer` 与 `DeletionAnalysis`），将每个语言变量 `x` 精确归入以下三类存储策略之一：

| 槽位类别 | 判定条件 | 生成的 C# 形态 | 装箱与分派开销 |
|----------|----------|----------------|----------------|
| **1. 单态强类型槽（Monomorphic Typed）** | 带非可空标量/具体类注解（如 `x:int`、`u:User`），或全作用域所有赋值点均为同一静态推断类型且无 `null` 混入 | `int __v_x = 0;` | **0 装箱、0 动态分派**（纯原生 CLR 指令） |
| **2. 直线 SSA 多版本槽（Versioned SSA）** | 未加固定类型注解、**不被**循环回边/跨分支汇合/嵌套闭包跨类型写回，仅在同一基本块直线代码中被重新赋为另一静态类型（如 `x <- 10; ... x <- "ok"`） | 第一次：`int __v_x_0 = 10;`<br>重赋后：`string __v_x_1 = "ok";`（符号表将当前活跃版本推进为 `__v_x_1`） | **0 装箱、0 动态分派**（比现有手写 IL 拓宽成 `object` 更快） |
| **3. 多态动态槽（Polymorphic `object?`）** | ① `int?` / `A \| B` 联合注解 / `any`；<br>② `if/else` 不同分支赋不同类型或 `null`；<br>③ 循环体内改变类型；<br>④ 被闭包捕获且存在跨类型写回 | `object? __v_x = 10;`（若被闭包或 `async` 捕获，Roslyn 自动将其提升至闭包 `DisplayClass` 或状态机字段） | 读写同一 `object?` 字段，算术/比较/成员访问走 `IlDynamicIntrinsics` |

### 2.2 `del x`（变量删除与复活）的零泄漏映射

仅对 `DeletionAnalysis` 标记为“当前作用域内存在 `del x` 语句”的变量生成存活守卫（无 `del` 的 99% 普通变量零额外开销）：
- **多态 `object?` 槽**：无需额外布尔变量，`del x` 直接发射：
  ```csharp
  IlDeleteIntrinsics.DeleteSlot(ref __v_x, "x", isLocked: false, line: 14); // 内部校验已删则报重复删除，否则写入 DeletedSentinel.Value
  ```
  读取处发射内联守卫 `IlDeleteIntrinsics.ReadSlot(__v_x, "x", line: 15)`，重新赋值直接覆盖 `__v_x = newValue;` 即自然复活。
- **单态值类型槽（如 `x:int`）**：配对生成 `bool __alive_x = true;`，`del x` 将 `__alive_x` 置 `false`（重复 `del` 报错），读取处调用 `[AggressiveInlining] IlDeleteIntrinsics.EnsureAlive(__alive_x, "x", line)`，重赋时恢复 `__alive_x = true;`。

### 2.3 为什么严禁使用 C# `dynamic` 关键字，而采用 `IlRuntimeIntrinsics`

生成代码中对 `object?` 动态槽的运算**绝对不生成 `(dynamic)__v_x + 1`**，而是生成对 `Old8Lang.Runtime` 静态内联原语的调用（如 `IlDynamicOps.Add(__v_x, 1, pos)`）：
1. **语义 100% 归属 Old8Lang**：Old8Lang 的数组/列表 `+` 拼接、禁止数组+列表混拼、Python 风格 `_add`/`_eq`/`_lt`/`_getitem`/`_setitem` 运算符重载、负数索引 `arr[-1]`、`if (cond)` 非布尔值必须抛 `TYPE_ERROR`、`VoidLangValue` 与 `null` 严格不等（`Sleep(1) == null` 为 `false`）、语言类型名（`TypeOf(42)` 为 `"Int"` 而非 `"Int32"`）等规则均与 C# DLR 不同。
2. **性能可做轻量级单态内联缓存（Monomorphic Inline Cache）**：对于动态点访问 `obj.Foo(a)`，转译器为每个调用点分配一个静态 `CallSiteCache` 槽位：
   ```csharp
   private static IlMemberCallSite __site_42;
   // 调用处：命中同一接收者 RuntimeType 时直接走缓存委托，避免重复反射！
   IlDynamicOps.InvokeMember(ref __site_42, ctx, receiver, "Foo", [a], pos);
   ```

---

## 3. 核心设计二：全语法族 C# 14 转译映射规范

### 3.1 模块与宿主上下文协议（`IlExecutionContext` & `IOld8CompiledModule`）

每个编译单元生成一个实现了 `IOld8CompiledModule`（定义在 `Old8Lang.Runtime`）的密封类，彻底消灭旧编译器中所有的进程级全局静态槽位（`RuntimeGlobals` / `Compiler.DebugOutputEnabled`）：

```csharp
public interface IOld8CompiledModule
{
    void Execute(IlExecutionContext context);
    void ExportGlobals(VariateManager target);
}
```

- **顶层变量作为模块实例字段**：脚本顶层声明的变量（如 `counter <- 0`）全部生成为 `__Old8Module` 实例的字段（如 `public int __g_counter;`）。
  - 顶层函数、类方法、嵌套 lambda 以及跨线程 `async Task` 方法均持有该模块实例引用（或 `IlExecutionContext`），**天然读写同一份顶层字段**，无需旧版复杂的 `GlobalVariableAnalysis` + `AsyncLocal` 双份回写补丁！
  - `Execute(ctx)` 主体用 `try { __RunTopLevel(); } finally { /* 确保顶层提前 return 时状态完整保留 */ }` 包裹，`IlAdapter` 或宿主调用 `module.ExportGlobals(interpreter.Manager)` 即可将全部顶层字段精确回填至 `VariateManager`（100% 兼容 `Conformance` 的 `ObservedGlobals`）。
- **标准输入输出与宿主隔离**：`IlExecutionContext` 持有当前 `VariateManager`、`StandardLibraryCatalog`、实例级 `TextWriter Out / Error`、`TextReader In` 与 `IlCompilationRuntimeOptions`，不再依赖进程全局静态开关。

### 3.2 函数、闭包、泛型与函数规约（`requires` / `ensures`）

1. **具名函数与嵌套本地函数**：
   - 顶层/类方法生成为实例方法（自动支持任意前向互调）；
   - 函数体内声明的嵌套具名函数生成为 **C# 本地函数（Local Function）**（天然支持自身递归、相互调用以及直接读写外层局部变量和 `this`！当作为一等函数值返回或传参时，直接包装为 `Func<...>` / `Old8CompiledCallable` 委托值）。
2. **默认参数、命名参数与实参展开 `...args`**：
   - 编译期已知目标签名时：在调用点按参数名重排并按从左到右求值一次临时变量后直调；
   - 含运行期动态 `...spread` 或动态函数值调用时：调用 `IlSpreadCallRuntime.Invoke(...)` 按统一元数与命名绑定规则分发（错误码统一 `ARGUMENT_ERROR`）。
3. **函数规约（`requires` / `ensures` / `result`）的无损映射**：
   ```csharp
   public int floorAt(int x, int lower)
   {
       // 1. 入口参数快照（防止函数体改写形参影响 ensures）
       int __snap_x = x;
       int __snap_lower = lower;
       // 2. 按声明顺序检查 requires（失败时函数体 0 副作用）
       if (!(__snap_lower >= 0))
           throw IlContractIntrinsics.PreconditionError("sample.old8::floorAt(int,int)", 0, line: 2);

       // 3. 函数体包裹为本地函数：确保一切多分支 return、try/finally、defer 全部正常走完，且返回值只计算一次！
       int __Body()
       {
           if (x < lower) return lower;
           return x;
       }

       int __result = __Body();
       // 4. 正常返回后按顺序检查 ensures（若 __Body 抛异常逃逸，自然跳过此处）
       if (!(__result >= __snap_lower))
           throw IlContractIntrinsics.PostconditionError("sample.old8::floorAt(int,int)", 1, line: 3);
       if (!(__result >= __snap_x))
           throw IlContractIntrinsics.PostconditionError("sample.old8::floorAt(int,int)", 2, line: 4);
       return __result;
   }
   ```

### 3.3 `defer`、`using`、`async/await` 与同步/异步生成器（`yield`）

1. **`defer` 语句（1 行代替 1,850 行状态机手写栈）**：
   - 凡函数体内含 `defer`，在方法体开头生成 `using var __defer = new DeferredStack(__ctx.Error);`，每处 `defer { ... }` 生成 `__defer.Push(() => { ... });`（循环内若捕获本轮循环变量，生成局部副本捕获）。
   - 无论函数通过 `return`、抛异常、`async await` 挂起后完成，还是 `yield` 生成器被消费方提前 `break` 触发 `Dispose()`，Roslyn 生成的状态机 `finally` 块都会精确触发一次 `__defer.Dispose()`，按 LIFO 执行！
2. **异步与生成器映射**：
   - `async func f():int` → `public async Task<int> f()`（包装为 `TaskLangValue` 以兼容 `.Then`/`.Catch`/`Task.WhenAll`）；
   - 同步生成器 `func gen()`（含 `yield`） → 生成 `IEnumerable<object?> __Core()` + 包装 `new IlSyncGenerator(__Core())`（保持单次遍历语义与 `ToStr()` 一致）；
   - 异步生成器 `async func agen()`（含 `yield`） → 生成 `async IAsyncEnumerable<object?> __Core([EnumeratorCancellation] CancellationToken ct = default)`，消费侧 `async for a, b in src` 映射为 `await foreach (var __elem in IlAsyncIntrinsics.EnumerateAsync(src))` + `IlDestructureIntrinsics.UnpackFixed(__elem, 2, pos)`（顺手统一三模式解构长度不匹配错误码为 `INVALID_OPERATION_ERROR`）。

### 3.4 面向对象（`class` / 继承 / `super` / 接口 / `mixin` / `invariant`）、`record` 与 `union`

1. **类、前向声明、泛型特化与嵌套类**：
   - 同一模块所有用户类直接生成为同一 C# 编译单元内的原生 C# `class`（泛型类直接生成 `public class Box<T>`，默认裸类名静态访问绑定 `Box<object?>` 或共享静态持有类 `Box__Static`，保证特化间静态字段共享与 [Docs/MODE_SUPPORT.md](../../Docs/MODE_SUPPORT.md) §7 完全一致）。
   - 因为 Roslyn 天然采用多遍符号绑定，**子类写在父类前面、互相引用类型、嵌套类、泛型父类继承链（`class Derived<T> : Base<T>`）无需任何特殊排序即可一次编译成功**，彻底根治 `TypeBuilder` 未完成前无法反射的顽疾！
2. **接口默认实现与 `mixin` 展开**：
   - `interface` 生成 C# `interface`（带默认方法体时使用 C# 原生接口默认实现 DIM 或合成转发）；
   - `mixin M` 生成标记接口 `public interface __IMixin_M`（使 `obj is M` 与 `obj as M` 原生生效），并在混入 `M` 的目标类中按 Old8Lang MRO 优先级（类自身 > `with` 靠后 > 靠前 > 父 mixin）直接合成每实例独立初值的字段与方法体。
3. **属性（`get/set/init`）、`required` 与对象初始化器**：
   - `init` 访问器生成受构造期标志位 `__initializing` 保护的 setter（确保构造或对象初始化器抛错后不遗留可写状态，并在构造器+初始化器尾部统一运行 `__ValidateRequiredFields()` 抛 `INVALID_OPERATION_ERROR`）。
4. **类型不变量（`invariant`）**：
   - 生成私有 `void __VerifyInvariants()`，在 `init` 正常返回前及每个实例方法的入口（`requires` 之前）与正常出口（`ensures` 之后）调用，违例抛 `INVARIANT_ERROR`。
5. **`record` 与可辨识联合 `union` + 模式匹配 `switch/match`**：
   - `record` 生成带结构化值相等（含声明身份）、哈希、`With(...)` 浅复制、解构及 JSON 序列化元数据的密封类；
   - `union` 生成抽象基类 + 嵌套密封 case 子类（无负载标签为单例属性，有负载标签为工厂/构造类），携带稳定 `$unionId` 属性供 JSON 持久化校验；`switch / match`（含值、范围、元组、列表 `[head, ..tail]`、对象 `{name: n}`、union 标签与 `guard`）转译为结构化 C# 模式匹配决策块。

### 3.5 异常处理（联合 `catch`、`where` 过滤器、`try/else`、`throw` 表达式）

```csharp
bool __tryNoException = false;
try
{
    // try body
    __tryNoException = true;
}
catch (Exception __ex) when (IlExceptionIntrinsics.TryMatch(__ex, ["ValueError", "KeyError"], out var e) && (FilterExpr(e)))
{
    // catch body
}
finally
{
    // finally body
}
if (__tryNoException)
{
    // Old8Lang try ... else 分支：仅在 try 正常无异常完成且未提前 return/break/continue 时执行，
    // 且 else 内抛出的异常不会被上面的同级 catch 误捕获！
}
```

---

## 4. 核心设计三：内置函数/实例方法无 `Emit` 化与 `Old8Lang.Runtime` 净化

现有 `Old8Lang.Runtime` 中有 260 个文件仅因实现 `IGlobalFunction.GenerateIl` / `IInstanceMethod.GenerateIl` 而耦合 `System.Reflection.Emit`。新后端通过**两层内建调用架构**彻底解耦：

1. **Tier-1 高频零分配内联层（`IlFastBuiltIns`，约 40 个高频原语）**：
   - 覆盖 `Print`、`PrintLine`、`Len`、`TypeOf`、`ToStr`、`Assert.*`、数学运算（`Sqrt`/`Abs`/`Min`/`Max`）、列表/数组/字典/字符串的读写与常用变换（`Add`/`Count`/`Substring`/`Contains`/`Keys`/`Values`）。
   - 转译器直接输出静态强类型方法调用（标 `[MethodImpl(MethodImplOptions.AggressiveInlining)]`），无参数数组 `object?[]` 分配，JIT 直接内联。
2. **Tier-2 通用元数据反射/注册表桥接层（`IlBuiltInBridge`，覆盖全部 294+ 内建与扩展模块）**：
   - 利用 `GlobalFunctionRegistry`、`InstanceMethodRegistry` 与宿主 `StandardLibraryCatalog` 已有的重载打分与纯 C# 执行入口（统一收敛 `Execute` / `ExecuteInVM` 为单一纯 CLR 执行契约），在编译期完成重载决议与参数个数静态检查，生成直接调用句柄缓存！
   - **对 AI 开发的巨大红利**：R6 退役旧 `Emit` 后，从 `IGlobalFunction` 和 `IInstanceMethod` **删除 `GenerateIl` 与 `GetReturnType(..., LocalManager)`**，并将 `LocalManager` 彻底移出 `Old8Lang.Runtime`。此后 AI 新增任何内置函数或实例方法，**只需在 `Runtime` 或 `Libs` 写一个普通 C# 方法**，解释器、Roslyn `-il` 与 VM 三模式即刻同时可用！

---

## 5. 核心设计四：多模块 `import`、`extern`、`dsl`、`--perf` 与 `--disasm` 对接

1. **模块系统（`import`）**：
   - 编译期由 `ModuleDependencyGraph` 解析导入闭包（循环导入与缺失选择性导出符号在编译期按既有契约报 `IMPORT_ERROR`）；
   - 被导入的 `.old8` 模块在同一 `CSharpCompilation` 中各自生成独立的 `__Old8Module_<ModuleId>` 类，由当前 `IlExecutionContext` 的模块实例表保证“同一会话每个模块体仅初始化执行一次”，普通导入、别名快照（`import "m" as a`）与选择性导入按快照/模块字段精确绑定。
2. **外部互操作（`extern`）**：
   - Python / JS 动态脚本 `extern`：与现有一致，在编译期明确报不支持错误；
   - 原生 C P/Invoke `extern`：直接在生成的 C# 模块类中发射静态 `[DllImport("...", CallingConvention = ..., EntryPoint = "...")] static extern ...` 方法声明（Roslyn 原生生成最标准的 P/Invoke 元数据，清零 `PersistedIlCompiler` 下的 P/Invoke 缺口！）；
   - 托管 C# DLL / 标准库模块 `extern`：将目标程序集加入当次 `CSharpCompilation` 的 `MetadataReference`（或经宿主 `StandardLibraryCatalog` 强类型委托直调）。
3. **原文嵌入 `dsl` 与桌面 `Gui`**：
   - `dsl <id> """..."""` 编译期仅将原始文本发射为 C# 原始字符串常量，求值期调用 `DslRuntime.Evaluate(ctx, id, rawText, pos)`；
   - `Gui` 回调委托通过 `IlNativeCallContext` 同步执行，与现有三模式行为 100% 一致。
4. **`--perf`、`--disasm` 与新增 `--dump-csharp`**：
   - `--perf`：当 `options.EnableFunctionProfiling == true` 时，转译器在每个用户函数/方法体入口生成 `using var __profScope = IlFunctionProfiler.Measure("QualifiedName");`（内部用 `ValueStopwatch` + `GC.GetAllocatedBytesForCurrentThread()` 记录耗时与分配，结构体 `Dispose` 零堆分配！）；
   - `--disasm`：从 Roslyn 编译加载的 `Assembly` 中提取生成的 `MethodInfo` 列表填入 `IlDebugMap`，现有 `IlDisassembler` 原样复用；
   - **`--dump-csharp`（新增 AI 调试神器）**：`Old8Lang.App -il foo.old8 --dump-csharp` 直接打印生成的带 `#line` 的格式化 C# 14 代码（也可通过 `--emit-csharp <file.cs>` 落盘）。

---

## 6. 核心设计五：编译延迟优化、三级缓存与可卸载内存管理

为彻底克服 Roslyn 相比裸 `DynamicMethod` 的单次编译开销，设计三层性能架构：

1. **进程级只读元数据引用池（`RoslynReferenceCache`）**：
   - 进程首次调用 Roslyn 时，一次性从 `AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")` 提取核心 BCL 程序集（`System.Private.CoreLib`、`System.Runtime`、`System.Collections`、`System.Linq`、`System.Threading.Tasks`、`System.Console` 等最小必需集，约 12 个引用，而非加载全部百余个 TPA DLL！）加上 `Old8Lang.Core`、`Old8Lang.Runtime` 的 `MetadataReference.CreateFromFile`，并预热一次空编译。这使同进程后续单次 `CSharpCompilation.Emit` 稳定在 **`8 ~ 25 ms`**。
2. **L1 内存缓存 + L2 磁盘持久化缓存（CLI 二次秒启动 `< 5ms`）**：
   - 缓存键：`SHA256(Old8CompilerVersion + TargetOptions + MainSource + TransitiveImportedSources + ExternDllTimestamps)`。
   - **L1（进程内 `ConcurrentDictionary`）**：基准测试编译抖动或同一测试进程重复构建相同代码时 `< 0.1ms` 直接命中委托工厂。
   - **L2（磁盘 `~/.old8lang/il-cache/`，默认在 CLI 文件执行模式启用，测试套件可通过 `UseDiskCache = false` 关闭以保证每次真实测试编译器）**：命中后跳过语法生成与 Roslyn 编译，直接把缓存的 `.dll` + `.pdb` 字节读入 `CollectibleIlLoadContext` 执行，使 CLI `-il script.old8` 二次启动比旧版每次重跑 `ILGenerator.Emit` 更快！
3. **可回收程序集加载上下文（`CollectibleIlLoadContext : AssemblyLoadContext`）**：
   - 构造时传入 `isCollectible: true`；每次内存执行实例化独立的 `IlExecutionContext`，不将动态程序集的 `Type` 或委托泄漏到进程级静态字典中（淘汰旧版的进程静态 `CompiledDelegateRegistry`！），使测试套件连续编译执行数千个用例后旧程序集可被 GC 干净回收。
