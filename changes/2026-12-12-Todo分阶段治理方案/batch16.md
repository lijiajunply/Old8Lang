# 批次 16：解析断句、运算符表达式、集合契约与 IL/VM 作用域

状态：实施中。基线 HEAD `acfbcc06`（批次 15 提交后），四代理并行（parser / operators / collections / ilvm）。

## 0. 基线与契约（当前版本实测）

探针位于 `/tmp/b16/`，命令为 `Old8Lang.App -f|-il|-vm <file>`。

| 项 | 基线下现象 | 裁决 / 目标 |
|---|---|---|
| 行首 `[` 语句 | 三模式 `SYNTAX_ERROR 缺少右方括号`（`p1_newline.old8`，上一行的表达式吞掉 `[`） | 换行后的 `[` 终止上一表达式并开始新语句；同行索引不变 |
| 悬空 `|>` | 三模式把下一行当作管道目标，输出 `5x`（`p2_pipe.old8`） | `|>` 目标必须同一行，否则三模式 `SYNTAX_ERROR` |
| 顶层 `defer` | `-f`/`-il` 忽略，`-vm` 执行（`p3_defer.old8`） | 函数/方法/lambda 外 `defer` 解析期 `SYNTAX_ERROR` |
| 后缀自增表达式 | `(i++) * 2` 得 `8,3`（返回新值且不改变量）；`k++ * 2` 无括号 `SYNTAX_ERROR`（`p4_postfix.old8`） | 返回旧值并改变量；后缀优先于 `*`；三模式一致 |
| `void` 参与 `??` | 三模式均输出 `v` 后 `after=`（静默接受，`p5_voidqq.old8`） | 维持「void 透传」：右侧不求值，三模式输出 `v` / `after=`（依据既有 Conformance `AsyncVoidAwaitTests`，见 §2 裁决修订） |
| 字典重复键 | `-f` 得 `2:1`（首值生效但计数 2）、`-il` `INVALID_OPERATION_ERROR`、`-vm` `1:2`（`p6_dupdict.old8`） | 后者覆盖：三模式 `1:2`，Count=1 |
| `JsonDeserialize("{}")` | 解释器 `ATTRIBUTE_ERROR __JsonObject__ 没有 Count`；IL/VM Count=0（`p7_json.old8`） | 三模式 Count=0 |
| 跨函数同名 const | `-f` 正常；`-il` 编译期「变量 'a' 未声明」；`-vm` const 标记泄漏报 `TYPE_ERROR`（`p8_constleak.old8`） | const/只读登记按函数隔离，三模式 `first=1` |
| IL void 模块调用赋值 | `-f`/`-vm` `x=`；`-il` `[IL001]`（`p9_voidmod.old8`） | IL 压入空值哨兵，三模式 `x=` |
| 模块错误位置 | 三模式未捕获时 `位置: 0:0`（`p10b_modpos.old8`） | 带调用点真实行:列 |
| 锁定变量未知成员 | `-f`/`-vm` `ATTRIBUTE_ERROR`；`-il` 编译期 `INVALID_OPERATION_ERROR`（`p11_lockmember.old8`） | 三模式 `ATTRIBUTE_ERROR`；已知成员不变 |

## 1. 代理结果

四个代理在旧 HEAD `7a31a185` 的 worktree 上并行完成，补丁收集到 `/tmp/b16/{parser,operators,collections,constlock,modvoid}.patch`，逐块挑拣回主线 `acfbcc06`。

**parser**（行终止与 defer 作用域）
- `ParserContext.FunctionScopeDepth` + `ParserBase.ParseFunctionScopeBody`；函数、方法、lambda（含 async lambda）函数体统一进入该作用域。
- `defer` 在深度 0 时解析期报 `SYNTAX_ERROR`。
- 换行开头的 `[` 结束上一表达式（`ParseDotExpr` 索引分支与 `PrimaryParser` 的 list-init 判定都检查同行）；`|>` 右侧跨行报 `SYNTAX_ERROR`。
- 新增 `ParserLineTerminationAndDeferScopeTests`、`ParserLineAndScopeContractTests`，调整 `DeferStatementTests`、`VMResourceCleanupTests`。

**operators**（后缀自增与 `??`）
- 新 AST 节点 `PostfixUpdateExpression`，`PostfixUpdateRules` / `PostfixUpdateRuntime` 共享规则；解释器、IL、VM、类型推断四处实现。
- 解析器：后缀运算在 `ParsePower` 内处理（优先级高于 `*`）；非变量目标（`true++`/`[1,2]++`）回落到旧 `Operation(+1)` 形式，保留原有 `INVALID_OPERATION_ERROR` 契约。
- `void ?? rhs` 三模式统一为 void 透传（见 §2 裁决修订）；删除临时 `__nullish_void_guard` 原生函数。

