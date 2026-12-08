# 工作区变更独立审核记录

日期：2026-12-08。范围：当前工作区相对 `HEAD` 的全部变更（29 个修改文件、1 个新增 Runtime 文件、9 个新增 `TestFiles/` 回归及本 change 目录文档与探针）。依据：[AGENTS.md](../../AGENTS.md) 与本目录 [spec.md](spec.md)、[design.md](design.md)、[plan.md](plan.md)、[task.md](task.md)、[test.md](test.md)。

---

## 一、按严重程度排序的具体问题

### 高（High）

1. **R02 / VM：`LockedVariable` 成员派发与 `.Value` 将未解包的 `LangValueType` 压入 VM 栈并传入 `Update` 回调**
   - **位置**：`Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs:849-872`、`Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs:373-378`
   - **原因**：`GetLockedValue()`、`UpdateCore`、`IncrementCore`、`DecrementCore`、`AddCore` 返回的是 `LangValueType`（如 `StringLangValue`/`IntLangValue`），VM 未经 `IlValueBridge.Unwrap` 直接 `Stack.PushObject(...)`，且 `UpdateCore` 回调里把未解包的 `current` 直接传给 `CallFunctionObject(callback, [current])`。
   - **复现**：
     ```old8
     ls <- lock("abc")
     PrintLine(ls.Value.ToUpper())
     PrintLine(ls.Update((s: string) -> s.ToUpper()))
     ```
     `-f` / `-il` 均输出 `ABC` / `ABC`；`-vm` 在两处均抛出 `ArgumentException: 实例必须是 string 类型`。

2. **R05 / G1 / IL：`EmitOperationSetValueToIl` 完全忽略 `annotation` 参数和 `LocalVarAnnotations`，动态 `null` 经 `Operation` 赋值写入非可空值类型局部时静默吞错**
   - **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs:454-640`（特别是 `:581-639`，对比 `EmitDefaultSetValueToIl` `:252-416`）
   - **原因**：`EmitOperationSetValueToIl` 接收了 `annotation` 参数但从未写入 `local.LocalVarAnnotations`，也未在写槽前发射 `EmitAnnotatedNullGuard`；当 `existingLocal.LocalType` 为值类型、`type == typeof(object)` 时直接走 `IlValueBridge.CoerceDynamic` + `Unbox_Any`。
   - **复现**：
     ```old8
     func getNull() -> object { return null }
     func t1() -> void { x:int <- 5; x <- getNull() ?? getNull(); PrintLine(x) }
     func t2() -> void { x:int <- getNull() ?? getNull(); PrintLine(x) }
     ```
     `-f` 抛 `TypeError`，`-vm` 抛 `VmException`；`-il` 编译成功且 `t1()` 打印 `0`（静默变成 CLR 默认值），`t2()` 打印 `null`，违背 `design.md` §1（line 21）与 §2（line 31）。

3. **R05/R06 / G1：闭包写回外层带注解局部变量时，三端均未在赋值点拒绝 `null`（IL 后续退化为 NRE）**
   - **位置**：`Old8Lang.Runtime/Interpreter/VariateManager.cs:875`（`declared.Depth != RecursionDepth` 跳过校验）、`Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs:456-502`（及 `EmitDefaultSetValueToIl` 的共享/捕获写入分支均无 null guard）、`Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs:173-181`（只查 `!IsCapturedVariable` 的全局）
   - **复现**：
     ```old8
     func getNull() -> object { return null }
     func f() -> int {
         x:int <- 5
         g <- () -> { x <- getNull() }
         g()
         return x
     }
     PrintLine(f())
     ```
     三端在 `x <- getNull()` 处均未拦截且破坏了原值 `5`；直到 `return x` 才失败，且 `-il` 报托管 NRE（`[RUNTIME_ERROR] Object reference not set to an instance of an object.`）而非 `TYPE_ERROR`，违背 `design.md` §1（line 21）「闭包写回不得丢注解」与 `test.md` §2（line 18）。

---

### 中（Medium）

4. **G1 / R05 / R07：值类型联合 `int|double <- null` 跨模式不一致，且未解析类型名 `NonExistentType <- null` 三端均被放行**
   - **位置**：`Old8Lang.Runtime/TypeSystem/TypeChecker.cs:291`、`Old8Lang.Runtime/TypeSystem/TypeChecker.cs:976-990`、`Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs:553-568`
   - **原因**：`IsNonNullableValueTypeAnnotation` 对含 `|`/`&` 及任何未知类型名均返回 `false`。解释器 `IsTypeCompatible` 直接用 `!IsNonNullableValueTypeAnnotation(expectedType)` 放行了 `int|double` 与未知类型；VM 拆分了 `|` 所以拒绝 `int|double`，但对未知类型名同样因 `!IsNonNullableValueTypeAnnotation` 返回 `true` 放行。
   - **复现**：
     - `x:int|double <- null; PrintLine(x ?? -1)`：`-f`/`-il` 输出 `-1`，`-vm` 报 `VmException: 期望 int|double`。
     - `x:NonExistentType <- null; PrintLine("accepted")`：三端均输出 `accepted`，违背 `design.md` §1（line 13）。

5. **R02 / IL：`LockedVariable` 经 `object` 形参或动态接收者调用 `.Increment()`/`.Decrement()`/`.Update()` 失败**
   - **位置**：`Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs:1945-1960`
   - **原因**：只补了静态类型为 `LockedVariableLangValue` 时的 `GenerateLockedVariableMethodCall` 映射，动态接收者走反射找不到 `Increment` 方法（CLR 方法名为 `IncrementIlValue`）。
   - **复现**：
     ```old8
     func bump(l: object) -> int { return l.Increment() }
     lx <- lock(1)
     PrintLine(bump(lx))
     ```
     `-f`/`-vm` 输出 `2`；`-il` 报 `[RUNTIME_ERROR] Method 'Old8Lang.AST.Expression.Value.LockedVariableLangValue.Increment' not found.`。

6. **R10 / IL：`TryEmitNamedFunctionClosure` 用 `ReferencesName` 判断自递归，会误伤同名成员访问并导致合法嵌套函数编译失败**
   - **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs:2018-2021`、`Old8Lang.Compiler/GlobalVariableAnalysis.cs:213-226`
   - **原因**：`ReferencesName` 只判断子树中是否存在任意 `LangId` 与 `methodName` 同名，连 `b.get` 里的成员标识符也会命中，从而跳过闭包编译回落独立 `DynamicMethod`。
   - **复现**：
     ```old8
     class Box { get <- "ok" }
     func wrap(b: object) -> object {
         func get() -> object { return b.get }
         return get()
     }
     PrintLine(wrap(Box()))
     ```
     `-f`/`-vm` 输出 `ok`；`-il` 报 `CompilerException: 变量 'b' 未声明`。

