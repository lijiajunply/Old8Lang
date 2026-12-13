# 第四十三批：解释器 super 调用缺失目标静默通过（2026-12-13）

## 1. 现象

批次 42 探针（`/tmp/b43/probe1.old8`）：

```old8
class A {
    func hello() -> string { return "a" }
}
class B extends A {
    init() {
        super.init()
    }
}
b <- B()
PrintLine("done")
```

- `-f` 修复前：打印 `done`、退出码 0 —— 父类 `A` 没有 `init`，`super.init()` 静默返回 `null`，构造照常完成。
- `-il` 修复前：编译期报 `[INVALID_OPERATION_ERROR] 父类 'A' 中未找到方法 'init'`（编译期检查，阶段差异）。
- `-vm` 修复前：运行期报 `[METHOD_NOT_FOUND_ERROR] 类 'A' 中未找到方法 'init'`。

带 `try/catch` 的探针（`probe2`）在 `-f` 下同样没有任何输出（错误根本没抛，catch 不触发），`-vm` 输出 `caught:METHOD_NOT_FOUND_ERROR`。

`super.noSuchMethod()`（`probe3`）在 `-f` 修复前报 `[ATTRIBUTE_ERROR] 类型 'A' 没有属性 'nope'`，与「调用形态的缺失方法 → `METHOD_NOT_FOUND_ERROR`」的既有契约（批次 21）不一致。

## 2. 根因

`Old8Lang.Runtime/Execution/Nodes/SuperProxy.cs` 的父链分派有两个「找不到就跳过」的分支：

1. `CallParentConstructor`：直接父类（方法表已合并祖类方法）既无 `init` 也无所属类同名方法时，`return new NullLangValue()`，静默通过。
2. `CallParentMethod`：父类链方法表里没有目标方法时抛 `AttributeError`（属性语义），而不是调用形态的 `MethodNotFoundError`。

父类元数据由 `TypeTemplate.BuildMethodTableAndFieldTable` 递归合并父类/接口/mixin 成员构建，因此「父类及其更上层都没有」这一条件由 `LookupMethod` 一次查表即可判定。

## 3. 修复

只改 `SuperProxy` 的两处分派，不动继承模型：

- `CallParentConstructor`：父类链找不到 `init` / 父类同名构造方法时改抛 `MethodNotFoundError(this, "init", parentMetadata.ClassName)`，即 `METHOD_NOT_FOUND_ERROR`，可被语言 `try/catch` 捕获；不再返回 `null`。
- `CallParentMethod`：`super.foo()` 在父类链找不到 `foo` 时改抛 `MethodNotFoundError`，与解释器普通缺失方法调用（`AnyLangValue.CallMethod`）和 VM 的错误码一致；非调用形态 `super.foo` 的成员访问仍由 `AccessParentMember` 报 `ATTRIBUTE_ERROR`。
- 不改父链查找的终止条件，也不引入回退到全局同名函数的兜底。

## 4. 探针前后对比

| 探针 | 模式 | 修复前 | 修复后 |
|---|---|---|---|
| probe1 缺父类 init | `-f` | `done`（静默通过） | `METHOD_NOT_FOUND_ERROR 类 'A' 中未找到方法 'init'`，exit 1 |
| probe1 | `-il` | 编译期 `INVALID_OPERATION_ERROR 父类 'A' 中未找到方法 'init'` | 不变（编译期阶段差异） |
| probe1 | `-vm` | `METHOD_NOT_FOUND_ERROR 类 'A' 中未找到方法 'init'` | 不变 |
| probe2 catch 缺父类 init | `-f` | 无输出（错误未抛） | `caught:METHOD_NOT_FOUND_ERROR` |
| probe2 | `-vm` | `caught:METHOD_NOT_FOUND_ERROR` | 不变 |
| probe3 `super.nope()` | `-f` | `ATTRIBUTE_ERROR 类型 'A' 没有属性 'nope'` | `METHOD_NOT_FOUND_ERROR 类 'A' 中未找到方法 'nope'` |
| probe3 | `-vm` | `METHOD_NOT_FOUND_ERROR 类 'A' 中未找到方法 'nope'` | 不变 |
| probe4 合法 `super.init(n)` + `super.hello()` | `-f`/`-il`/`-vm` | `a:x:b` | `a:x:b`（不回归） |

## 5. 回归

新增 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/SuperMissingTargetCrossModeTests.cs`（5 例）：

- `LegalSuperCalls_WorkAcrossModes`：合法 `super.init()` / `super.hello()`，三模式输出 `a:x:b`。
- `MissingParentInit_ReportsMethodNotFoundInInterpreterAndVm`：解释器 / VM 同报 `METHOD_NOT_FOUND_ERROR`，消息 `类 'A' 中未找到方法 'init'`。
- `MissingParentInit_IsCompileErrorInIl`：IL 编译期报父类 `A` 未找到 `init`（阶段差异单独断言）。
- `MissingParentMethod_ReportsMethodNotFoundInInterpreterAndVm`：`super.nope()` 解释器 / VM 同报 `METHOD_NOT_FOUND_ERROR`。
- `MissingParentInit_IsCatchableWithErrorCodeInInterpreterAndVm`：语言 `try/catch` 捕获后输出 `caught:METHOD_NOT_FOUND_ERROR`（解释器 / VM）。

更新 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/SuperExpressionTests.cs`：

- `Super_CallParentConstructorByClassName_WorksCorrectly`：保留合法 `super.Person(name)` 用例，移除「父类无 init 时 `super.init()` 静默成功」的旧断言。
- 新增 `Super_CallParentConstructorWhenParentChainHasNoInit_ThrowsMethodNotFoundError`、`Super_MissingParentInit_IsCatchableWithErrorCode`（解释器可捕获）。
- `Super_AccessNonExistentParentMember_ThrowsAttributeError` 改为 `Super_CallNonExistentParentMethod_ThrowsMethodNotFoundError`（调用形态错误码变更）。

### 实测

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-restore
# Passed 2269, Skipped 2, Failed 0（共 2271；2 例为 Performance 分档）

dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --no-restore
# Passed 996, Failed 0

# 定向
dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~SuperExpressionTests|FullyQualifiedName~SuperMissingTargetCrossModeTests"
# Passed 22, Failed 0
```

首次全量 Backends 运行时恰逢工作区另一并行任务（batch43-vmfield）正在改 `BytecodeCompiler`/`GenericClassSpecializer`，
有 4 例 mixin/裸名用例按中间态失败；待其改动稳定后复跑全量 0 失败（单独复跑该 4 例所在类 16/16 通过），
与本条 `SuperProxy` 改动无关。

## 6. 遗留

- IL 对 `super` 缺目标仍是编译期 `INVALID_OPERATION_ERROR`（消息与运行期一致但错误码不同），属已知阶段差异，未在本批调整。
- 解释器 `super.init()` 在「直接父类无 init、更上层祖类有 init」时会调用祖类 init；VM 是否同样沿父链查找未在本批验证（超出本条范围，未改继承模型）。
