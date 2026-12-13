# 第二十八批：继承字段槽共享、类方法裸调用、IL 泛型嵌套函数桥接与 Spawn 契约（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1581 | 多级 `super.method()` 链三模式结果不同（父方法读子类重声明字段） | IL 子类重声明可访问的同类型实例字段时复用父类 `FieldInfo` 槽位（`ClassInitRuntimeExtensions.DefineFields`/`DefineConstructor` 改收 `FieldInfo`），同名实例字段「名字共享一份存储」；VM 类方法体内裸方法调用按隐式 `this.method()` 发 `LoadThis + CallMethod` |
| 159 | IL 类方法体内泛型嵌套具名函数报跨模块 `DynamicMethod` 导入错误 | 隐式推断调用点在 `CompilerVisitor` 判定 `matchingMethod` 属于 `GenericSpecializations` 后经 `CompiledDelegateRegistry` 登记同签名委托并 `Callvirt Invoke`；显式 `f<T>(...)` 在 `GenericInstanceExpressionRuntimeExtensions` 经 `RuntimeConstantRegistry` 桥接 |
| 1548 | VM 字典转导入类实例的默认字段丢失 | 类层级逐层携带所属 `BytecodeFile`（`GetClassHierarchyWithFiles`），每层从自己模块的常量池取字段默认值；实例布局、字段写入校验与字典转换共用该层级 |
| 773 | 非法目标调用 `Spawn`：IL 生成无效程序、VM 静默建线程 | IL 改用 `IlValueBridge.EmitLoadWrapped` 加载目标，VM 新增 `SpawnFunction.ValidateRuntimeTarget`，三模式统一可捕获 `TYPE_ERROR`；`Assert(false, "x")` 复测本就三模式 `ASSERTION_ERROR` |

## 2. 证据

**继承字段槽共享与类方法裸调用（Todo 1581）**

- 探针 `/tmp/b28/field.old8`（`A.x <- 1`、`B extends A` 重声明 `x <- 2`、`C extends B` 重声明 `x <- 3`，`c.raw()` 读字段）：`-f`/`-il`/`-vm` 均 `3`（修复前 IL 为 `1`）。
- 探针 `/tmp/b28/super.old8`（`describe()` 裸调 `value()` + 显式 `this.value()`）：解释器与 VM 均 `43`、`33`。
- 探针 `/tmp/b28/s1.old8`（类方法体内裸实例方法调用）：`-f`/`-vm` 正常，`-il` 仍 `NAME_ERROR`——既有缺口，另立 Todo 条目，不是本批引入（用 `git stash` 式回退对照确认基线一致）。
- 回归 `InheritedFieldRedeclarationCrossModeTests` 3 例（三模式字段值、裸调用解释器+VM、显式 `this` 三模式）。

**IL 泛型嵌套具名函数（Todo 159）**

- 探针 `/tmp/b28_genericnested.old8`、`_explicit.old8`、`_multi.old8` 三模式一致（`5`/`7`/`hi:11`）。
- 桥接只在 `local.GenericSpecializations` 命中、类环境内、非 `DynamicMethod` 自身、非异步状态机时启用，签名 ≤17 参数且无 byref/pointer。
- 过程中曾把「类方法体内隐式 `this` 合成」一起合入，导致 IL 生成 invalid program；已剥离该部分，仅保留泛型桥接。
- 回归 `NestedGenericNamedFunctionInClassMethodTests` 6 例。

**VM 导入类默认字段（Todo 1548）**

- 模块探针：`base_mod` 定义 `Box { name <- "Bob"; size <- 1 }`，`derived_mod` 继承并加字段；`d as Box` 后读继承字段，三种模式 `Bob/5/1`；字典覆盖形态 `Bob/9/1`。
- 回归 `ImportedClassDefaultsCrossModeTests` 2 例。

**Spawn/Assert 实参契约（Todo 773）**

- 探针 `/tmp/b28/spawn.old8`（`Spawn(42)`）三模式 `spawn:TYPE_ERROR`；`/tmp/b28/assert.old8` 三模式 `assert:ASSERTION_ERROR`；`/tmp/b28/both.old8` 三模式 `caught=2`。
- 合法路径 `Spawn(f, 21)` 三模式仍得 `42`。
- 回归 `SpawnAndAssertArgumentContractCrossModeTests` 4 例。

## 3. 提交

- `e3c99a8f` fix: 统一继承字段槽、类方法裸调用与 Spawn 实参契约（含 4 个回归测试类与 2 个测试串行化调整）
- 文档（Todo/CHANGELOG/MODE_SUPPORT/本文件/test.md）随后单独提交；多 Agent 输出均已移植到 master 并独立复验。

## 4. 遗留

- IL：类方法体内裸实例方法调用仍 `NAME_ERROR`（已记 `changes/Todo.md`）。
- 断言失败消息的引号格式三模式不一（错误码已一致，仅文案）。
- IL：布尔值 `.ToInt()` 返回垃圾值（独立复现）。
- `CollectionLengthAlias_CallableAcrossModes` 偶发因 IL 编译提示未过滤失败（既有）。
