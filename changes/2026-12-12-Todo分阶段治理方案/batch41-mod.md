# 第四十一批：IL 模块函数读取本模块顶层变量（m3）（2026-12-13）

## 1. 修复清单

| 子项 | 问题 | 处置 |
|---|---|---|
| m3 | IL 对被导入模块里「函数体读取本模块顶层变量」报「变量 'count' 未声明」 | **IL**：模块体首次内联前按模块单独跑 `GlobalVariableAnalysis.Analyze(block, moduleAbsolutePath, interpreter)`，把 `SlotNames / Types / Annotations` 合并进入口的 `GlobalVariableScope`（`CompilerVisitor.MergeImportedModuleGlobals`）。模块函数编译进独立 `DynamicMethod`，只能经全局槽位访问模块顶层变量；入口分析看不到被内联的模块块，补齐后才能与解释器/VM 同口径运行。 |
| m3 配套 | 模块变量提升为全局槽位后，`FileModuleExports.Variables` 只从 `local.LocalVar` 取快照，`alias.member` / 选择性导入取不到该变量 | **IL**：`CaptureModuleVariables` 增加全局槽位分支，用 `PersistedAssemblyHelper.EmitLoadGlobal` 取一份与局部变量同口径的值快照，登记进 `Variables/VariableTypes`。 |
| 缺失符号 | IL 的选择性导入遇到模块未导出符号时静默跳过，程序继续执行（`-f`/`-vm` 均报 `IMPORT_ERROR`） | **IL**：`RegisterFileModuleAliases` 先按模块导出快照（函数含 `name$参数` 键、类、泛型、变量）校验符号，缺失时抛 `ImportError`（错误码 `IMPORT_ERROR`）。 |
| m4 核销 | 命名空间别名成员访问无法区分两模块同名函数 | 批次 40（`ModuleAliasExports` + `FileModuleExports.Variables/VariableTypes`）已覆盖直接成员访问；本批实测 `a.f()/b.f()`、`a.payload/b.payload` 三模式一致，未重复改动。模块函数内部读取同名模块变量的更深形态见「遗留」。 |

## 2. 契约裁决

先说结论，再给证据：

- **模块顶层变量在导入方按裸名提升**（普通导入与解释器/VM 一致，后导入同名变量覆盖先导入）。IL 原先就是内联同一方法的局部槽位，本批只是把「被模块函数引用」的变量提升为全局槽位，裸名可读性不变。
- **模块函数读取模块顶层变量：运行时读当前值，函数内写回也落在同一模块变量上**。裁决依据是解释器实测：`get()/inc()/get()` 输出 `1/2/2`。IL 修复后同为 `1/2/2`。
- VM 对同一探针输出 `1/2/1`（函数内 `count <- count + 1` 的写入不持久），与解释器/IL 不同，属 VM 侧既有分歧，本批不改 VM，记入遗留。
- 选择性导入缺失符号：解释器/VM 在导入时抛 `IMPORT_ERROR` 且可被语言层 `try/catch` 捕获；IL 的导入是编译期展开，只能以编译期 `ImportError` 诊断呈现，错误码已对齐，捕获时机差异记入遗留。

## 3. 探针（修复前 → 修复后，`-f` / `-il` / `-vm`）

