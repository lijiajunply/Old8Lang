# 第四十五批：IL `super` 缺失目标改为运行期可捕获错误（2026-12-13）

> 工作区说明：worktree 初始基点为 `44291e53`（早于批次 43/44）。开工前已
> `git merge --ff-only master` 对齐到 `a0c4495b`，否则批次 43 的解释器修复与
> `SuperMissingTargetCrossModeTests` 不存在，本文基线以 `a0c4495b` 为准。

## 1. 现象（修复前，基线 `a0c4495b`）

来源：Todo「批次 43 探针顺带发现」中的
「IL `super` 缺失目标为编译期 `INVALID_OPERATION_ERROR`」。

探针 `/tmp/b45super/`：

- `super_init_missing.old8`：`class A { }` + `class B extends A { func init() { super.init() } }`，
  实例化 B 包在 `try/catch (e)` 中打印 `e.ErrorCode` 与 `e.Message`。
- `super_method_missing.old8`：同上，子类方法里调 `super.nope()`。
- `super_regression.old8`：父类有 `init` 与 `hello()`，子类 `super.init()` / `super.hello()` 正常。

修复前三模式：

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `super.init()` 父类无 init | `caught=METHOD_NOT_FOUND_ERROR`（批 43 已修） | **编译期** `[INVALID_OPERATION_ERROR] 父类 'A' 中未找到方法 'init'`，`catch` 不执行 | `caught=METHOD_NOT_FOUND_ERROR` |
| `super.nope()` 父类无该方法 | `caught=METHOD_NOT_FOUND_ERROR` | **编译期** `[INVALID_OPERATION_ERROR] 父类 'A' 中未找到方法 'nope'` | `caught=METHOD_NOT_FOUND_ERROR` |
| 合法 `super.init()` + `super.hello()` | `7` / `5` | `7` / `5` | `7` / `5` |

结论：解释器（批次 43）与 VM 已在运行期抛出可被语言 `try/catch` 捕获的
`METHOD_NOT_FOUND_ERROR`，只有 IL 让编译期异常绕过语言错误处理。

## 2. 根因

`super.method(...)` 在 IL 里不走普通实例分派，而是由
`Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.GenerateSuperInstanceMethodCall`
在父类 CLR 类型上按「方法名 + 实参类型」反射查签名后发非虚 `call`（避免 `Child.init()` 中的
`super.init()` 递归）。目标签名不存在时该方法直接 `throw new InvalidOperationError(...)`，
发生在**代码生成阶段**，因此语言层 `try/catch` 看不到，程序以编译错误退出。

IL 无法为找不到的目标构造调用签名，但可以在调用点发射一个「运行期必抛」的桩：
仓库已有同类做法（`IlTypeErrors.ThrowInvalidOperation`、`PostfixUpdateRuntime.ThrowNonNumeric`
等运行期 helper），编译期只发 `ldstr/ldc.i4 + call` 并在栈上留一个不可达的 `object` 结果。

## 3. 修复

### 3.1 `Old8Lang.Runtime/InstanceMethods/Core/IlTypeErrors.cs`

新增运行期 helper：

```csharp
public static object? ThrowMethodNotFound(string className, string methodName, int line, int column)
    => throw new MethodNotFoundError(new SourcePosition(line, column), methodName, className);
```

`MethodNotFoundError` 本就是 Runtime 的 `RuntimeError` 子类（错误码 `METHOD_NOT_FOUND_ERROR`），
解释器 `SuperProxy`（批 43）与 VM `CallSuperMethod` 抛的是同一类型，消息格式天然一致：
`类 'A' 中未找到方法 'init'`。

### 3.2 `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`

`GenerateSuperInstanceMethodCall` 在目标签名为空时不再编译期抛错，而是：

1. `Ldstr` 父类语言类名（`ResolveLanguageClassName` 反查 `local.ClassVar`，
   避免消息里出现 CLR 名称；反查不到退回 `Type.Name`）；
2. `Ldstr` 方法名；
3. `Ldc_I4` 调用点的行、列（`instance.Position`，来自 AST 而非 CLR 堆栈）；
4. `Call IlTypeErrors.ThrowMethodNotFound`；
5. 返回 `typeof(object)` 作为表达式静态类型——helper 返回后不会继续执行，
   但保证后续不可达代码块的栈类型自洽（与 `ThrowInvalidOperation` 的用法一致）。

「当前类没有父类」的分支（`parentType` 为空或 `object`）保持原编译期诊断不变。

## 4. 探针前后对比（三模式，实测）

