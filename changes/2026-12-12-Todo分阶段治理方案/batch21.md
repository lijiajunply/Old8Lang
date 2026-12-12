# 第二十一批：扩展方法优先级、显式泛型与重载选择

日期：2026-12-13
状态：实施中（已合入 4 项；并行代理继续补齐至约 10 项后统一提交）

## 1. 已合入修复

### 1.1 扩展方法覆盖内置原生方法（Todo「扩展方法覆盖内置原生方法，与文档优先级相反」）

- **契约**：类型原生方法优先，扩展方法兜底（Grammar §5.6）。
- **改动**：
  - `Old8Lang.Runtime/InstanceMethods/Core/InstanceMethodRegistry.cs`：新增按接收者类型集合解析的 `ResolveMethodByArity(..., includeExtensions)`，只解析原生方法的入口；新增 `UnregisterExtensionMethods(Type)` 按类型回收。
  - `Old8Lang.Runtime/InstanceMethods/Core/InstanceMethodOverloadGroup.cs`：新增 `HasNativeOverload` / `RemoveOverload`，区分原生重载组与扩展重载组。
  - `Old8Lang.VirtualMachine/VM/BytecodeExtensionMethod.cs`：`IsExtensionMethod` 返回 `true`，包装器不再被重载解析当成原生方法。
  - `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ReflectionAndTasks.cs`：分派顺序改为 原生注册表 → CLR 属性 → VM 私有扩展表。
- **证据**：`/tmp/b21extprec.old8`（`extension list { func Count() -> int { return 999 } }`，再调用 `values.Count()`）三模式均输出 `3`；`ExtensionMethodPrecedenceTests` 3 例通过。
- **Conformance**：`SYN-FN-006:method_resolution_precedence` 维度恢复覆盖（新增 `SYN-FN-006-N3`），Conformance 996 通过、uncovered=0。

### 1.2 带约束的泛型扩展在解释器/IL 无法执行（Todo 同名条目）

- **根因**：VM 的 `RegisterExtensionMethods` 把只支持 `ExecuteInVM` 的 `BytecodeExtensionMethod` 写进进程级 `InstanceMethodRegistry`；同进程后续解释器/IL 命中该包装器后抛 `NotSupportedException` 或被误当原生方法。
- **改动**：`Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs` 只登记 VM 私有表（`_vmExtensionMethods` / `_vmClassExtensionMethods`），不再写全局注册表。
- **证据**：`/tmp/b21genext.old8` 三模式 `6`；`GenericExtensionConstraintCrossModeTests` 5 例通过，其中包含「先跑 VM，再跑解释器/IL」的污染顺序；约束违反三模式均为可捕获 `TYPE_ERROR` 且消息含「约束」。

### 1.3 解释器显式泛型调用要求泛型声明在首位（Todo 同名条目）

- **改动**：`Old8Lang.Interpreter/Visitors/InterpreterVisitor.Values.cs` 的 `VisitGenericInstanceExpression` 按泛型实参重新解析目标函数；新增 `ResolveExplicitGenericFunction`，扫描 `manager.ImportInfos` 中同名、泛型元数匹配的声明。
- **证据**：`/tmp/b21gcall_b.old8`（非泛型声明在前）三模式 `B explicit<int>(42) = generic:42` / `B plain(7) = int:7`；`ExplicitGenericOverloadResolutionTests` 6 例通过。

### 1.4 IL 专用重载对 double 实参误选 int 重载（Todo 同名条目）

- **改动**：`Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs`：
  - 兼容候选表移除 `double → int` 与任意值 → `string`；
  - 新增 `ScoreOverloadCandidate`：精确 4 / 可赋值 2 / 装箱 `object` 1 / 无损数值放宽 1 / 有损收窄 -1；
  - 无匹配时记录 `pendingOverloadMismatch`，运行期抛语言层 `TYPE_ERROR`，不再截断或产出无效 IL。
- **证据**：`/tmp/b21ovl2.old8` 三模式 `generic:3.14`；`/tmp/b21gcall_bad.old8`（`process<int>("s")`）三模式 `TYPE_ERROR`；`OverloadResolutionByArgumentTypeTests` 5 例通过（含 VM 专用重载分派）。