**collections**（集合值语义）
- 字典字面量重复键「最后写入胜出」：解释器原地覆盖、IL 用索引器 `set_Item` 替代 `Add`。
- 新增运行时值 `JsonObjectLangValue`，`ToObj` 产出该类型；`JsonDeserialize("{}")` 三模式 `Count=0`。
- 新增 `CrossModeCollectionValueSemanticsTests`（5 例）。

**ilvm**（const/lock/void 模块与位置）
- `LocalManager.ReadonlyNames` / `InheritedReadonlyNames` / `MarkReadonlyName`；`DeletionAnalysis.IsConstAnnotation` 在声明点登记，只作用本函数与捕获它的闭包。VM 在 `BytecodeCompiler` 捕获栈中同步快照/恢复。
- 锁定变量未知成员：IL 走 `LockedVariableLangValue` 转发 + `GetLockedVariableProperty`，未知成员报 `ATTRIBUTE_ERROR`；已知成员行为不变。
- `StandardLibraryILHelper`：void 模块方法压入 `VoidLangValue.Instance`（不再只 `Pop`），`InvokeTarget` 增加调用点位置参数；`CallExpression` 携带位置，VM `CallNative` 传 `position`。
- 新增 `ConstAndLockedVariableScopingTests`、`ModuleBridgeCallSiteTests`。

## 2. 合并与验证

**挑拣冲突与修法**
- `parser.patch`：`FunctionParser` 与 `PrimaryParser.LambdaAndTuple` 主体已改为 `EnterFunctionBody` 结构，手工把 `ParseBlock()` 包进 `ParseFunctionScopeBody`；`CHANGELOG` 因主线已有 2026-12-12 节，手工插入新节。
- `modvoid.patch`：`FuncLangValue.Execution.cs` 末块上下文已不存在（主线无该 `errorCode` 包装），丢弃该 hunk。
- `constlock.patch`：`DotOperatorILHelper`/`CallDispatch` 的锁定成员转发在批次 15 已存在，仅补 const 登记与只读栈快照。

**裁决修订：`void ?? rhs` 由 TYPE_ERROR 改为 void 透传**
批次契约原定三模式 `TYPE_ERROR`，但既有 Conformance `AsyncVoidAwaitTests.AwaitVoid_IsDistinctFromNull_AcrossThreeModes`（T13）明确要求 void 结果用 `??` 时为非 null 透传、右侧不求值。以既有绿色用例为准：删除 `NullishCoalescingTypeRules` 的 void 错误助手与 VM 守卫，IL 把 void 有效类型映射为 object（栈上是 `VoidLangValue` 哨兵），解释器保持「非 null 直接返回」。`p5_voidqq` 三模式均为 `v` + `after=`。

**合并期回归与修复**
- 五参 `Run` 的无命名参数路径改为直接进 `RunCore`，绕过了 `IlDelegateFuncLangValue` 仅重写的三参 `Run`，导致高阶函数调用得到 void：`SYN-FN-001-N5` 的 `operation(x, y)` 在 IL 报「期望 int，但得到 void」。修法：`Method is null` 时仍虚分派到三参 `Run`，原生方法继续走带调用点的 `RunCore`。最小复现 `/tmp/fncall.old8` IL 恢复 `30 / 5`。

**三模式探针（回主仓实测，`/tmp/b16/`）**

```text
p1_newline      -f/-il/-vm: 5 / 4
p2_pipe         -f/-il/-vm: SYNTAX_ERROR（5 |> 换行）
p3_defer        -f/-il/-vm: SYNTAX_ERROR（顶层 defer）
p4_postfix      -f/-il/-vm: 6,4 / 10,4 / 6,4
p5_voidqq       -f/-il/-vm: v / after=
p6_dupdict      -f/-il/-vm: 1:2
p7b_json        -f/-il/-vm: json=0 / ncount=2
p8_constleak    -f/-il/-vm: first=1
p9_voidmod      -f/-il/-vm: x=
p10b_modpos     -f/-il/-vm: 未捕获 ARGUMENT_ERROR，调用栈 Process at 2:1（VM 列 2:12）
p11_lockmember  -f/-il/-vm: ATTRIBUTE_ERROR
gconst/lconst/tconst     三模式 caught=TYPE_ERROR，值不变
closure_const           三模式 caught / x=1
p9_locked/p9b/p9b_assert 三模式输出一致
```

**测试**（详细命令与结果见 `test.md` §8.39）
- Parser：955 passed / 0 failed。
- Backends：1902 passed / 2 skipped / 0 failed。
- Conformance（默认档）：全绿；严格档 991 passed / 4 failed，均为 `known-defects.json` 已登记的 TASK002-N1/TASK004-N1/THREAD001-N1/VECTOR-STATIC-N1，无 UNEXPECTED_PASS。
- `update_scenario_catalog.py`：uncoveredScenarios=0。
- PR 门禁：`--profile default --gate pr` 退出码 0，Parser 955 / Conformance 995 / Runtime 102 / Backends 1902（2 skipped）/ Libraries 109 / LanguageServer 556 / Integration 148，无失败项。详见 `test.md` §8.39。