7. **G1 / 实例字段动态 `null` 写入缺守卫，`del` 全局变量后注解表未清理，且 `_declaredGlobalTypes` 存在并发共享风险**
   - **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs`（`EmitDefaultSetValueToIl` 字段分支缺 null guard，而 `EmitOperationSetValueToIl:522` 有）、`Old8Lang.Runtime/Interpreter/VariateManager.cs:837-853` 及 `:1572`
   - **复现**：
     - `class C { x:int <- 5; func clear() -> void { x <- getNull() } }; c <- C(); c.clear()`：`-vm` 报 `TYPE_ERROR`，`-il` 报 NRE，`-f` 接受并输出 `null`。
     - `g:int <- 5; del g; g <- "hello"; PrintLine(g)`：`-il` 输出 `hello`，`-f`/`-vm` 仍按已删除绑定的旧 `int` 注解报错。
     - `VariateManager._declaredGlobalTypes` 是普通 `Dictionary<string, string>`，在 `:1572` 直接按引用共享给异步/多线程克隆管理器，无锁读写存在竞态风险。

---

### 中-低（测试遗漏、记录失实与文档偏差）

8. **正式回归测试严重遗漏（违背 `spec.md` §3、`test.md` §3、`AGENTS.md` 硬规则 2）**
   - `TestFiles/{InterpreterTests,CompilerTests,VirtualMachine}/` 仅新增了 **R02、R08、R10** 三项的 `.old8` 用例；**R03、R04、R05、R06、R07、R09、R11、R12、R13** 的测试文件仍仅存放在 `changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/` 中，未入库 `TestFiles/`（违背 `test.md` §3 line 31「不把新测试源放入 change 的 artifacts」与 `spec.md` §3 line 34）。
   - `Old8Lang.Tests/` 仅修改了 3 个文件（`LockBindingTests.cs` + 2 个注解赋值测试文件中更新了 3 个旧用例），**R03、R04、R05、R06（函数写全局）、R07、R08、R09、R10、R11、R12、R13** 均缺少新增的自动化 xUnit 回归断言。

9. **R05 实测记录与基线日志自相矛盾**
   - **位置**：`changes/2026-12-08-Todo非偶发问题修复方案/test.md:62`、`changes/Todo.md:63`
   - **矛盾**：两处均写「修前 `-f/-il/-vm` 均接受并打印 null（与历史记录不同）」；但同目录基线日志 `artifacts/p0/baseline/summary.txt:13-15`、`artifacts/p0/baseline/r05_dynamic_null_to_int.f.txt` 与 `artifacts/p0/baseline/r05_dynamic_null_to_int.vm.txt` 明确记录修前 `-f`（exit 1, `TypeError`）与 `-vm`（exit 1, `VmException`）均已拒绝，仅 `-il`（exit 0）接受——历史记录才是准确的。

10. **文档与 CHANGELOG 同步遗漏（违背 `design.md` §1、`plan.md` P8、`AGENTS.md` CHANGELOG 规则）**
    - `Docs/Old8Lang_Grammar.md` 未按 `design.md` §1（line 15）与 `plan.md` P8（line 43）补明引用类型 null 兼容契约。
    - `Docs/CHANGELOG.md:22` 只记录了 R02 锁包装器，未记录 G1（R05/R06/R07）的可见行为变化（顶层带注解变量后续赋值改为持续校验、VM 允许 `string <- null`、IL 拒绝动态 null 写入非可空值类型）。

---

## 二、R01 未复现结论核对

- **结论**：**未复现判断成立**，按规则保持 `changes/Todo.md:26-30` 未勾选且不修改产品代码是恰当的。
- **核对过程**：
  - 原探针 `artifacts/p0/r01_sync_lambda_await.old8` 覆盖较窄（外层 `async func run()` 不含直接 `await`，且 `counter`/`tcs` 均为全局）。
  - 本次补充验证了 6 种更强变体：外层 `async func` 含后置 `await`、含前置 `await`（恢复态调用同步 lambda）、顶层同步 lambda、同步 lambda 作为高阶函数实参、同步 lambda 返回 `await` 结果、`async` lambda、以及 `async func` 内捕获局部变量的同步 lambda。在 `-il` 下均稳定输出 `sync:1 / final:2:2`，未出现「退出码 0 但无输出」。
  - 顺带记录一个无关观察：在 `async func` 内同步 lambda 捕获外层局部变量（如 `tag <- "local"`）时，`-f`/`-il` 正常，`-vm` 报 `NAME_ERROR 'tag' 未定义`。

---

## 三、已关闭条目（R02–R13）证据核对

| 编号 | Todo 状态 | 核对结论 | 缺口说明 |
|---|---|---|---|
| **R02** | `[x]` | **不应关闭（存在高危缺陷）** | VM 未解包 `LangValueType` 导致 `ls.Value.ToUpper()` / `ls.Update((s: string) -> s.ToUpper())` 抛 `ArgumentException`；IL 下 `object` 接收者调用 `Increment()` 失败。 |
| **R03** | `[x]` | 根因修复成立，**证据不足** | `IsPolymorphicCompatible` 参数顺序修复正确；缺少 `TestFiles/` 正式 `.old8` 与 xUnit 回归。 |
| **R04** | `[x]` | 根因修复成立，**证据不足** | `EmitOperationSetValueToIl` 参数分支已补；缺少 `TestFiles/` 与 xUnit 回归（且未验收带注解参数/遮蔽组合）。 |
| **R05** | `[x]` | **存在未闭合缺口且记录失实** | IL `Operation` 赋值与闭包写回仍绕过 null 守卫；`test.md`/`Todo.md` 对修前基线的描述与 `baseline/` 日志矛盾；缺少正式回归。 |
| **R06** | `[x]` | 基本成立，**边界与回归不足** | 顶层/函数写全局已拦 `null`；但闭包写带注解局部、字段写 `null`、`del` 后残留、以及缺少 `TestFiles/` 与 CHANGELOG 更新。 |
| **R07** | `[x]` | **存在边界缺陷** | `string <- null` 已对齐，但引入了 `int|double <- null` 跨模式分裂与 `NonExistentType <- null` 被放行；缺正式回归与 Grammar 说明。 |
| **R08** | `[x]` | 修复与证据基本充分 | 补齐了 `VisitSetStatement` 动态成员写兜底并有 3 模式 `.old8` 与持久化 DLL 验证；仅缺独立 xUnit 与 `null` 接收者跨模式一致检查（`-f` 对 `readPerson().name <- "Bob"` 在 `person == null` 时静默未抛错，`-il`/`-vm` 抛错）。 |
| **R09** | `[x]` | 根因修复成立，**证据不足** | `EmitOperationSetValueToIl` 字段分支已补；缺少 `TestFiles/` 正式 `.old8` 与独立 xUnit 回归。 |
| **R10** | `[x]` | 核心成立，**存在边界缺陷** | 常见场景三模式及持久化 DLL 通过；但 `ReferencesName` 会误伤与函数同名的成员访问（`b.get`），且缺独立 xUnit。 |
| **R11** | `[x]` | 根因修复成立，**证据不足** | `EmitComprehensionLevel` 补 `Pop` 有效；缺少 `TestFiles/` 正式 `.old8` 与独立 xUnit 回归（含修改内层列表独立性验证）。 |
| **R12** | `[x]` | 根因修复成立，**证据不足** | 同 R11 根因修复；缺少 `TestFiles/` 正式 `.old8` 与独立 xUnit 回归。 |
| **R13** | `[x]` | 根因修复成立，**证据不足** | `ForInElementConverter.ConvertDynamicElement` 思路清晰且覆盖同步/异步路径；缺少 `TestFiles/` 正式 `.old8` 与独立 xUnit 回归。 |

---

# 第二轮独立复审记录（2026-12-08）

范围：复核首轮 10 项修复与 P9 新增变更（37 个修改文件、新增 `Old8Lang.Tests/Compiler/TodoDeterministicGapRegressionTests.cs` 及 39 个新增 `TestFiles/*.old8`）。不修改任何产品代码；定向 xUnit 复跑 `TodoDeterministicGapRegressionTests|LockBindingTests|AnnotatedLocalAssignmentTests` 共 **47 通过 / 0 失败**（233ms），确认 `test.md` §5 P9 报告的 xUnit 结果真实。

## 一、首轮 10 项修复复核结论

| 首轮编号 | 状态 | 复核说明 |
|---|---|---|
| #1（高，R02/VM 锁解包） | **已修复** | `ls.Value.ToUpper()` 与 `ls.Update((s: string) -> s.ToUpper())` 三模式均返回 `ABC`。 |
| #2（高，R05/IL Operation 注解） | **已修复** | `EmitOperationSetValueToIl` 已记录 `LocalVarAnnotations` 并发射 `EmitAnnotatedNullGuard`。 |
| #3（高，R05/R06 闭包写回） | **核心已修，引入新缺陷** | 闭包写回外层带注解局部已三端拦截；但 IL `InheritLocalVarAnnotations` 未排除内层同名形参遮蔽（见下 **#1**）。 |
| #4（中，G1 联合与未知类型） | **代码已修，文档措辞偏差** | `int|double <- null`、`NonExistentType <- null` 三模式均拒绝，`int|string <- null` 三模式均接受；文档措辞不准确（见下 **#6**）。 |
| #5（中，R02/IL 动态锁成员） | **部分修复** | 动态方法调用已通，但漏了 `.Value` 动态属性读取（见下 **#4**）。 |
| #6（中，R10 `ReferencesName`） | **已修复** | `b.get` 成员访问不再误判自递归，三模式均输出 `ok`。 |
| #7（中，字段/del/并发） | **部分修复，遗留 3 处缺陷** | `ConcurrentDictionary` 已修复竞态；但 IL `del` 未清注解（**#2**）、VM `del` 编译期无条件清注解破坏死分支语义（**#3**）、解释器方法内 `try/catch` 无法捕获字段写 `null`（**#5**）。 |
| #8（测试遗漏） | **大幅补齐，存在盲区** | 新增 19 项 xUnit（47/47 通过）和 39 份 `.old8`；但 `del` 回归未测 `del` 后写 `null`（见 **#7**）。 |
| #9（R05 基线记录矛盾） | **已修复** | `test.md` 与 `changes/Todo.md` 已与 `baseline/summary.txt` 对齐。 |
| #10（文档与 CHANGELOG） | **已补齐（含措辞偏差）** | `Old8Lang_Grammar.md`、`MODE_SUPPORT.md`、`CHANGELOG.md` 已同步，见下 **#6** 措辞修正。 |

---

## 二、第二轮新发现与残留缺陷（按严重程度排序）

### 高（High）

1. **P9 新引入 / IL：`LocalManager.InheritLocalVarAnnotations` 盲目继承外层全部注解，导致内层同名形参遮蔽（`x: object`）被外层 `x:int` 注解误杀**
   - **位置**：`Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs:1037-1043`、`Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs:475`、`Old8Lang.Compiler/Visitors/CompilerVisitor.Values.cs:139`、`Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs:280`、`Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs:141-155`
   - **原因**：构造闭包/子函数 `LocalManager` 时直接把外层全部 `LocalVarAnnotations` 复制进去，未剔除被内层形参遮蔽的同名条目。
   - **复现**：
     ```old8
     func getNull() -> object { return null }
     func outer() -> string {
         x:int <- 5
         f <- (x: object) -> {
             x <- getNull()
             return x ?? "ok"
         }
         return f("hi")
     }
     PrintLine(outer())
     ```
     `-f` / `-vm` 均输出 `ok`；`-il` 运行期抛出 `[TYPE_ERROR] 类型不匹配: 期望 int，但得到 null。变量 'x' 赋值类型不匹配`。

2. **P9 遗漏 / IL：`del` 全局变量与局部变量从未清理 `GlobalVariableScope.Annotations` 与 `LocalManager.LocalVarAnnotations`，`del` 后赋 `null` 仍按旧注解报错**
   - **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs:943-974`、`Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/SetStatementRuntimeExtensions.cs:139-151`
   - **原因**：P9 仅在解释器和 VM 实现了 `del` 清除注解，IL 的 `del` 路径完全未清除注解；新增回归 `r06_del_annotation_clear.old8` / `R06_DelClearsAnnotation_AllModes` 只写 `g <- "hello"`（而 IL 本就不检全局非 null 错类型），掩盖了此缺陷。
   - **复现**：
     ```old8
     // 全局
     g:int <- 5
     del g
     g <- null
     PrintLine("ok:" + (g ?? "was-null").ToStr())
     ```
     ```old8
     // 局部
     func getNull() -> object { return null }
     func test() -> void {
         x:int <- 5
         del x
         x <- getNull()
         PrintLine("ok:" + (x ?? "was-null").ToStr())
     }
     test()
     ```
     两段代码在 `-f` / `-vm` 均输出 `ok:was-null`；`-il` 均抛出 `[TYPE_ERROR] 类型不匹配: 期望 int，但得到 null`。

3. **P9 新引入 / VM：`del` 在编译期无条件移除注解表条目，未执行的死分支 `if false { del g }` 会永久关闭后续写入校验**
   - **位置**：`Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs:82`、`:90`、`:114`
   - **原因**：字节码编译遇到 `del` 语句即直接修改编译期符号表（`RemoveLocalVariableType` / `RemoveCapturedVariableType` / `RemoveGlobalVariableType`），不区分控制流是否执行。
   - **复现**：
     ```old8
     g:int <- 5
     if false {
         del g
     }
     g <- null
     PrintLine("accepted:" + (g ?? -1).ToStr())
     ```
     `-f` / `-il` 均抛出 `[TYPE_ERROR] 类型不匹配: 期望 int，但得到 null`；`-vm` 放行并输出 `accepted:-1`。

---

### 中（Medium）

4. **P9 遗漏 / R02 / IL：`LockedVariable` 经 `object` 动态接收者访问 `.Value` 属性失败**
   - **位置**：`Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs:2446-2475`（`GetDynamicObjectProperty` 未处理 `LockedVariableLangValue`，仅 `InvokeDynamicObjectMethod` 补了方法映射）
   - **复现**：
     ```old8
     func readVal(l: object) -> int { return l.Value }
     lx <- lock(7)
     PrintLine(readVal(lx))
     ```
     `-f` / `-vm` 输出 `7`；`-il` 抛出 `[RUNTIME_ERROR] Member 'Old8Lang.AST.Expression.Value.LockedVariableLangValue.Value' not found.`。

5. **P9 缺陷 / G1 / 解释器：方法体内按名直写字段的注解校验推迟到方法返回后的 `SyncFieldsFromExecutionScope`，导致方法内 `try/catch` 无法捕获**
   - **位置**：`Old8Lang.Runtime/AST/Expression/AnyValues/AnyLangValue.cs:388-404`
   - **原因**：方法体执行 `x <- getNull()` 时修改的是执行作用域中的局部拷贝，未立即校验字段注解；退出 `try/catch` 并离开方法后才由 `SyncFieldsFromExecutionScope` 抛出 `TypeError`。
   - **复现**：
     ```old8
     func getNull() -> object { return null }
     class C {
         public x:int <- 5
         func tryClear() -> string {
             res <- "no-throw"
             try {
                 x <- getNull()
             } catch (e) {
                 res <- "caught:" + x.ToStr()
             }
             return res
         }
     }
     c <- C()
     PrintLine(c.tryClear())
     ```
     `-il` / `-vm` 均输出 `caught:5`；`-f` 逃出 `try/catch` 并抛出未捕获的 `[TYPE_ERROR] 字段 'C.x' 类型不匹配`。
   - *附注（无关既有问题）*：若把上述 `try`/`catch` 改为直接在块内 `return`，`-il` 会报 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`，与字段守卫本身无关，属 IL `try/catch` 内直接 `return` 的既有边界。

---

### 低（Low / 文档与测试覆盖）

6. **文档对联合类型 `null` 契约的措辞不准确**
   - **位置**：`Docs/Old8Lang_Grammar.md:931`、`Docs/CHANGELOG.md:18`、`Docs/MODE_SUPPORT.md:52`
   - **问题**：三处均写为「含值类型的联合（如 `int|double`）拒绝 `null`」，但实际实现（`TypeChecker.AcceptsNullAnnotation`）与三端实测对 `x:int|string <- null` 均接受 `null`（输出 `ok:was-null`），仅「所有分支均不接受 `null` 的联合（如 `int|double`）」拒绝 `null`。应修正措辞以免误导使用者。

7. **新增回归覆盖盲区**
   - `Old8Lang.Tests/Compiler/TodoDeterministicGapRegressionTests.cs:186-196` 与 `TestFiles/*/r06_del_annotation_clear.old8` 仅测 `del g; g <- "hello"`，未覆盖 `del` 后赋 `null` 与局部 `del x`，导致未能拦截本轮 **#2**。
   - `TestFiles/*/g1_reject_*.old8`（18 份）因末尾裸 `error` 在 CLI 均止步于 `SYNTAX_ERROR`（`test.md:188` 已如实注明），运行期拒绝契约仍仅由 xUnit 覆盖。

---

## 三、第二轮复审总结论

首轮 10 项问题中，**#1、#2、#6、#9** 已完整闭环，**#4、#8、#10** 基本完成；但本轮修改在 **G1 注解继承/清理（#1、#2、#3）**、**R02 动态 `.Value`（#4）** 及 **解释器方法内字段 `try/catch`（#5）** 上存在 3 项高危、2 项中危缺陷，建议先修复 **#1–#5** 并补齐对应 xUnit 回归（含形参遮蔽、`del` 后写 `null`、`if false { del g }`、动态 `l.Value`、方法内 `try/catch` 写字段）及修正文档措辞 **#6** 后再提交。

---

# 第三轮独立复审记录（2026-12-08）

范围：逐项验证第二轮 `#1–#7` 修复（P10 变更，44 个修改文件 + 新增 `TestFiles/*/r14_*`–`r17_*` / `r06_union_mixed_null` 共 24 份 `.old8`）、新增 VM 字节码指令（`0xF6–0xF8`）生命周期与 `.o8c` 序列化兼容性，以及 IL 持久化产物（`build-dll`）一致性。不修改任何产品代码。

定向复跑 `TodoDeterministicGapRegressionTests`：**28 通过 / 0 失败**（229ms），`test.md` §5 P10 报告的 xUnit 结果真实。

## 一、第二轮 #1–#7 修复复核结论

| 第二轮编号 | 状态 | 复核说明 |
|---|---|---|
| #1（高，IL `InheritLocalVarAnnotations` 遮蔽） | **已修复** | 外层注解独立存放 `InheritedLocalVarAnnotations` 且仅对真实捕获变量生效，lambda 与具名函数同名形参遮蔽三模式均通过。 |
| #2（高，IL `del` 不清注解） | **内存模式已修，持久化 `build-dll` 失败且重声明换类型有缺陷** | `-il` 内存模式通过；但 `build-dll` 独立进程执行 `r15_del_rebind_null_global.old8` 仍抛 `TypeError`（见下 **#1**），且提升全局 `del` 后换类型重声明 `g:string` 会重新激活旧 `int` 守卫（见下 **#4**）。 |
| #3（高，VM `del` 编译期清注解） | **死分支已修，引入全局/捕获命名空间串扰** | `if false { del g }` 已改为运行期状态且 `.o8c` 往返通过；但 `GlobalTableState.ClearedAnnotations` 把全局变量与闭包捕获局部混在同一张按名哈希表里导致跨作用域污染（见下 **#2**）。 |
| #4（中，IL 动态 `l.Value`） | **已修复** | `DotOperatorILHelper.GetDynamicObjectProperty` 已补 `LockedVariableLangValue.Value` 特判，三模式输出 `7`。 |
| #5（中，解释器方法内字段 `try/catch`） | **字段可捕获已修，引入形参遮蔽误杀** | `try { x <- getNull() } catch (e)` 三模式均输出 `caught:5`；但 `ValidateDirectFieldWrite` 未判断方法形参/局部遮蔽，误杀同名形参写入（见下 **#3**）。 |
| #6（低，联合 null 文档措辞） | **已修复** | `Old8Lang_Grammar.md:932`、`CHANGELOG.md:18`、`MODE_SUPPORT.md:52` 均已更正为「任一分支接受即接受（`int|string` 接受、`int|double` 拒绝）」。 |
| #7（低，覆盖盲区） | **已补齐（仍缺 `build-dll` 与遮蔽/串扰场景）** | `TodoDeterministicGapRegressionTests` 增至 28 项全部通过；`r15_*` 已覆盖 `del` 后赋 `null` 与死分支 `del`。 |

---

## 二、VM 新字节码（`0xF6–0xF8`）生命周期与 `.o8c` 序列化兼容性核对

- **`.o8c` 往返实测**：对包含全局 `del`、局部 `del`、死分支 `if false { del h }`、以及 `del` 后带注解重声明重新启用守卫的脚本执行 `-compile` → `-execute`，输出 `global:was-null / local:was-null / dead-del-ok / rearm-ok:7`，`int`（局部槽位）与 `string`（变量名）两类操作数序列化与反序列化均正常。
- **帧池化与优化器**：`CallFrame.Reset`（`CallFrame.cs:109`）清空 `ClearedAnnotationLocals`、`ResetForPool`（`:130`）置空引用；`BytecodeOptimizer.cs:716-722, 773-779` 已覆盖 `int` 槽位重映射；`BytecodeVisitor.cs:110` 对 `LoadAnnotationCleared` 的栈深度 `+1` 计账正确。
- **生命周期缺陷**：`GlobalTableState.ClearedAnnotations`（`GlobalSlot.cs:24-25`）既承载顶层全局又承载所有闭包捕获局部且仅以变量名为键，造成跨作用域/跨实例污染（见下 **#2**）。
- **版本兼容说明（低）**：`BytecodeFile.cs:19-20` 保持 `v1.2` 未递增，旧 v1.2 `.o8c` 仍可加载；含 `0xF6–0xF8` 的新 `.o8c` 需新版 VM 执行。

---

## 三、第三轮新发现问题（按严重程度排序）

### 高（High）

1. **P10 缺陷 / IL 持久化产物（`build-dll`）：全局 `del` 注解清除状态依赖内存态 `RuntimeGlobals._slots`，导致 `build-dll` 产物对 `r15_del_rebind_null_global.old8` 运行失败**
   - **位置**：`Old8Lang.Runtime/Compiler/RuntimeGlobals.cs:97-120`、`Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/SetStatementRuntimeExtensions.cs:155-158`、`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs:960-977`
   - **原因**：`build-dll` 持久化模式把全局变量存放在生成类的静态字段（`PersistedGlobalFields`），从不初始化 `RuntimeGlobals._slots`（恒为 `null`）；`MarkAnnotationCleared` 为空操作，`IsAnnotationCleared` 恒返回 `false`。
   - **复现**：
     ```bash
     dotnet run --no-build --project Old8Lang.App -- build-dll TestFiles/CompilerTests/r15_del_rebind_null_global.old8 -o /tmp/r3_dll_del/app.dll
     dotnet /tmp/r3_dll_del/app.dll
     ```
     `-il` 内存模式正常输出 `ok:was-null`；持久化 DLL 独立进程抛出未捕获异常：`Old8Lang.Error.TypeError: [TYPE_ERROR] 类型不匹配: 期望 int，但得到 null。变量 'g' 赋值类型不匹配`。

2. **P10 新引入 / VM：`GlobalTableState.ClearedAnnotations` 把全局绑定与闭包捕获局部混用同一张按名表，删除全局 `x` 会关闭无关闭包捕获局部 `x:int` 的类型检查**
   - **位置**：`Old8Lang.Runtime/Bytecode/Core/GlobalSlot.cs:24-25`、`Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Stack.cs:152-175`、`Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs:199-203`
   - **原因**：所有非本地槽位（全局变量和闭包捕获变量）都用裸变量名 `string` 读写同一张 `_globalsState.ClearedAnnotations`；删除顶层全局 `x` 会污染任意闭包内捕获的同名局部 `x`（反之亦然，且两个独立闭包实例之间也会互相串扰）。
   - **复现**：
     ```old8
     func getNull() -> object { return null }
     x:int <- 1
     del x

     func outer() -> string {
         x:int <- 10
         f <- () -> { x <- getNull() }
         try {
             f()
             return "ACCEPTED-BUG"
         } catch (e) {
             return "REJECTED:" + x.ToStr()
         }
     }
     PrintLine(outer())
     ```
     `-f` / `-il` 均输出 `REJECTED:10`；`-vm` 输出 `ACCEPTED-BUG`。

3. **P10 新引入 / 解释器：`ValidateDirectFieldWrite` 未判断方法形参/局部遮蔽，方法体内写同名形参 `x: object <- null` 被字段 `x:int` 注解误杀**
   - **位置**：`Old8Lang.Interpreter/Visitors/InterpreterVisitor.Statements.cs:1049-1056`、`Old8Lang.Runtime/AST/Expression/AnyValues/AnyLangValue.cs:412-420`
   - **原因**：只要作用域中存在 `this` 且 `InstanceData.ContainsKey(fieldName)` 为真，普通赋值就按字段注解校验，未区分该名字已被方法形参或更内层局部变量遮蔽。
   - **复现**：
     ```old8
     class C {
         public x:int <- 5
         func foo(x: object) -> string {
             x <- null
             return x ?? "ok"
         }
     }
     c <- C()
     PrintLine(c.foo("hi"))
     PrintLine("field:" + c.x.ToStr())
     ```
     `-il` / `-vm` 均输出 `ok` / `field:5`；`-f` 在 `x <- null` 处抛出 `[TYPE_ERROR] 类型不匹配: 期望 int，但得到 null。字段 'C.x' 类型不匹配`。

---

### 中（Medium）

4. **P10 缺陷 / IL：被提升的全局变量 `del` 后换为可空/引用类型重声明（`g:string <- "hi"`），`MarkAnnotationActive` 重新激活了旧的 `int` 守卫**
   - **位置**：`Old8Lang.Compiler/GlobalVariableAnalysis.cs:44-47`（`scope.Annotations.TryAdd` 只保留首次注解 `int`）、`Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/SetStatementRuntimeExtensions.cs:141, 175-178`
   - **原因**：`g:string <- "hi"` 因 `hasOwnAnnotation == true` 调用 `EmitMarkAnnotationActive("g")`，但后续无注解写入 `g <- getNull()` 仍取 `globals.GetAnnotation("g")`（即首次的 `"int"`），导致 `string` 变量被拒绝写 `null`。
   - **复现**：
     ```old8
     func getNull() -> object { return null }
     g:int <- 5
     func readG() -> object { return g }
     del g
     g:string <- "hi"
     g <- getNull()
     PrintLine("ok:" + (readG() ?? "was-null").ToStr())
     ```
     `-f` / `-vm` 均输出 `ok:was-null`；`-il` 抛出 `[TYPE_ERROR] 类型不匹配: 期望 int，但得到 null。变量 'g' 赋值类型不匹配`。

---

## 四、第三轮复审总结论

**暂不建议直接提交**。P10 已把第二轮 `#1、#4、#6、#7` 以及 VM `.o8c` 往返基本收口，但新增机制暴露了 **3 项高危 + 1 项中危**跨模式/持久化缺陷：
1. IL `build-dll` 持久化模式下全局 `del` 注解清除失效（官方回归 `r15_del_rebind_null_global.old8` 失败）；
2. VM `GlobalTableState.ClearedAnnotations` 造成全局变量与闭包捕获局部跨作用域串扰；
3. 解释器 `ValidateDirectFieldWrite` 误杀遮蔽字段的方法形参；
4. IL 提升全局 `del` 后换类型重声明 `g:string` 错误重激活旧 `int` 守卫。