### 1.5 IL 泛型 void 函数生成无效 IL（本批探针发现，`a56fdd82` 引入）

- **现象**：`func process<T>(value:T) { PrintLine("generic: " + value) }` + `process(42)` 在 `-il` 报 `IL001 … CLR在创建委托时检测到无效IL代码`；`-f`/`-vm` 正常。回归自 `a56fdd82`（第二批）起存在。
- **根因**：泛型调用点的类型推断走 `resolver.ResolveReturnType(...)` 原样返回 `System.Void`，而发射端经 `IlReturnTypeHelper` 修正后在调用点压入 `VoidLangValue`；语句丢弃看到 `void` 就不 `pop`，求值栈残留一个值，`CreateDelegate` 时 IL 校验失败。非泛型 void 与返回 `string` 的泛型调用不受影响。
- **改动**：
  - `Old8Lang.Runtime/Compiler/Specialization/GenericMethodSpecializer.cs`：新增 `ResolveSpecializedReturnType`，`CreateSpecialization` 与类型推断共用同一入口。
  - `Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs`：泛型分支改用该入口，并把 `void` 映射为 `typeof(VoidLangValue)`，与发射端一致。
- **证据**：`/tmp/ovl_g.old8` 三模式均输出 `generic: 42`；`GenericVoidFunctionIlTests` 1 例通过（含 `-> void` 标注、多参数、泛型→泛型、结果与 `null` 比较等 6 个形状）；Backends 20 例定向回归全绿。

### 1.6 顶层嵌套元组解构在前置语句后解析失败（代理 A）

- **根因**：`ExpressionParser.IsFollowingTupleAssignment` 只认「标识符(逗号标识符)+」的平坦形态，`(x, (y, z))` 在内层括号处提前结束判定，换行后的语句被当成上一行表达式的调用实参。
- **改动**：`Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs` 改为从当前左括号开始做深度配对；括号内允许标识符、逗号与嵌套括号，配对右括号后紧跟 `<-` 才判定为解构目标。支持 `(a, b)`、`(x, (y, z))`、单元素 `(x)`。
- **证据**：`/tmp/b22destr.old8`（`a <- 1` 后接 `(x, (y, z)) <- (1, (2, 3))`）三模式输出 `123`；`ParserLineTerminationAndDeferScopeTests` 新增 2 例（嵌套与深嵌套）通过。

### 1.7 IL 带类型标注目标的解构缺少类型校验（代理 A）

- **根因**：IL 解构写回直接把元素拆箱进目标槽：无校验路径静默接受错值，元组形态则抛宿主 `InvalidOperationException`；且迁移目标槽发生在写入阶段，校验失败后 catch 可能读到未初始化槽。
- **改动**：
  - `Old8Lang.Runtime/Execution/RestDestructuringRuntime.cs` 新增 `ValidateFixedTarget`，按注解用 `TypeChecker.GetLangValueType`/`IsAssignmentCompatible` 校验，失败抛语言 `TypeError`。
  - `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs`：定长数组、元组、嵌套元组与剩余解构均在写回前逐项预校验（`EmitValidateStagedTarget`）；元组目标在取齐前完成 object 槽迁移（`PrepareStagedTupleTargets`），成功路径按槽类型写入（`EmitTupleDestructuredTargetStore`），抽出 `EmitLoadTupleField` 处理 8 项以上 Rest 续接。
- **证据**：`/tmp/b22destrbad.old8`（`try { (a, (b, c)) <- ("x", (2, 3)) } catch …`）三模式输出 `TYPE_ERROR` 且 `a` 保留原值；`TypedDestructuringTypeCheckCrossModeTests` 9 例通过（数组/元组/嵌套/剩余/成功路径/原子性）。

### 1.8 解释器 `ATTRIBUTE_ERROR` 泄漏 `StringLangValue`（代理 A）

- **改动**：`Old8Lang.Runtime/AST/Expression/LangValueType.cs` 与 `Value/Special/Instance.cs` 的缺失成员错误改用 `TypeToString()`，位置取成员访问处。
- **证据**：`x <- "boom"; x.Message` 解释器/VM 均为「类型 'String' 没有属性 'Message'」，IL 类型名同为 `String`；`AttributeErrorTypeNameTests` 5 例通过（String/Int/Bool 与缺失方法）。

