# Batch 10：解释器全局函数宿主异常包装 + `TypeValue.IsAssignableFrom` 非类型实参统一报错

对应 `changes/Todo.md` 两条未完成项：

- 「解释器：全局函数抛出的宿主异常不被 try/catch 捕获」
- 「`TypeValue.IsAssignableFrom` 非类型实参三模式不一致」

探针全部在 `/tmp/batch10interp/`（单用例）与 `/tmp/batch10interp2/`（合并用例）下，用
`apps/Old8Lang.App -f|-il|-vm <file.old8>` 逐模式跑；`-il`/`-vm` 的编译统计尾巴已从摘录里略去。

---

## 1. 解释器：全局函数宿主异常逃逸

### 1.1 修复前（pre-fix）

`hostargs.old8`（6 个并发全局函数各包一层 try/catch，catch 里 `n <- n + 1` 并打印 `e.ToStr()`）：

| 模式 | 输出 |
|------|------|
| `-f` | 只打印 `Mutex ID 42 不存在`，`exit=1`；**第一个用例就终止进程**，后面 5 个用例根本没执行（A~F 计数一个都没有） |
| `-il` | `A caught msg=Mutex ID 42 不存在` … `F caught msg=计数不能为负数 (Parameter 'initialCount')`，`A count=1` … `F count=6`，`exit=0` |
| `-vm` | A~C/E/F 都进了 catch，但 `e.ToStr()` 是宿主异常 `ex.ToString()`（`System.ArgumentException: Mutex ID 42 不存在` + 完整 .NET 栈）；`SemaphoreCreate` 那条路径是 `[INVALID_OPERATION_ERROR] 调用全局函数 SemaphoreCreate 时发生错误: 信号量参数无效`；`exit=0` |

`nocatch.old8`（`r <- MutexTryLock(42, 10)` 不在 try/catch 里）：

| 模式 | 输出 |
|------|------|
| `-f` | `Mutex ID 42 不存在`，`exit=1`（裸宿主消息，无错误码、无位置、无语言调用栈） |
| `-il` | `[RUNTIME_ERROR] Mutex ID 42 不存在`，`exit=1` |
| `-vm` | `虚拟机执行错误: Mutex ID 42 不存在`，`exit=1` |

`Sleep(1.5)`：`-f` 为 `Unable to cast object of type 'Old8Lang.AST.Expression.Value.DoubleLangValue' to type 'Old8Lang.AST.Expression.Value.IntLangValue'.`，`exit=1`；`-il`/`-vm` 均 `sleep returned normally` + `SLEEP count=0`，`exit=0`。

`AtomicIntCreate("x")`：`-f` 为同款 `InvalidCastException` 文本，`exit=1`；`-il` 编译期 `[IL001] 无效的IL代码`，`exit=1`；`-vm` 进 catch（宿主 `FormatException` 对象直接可见），`exit=0`。

### 1.2 修复后（post-fix）

`hostargs.old8`：

| 模式 | 输出 |
|------|------|
| `-f` | `A caught msg=调用全局函数 MutexTryLock 时发生错误: Mutex ID 42 不存在` … `F caught msg=调用全局函数 CountDownLatchCreate 时发生错误: 计数不能为负数 (Parameter 'initialCount')`，`A count=1` … `F count=6`，`exit=0` |
| `-il` | 不变（A~F 全部捕获，`count=1..6`，`exit=0`） |
| `-vm` | 不变（既有 VM 表现，见「遗留」） |

`nocatch.old8`：

| 模式 | 输出 |
|------|------|
| `-f` | `[INVALID_OPERATION_ERROR] 调用全局函数 MutexTryLock 时发生错误: Mutex ID 42 不存在`（含时间/请求ID/位置/源码上下文/建议），`exit=1` |
| `-il` | 不变：`[RUNTIME_ERROR] Mutex ID 42 不存在`，`exit=1` |
| `-vm` | 不变：`虚拟机执行错误: Mutex ID 42 不存在`，`exit=1` |

`Sleep(1.5)`：三模式统一 `SLEEP returned normally` + `SLEEP count=0`，`exit=0`。