修复上述 4 项并补齐对应三模式 + `build-dll` 回归后，即可收口。

---

# 第四轮独立复审记录（2026-12-08）

范围：核实第三轮 `#1–#4` 修复、持久化 DLL（`build-dll`）与 VM 隔离回归、审查 P11 引入的缺陷，并重点核对 `test.md:246` 与 `changes/Todo.md` 中 3 项「无关既有问题」的归因及是否违反方案。不修改任何产品代码。

定向复跑 `TodoDeterministicGapRegressionTests`：**33 通过 / 0 失败**（259ms），`test.md` §5 P11 报告的 xUnit 结果真实。

## 一、第三轮 #1–#4 修复核实

| 第三轮编号 | 状态 | 复核说明 |
|---|---|---|
| #1（高，IL `build-dll` 全局 `del` 注解清除） | **已修复** | `build-dll TestFiles/CompilerTests/r15_del_rebind_null_global.old8` 独立进程执行输出 `was-null / was-null`；`PersistedIlCompiler` 序言调用 `ResetPersistedAnnotationState()`；xUnit `R18_PersistedDll_*` 通过。 |
| #2（高，VM 全局/捕获清除状态串扰） | **已修复** | `ClosureEnvironment` 独立维护 `_clearedAnnotations` 并沿 `Parent` 链定位绑定归属，不再与 `GlobalTableState.ClearedAnnotations` 混用；`R18_GlobalDelDoesNotClearCapturedLocalAnnotation_AllModes` 通过。 |
| #3（高，解释器方法形参遮蔽字段） | **部分修复（遗漏嵌套 lambda/函数形参遮蔽）** | 方法直接形参 `func foo(x: object)` 遮蔽字段三模式均输出 `ok / field:5`；但方法内嵌套 lambda 同名形参 `(x: object) -> { x <- null }` 仍被误杀（见下 **#1**）。 |
| #4（中，IL 提升全局 `del` 后换类型重声明） | **已修复** | `r20_redeclare_retag.old8` 在 `-f/-il/-vm` 及 `build-dll` 独立进程下均输出 `ok:was-null`。 |