### 1.9 原生转换失败的消息形态因模式而异（代理 B）

- **根因**：模块桥接用 `Convert.ChangeType` 转实参，`FormatException` 原样逃出；只有 IL 顶层兜底补错误码。
- **改动**：`Old8Lang.Runtime/Execution/Nodes/FuncLangValue.Execution.cs` 新增 `ConvertArgument`，`FormatException` 在桥接边界翻译为 `CastError`（原生方法内部格式失败仍按 `ARGUMENT_ERROR`）；`HostExceptionBridge` 注释同步口径。
- **证据**：`import Math; Math.Factorial("abc")` 三模式均为 `CAST_ERROR`，消息 `The input string 'abc' was not in a correct format.` 且调用点行号 > 0；`ErrorSurfaceCrossModeBatchTests` 通过。

### 1.10 锁定变量未知成员的类型名与位置因模式而异（代理 B）

- **改动**：
  - `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`：成员访问把 `LangId` 行列与文件名传给 `GetLockedVariableProperty`，缺省回落到 `IlExecutionLocationTracker.CurrentPosition`；类型名改用 `VMReflectionHelper.DescribeValueType`，转发内部值失败时不再暴露 `LockedVariable`。
  - `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs`：VM 锁定变量转发失败同样按内部值类型名报错。
- **证据**：`l <- Lock("abc"); z <- l.NoSuchMember` 三模式 `ATTRIBUTE_ERROR`、消息「类型 'String' 没有属性 'NoSuchMember'」、行号 2；`ErrorSurfaceCrossModeBatchTests` 通过。

### 1.11 普通缺失方法的错误码解释器与 IL/VM 不一致（代理 B）

- **契约**：调用形态的缺失成员 → `METHOD_NOT_FOUND_ERROR`；非调用属性访问 → `ATTRIBUTE_ERROR`（与接口「声明未实现」先例一致）。
- **改动**：`Old8Lang.Runtime/AST/Expression/AnyValues/AnyLangValue.cs` 的类实例方法调用路径改抛 `MethodNotFoundError`；属性访问路径保持不变。
- **证据**：`c.missing()` 三模式 `METHOD_NOT_FOUND_ERROR:类 'C' 中未找到方法 'missing'`；`z <- c.missing` 仍为 `ATTRIBUTE_ERROR`。`ErrorSurfaceCrossModeBatchTests` 通过。

## 2. 并行代理（均已结束并合入）

| 代理 | 条目 | 结果 |
|------|------|------|
| A | 顶层嵌套元组解构解析；IL 带注解目标解构校验；`ATTRIBUTE_ERROR` 泄漏 `StringLangValue` | 到达轮次上限，主分支从 `wt-ilvoid` 取回补丁并复验（§1.6–1.8） |
| B | 原生转换消息形态；锁定变量类型名/位置；缺失方法错误码 | 到达轮次上限，主分支从 `/tmp/b22b-worktree` 取回补丁并复验（§1.9–1.11） |
| C | IL 泛型 void 函数无效 IL（`GenericVoidFunctionIlTests`） | 已合入（§1.5） |

探针与测试计数见 test.md §8.44–§8.45。

## 3. 顺带发现

- 解释器 `ListLangValue` 缺少 `Length()`（IL/VM 原生提供）；声明同名扩展后三模式出现 `999/3/3` 差异（已记入 `changes/Todo.md`）。

## 4. 合并与验证

- 构建：`dotnet build Old8Lang.sln -c Release` → 0 错误。
- 测试：Backends 2006 通过 / 2 skipped；Conformance 996 通过；严格档 992 通过、4 条既定已知缺陷（VECTOR-STATIC-N1 / TASK002-N1 / TASK004-N1 / THREAD001-N1）。
- 目录：`python3 tests/Tools/update_scenario_catalog.py` → `uncoveredScenarios=0`（entries 848 / covered 2684 / applicable 3068 / mappingRate 0.8748）。
- 全量门禁：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` → 退出码 0，七项目 0 failed / 0 unregisteredFailure。
- 提交：批次 21 共 11 项修复，按「每约 10 项提交一次」本地提交。