`AtomicIntCreate("x")`：`-f` 进 catch，`ATOMIC caught msg=调用全局函数 AtomicIntCreate 时发生错误: Unable to cast object of type 'Old8Lang.AST.Expression.Value.StringLangValue' to type 'Old8Lang.AST.Expression.Value.IntLangValue'.`，`count=1`，`exit=0`；`-il` 仍是 `[IL001]`（另案，见「遗留」）；`-vm` 不变。

### 1.3 选定的错误契约与理由

- **错误类型/码**：`InvalidOperationError` → `INVALID_OPERATION_ERROR`。理由：VM 在同一边界（`CallNativeFunction` 的全局函数分支）已经用
  `new InvalidOperationError(..., $"调用全局函数 {funcName} 时发生错误: {ex.Message}")` 包装宿主异常，探针 `SemaphoreCreate` 就是这条路径；解释器的实例方法路径
  （`Instance.TryExecuteInstanceMethod`）也是「非 `Old8Exception` 一律包成 `InvalidOperationError(... 时发生错误: {ex.Message})`」。沿用同一措辞可以让「同一类错误」在解释器与 VM 上完全同字符串。
- **消息格式**：`调用全局函数 {调用点函数名} 时发生错误: {ex.Message}`。用调用点名字（`Id.IdName`）而不是 `Names[0]`，别名调用才不会串名。
- **不改写 `ex.Message`**：IL 侧 catch 拿到的就是 `ex.Message`（`ExceptionWrapper.ToString()`），保留原文才能和 IL 对齐；`ArgumentException` 的
  `(Parameter 'participantCount')` 尾巴因此和 IL 一模一样。
- **`Old8Exception` 原样透传**：全局函数自己抛的语言错误（如 `Range` 的 step=0）不能被二次包装，`LanguageErrorFromGlobalFunction_IsNotDoubleWrapped` 用例守住这条。
- **`Sleep(1.5)` 不包装而是取整**：探针显示 IL（`conv.i4`）与 VM（`Convert.ToInt32`）都能接受小数并正常返回，只有解释器抛宿主 `InvalidCastException`。
  若按「包装」处理，错误消息里会把 `DoubleLangValue`/`IntLangValue` 这类宿主类型名泄给使用者，而另外两个模式根本没有这条错误。
  因此改为与 `Range` 既有口径一致（`IntLangValue`/`DoubleLangValue` 都接受，`(int)` 截断，其他类型抛语言级 `InvalidOperationError`），三模式同为成功。
- **无非 try/catch 时的行为变化**：进程仍然失败（`exit=1`），只是从「未处理宿主异常」变成结构化语言错误（`[INVALID_OPERATION_ERROR]` + 位置/上下文）。

### 1.4 改动文件

- `Old8Lang.Runtime/AST/Expression/Value/Special/Instance.GlobalFunctions.cs`：`TryExecuteGlobalFunction` 在 `globalFunc.Execute(...)` 外包一层
  try/catch（`Old8Exception` 透传，其余包装为 `InvalidOperationError`）。这是解释器唯一的全局函数 `Execute` 调用点。
- `Old8Lang.Runtime/GlobalFunctions/Implementations/Concurrency/ConcurrencyUtils.cs`：`SleepFunction.ExecuteInternal` 接受 `DoubleLangValue`（按 int 取整），非数值给出语言错误。
- 回归用例：`tests/Old8Lang.Tests.Backends/Interpreter/Exceptions/GlobalFunctionHostExceptionWrappingTests.cs`

### 1.5 回归用例（6+6+2 = 14 例）

- `HostExceptionFromGlobalFunction_IsWrappedAsLanguageError`（Theory，6 个并发 API）：错误码 `INVALID_OPERATION_ERROR`、前缀 `调用全局函数 {name} 时发生错误: `、含宿主消息片段、不出现 `Old8Lang.AST.Expression.Value`。
- `HostExceptionFromGlobalFunction_IsCatchableByLanguageTryCatch`（Theory，同 6 个 API）：catch 计数为 1，捕获到的消息是结构化文本。
- `LanguageErrorFromGlobalFunction_IsNotDoubleWrapped`：`Range(1, 10, 0)` 消息保持 `Range 的 step 不能为 0`。
- `Sleep_AcceptsFractionalMilliseconds`：`Sleep(1.5)` 不抛异常。

---

## 2. `TypeValue.IsAssignableFrom` 非类型实参

### 2.1 修复前（pre-fix）

