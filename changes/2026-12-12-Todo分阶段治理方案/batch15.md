# 批次 15：模块非法实参、宿主异常、IL 递归闭包与解构原子性（代理并行）

本批按主题拆给四个并行代理（独立 worktree，基于批次 14 提交 `9b6c3247`），
主仓同时处理同名函数遮蔽内置函数的 VM 差异；结果回主仓逐项复检后合并。

| 代理 | 范围 | 对应 Todo |
|------|------|-----------|
| A | `ToObj` 非字符串实参、`LockedVariable` 实例方法 IL/VM 分派 | 全局函数非法实参差异 |
| B | 模块桥接层宿主异常改语言错误（OS/Time/Csv/TemplateEngine/ML） | OS.Process、Time 额外实参、Csv 空内容、TemplateEngine 空模板、ML 缺参 |
| C | IL 递归嵌套具名函数捕获外层局部变量 | Todo 898 |
| D | 短解构失败原子性与 const 守卫 | Todo 146 |

## 0. 主仓直接修复

### 0.1 用户函数优先于同名内置（VM）

探针（`/tmp/b15/shadow_fn.old8`、`shadow_val.old8`）：

```text
func PrintLine(x: string) -> void { }
PrintLine("hidden")
```

修复前 `-vm` 输出 `hidden`（`-f`/`-il` 无输出）。另一探针：

```text
func GetCurrentThreadId() -> int { return 99 }
func ToInt(x: string) -> int { return 77 }
```

修复前 `-vm` 得到真实线程号 `1`，`ToInt` 报 `METHOD_NOT_FOUND_ERROR`；`-f`/`-il` 为 `99`/`77`。

根因：VM 两处调用发射在 `GetFunctionIndex(name) >= 0` 时仍先判断硬编码原生函数表
（`IsNativeFunction`），同名用户函数被跳过。修复：`BytecodeVisitor.Values.cs` 与
`BytecodeVisitor.Expressions.FunctionCall.cs` 改为仅在不存在同名用户函数时走原生调用。
修复后三模式：`PrintLine` 遮蔽无输出，`tid=99`，`toint=77`。

回归：`CrossModeValueSemanticsTests.UserFunctionShadowsNativeFunction_AcrossAllThreeModes`。
变量形式（`PrintLine <- ...`）三模式仍一致忽略局部变量、调用内置，保持原语义。

## 1. Agent A：全局函数非法实参与 LockedVariable

代理 worktree 基于旧 HEAD `7a31a185`，补丁中 ConcurrencyUtils/GetTypeFunction/UtilityFunctions 三处
在主线早已修过（char/Len/Sleep/GetEnv/GetType），只 `--include` 合入仍有效的 4 个文件。

修复：
- `ToObjFunction.cs`：IL 代码生成与 VM 共用 `ConvertRuntime(object?)`，非字符串实参抛 `TYPE_ERROR`
  （解释器消息 `期望 String，但得到 Int`），删除 VM 里静默返回 null 的转换分支。
- `DotOperatorILHelper.cs`：`LockedVariable` 已知原子成员（`Set/Get/Add/Update/Increment/Decrement`）
  仍在编译期拒绝；其余成员先 `GetIlValue()` 解包再 `InvokeDynamicObjectMethod`，与解释器/VM 对齐。
  同文件补 `ExceptionWrapper` 的 `ErrorCode/Message/FriendlyMessage/Type/Suggestion` 属性桥接。
- `VirtualMachine.Helpers.CallDispatch.cs`：`InvokeLockedVariableMember` 未命中已知成员时转发到
  `InvokeTypeMethod(inner, …)`。
- `ReflectionHelper.cs`：IL 侧 `GetType` 非法类型名由宿主异常改为语言 `InvalidOperationError`。

探针（回主仓实测，三模式一致）：`char(65)` → `A`；`Len(1)` → `INVALID_OPERATION_ERROR`；
锁定变量未知成员 `lock.x()` → `abc`；`ToObj(1)` → `TYPE_ERROR`；`GetType("NoSuch")` →
`INVALID_OPERATION_ERROR`。与 B 的 11 例、C 的 3 例、CrossMode 14 例合并 28/28 通过；
另有 `GlobalFunctionArgumentContractCrossModeTests` 7 例全绿。

## 2. Agent B：模块边界宿主异常

代理 worktree 基于旧 HEAD `7a31a185`，补丁 123 行涉及 Runtime 四个文件 + 新增两文件；
回主仓 `9b6c3247` 后 `git apply --check` 通过并干净合入。

根因：模块/静态类桥接通过 `MethodInvokerCache` 的编译委托直接调 CLR 方法，宿主异常不经
`TargetInvocationException` 包装，绕过了 `FuncLangValue.Run` 的语言错误翻译；IL/VM 把原始 CLR
异常塞进 catch 变量（VM 为 `NativeAny(ArgumentNullException)`，IL 为无 `ErrorCode` 的 `ExceptionWrapper`）。

修复：
- 新增 `Old8Lang.Runtime/Runtime/HostExceptionBridge.cs`：`ArgumentException`/`FormatException`/
  `InvalidCastException` → `ARGUMENT_ERROR`，其余 → `RUNTIME_ERROR`；剥离 `TargetInvocationException`、
  保留 inner，`Old8Exception`/`LangThrownException` 原样透传。
- `FuncLangValue.Execution.cs` 原生方法调用统一捕获并翻译（解释器、IL `InvokeTarget`、VM 模块分派共用此点）；
  `NativeStaticAny.Split.cs` 与 `StandardLibraryILHelper.cs` 同样包裹。
