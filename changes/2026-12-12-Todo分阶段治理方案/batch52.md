# 批次 52（2026-12-13）

来源：批次 51 遗留的 IL 导入形态条目（Todo 2500/2505/2510）+ 复检补测的选择性导入泄漏 + 类方法体别名调用探针。共 4 项修复、1 项记录未修。

| # | 问题 | 契约/做法 | 负责 | 状态 |
|---|------|-----------|------|------|
| 1 | IL：别名导入仍泄漏裸名变量绑定（Todo 2500） | 别名导入跳过 `PromoteModuleVariables`；槽位传播按导入形态过滤（别名传空集） | 代理 A | ✅ 已修复（回归 8 例共享类，含选择性） |
| 2 | IL：入口函数声明在别名导入之前、函数体调用 `别名.成员()` 报「变量未声明」（Todo 2505） | 入口块两阶段编译：先按源码顺序编译全部 ImportStatement，再编译块内声明 | 主代理 | ✅ 已修复（回归 6 例） |
| 3 | IL：别名成员调用作字符串实参输出 `hi System.String`（Todo 2510） | 引用类型接收者改 `Callvirt object.ToString()`，值类型保持直接 `Call` | 代理 C | ✅ 已修复（回归 1 例） |
| 4 | IL：选择性导入把列表外/改名后的原名提升为裸名（批次 52 探针发现） | 只有普通导入调用 `PromoteModuleVariables`；`PropagateModuleVariableSlots` 增加名字过滤（选择性只含未改名的列表项） | 主代理 | ✅ 已修复（回归同第 1 项） |
| 5 | IL：类方法体内调用 `别名.成员()`（探针发现） | 类方法生成在类的动态模块，别名成员调用跨动态模块引用被 CLR 拒绝 | —— | ⏸ 未修复，记入 Todo「批次 52 探针顺带发现」（待裁决） |

## 关键改动

- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs`：入口块判定 `isEntryBlock` 提前到 `BlockDepth` 自增前；`isEntryBlock` 时两阶段编译 `ImportStatements`（先导入、后声明），非入口块保持 `GenerateImportIl`；`PreRegisterImportedModuleVariables` 仅对「声明在导入之前」补齐槽位元数据。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs`：`isPlainImport` / `importedVariableFilter` 按导入形态分支，普通导入才提升裸名；`PropagateModuleVariableSlots(exports, onlyNames)` 过滤传播名字；缓存命中与新鲜内联两条路径同口径。
- `Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs`：`LoadParameterWithConversion` 的 string 分支对引用类型用 `Callvirt object.ToString()`。

## 新增回归

- `tests/Old8Lang.Tests.Backends/Compiler/Modules/EntryFunctionBeforeImportModuleVariableCrossModeTests.cs`（6 例：普通/选择性/别名/交替声明/类方法声明在导入前）
- `tests/Old8Lang.Tests.Backends/Compiler/Modules/ModuleAliasBareNameLeakCrossModeTests.cs`（8 例：别名裸名、缓存命中、别名成员可读、普通后别名保留、选择性列表内可读、列表外拒绝、改名原名拒绝、改名别名可读）
- `tests/Old8Lang.Tests.Backends/Compiler/Modules/AliasMemberArgumentConversionCrossModeTests.cs`（1 例）

## 探针（三模式一致）

- `/tmp/b51res/fnbefore.old8`：`42`（修复前 `-il` 编译期「变量 'bumpB' 未声明」）。
- `/tmp/b51res/aliasarg.old8`：`hi ok`（修复前 `-il` `hi System.String`）。
- `/tmp/b51res/leak.old8`：`-f`/`-vm` NAME_ERROR、`-il` 编译期「未声明」（修复前 `-il` `41`）。
- `/tmp/b52sel/sel_unlisted.old8`、`sel_renamed.old8`：同上（修复前 `-il` `7`/`41`）。
- 反例保持：`selective` `41`/`hi x`、`rename` `41`、`alias` `41`、`plain` `41/42/ok`。
- 类方法探针 `/tmp/b52probe/clsbefore.old8`、`cls_after.old8`：`-il` 报错，记录未修。

## 新发现（按硬规则 6 记入 `changes/Todo.md`，不在本批修复）

- 类方法体内调用 `别名.成员()`：`-il` 编译期「变量 'm' 未声明」或跨动态模块引用被 CLR 拒绝（探针 `clsbefore`/`cls_after`）。
- 入口函数读取改名选择性导入的别名：`-f`/`-vm` `41`，`-il` 编译期「变量 'b' 未声明」（探针 `fn_renamed`/`fn_renamed_after`）。
- 选择性导入变量被入口重赋值后读取：`-f`/`-vm` `41/7/42`，`-il` 运行期 NAME_ERROR（探针 `sel_listed_reassign`）。

## 验收

- `Old8Lang.Tests.Backends` 模块过滤 275/275 通过；完整后端 2445 通过 / 2 跳过 / 0 失败；Runtime/Conformance 与最终门禁结果见 `test.md §8.86`。