---

## 二、重点核对：`test.md:246` 三项遗留问题归因与方案合规性

| 编号 | `test.md:246` / `Todo.md` 描述 | 归因核实 | 是否违反方案 |
|---|---|---|---|
| ① | VM 注解守卫异常被 `catch` 时污染调用方活动操作数栈（`Assert.Equal(5, thrower())` 报「期望值 'bad' 但实际为 '5'」） | **HEAD 既有缺陷（非本轮首次引入）**。核对 `HEAD` 版 `BytecodeVisitor.Statements.Basic.cs:175-196`，`Dup → IsType → JumpIfTrue → LoadConst → Throw` 原先就未在 `Throw` 前 `Pop` 栈上副本；本轮将其扩展至全局与捕获写入后触发面扩大。`Todo.md` 写成「属 P9-3 守卫机制引入的既有 VM 缺陷」措辞自相矛盾，应改为「HEAD 既有缺陷，P9/P10 扩展守卫后暴露」。 | **不违反**，按硬规则 6 记入 `Todo.md` 合理。 |
| ② | IL 块作用域/闭包写回注解局部变量不做非 `null` 错类型守卫（`x:int <- "bad"` 放行或后续 `InvalidCastException`） | **HEAD 既有缺口**，且在 P1（`test.md:69`）已明确划出本 change 范围（本 change G1 仅冻结 `null` 契约）。 | **不违反** `spec.md` / `design.md` §1。 |
| ③ | 「解释器：无注解全局写入不按运行期有效注重复核（p5/p6）」，称 `g:int <- 5`（或 `del g; g:int <- 6`）后 `g <- getNull()` 在 `-f` 放行并输出 `BUG` | **记录失实 / 未复现！** 本次在当前工作区实测三组最小复现（`g:int <- 5; g <- getNull()`、`g:int <- 5; del g; g:int <- 6; g <- getNull()`、`g:int <- 5; if true { g <- getNull() }`），**`-f` 全部准确抛出 `TYPE_ERROR: 期望 int，但得到 null`（输出 `REJECTED:5` / `REJECTED:6`）**，与 `-il` / `-vm` 完全一致。 | **若属实则直接违反 R06**；实际已正常工作，应核实 `p5/p6` 原探针并删除/更正 `test.md:246` 与 `Todo.md` 中的该条误报。 |