- `ExceptionWrapper` 补 `Message`/`ErrorCode`，IL catch 变量首次支持 `e.ErrorCode`。

探针（`/tmp/b15/mod_host.old8`，回主仓实测）：`OS.Process("")`、`Time.GetLocalTime(1)`、
`Csv.ConvertCsvToJson("")`、`MachineLearning.SplitData(1)` 三模式全部 `ARGUMENT_ERROR`；
修复前 `-f` 直接泄漏宿主异常，IL 报 `ErrorCode` 缺失，VM 报 `AttributeError: 类型 'ArgumentNullException'`。
`Csv.ConvertCsvToJsonFile(空文件)`、`TemplateEngine.RenderHtml("")` 三模式均为 `RUNTIME_ERROR`。
成功路径三模式复核无回归。

回归：`NativeModuleHostExceptionTests`（11 例，三模式断言错误码）；与 C 的 3 例、CrossMode 14 例合并运行 28/28 通过。

## 3. Agent C：IL 递归嵌套闭包

代理 worktree 基于旧 HEAD `7a31a185`（interpreter 尚无批次 14 的具名闭包捕获），
其 `-f` 探针失败属基线差异；改动仅涉及 IL，回主仓 `9b6c3247` 后用 `git apply` 干净合入。

修复：`TryEmitNamedFunctionClosure` 不再因自引用提前放弃，自由名分析排除函数自身；
需要外层捕获时先建共享捕获单元与委托槽位（`RegisterRecursiveSelfSlot`）再收集捕获，
闭包完成后回填委托。无捕获递归仍走原 `DynamicMethod` 路径。

探针（`/tmp/b15/nested_rec.old8`）：修复前 `-il` 编译期报「变量 'offset' 未声明」；
修复后 `-f`/`-il`/`-vm` 均 `120`。变体：外层计数器写回 `15`→`21`，无捕获递归 `fib(10)=55`。

回归：`NestedRecursiveClosureCaptureTests`（3 例，IL 与 VM 断言）。

## 4. Agent D：短解构原子性

代理 worktree 基于旧 HEAD `7a31a185`；Compiler/Bytecode 两个大文件在主线有分歧（主线已把写回助手
改名为 `EmitBindingWriteBack`，数组路径已走带长度校验的 `RestDestructuringRuntime.Stage`），
因此只 `--include` 合入 4 个干净文件，Compiler 的数组 hunk 判为冗余丢弃，VM 两个路径手工移植。

修复：
- `RestDestructuringRuntime.cs` 新增 `StageArrayFixed/StageTupleFixed/TryGetTupleItems/TakeFixed`：
  先校验长度与类型，一次性取齐定长元素后再由调用方写回，失败时三个模式都不改任何目标。
- 解释器 `InterpreterVisitor.Statements.cs`：数组/元组定长解构改为「先暂存、后统一 `Set`」。
- IL `CompilerVisitor.Statements.cs`：新增 `EmitStagedTuplePattern`、`CountTupleArity`，
  元组解构先调 `StageTupleFixed` 暂存到临时槽，再逐个写回；补只读目标守卫与全局字段写回分支。
- VM `BytecodeVisitor.Statements.Basic.cs`：数组路径改调 `__array_destructure_fixed` 暂存到局部槽；
  元组路径改走新 `EmitStagedTuplePattern`（支持嵌套元组）。`VirtualMachine.Helpers.FunctionCall.cs`
  新增两个 native，元组多段扁平化沿用 `Runtime.VmTupleShape.TryGetElements`。

探针（回主仓实测）：`[a,b] <- [1]` 三模式均为 `a=1|b=0`（短解构不写）、未捕获时
`INVALID_OPERATION_ERROR` 三模式一致；`x:const` 目标失败后仍为 `1|0`；恰好等长 `5|6`。
遗留：`[a,b] <- …` 作为行首仍被解析成上一行的索引访问（既有解析器怪癖，包 `if true { }` 绕过）；
IL 后续函数里的 `const a` 会污染先前同名局部（d10/d11 复现，已记 Todo）。

回归：`FixedDestructuringAtomicityTests` 7 例全绿；Conformance 移除 SYN-COL-005-E1 的 IL `ModeOverrides`
（IL 现在是执行期错误而不再编译期拒绝）。

## 5. 合并与验证

四份补丁回主线 `9b6c3247` 后统一构建（0 警告 0 错误），按四级顺序复验：

```text
Backends    1880 passed / 2 skipped / 0 failed（较第十四批 +29：B 11、C 3、A 7、D 7，另 1 例并入）
Conformance 995 passed / 0 failed
strict      991 passed / 4 failed（TASK002-N1、TASK004-N1、THREAD001-N1、VECTOR-STATIC-N1，
            均为 known-defects.json 已登记项；UNEXPECTED_PASS = 0）
catalog     uncoveredScenarios = 0
PR gate     947 / 995 / 97 / 1880 / 109 / 556 / 148 passed，failed 0，退出码 0
```

文档同步：`Docs/CHANGELOG.md` 增批次 15 的语法/API 两条；`Docs/MODE_SUPPORT.md` 增三模式行为
小节（遮蔽优先级、模块宿主异常、IL 递归闭包）并更新闭包表注；`changes/Todo.md` 关闭 5 个模块项
与短解构原子性，另记 6 条与本批无关的遗留缺陷。