| 探针 | 场景 | 修复前 | 修复后 |
|---|---|---|---|
| `/tmp/b41-mod/m3_plain.old8` | `import "./mod_m3.old8"; bump()`，模块 `bump` 读顶层 `count` | `42` / 编译错误「变量 'count' 未声明」 / `42` | `42` / `42` / `42` |
| `/tmp/b41-mod/m3_alias.old8` | `import ... as m; m.bump()` | `42` / 同上编译错误 / `42` | `42` / `42` / `42` |
| `/tmp/b41-mod/m3_selective.old8` | `import { bump }`、`import { count as c }` | `42,41` / 同上编译错误 / `42,41` | `42,41` / `42,41` / `42,41` |
| `/tmp/b41-mod/m3_visible.old8` | 普通导入后裸名读模块变量 `count` | `1` / 同上编译错误 / `1` | `1` / `1` / `1` |
| `/tmp/b41-mod/m4_fn.old8` | 两模块同名 `f()`，`a.f()/b.f()` | `A,B` / `A,B`（批次 40 已修） / `A,B` | 不变，m4 直接成员访问已一致 |
| `/tmp/b41-mod/m4_alias.old8` | 两模块同名 `f/payload` 经别名访问，另含模块函数读同名 `payload` | `A,B,PA,PB,PA,PB` / 编译错误「变量 'payload' 未声明」 / 同 `-f` | `A,B,PA,PB,PB,PB` / 同左 / `A,B,PA,PB,PA,PB`（函数内同名变量仍共享裸名槽位，见遗留） |
| `/tmp/b41-mod/m3_mut.old8` | 模块函数 `inc()` 写回模块变量后 `get()` | `1,2,2` / 编译错误 / `1,2,1` | `1,2,2` / `1,2,2` / `1,2,1` |
| `/tmp/b41-mod/m3_missing.old8` | 选择性导入不存在的 `nope` | `-f`/`-vm` `IMPORT_ERROR`；`-il` 静默成功并输出 `1` | 三模式均 `IMPORT_ERROR`（IL 编译期） |

## 4. 回归

新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/ModuleTopLevelVariableCrossModeTests.cs` 4 例（`[Collection("Sequential")]`，三模式、剥离 IL `[编译信息]`）：

1. `ModuleFunctionReadsOwnTopLevelVariable_PlainAndAliasImport_AllModes`：普通导入 + 别名导入，`bump()/count/c.bump()/c.count` → `42/41/42/41`。
2. `ModuleFunctionReadsOwnTopLevelVariable_SelectiveImport_AllModes`：`import { bump }` 与 `{ bump as bumpAgain }` → `42/42`。
3. `TwoModulesSameNameMembersAndOwnVariables_ViaAlias_DoNotCrossTalk_AllModes`：两模块同名 `f/payload` 经别名互不串味，且各自模块函数读自己的模块变量（`onlyA/onlyB`）→ `A,B,PA,PB,A-only,B-only`。
4. `SelectiveImportMissingSymbol_ReportsImportError_AllModes`：解释器/VM 输出 `caught:IMPORT_ERROR`，IL 断言抛出 `ImportError` 且消息含符号名。

同时调整批次 40 的 `ModuleImportScopeCrossModeTests.SelectiveImport_MissingName_IsCatchableImportError_InterpreterAndVm`：IL 侧断言从 `CompilerException` 改为 `ImportError`（缺失符号现在在导入点报错，而不是等到使用处报「变量未声明」）。

**定向**：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~ModuleTopLevelVariableCrossModeTests|FullyQualifiedName~ModuleImportScopeCrossModeTests|FullyQualifiedName~SelectiveImportOrderCrossModeTests"` → 11/11 通过（新增 4 例 + 既有 7 例）。

**项目级**：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --configuration Release` → 通过 2241、跳过 2（既有递归深度用例）、失败 0。未跑全量门禁。

## 5. 遗留

- **IL 同名模块变量在模块函数间共享裸名全局槽位**：两个模块各自有 `payload` 且各自的函数读取它时，IL 的 `a.readOwn()` 会读到后导入模块的值（探针 `m4_alias` 的 `PB/PB`）；`a.payload` 仍按导入时快照取本模块值。彻底隔离需要给模块变量按模块改名槽位并同步入口裸名解析，改动面大（全局槽位查找约十余处），未在本批展开。
- **VM 模块函数写回模块顶层变量不持久**：`get()/inc()/get()` 在 VM 为 `1/2/1`，解释器与 IL 为 `1/2/2`，属 VM 侧待对齐项。
- **IL 缺失导入符号只能编译期报错**：语言层 `try/catch` 无法捕获（解释器/VM 可捕获），错误码已一致，捕获时机差异保留。
