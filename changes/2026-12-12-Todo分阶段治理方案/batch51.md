# 批次 51（2026-12-13）

来源：批次 50 遗留的 IL 模块变量条目（Todo 2461/2466/2483）+ 同类边界探针 + S0 依赖审计收尾。共 5 项修复。

| # | 问题 | 契约/做法 | 负责 | 状态 |
|---|------|-----------|------|------|
| 1 | IL：入口函数声明在导入之前时，函数体读取导入模块变量报「变量未声明」（Todo 2461） | 入口块编译前按源码顺序预登记后续导入的模块变量元数据（不内联模块体） | 代理 A | ✅ 已修复（回归 4 例） |
| 2 | IL：模块函数体内调用 `别名.成员()` 生成无效程序（Todo 2483） | 别名链结果按 `object` 装箱，void 保持 `VoidLangValue` | 代理 C | ✅ 已修复（回归 3 例） |
| 3 | IL：先后普通导入两个导出同名变量的模块时，第二个模块的 `x <- ...` 运行期 NAME_ERROR（Todo 2466） | 模块内联时模块自己的顶层变量不被导入方同名裸名局部遮断：读写都走自己的隔离槽位；模块变量快照优先取槽位 | 主代理 | ✅ 已修复（回归 4 例） |
| 4 | IL：只有顶层变量（无函数）的模块，导入方函数读取该变量报「变量未声明」 | `MergeImportedModuleGlobals` 把模块全部顶层变量提升为隔离槽位（不再只提升被模块函数引用的） | 主代理 | ✅ 已修复（同上回归覆盖） |
| 5 | npm audit 开发依赖告警（Todo 顶部条目） | 迁移 `eslint@10.17.0` + `@typescript-eslint@8.75.0`，补 flat config，审计清零 | 主代理 | ✅ 已修复（审计 0/0，lint/compile/E2E 通过） |

## 关键改动

- `Old8Lang.Runtime/Compiler/CodeGeneration/GlobalVariableScope.cs`：新增 `IsOwnModuleSlotScoped`，判定「当前模块内联中、名字映射到本模块自己的隔离槽位」。
- `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/SetStatementRuntimeExtensions.cs`：`TryEmitGlobalStore` 在模块顶层赋值时绕过导入方同名裸名局部，写模块槽位。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs`：模块顶层读取同样优先自己的槽位。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs`：`MergeImportedModuleGlobals` 提升模块全部顶层变量；`CaptureModuleVariables` 先取槽位快照再退回裸名局部。
- 代理 A/C 的改动见 `CompilerVisitor.Statements.cs` / `CompilerVisitor.Statements2.cs`（预登记）与 `OperationHelpers/DotOperatorILHelper.cs`（别名链装箱）。

## 新增回归

- `tests/Old8Lang.Tests.Backends/Compiler/Modules/EntryFunctionBeforeImportModuleVariableCrossModeTests.cs`（4 例）
- `tests/Old8Lang.Tests.Backends/Compiler/Modules/NestedModuleAliasFunctionCallCrossModeTests.cs`（3 例）
- `tests/Old8Lang.Tests.Backends/Compiler/Modules/MultipleImportedModuleVariablesCrossModeTests.cs`（4 例）

## 探针（三模式一致）

- `/tmp/b50edge/main2.old8`：`20/10/20`（修复前 `-il` 在 `readB()` 报 NAME_ERROR）。
- `/tmp/b51dup/t2.old8`、`t3.old8`：`20/10`、`20`。
- `/tmp/b51probe/main_v1.old8`、`main_v2.old8`：`41`（变量-only 模块，函数在导入前/后）。
- `/tmp/b50edge/main4.old8`：`41`；`/tmp/b50wb/main_nested.old8`：`7`；`/tmp/b51z/main_write.old8`：`10/11`。

## 新发现（按硬规则 6 记入 `changes/Todo.md`，不在本批修复）

- 别名导入在 `-il` 下仍泄漏裸名：`import "./mod.old8" as m; PrintLine(base)` → `-f`/`-vm` NAME_ERROR，`-il` 输出 `41`。
- 入口函数声明在别名导入之前、函数体调用 `m.bumpB()`：`-f`/`-vm` 输出 `42`，`-il` 编译期报 `变量 'bumpB' 未声明`（预登记按设计跳过别名导入）。
- 别名成员调用作为别名函数实参：`m.greet(m.hello())` → `-f`/`-vm` 输出 `hi ok`，`-il` 输出 `hi System.String`。

## 验收

- 针对性模块回归 11/11 通过；完整 `Old8Lang.Tests.Backends` 与严格档全量门禁结果见 `test.md §8.85`。
