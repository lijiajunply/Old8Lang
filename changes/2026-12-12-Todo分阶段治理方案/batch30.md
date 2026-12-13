# 第三十批：类方法体内裸实例方法调用（隐式 this）三模式收口（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1598 | IL：类方法体内裸实例方法调用报 `NAME_ERROR` | IL 在 `VisitInstance` 方法解析全部落空时新增隐式 this 兜底：`LocalManager.TryResolveBuildingMethod` 命中本类/父类（含已完成基类）方法后，复用 `DotOperatorILHelper.GenerateInstanceMethodCall` 发射 `this.method()` 实例调用；返回类型同步交给 `TypeInferenceVisitor`，void 方法在调用点补压 `VoidLangValue` 单例（与显式 `this.` 调用一致），避免语句丢弃 `pop` 空栈生成无效 IL。解释器前置隐式 this 分派，并用「匿名 lambda 或捕获外层环境的闭包」识别局部绑定：局部 lambda 仍遮蔽同名方法，同名**顶层具名函数**不再抢先于实例方法；命中方法直接在调用方作用域执行，不能走嵌套 `ExecuteMethod`（否则返回后同步字段时被调用方旧局部值覆盖）。VM 的 `IsInstanceMethodInClassChain` 把类声明的 mixin（含 mixin 的父 mixin）方法也算进实例方法面，裸调用 mixin 方法不再 `NAME_ERROR`。 |

解析优先级在三模式统一为：**局部绑定 → 本类/父类（含 mixin）实例方法 → 同名顶层函数**。

## 2. 证据

**探针（`/tmp/b30/`）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `s1.old8` | 方法体内裸调用 `value() + 1` | 2 | 2 | 2 |
| `s2.old8` | 同名顶层 `func value()` 与实例方法冲突 | 2 | 2 | 2 |
| `s3.old8` | 显式 `this.value() + 1` | 2 | 2 | 2 |
| `s4.old8` | 裸 `return value()`（返回类型推断路径） | 1 | 1 | 1 |
| `s5.old8` | 方法体内局部 lambda `value <- () -> 50` 遮蔽方法 | 51 | 51 | 51 |

修复前：`s1` IL 报 `NAME_ERROR 名称 'value' 未定义`；`s2` 解释器输出 101（顶层函数抢先）。

**门禁回归探针（`/tmp/b30m/`）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `m1.old8` | mixin 方法被裸调用并改 mixin 字段 | `2/2/2` | `2/2/2` | `2/2/2` |
| `m2.old8` | 裸调用改本类字段（`after`/`final`） | `2/2` | `2/2` | `2/2` |
| `m3.old8` | 显式 `this.inc()` 改本类字段 | `1/1`（遗留） | `2/2` | `2/2` |

修复前的门禁失败：`MixinRetainedTests.Mixin_PropertyAccess_AccessMixinProperties` 期望 `Doc v2 (age: 0)` 得 `Doc v1 (age: 0)`；`m1`/`m2` IL 报 `Common Language Runtime detected an invalid program`，`m1` VM 报 `NAME_ERROR`。修复后除 `m3` 解释器遗留（见 §4）外三模式逐列一致。

**回归**

- `tests/Old8Lang.Tests.Backends/Compiler/Classes/ImplicitThisMethodCallCrossModeTests.cs` 6 例：裸调用、裸返回、局部 lambda 遮蔽、同名顶层函数冲突、裸调用改本类字段、裸调用 mixin 方法改字段。
- `InheritedFieldRedeclarationCrossModeTests.BareCallInClassMethod_DispatchesLikeExplicitThis_AllModes` 纳入 IL（原解释器/VM 两模式），多级继承下裸调用按实际类型分派也覆盖 IL。
- 定向：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~ImplicitThisMethodCallCrossModeTests|FullyQualifiedName~MixinRetainedTests|FullyQualifiedName~InheritedFieldRedeclarationCrossModeTests"`：16/16 通过。

## 3. 提交

- 本批修复与回归测试随本文件同次提交；文档（Todo/CHANGELOG/MODE_SUPPORT/本文件/test.md）随后单独提交。
- 本批无外部 Agent 交付物；全部改动在本机 master 工作区完成并复验。

## 4. 遗留

- 解释器显式 `this.method()` 调用后，调用方字段局部值会覆盖被调方法写回的值（`m3`：`-f` 为 1，IL/VM 为 2）。该缺陷早于本批，裸调用已通过「在调用方作用域执行」绕开；显式路径已记录到 `changes/Todo.md`「批次 30 探针顺带发现」。
- 方法体内**具名**嵌套函数与实例方法同名时，按「顶层函数」处理（实例方法优先）：局部具名嵌套函数遮蔽实例方法的场景未单独裁决，若后续需要可再收紧。
- `import` 进来的同名函数同样不视为局部绑定，与顶层函数同口径。