| 探针 | 模式 | 修复前 | 修复后 |
|---|---|---|---|
| 缺父类 init（`try/catch` 捕获） | `-f` | `caught=METHOD_NOT_FOUND_ERROR` | 不变 |
| 同上 | `-il` | 编译期 `INVALID_OPERATION_ERROR 父类 'A' 中未找到方法 'init'` | `caught=METHOD_NOT_FOUND_ERROR`，`msg=类 'A' 中未找到方法 'init'` |
| 同上 | `-vm` | `caught=METHOD_NOT_FOUND_ERROR` | 不变 |
| `super.nope()`（`try/catch` 捕获） | `-f` | `caught=METHOD_NOT_FOUND_ERROR` | 不变 |
| 同上 | `-il` | 编译期 `INVALID_OPERATION_ERROR 父类 'A' 中未找到方法 'nope'` | `caught=METHOD_NOT_FOUND_ERROR`，`msg=类 'A' 中未找到方法 'nope'` |
| 同上 | `-vm` | `caught=METHOD_NOT_FOUND_ERROR` | 不变 |
| 未捕获的 `super.nope()` | `-f` | exit 1，`METHOD_NOT_FOUND_ERROR`，位置 7:9 | 不变 |
| 同上 | `-il` | **编译期**退出 | exit 1，运行期 `[METHOD_NOT_FOUND_ERROR] 类 'A' 中未找到方法 'nope'`，位置 7:15（指向 `nope` 记号；行号与解释器/VM 一致） |
| 同上 | `-vm` | exit 1，`METHOD_NOT_FOUND_ERROR`，位置 7:9 | 不变 |
| 类型化/链式使用：`return super.nope() + 1`、`x:string <- super.nope()`、`super.nope().ToStr()` | `-f`/`-il`/`-vm` | `-il` 编译期报错 | 三模式均 `number/text/chained:METHOD_NOT_FOUND_ERROR`，IL 无无效程序 |
| 合法 `super.init()` + `super.hello()` | `-f`/`-il`/`-vm` | `7` / `5` | `7` / `5`（不回归） |
| 三层链式 `super.label()` + 继承字段 | `-f`/`-il`/`-vm` | `ABC` / `a` | `ABC` / `a`（不回归） |

## 5. 回归

更新 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/SuperMissingTargetCrossModeTests.cs`
（批次 43 建立，本批把 IL 从「编译期差异」并入三模式断言）：

- `LegalSuperCalls_WorkAcrossModes`：合法调用三模式 `a:x:b`（保留）。
- `MissingParentInit_ReportsMethodNotFoundInAllModes`：原「解释器 + VM」扩为三模式，
  断言 `METHOD_NOT_FOUND_ERROR` 与 `类 'A' 中未找到方法 'init'`。
- `MissingParentInit_ReportsMethodNotFoundAtCallSiteInIl`：替代原
  `MissingParentInit_IsCompileErrorInIl`；断言 IL 的错误码与调用点行号（第 6 行）。
- `MissingParentMethod_ReportsMethodNotFoundInAllModes`：`super.nope()` 三模式同码同消息。
- `MissingParentInit_IsCatchableWithErrorCodeInAllModes`：语言 `try/catch` 捕获后
  三模式都输出 `caught:METHOD_NOT_FOUND_ERROR`。
- 新增 `MissingParentMethod_Uncaught_StopsScriptAtRuntimeInAllModes`：未捕获时三模式均
  因运行期错误中止、后续 `PrintLine` 不执行（IL 不再提前挡掉脚本）。

### 实测

```bash
dotnet build Old8Lang.sln -c Release          # 0 错误

dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build \
  --filter "FullyQualifiedName~SuperMissingTargetCrossModeTests"
# Passed 6

dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build \
  --filter "FullyQualifiedName~Super|FullyQualifiedName~InheritanceRetainedTests|FullyQualifiedName~InheritedFieldRedeclaration|FullyQualifiedName~ErrorSurfaceCrossModeBatchTests"
# Passed 45
```

### 5.1 全项目与边界

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build
# Passed 2296, Skipped 2, Failed 0, Total 2298（1m16s）

dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build \
  --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
# Passed 74, Failed 0
```

未跑全量七项目门禁（按任务要求只跑定向）。

## 6. 遗留（本批未改，均为既有缺口）

1. **`super` 目标存在但实参不匹配**：`class A { func init(x:int) }` + `super.init()` 时，
   `-f`/`-vm` 为运行期 `ARGUMENT_ERROR`（消息措辞各不相同），IL 因找不到匹配签名仍报
   `METHOD_NOT_FOUND_ERROR`。本批把 IL 从编译期 `INVALID_OPERATION_ERROR` 改为运行期可捕获，
   错误码对齐属另一类重载/元数解析差异，未处理。
2. **无父类类里的 `super`**：IL 的基类是 `LangObject`，`super.nope()` 现在报运行期
   `类 'LangObject' 中未找到方法 'nope'`；`-f` 为 `INVALID_OPERATION_ERROR 当前类没有父类`、
   `-vm` 为 `TYPE_ERROR 类 Standalone 没有父类`。三模式错误码本就不一致，本批只把它从
   「编译期 `INVALID_OPERATION_ERROR`」改为「运行期 `METHOD_NOT_FOUND_ERROR`」（可捕获），
   未统一码值。
3. **`super.父类名(...)` 构造调用**：`-f` 支持 `super.Person(name)`（映射到父类 `init`）；
   `-vm` 与 `-il` 只查字面名为 `Person` 的方法，报 `METHOD_NOT_FOUND_ERROR`（IL 修复前是编译期
   同码错误）。属既有形状差异，未改。
4. 本批未修改 `Docs/` 与 `changes/Todo.md`。上述 1–3 若需登记，建议在
   `Docs/MODE_SUPPORT.md` 的「已知限制」里按「IL 运行期错误码与解释器/VM 的差异」归类；
   本条目标探针（缺 `init` / 缺方法）已无阶段差异，无需登记。