---

## 三、第四轮新发现问题（按严重程度排序）

### 中（Medium）

1. **P11 遗漏 / 解释器：方法体内的嵌套 lambda / 嵌套函数同名形参遮蔽类字段时，仍被 `ValidateDirectFieldWrite` 误杀**
   - **位置**：`Old8Lang.Interpreter/Visitors/InterpreterVisitor.Statements.cs:1049-1058`、`Old8Lang.Runtime/AST/Expression/AnyValues/AnyLangValue.cs:412-420`、`Old8Lang.Runtime/Interpreter/VariateManager.cs`（`ParameterShadowedFields` 仅记录外层方法形参，未考虑更内层作用域/lambda 形参遮蔽）
   - **复现**：
     ```old8
     class C {
         public x:int <- 5
         func run() -> string {
             f <- (x: object) -> {
                 x <- null
                 return x ?? "ok"
             }
             return f("hi")
         }
     }
     c <- C()
     PrintLine(c.run())
     PrintLine("field:" + c.x.ToStr())
     ```
     `-il` / `-vm` 均输出 `ok` / `field:5`；`-f` 在第 5 行 `x <- null` 抛出 `[TYPE_ERROR] 类型不匹配: 期望 int，但得到 null。字段 'C.x' 类型不匹配`。

---