`typevalue.old8`（`TypeOf(42).IsAssignableFrom(42)` 包在 try/catch 内，catch 计数并打印 `e.ToStr()`）：

| 模式 | 输出 |
|------|------|
| `-f` | `caught msg=IsAssignableFrom 参数必须是 TypeLangValue`，`T count=1`，`exit=0` |
| `-il` | `[编译错误] IL验证错误 [IL001]: 无效的IL代码: Common Language Runtime detected an invalid program.`（委托创建期），`exit=1` |
| `-vm` | `assignable=false`，`T count=0`，`exit=0`（静默返回 false） |

### 2.2 修复后（post-fix）

| 模式 | 输出 |
|------|------|
| `-f` | 不变：`caught msg=IsAssignableFrom 参数必须是 TypeLangValue`，`T count=1`，`exit=0` |
| `-il` | `caught msg=[INVALID_OPERATION_ERROR] IsAssignableFrom 参数必须是 TypeLangValue`（Old8Exception 的格式化文本），`T count=1`，`exit=0` |
| `-vm` | `caught msg=Old8Lang.Error.InvalidOperationError: [INVALID_OPERATION_ERROR] IsAssignableFrom 参数必须是 TypeLangValue`，`T count=1`，`exit=0` |

三模式的错误码统一为 `INVALID_OPERATION_ERROR`，消息正文统一为 `IsAssignableFrom 参数必须是 TypeLangValue`（与解释器原文逐字一致）。
catch 里 `e.ToStr()` 的**外观**仍有差异（解释器绑 `ErrorLangValue` 只给 `FriendlyMessage`；IL 绑 `ExceptionWrapper`，拿到 `Old8Exception.Message` 整块格式化文本；
VM 绑宿主异常对象，拿到 `ex.ToString()`），这是 catch 绑定表示的既有差异，不属于本次错误码契约。

### 2.3 IL 为什么会生成无效 IL

`TypeIsAssignableFromMethod.GenerateIlInternal` 原先直接
`instance → parameters[0] → CurrentManager → call IsAssignableFromHelper(TypeLangValue, TypeLangValue, VariateManager)`。
`TypeOf(...)` 的 IL 静态返回类型确实是 `TypeLangValue`，但实参 `42` 在栈上是 `int`（`IsAssignableFrom(42)`），
`call` 的形参签名要求 `TypeLangValue`，栈类型对不上 → CLR 委托创建期判定无效程序集（`[IL001]`）。
即便实参静态类型是 `object`，也缺 `castclass`，同样是无效 IL。`InstanceMethodTypeResolver` / `IlValueBridge` 本身没有问题
（接收者静态类型是 `TypeLangValue`，解析出的就是本方法；`IlValueBridge.Wrap` 只处理集合/基础值，不参与这里）。

修法：两个操作数都按 `object` 形参加载（值类型先 `box`），运行期 helper 内再校验：

- 接收者不是 `TypeLangValue` → `INVALID_OPERATION_ERROR`：`IsAssignableFrom 方法只能在 TypeLangValue 类型上调用，但实际类型是 {语言类型名}`；
- 实参不是 `TypeLangValue` → `INVALID_OPERATION_ERROR`：`IsAssignableFrom 参数必须是 TypeLangValue`（与解释器同字）。

`TypeLangValue.RequireTypeArgument` 是三者共用的校验入口（解释器分支也改用它，措辞只留一处）。

### 2.4 改动文件

- `Old8Lang.Runtime/AST/Expression/Value/Special/TypeLangValue.cs`：新增 `RequireTypeArgument(object?, string methodName, SourcePosition)`。
- `Old8Lang.Runtime/InstanceMethods/Implementations/TypeValue/TypeJudgmentMethods.cs`：`TypeIsAssignableFromMethod` 的解释器/IL/VM 三条路径改用同一校验；
  IL 发射改成 `object` 形参 + 运行期判定；VM 由「静默 false」改为抛 `INVALID_OPERATION_ERROR`。
- 回归用例：`tests/Old8Lang.Tests.Backends/Compiler/TypeValueAssignableFromCrossModeTests.cs`

### 2.5 回归用例（5 例）