### 低（Low / 文档记录与工作区卫生）

2. **`test.md:246` 与 `changes/Todo.md` 存在失实/矛盾记录**
   - 「解释器：无注解全局写入不按运行期有效注重复核」在当前工作区无法复现（`-f` 正常拒绝），需核实并清理，避免污染 `Todo.md` 及与已关闭的 R06 冲突。
   - VM 栈污染条目中「属 P9-3 守卫机制引入的既有 VM 缺陷」归因表述自相矛盾，应修正为「HEAD 既有缺陷，P9/P10 扩展守卫后暴露」。

3. **工作区根目录残留未跟踪临时文件 `-o`**
   - 根目录存在未跟踪的 493B 二进制文件 `-o`（CLI `-compile <in> -o <out>` 误把 `-o` 当作输出路径产生），提交前应清理。

---

## 四、第四轮复审总结论

**整体已接近可提交状态**。第三轮 3 项高危与 1 项中危核心问题均已修复并通过三模式、`build-dll` 独立进程及 33/33 xUnit 验证；剩余仅 **1 项中危边界缺陷**（解释器方法内嵌套 lambda/函数同名形参遮蔽字段被误杀）、**2 处文档/Todo 措辞清理**与删除根目录未跟踪文件 `-o`。建议修复上述小项后即可提交。

---

# 第五轮独立复审记录（2026-12-08，终审）

范围：核实第四轮 `#1–#3` 修复（P12 变更）、`VariateManager.FieldBindingScopeDepth` 遮蔽边界与相关回归，检查是否引入新缺陷。不修改任何产品代码。

## 一、第四轮 #1–#3 修复核实

| 第四轮编号 | 状态 | 复核说明 |
|---|---|---|
| #1（中，解释器方法内嵌套 lambda / `init` 形参遮蔽字段） | **已修复** | `VariateManager.MarkFieldBindingScope()` + `GetBindingScopeDepth(name) == FieldBindingScopeDepth` 精确区分字段绑定与内层形参/局部遮蔽；`r21_nested_lambda_shadow.old8` 三模式均输出 `ok / field:5 / init-field:5`；非遮蔽对照（方法内 lambda 直接写回字段 `x <- getNull()`）三模式均在 `try/catch` 内捕获并输出 `CAUGHT:5`。 |
| #2（低，`test.md` 与 `Todo.md` 失实/矛盾记录） | **已修复** | `changes/Todo.md` 已删除不复现的「解释器无注解全局写入放行」条目，`test.md:247,263` 已补充撤回说明；VM 注解守卫栈污染归因已更正为 HEAD 既有缺陷（P9/P10 扩展守卫后暴露）。 |
| #3（低，根目录未跟踪文件 `-o`） | **已清理** | `git status` 确认根目录 `-o` 已移除。 |

## 二、回归与新缺陷排查

- 定向复跑 `TodoDeterministicGapRegressionTests`：**34 通过 / 0 失败**（259ms），与 `test.md` §5 P12 记录一致。
- 检查 `FieldBindingScopeDepth` 在方法调用、`init`、嵌套 lambda（遮蔽与非遮蔽两路）及 `CloneInternal` 传播中的行为，未发现新引入缺陷。

## 三、最终结论

**无本任务必须修复的遗留问题，当前工作区已达到可提交状态。**

- R02–R13（12 项）修复、三模式与持久化 DLL / `.o8c` 往返、xUnit 与 `TestFiles/` 正式回归、以及 `Docs/`（`MODE_SUPPORT.md`、`API_REFERENCE.md`、`Old8Lang_Grammar.md`、`CHANGELOG.md`）均已闭环；
- R01 未复现保持开放、X01 偶发排除、V01 历史未复现维持原判，与本任务无关的既有缺口已按硬规则 6 归档至 `changes/Todo.md`。