- `NonTypeArgument_InterpreterRaisesInvalidOperation`
- `NonTypeArgument_IlRaisesInvalidOperationAtRuntime`（原先这里是 `[IL001]` 编译失败）
- `NonTypeArgument_VmRaisesInvalidOperation`（原先静默 `false`）
- `NonTypeArgument_IsCatchableInAllThreeModes`（三模式都能进 catch 继续跑）
- `TypeArgument_StillReturnsBoolValueInAllThreeModes`（正向路径不被误伤）

---

## 3. 测试执行

| 范围 | 命令 | 结果 |
|------|------|------|
| 两个新用例类 | `dotnet test tests/Old8Lang.Tests.Backends --filter "FullyQualifiedName~GlobalFunctionHostExceptionWrappingTests|FullyQualifiedName~TypeValueAssignableFromCrossModeTests"` | 19/19 通过 |
| 整个 Backends 项目 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release` | `Failed: 0, Passed: 1667, Skipped: 2, Total: 1669`（43 s；2 个 Skip 是既有的 `DeepRecursion_/InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted`） |

`dotnet build Old8Lang.sln -c Release`：0 错误。

---

## 4. 遗留与后续建议（本次未改）

1. **`AtomicIntCreate("x")` 的跨模式契约仍不齐**：解释器现在报可捕获的 `INVALID_OPERATION_ERROR`，但消息正文是 CLR 的 cast 文本
   （`Unable to cast object of type '...StringLangValue' to type '...IntLangValue'`），IL 仍是编译期 `[IL001]`（全局函数实参按 `int` 形参直接
   `unbox.any` 发射，与 §2.3 同源），VM 把宿主 `FormatException` 原样丢给 catch。建议单开一条：全局函数实参的 IL 发射统一走
   `ConcurrencyIlHelpers.EmitLoadIntArgument` 式的运行期转换 + 语言级 `TypeError`，并把解释器的 `(IntLangValue)x` 强转换成语义化校验。
2. **VM 全局函数边界的宿主异常包装不统一**：`CallDispatch.cs` 的 `TryGetFunction(...).ExecuteInVM(...)` 快速路径不包，`CallNativeFunction` 包，
   于是同一族 API 有的 catch 到 `[INVALID_OPERATION_ERROR]`、有的 catch 到带 .NET 栈的裸异常对象。建议把包装下沉到 `BaseGlobalFunction.ExecuteInVM`。
3. **catch 变量的表示三模式不一致**：`e.ToStr()` 在解释器是 `FriendlyMessage`、IL 是 `ExceptionWrapper.Message`（即整块格式化文本）、VM 是 `ex.ToString()`；
   `e.Type` 在 IL/VM 对「宿主异常包装」不可用（`Member 'Old8Lang.Compiler.Helpers.ExceptionWrapper.Type' not found` /
   `[ATTRIBUTE_ERROR] 类型 'ArgumentException' 没有属性 'Type'`），探针因此只用 `e.ToStr()`。
4. **`IsAssignableFrom` 对两个类型值的结果仍跨模式不一致**：`TypeOf(42).IsAssignableFrom(TypeOf(42))` 解释器/IL 为 `false`、VM 为 `true`
   （内建类型没有用户类元数据，`GetMetadata` 返回 null）。不在本次范围内，正向用例只断言返回 `Bool`。
5. **文档建议（未改 Docs/ 与 changes/Todo.md，按要求只记在这里）**：
   - `changes/Todo.md` 两条可关闭；第 1 条建议改写成「解释器已包装；VM 快速路径与 AtomicIntCreate 的 IL 发射仍未统一」，或拆成新条目承接上述 1、2 点。
   - `Docs/MODE_SUPPORT.md` 若要记错误码契约，可补一行：全局函数宿主参数校验失败 → 三模式均为可捕获的语言错误，解释器/VM 路径为
     `INVALID_OPERATION_ERROR`（消息 `调用全局函数 X 时发生错误: …`），IL 为 `RUNTIME_ERROR`/`ExceptionWrapper`。
   - `Docs/CHANGELOG.md`（若本批要登记）：语法无变化；API 行为变化两条——「解释器全局函数的宿主异常改为可捕获的语言错误」与
     「`Type.IsAssignableFrom` 非类型实参在三种模式下都报 `INVALID_OPERATION_ERROR`」；`Sleep` 接受小数毫秒属行为放宽，可一并记在 API 组。
