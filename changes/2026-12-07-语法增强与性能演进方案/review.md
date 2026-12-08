# 语法增强与性能演进方案：独立代码审核报告（第 1 轮）

## 1. 审阅版本身份

- **审核日期**：2026-12-08
- **基线 HEAD**：`5449a3377ee2910784a8172e50db1ed718373b93`
- **审阅范围**：当前工作区全部与本方案相关的 tracked diff（33 个文件，+1321/-44）与 untracked 新增源码/测试/文档/基准产物，对应输入指纹 `changes/2026-12-07-语法增强与性能演进方案/review-input.sha256`（55 项）。
- **审核结论**：**不通过（需修复）**。共发现 **8 项问题**（**6 项 High**、**1 项 Medium**、**1 项 Low**），覆盖集合展开强类型数组失败、空对象模式匹配错误、解释器/VM 结构模式绑定泄漏、IL 结构模式守卫缺失形参/作用域、IL `async`/`await` 路径崩溃、LSP 语义分析/符号表假阳性、P3 性能证据不足及解析器边界小问题。

---

## 2. 问题清单

### [High-1] 集合展开 `...items` 在 IL 与 VM 模式下拒绝强类型数组（如范围 `[1~3]` 产生的 `Int32[]` / `Char[]`）

- **位置**：`Old8Lang.Runtime/Execution/SpreadRuntime.cs:33-65`
- **问题描述**：
  `SpreadRuntime.AppendObjectList` 仅匹配 `object?[]`、`List<object?>`、`List<LangValueType>`、`ArrayLangValue`、`ListLangValue`，缺少对一般 `IList` / `Array`（如 `int[]`、`char[]`、`double[]`、`List<int>`）的处理。在 IL 与 VM 模式下，范围字面量（`[1~3]`、`['a'~'c']`）及强类型数组返回 CLR `Int32[]` / `Char[]`，在 C# 中值类型数组不协变为 `object?[]`，导致直接落入 `default` 分支抛出 `TypeError`。对照同目录下的 `RestDestructuringRuntime.TryGetItems`（第 71 行）与 `StructuralPatternRuntime.TryGetListItems`（第 278 行），两者均有 `case IList` 兜底，唯独 `SpreadRuntime.AppendObjectList` 遗漏。
- **触发示例**：
  ```old8
  a <- [0, ...[1~3], 4]
  PrintLine(Len(a))
  PrintLine(a[1])
  PrintLine(a[3])
  ```
- **独立探针验证结果**（`Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll`）：
  - `-f`：输出 `5 / 1 / 3`（正常）
  - `-il`：运行时报错 `[TYPE_ERROR] 展开语法 '...' 只支持数组或列表，但得到 Int32[]`
  - `-vm`：运行时报错 `[TYPE_ERROR] 展开语法 '...' 只支持数组或列表，但得到 Int32[]`
- **修复建议**：
  在 `SpreadRuntime.AppendObjectList` 中补充 `case IList rawList:` 分支（`Array` 与 `List<T>` 均实现 `IList`，而 `string`、`IDictionary`、生成器不实现 `IList`），执行 `EnsureCapacity(target.Count, rawList.Count)` 后按索引逐项追加；补充三模式回归用例，覆盖 `[0, ...[1~3], 4]`、`{0, ...['a'~'c']}` 及强类型数组/列表来源。

---

### [High-2] 对象结构模式 `{}` 未校验目标类型，匹配任意非空标量/数组/列表，且三端对 `null` 行为不一致

- **位置**：`Old8Lang.Runtime/Execution/StructuralPatternRuntime.cs:107-123`
- **问题描述**：
  `TryMatchObject` 仅判断 `if (value is null) return false;`，随后直接遍历 `pattern.Fields`。当对象模式为空 `{}` 时循环体不执行，直接返回 `true`：
  1. 对整数、字符串、数组、列表等非对象/非字典标量均错误返回匹配成功；
  2. 在解释器及 IL 桥接路径下，Old8Lang 的 `null` 为 `NullLangValue.Instance`（非 C# `null`），导致 `case {}` 甚至匹配 `null`；而在 VM 下 `null` 为 C# `null`，返回 `false`，三端不一致。
- **触发示例**：
  ```old8
  func classify(v) {
      return match v {
          case {} -> "matched_obj"
          case _ -> "other"
      }
  }
  PrintLine(classify(42))
  PrintLine(classify("hi"))
  PrintLine(classify([1, 2]))
  PrintLine(classify(null))
  ```
- **独立探针验证结果**：
  - `-f`：`matched_obj / matched_obj / matched_obj / matched_obj`
  - `-il`：`matched_obj / matched_obj / matched_obj / matched_obj`
  - `-vm`：`matched_obj / matched_obj / matched_obj / other`
- **修复建议**：
  在 `TryMatchObject` 循环前显式检查 `value` 是否为合法对象或字典类型（`DictionaryLangValue`、`AnyLangValue`、`BytecodeObjectInstance`、`NativeAnyLangValue`、`LangObject`、`IDictionary`），其余类型（含 `NullLangValue`、数组、列表、标量）一律返回 `false`。补充三模式空对象模式 `{}` 对标量/数组/列表/`null`/字典/类实例的回归测试。

---

### [High-3] 结构模式绑定污染外层同名变量（解释器守卫失败污染外层；VM 无论有无守卫均污染外层）

- **位置**：
  - `Old8Lang.Runtime/Execution/LegacyNodeExtensions/RuntimeValues/MatchCaseRuntimeExtensions.cs:204-216`
  - `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Expressions.Conditional.cs:166-194`
- **问题描述**：
  违反 `design.md §5`「模式变量仅在该分支守卫和结果可见；失败模式/守卫不污染外层」：
  1. **解释器**：`MatchStructural` 在 `manager.AddChildren()` 子作用域内调用 `manager.Set(new LangId(name), boundValue)`。在 Old8Lang 解释器中，`manager.Set` 会向上查找并**覆写**外层已存在的同名变量，而非在子作用域遮蔽声明。当守卫返回 `false` 时，外层变量已被永久篡改。
  2. **VM**：`GenerateStructuralMatchCode` 与 `PublishStructuralBindings` 调用 `_compiler.AllocateLocal(names[index])` 并执行 `StoreLocal`，直接复用并覆写外层同名局部变量槽位，既在守卫失败时破坏外层变量，也在分支正常匹配结束后把模式绑定泄漏/写回外层变量。
- **触发示例 1（守卫失败污染外层）**：
  ```old8
  func testLeak(v) {
      x <- 100
      r <- match v {
          case [x, ..rest] if x > 10 -> x
          case _ -> x
      }
      return r
  }
  PrintLine(testLeak([1, 2]))
  ```
  - **验证结果**：`-il` 输出 `100`（正确）；**`-f` 输出 `1`**、**`-vm` 输出 `1`**（外层 `x` 被篡改）。
- **触发示例 2（无守卫匹配污染外层）**：
  ```old8
  func testShadow(v) {
      x <- 100
      r <- match v {
          case [x, ..rest] -> x
          case _ -> 0
      }
      return x
  }
  PrintLine(testShadow([1, 2]))
  ```
  - **验证结果**：`-f` 输出 `100`、`-il` 输出 `100`；**`-vm` 输出 `1`**（外层 `x` 被篡改）。
- **修复建议**：
  - 解释器：`MatchStructural` 评估守卫时应只在当前子作用域遮蔽绑定（与 `MatchExpression` 分支结果绑定一致，不通过 `manager.Set` 写穿外层作用域）。
  - VM：为结构模式分支的绑定使用独立的遮蔽局部槽（或在守卫与分支结果作用域退出时隔离/恢复外层槽位映射），确保模式变量仅在当前分支守卫与结果表达式内可见。补充上述两类三模式回归用例。

---

### [High-4] IL 模式结构模式守卫走 `IlMatchRegistry` 解释桥接，无法访问函数形参、`this`、闭包捕获或 IL 编译函数

- **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs:238-265, 506-544`
- **问题描述**：
  `CanCompileMatchCaseNatively` 对 `PatternType.Object` 和 `PatternType.List` 返回 `false`，IL 模式因此走 `IlMatchRegistry.TryMatch` 解释桥接。但 `EmitMatchScopeArrays` 只打包了 `local.LocalVar`，明确跳过函数形参（`ArgumentIndices`）、`this`、闭包捕获变量以及 IL 编译函数。任何在函数内引用形参或调用其他函数的结构模式守卫在 IL 模式下都会运行期报 `NameError`，也偏离 `design.md §5`「IL/VM 生成本端检查和分支」的设计方向。
- **触发示例**：
  ```old8
  func check(v:object, limit:int) -> int {
      return match v {
          case [x, .._] if x > limit -> x
          case _ -> -1
      }
  }
  PrintLine(check([20, 30], 10))
  PrintLine(check([5, 30], 10))
  ```
- **独立探针验证结果**：
  - `-f`：`20 / -1`
  - `-vm`：`20 / -1`
  - `-il`：运行时报错 `[NAME_ERROR] 名称 'limit' 未定义`（位置 3:30）
- **修复建议**：
  在 `CompilerVisitor.Expressions.cs` 中为 `PatternType.Object` 与 `PatternType.List` 实现本端 IL 编译分支：直接调用 `StructuralPatternDescriptor.TryMatch` 获取 `object?[]?`（为 `null` 则跳 `nextCaseLabel`），使用 `SaveShadowedLocal` 绑定局部变量，再复用 `ConditionIlHelper.EmitBoolOperand` 原生编译 `GuardCondition`。这样即可自然访问形参、`this`、捕获变量和 IL 函数，且避免跨解释器桥接开销。

---

### [High-5] IL 异步状态机（`async`/`await`）未适配集合展开 `...items` 及含嵌套 `await` 的剩余解构

- **位置**：
  - `Old8Lang.Compiler/AsyncGeneration/AsyncExpressionAwaitLowerer.cs:71-78, 175-241, 251-270, 695-705`
  - `Old8Lang.Compiler/AsyncGeneration/AsyncStateMachineGenerator.cs:193-195`（及 `AnalyzeExpression`）
- **问题描述**：
  违反 `design.md §6.2`「若展开来源求值含 await，状态机仍须保持该顺序与快照时点」：
  1. `AsyncExpressionAwaitLowerer.ContainsAwait` 与 `AsyncStateMachineGenerator.AnalyzeExpression` 均未处理 `SpreadElementExpression`，导致 `[1, ...await fetchItems(), 4]` 中的 `await` 未被降级和登记状态点，编译期抛出 `CompilerException`；
  2. 当集合字面量同时包含 `...src` 与后续 `await`（如 `[...src, await bump(src)]`）时，`LowerSequence` 把 `SpreadElementExpression` 直接提升成 `SetStatement(temp, SpreadElementExpression)`，既导致 IL 编译崩溃（`ArgumentException: Local passed in does not belong to this ILGenerator`），也无法在 `await` 之前完成前序展开元素的快照复制；
  3. `AsyncExpressionAwaitLowerer.LowerStatementInto` 处理 `SetStatement`（第 266 行）时直接构造 `new SetStatement(setStmt.Id!, loweredValue, setStmt.Position)`，丢弃了 `setStmt.DestructuringPattern`（此时 `setStmt.Id` 为 `null`），导致 `[h, ..t] <- [10, await fetchVal(), 30]` 编译失败。
- **触发示例与独立探针验证结果**：
  1. `arr <- [1, ...await fetchItems(), 4]`：`-f`=`4`，`-vm`=`4`，**`-il` 编译失败**（`CompilerException: await 位于异步状态机无法恢复的表达式位置（分析阶段未登记该节点）`）。
  2. `snap <- [...src, await bump(src)]`（`bump` 修改 `src[0] <- 99`）：`-f`=`1`，`-vm`=`1`，**`-il` 编译失败**（`ArgumentException: Local passed in does not belong to this ILGenerator`）。
  3. `[h, ..t] <- [10, await fetchVal(), 30]`：`-f`=`60`，`-vm`=`60`，**`-il` 编译失败**（`CompilerException: 变量 'h' 未声明`）。
- **修复建议**：
  1. 在 `AsyncExpressionAwaitLowerer` 与 `AsyncStateMachineGenerator` 中补齐 `SpreadElementExpression` 遍历；对含展开且含 `await` 的数组/列表字面量，在降级阶段按从左到右顺序将前序展开来源先复制快照（或降级为顺序追加到临时列表），再在栈空位置执行 `await`，保证顺序与快照语义一致；
  2. 在 `AsyncExpressionAwaitLowerer.LowerStatementInto` 的 `SetStatement` 分支显式保留 `DestructuringPattern`（`if (setStmt.DestructuringPattern is not null)`），且 `StatementNeedsLowering` 中对 `DestructuringPattern is not null` 的 `allowTopLevelAwait` 谨慎处理；
  3. 补充上述三类 `async`/`await` 三模式回归测试。

---

### [High-6] 计划中的工具支持（LSP 语义分析/符号表、VS Code 语法、调试器）不完整，LSP 对新语法产生假阳性诊断

- **位置**：
  - `Old8Lang.LanguageServer/Services/SymbolTableBuilder.cs:577-584, 967-972`
  - `Old8Lang.LanguageServer/Services/SemanticAnalyzer.cs:716-760, 942-955, 1011-1055, 1983-1984`
  - `vscode-old8lang/`（未改动）、调试器（未改动亦无验证记录）
- **问题描述**：
  `execution.md` 与 `design.md §7` 明确要求新语法覆盖 LSP（诊断、高亮、补全、类型解析）与调试器，`test.md §2` 也列明「LSP 无假阳性、语义高亮、调试读取、错误源位置」。但本次实现仅在 `SemanticTokensHandler.cs` 增加了 2 行 token 映射，便在 `task.md` 将 LSP/调试器勾为完成。代码审查确认以下明确缺口：
  1. **`SymbolTableBuilder.VisitVariable`（第 581 行）**：`setStatement.Id == null` 直接 `return`，导致 `[head, ..tail] <- values` 中的 `head`/`tail` 完全不进入符号表，后续引用全部触发 LSP「未定义变量」假阳性诊断，且无悬停/补全/跳转；
  2. **`SemanticAnalyzer.AnalyzeMatchExpression`（第 1043-1054 行）**：仅声明了 `BindingVariable` 与 `TuplePattern`，未声明 `ObjectPattern` 与 `ListPattern` 的绑定变量，导致结构模式守卫和结果表达式中引用绑定变量全部报假阳性「未定义变量」；
  3. **`SemanticAnalyzer.AnalyzeExpression`（第 942-955 行）及 `SymbolTableBuilder` / `MayInvokeUserCode`**：均未处理 `SpreadElementExpression`，导致仅在 `...items` 中使用的变量被误报未使用，而 `[1, ...undefinedVar]` 中的未定义变量不被检出；
  4. **测试与调试器缺失**：无 LSP 诊断/无假阳性测试，无 `vscode-old8lang` 语法同步，也无调试器读取结构模式/剩余解构变量的验证证据。
- **修复建议**：
  1. 在 `SymbolTableBuilder.VisitVariable` 中支持 `SetStatement.DestructuringPattern`，将非弃元定长目标与尾部目标注册到当前作用域；
  2. 在 `SemanticAnalyzer.AnalyzeMatchExpression` 中递归声明 `ObjectPattern` 与 `ListPattern` 的绑定变量到 `caseScope`；
  3. 在 `SemanticAnalyzer.AnalyzeExpression`、`MayInvokeUserCode` 与 `SymbolTableBuilder.VisitExpressionForNestedScopes` 中递归遍历 `SpreadElementExpression.Expression`；
  4. 补充 LSP 诊断单元测试验证三类新语法零假阳性（且能检出真实未定义变量），并补齐调试器变量读取的最小回归验证（及按需同步 `vscode-old8lang` 词法规则）。

---

### [Medium-1] P3「不启用序列融合」的实验证据不充分，且 P2/P3 基准未满足方案测量规范

- **位置**：
  - `changes/2026-12-07-语法增强与性能演进方案/test.md:108-140`
  - `changes/2026-12-07-语法增强与性能演进方案/artifacts/bench_runner.py`
  - `changes/2026-12-07-语法增强与性能演进方案/artifacts/p3/*.old8`、`p3_*_result.json.txt`
- **问题描述**：
  `execution.md` 要求「不能保证等价或收益不足时允许按设计保留慢路径，但必须记录实验和不启用理由」，`spec.md §5` 与 `test.md §4` 规定了具体测量标准。当前 P3（及部分 P2）实验存在以下方法学缺口，尚不足以支撑「无可证 ≥15% 空间」的结论：
  1. **冷启动与数组物化淹没热路径**：`bench_runner.py` 计时包含完整 `dotnet Old8Lang.App.dll -f` 进程启动、解析与 `xs <- [0~<200000]` 物化。`p3_short` 中 `0.0825s` vs `0.0842s` 几乎全为进程启动与数组构造耗时，据此推出「融合最多消除 2% 开销」在数学上不成立，违反 `test.md §4`「分开冷启动、编译与热执行」；
  2. **缺少内存分配与 GC 测量**：`spec.md §5` 的收益门槛是「耗时**或分配**至少改善 15%」，`test.md §4` 要求报告 `B/op` 与 GC；当前 P2/P3 完全没有分配数据；
  3. **覆盖面不足**：P3 仅测了解释模式（`-f`）单一规模（N=200,000），未测 IL/VM 或多规模（0/1/32/1000/1000000）；P2 也未按 `spec.md §5` 验证「非目标代表场景中位耗时回退不超过 5%」；
  4. **对照论证不闭合**：`p3_full` 中 `lazy_full`（`0.5666s`）比 `comprehension_full`（`0.3971s`）慢 42.7%，用 C# 原生迭代器对比解释执行的 `for` 循环（`0.6715s`）不能证明 C# 侧融合枚举器无法缩短 `lazy_full` 耗时或分配；同时以「当前 `Where/Select/Take` 不携带可融合元数据」作为不启用理由属于循环论证（`design.md §4` 本身即提议在 Runtime 引入序列计划）。
- **修复建议**：
  使用隔离进程启动与冷编译的热路径基准（如进程内预热循环或 `Old8Lang.Benchmarks`/BDN），同时采集耗时与分配（`B/op`、GC 次数），覆盖代表性规模与执行模式；据此重新评估并固化「是否启用 P3 融合」的客观证据，同时为 P2 补齐非目标代表场景的回归对照数据。

---

### [Low-1] 解析器边界问题：嵌套对象模式语法错误被回退吞并；剩余解构缺少逗号未被拒绝

- **位置**：
  - `Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.PatternMatching.cs:300-331`
  - `Old8Lang.Syntax/LangParser/Parsers/StatementParser.Assignment.cs:156-169`
- **问题描述**：
  1. `PrimaryParser.PatternMatching.cs:305-314` 对 `ParseObjectPattern` 使用宽泛的 `catch (SyntaxError)` 回退到普通表达式解析。若用户书写嵌套了非法列表模式的对象模式（如 `case {a: [..x, y]} -> 1`），原本精确的「剩余捕获必须位于末尾」诊断会被吞掉，转而报出令人困惑的表达式语法错误。
  2. `StatementParser.Assignment.cs:166-169` 在解析标识符后仅做 `if (CurrentToken.Type == LangTokenType.Comma) Expect(Comma);`，未要求元素间必须由 `,` 分隔，导致 `[a ..tail] <- [1, 2]`（缺少逗号）被静默接受。
- **修复建议**：
  1. 仅在 `{` 开头不符合对象模式形态（如字典字面量键为字面量或表达式）时回退，已确认进入对象模式字段子模式后的内部语法错误直接向上抛出；
  2. 在 `ParseArrayDestructuring` 中，标识符后若下一个 token 不是 `,` 且不是 `]`，抛出明确的语法错误。

---

## 3. 已确认通过的检查项

- **解释器直接范围循环快路径（P2 语义）**：
  审阅 `Old8Lang.Runtime/AST/Expression/Advanced/Access/RangeLangValue.cs` 与 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow/ForInStatementRuntimeExtensions.cs` 并运行独立探针验证：
  - `RangeLangValue.CreatePlan` 与 `CreateRange` 共用同一套端点类型校验、步长 `<= 0`（`InvalidOperationError`）及元素数 `> Array.MaxLength`（`OutOfMemoryError`）校验，均在进入循环体前触发；
  - 端点与步长求值顺序及单次求值语义保持不变；
  - 探针验证循环变量闭包捕获、循环体内改写循环变量、外层同名变量行为、`break`/`continue`/`return` 及弃元 `_` 均与先物化到变量的原路径一致。
- **对象模式私有字段访问控制**：
  审阅 `StructuralPatternRuntime.TryGetMember`（解释器 `FieldTable.IsAccessibleFrom(false)`、IL `FieldInfo.IsPublic`、VM `AccessModifier != AccessModifier.Public`），三端均在读取私有/非公有字段时统一抛出 `AttributeError` 而非静默吞掉。
- **新增 Visitor 与程序集边界**：
  - `SpreadElementExpression` 位于 `Old8Lang.Syntax`，已同步更新 `Old8Lang.Syntax/AST/IVisitor.cs` 与四个 Visitor 实现（`TypeInferenceVisitor`、`InterpreterVisitor`、`CompilerVisitor`、`BytecodeVisitor`）；`Old8Lang.CodeGen/visitor-codegen.json` 仅扫描 `Old8Lang.Runtime/AST`，未手改 `IVisitor.generated.cs`；
  - 静态检查程序集依赖：`Syntax` 仅含语法节点，`Runtime` 放共享匹配/解构/展开契约且不引用后端，三后端互不引用，符合 `AGENTS.md` 硬规则 7。
- **字节码格式与往返**：
  未新增字节码指令；结构模式编码为常量池可序列化的 `object?[]` 树（`StructuralPatternDescriptor`），剩余解构与展开复用 `CallNative` + 基础常量，已有 `StructuralPattern_BytecodeRoundTrip_PreservesMatchSemantics` 验证 `.o8c` 落盘与加载。

---

## 4. 未覆盖范围与剩余风险

1. **未在沙箱内重跑 xUnit 全量 / Architecture / 性能档与四套 `run_*_tests.sh`**：
   尝试在沙箱内执行 `dotnet test --no-build` 定向用例时，`vstest.console` 因沙箱限制本地回环连接在 90s 后超时中止（`vstest.console process failed to connect to testhost process`）。因此本次独立验证以**直接源码审查 + `Old8Lang.App.dll` 最小三模式探针实测**为主，xUnit 全量与 Architecture 用例结果仍待修复后在控制门槛阶段重跑确认。
2. **未实测巨量容量溢出分支**：
   `SpreadRuntime.EnsureCapacity` 的 `Array.MaxLength` 溢出保护仅通过代码审查确认逻辑正确（`sourceCount > Array.MaxLength - existingCount` 避免整数溢出），未构造真实超大内存分配测试。
3. **剩余风险**：
   - 修复 High-4（IL 原生结构模式匹配）时需注意：对象/列表模式嵌套与守卫中若含 `await`，也应确认 IL 异步状态机对 `MatchExpression` 的兼容边界；
   - 修复 High-3（解释器/VM 结构模式绑定隔离）时需同时检查 `TuplePattern` 或其他模式是否存在类似外层遮蔽问题（若属已有无关问题，按硬规则 6 记入 `changes/Todo.md` 而不扩大本任务范围）；
   - 修复 High-1 后需核对 IL 下 `List<T>`、`int[]`、`char[]`、`double[]`、`string[]` 等常见强类型容器在 `[...x]` 与 `{...x}` 中的互操作一致性。


---

# 语法增强与性能演进方案：独立代码复审报告（第 2 轮）

## 5. 第 2 轮审阅版本身份

- **复审日期**：2026-12-08
- **基线 HEAD**：`5449a3377ee2910784a8172e50db1ed718373b93`
- **审阅范围**：对应输入指纹 `changes/2026-12-07-语法增强与性能演进方案/review-round2-input.sha256`（74 项），工作区 tracked diff（43 个文件，+1680/-60）及新增源码/测试/基准产物。
- **独立探针环境**：`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`（2026-12-08 14:36 构建），全部临时探针运行完毕后已清理。
- **复审结论**：**不通过（仍有 1 项新增 High 缺陷需修复）**。首轮 8 项问题（High-1 ~ High-6、Medium-1、Low-1）均已实质关闭；但在复审 High-3/High-4 的 IL 遮蔽与恢复路径时，独立探针发现了 **1 项新增 High 级别 IL 代码生成缺陷（`R2-High-1`：`InvalidProgramException`）**。

---

## 6. 首轮 8 项问题逐项复审结论

| 编号 | 状态 | 独立验证依据 |
|---|---|---|
| **High-1** | **已关闭** | 审阅 `SpreadRuntime.cs:62-66` 已补充 `case System.Collections.IList rawList`（含 `EnsureCapacity`）。独立探针 `a <- [0, ...[1~3], 4]; b <- {0, ...['a'~'c'], 'z'}` 在 `-f`/`-il`/`-vm` 均输出 `5,1,3,5,a,z`。 |
| **High-2** | **已关闭** | 审阅 `StructuralPatternRuntime.cs:112-139` 已在 `TryMatchObject` 循环前增加 `IsObjectLike` 类型门。独立探针 `case {}` 对 `42/"hi"/[1,2]/{1,2}/null/{"a":1}/Box(1)` 在 `-f`/`-il`/`-vm` 均一致输出 `other,other,other,other,other,obj,obj`。 |
| **High-3** | **已关闭** | 审阅 `MatchCaseRuntimeExtensions.cs:140`（`manager.SetLocal`）与 `BytecodeVisitor.Expressions.Conditional.cs:158-167, 397-406`（`EnterScope`/`LeaveScope` 遮蔽子作用域）。独立探针覆盖全局 `gx`、函数局部 `x`（有无守卫）、形参 `px`、外层 `const cx`，`-f` 与 `-vm` 均输出 `200,200\|100,100,1,50,50,1,300`（无外层污染）；IL 局部/全局/`const` 隔离正常（IL 形参遮蔽暴露出下方新增 `R2-High-1`）。 |
| **High-4** | **已关闭（新增衍生缺陷见 R2-High-1）** | 审阅 `CompilerVisitor.Expressions.cs:199-201, 346-350, 501-536` 与 `IlMatchRegistry.cs:188-221`：结构模式已在本端 IL 编译，`GuardCondition` 走 `ConditionIlHelper.EmitBoolOperand` 原生生成。独立探针组合测试类方法 `this.threshold`、形参 `limit`、嵌套 `{items: [x, .._]}` 与 IL 函数 `isGood(x)`，`-f`/`-il`/`-vm` 均一致输出 `20,-1`。但本端绑定恢复逻辑存在 `R2-High-1`。 |
| **High-5** | **已关闭** | 审阅 `AsyncExpressionAwaitLowerer.cs:224-225, 268-270, 800-804, 943-960`、`AsyncStateMachineGenerator.cs:689-693` 与 `CompilerVisitor.Statements.cs:1978-1986`。独立探针覆盖 `[1, ...await fetchItems(), 4]`、`[...src, await bump(src)]`、`{0, ...src2, await bump(src2)}`、`[h, ..t] <- [10, await fetchVal(), 30]` 及 `[1, ...null, await later()]`（校验异常短路不调用 `later()`），`-f`/`-il`/`-vm` 均一致输出 `4,1,99,10,99,60,1,0`。 |
| **High-6** | **已关闭** | 审阅 `SymbolTableBuilder.cs:581-585, 646-682, 1020-1022`、`SemanticAnalyzer.cs:956-958, 1052-1053, 1117-1166, 1906-1907, 2050`、`vscode-old8lang/syntaxes/old8lang.tmLanguage.json:337-340` 以及新增测试 `SpreadRestStructuralLanguageSupportTests.cs`（6 项 LSP 诊断/符号测试）与 `BindingsDebugVariableReadTests.cs`（VM 调试器读取剩余解构与结构模式绑定）。 |
| **Medium-1** | **已关闭** | 核实 `artifacts/perf/results/` 原始数据与 `test.md §9–§10`：`HotExecute` 与 `CompilePhases` 分离，覆盖 5 规模（0/1/32/1000/1e6）× 3 后端 + C# 原生对照，采集 `MedianMs`/`MedianAllocatedBytes`/Gen0-2；P2 同构建 A/B（1e6 解释器 +30.8% 耗时 / +22.1% 分配，1000 规模 +20.9% 分配）与干净 HEAD worktree 对照一致，污染样本 `head-baseline2-contaminated/` 已如实隔离保留，5% 耗时门槛受设施噪声限制已诚实披露；P3 按 `design.md §4` 实际实现了线性计划原型并通过 6/6 等价探针，20 个独立进程样本实测分配改善 0.0%（小规模回退 -3.7%~-9.8%）、耗时最高 +11.8%（IL/VM 1e6 回退 -2.1%/-4.1%），未达 15% 门槛而回退原型；全仓 `*.cs` 检索确认 0 处 `O8L_P2_RANGE_DIRECT`/`DirectRangeFastPathEnabled`/`O8L_SEQ_PLAN`/`LazySequencePlan` 残留。 |
| **Low-1** | **已关闭** | 审阅 `PrimaryParser.PatternMatching.cs:74-94, 305-332`（`LooksLikeObjectPattern` 前向判形）与 `StatementParser.Assignment.cs:165-174`（强制 `,` 或 `]`）。独立探针 `-s` 验证：`case {a: [..x, y]} -> 1` 直接报 `列表模式的剩余捕获 '..rest' 必须位于末尾`；`[a ..tail] <- [1, 2]` 直接报 `数组解构元素之间期望 ',' 或 ']'，但得到 DotDot`。 |

### 既有问题与新路径归属核对

核对 `changes/Todo.md` 新增记录，以下项目确属 HEAD `5449a337` 既有行为，未用于掩盖本方案 P4/P5 必须满足的新契约：
- 无剩余捕获的旧 `[a, b]`/`{x: c}` 解构路径 const/槽位问题（新 `[a, ..tail]` 路径已三端通过）；
- `TuplePattern` 在 VM 层的绑定泄漏与 `TypeMatch` 守卫绑定泄漏（新结构模式在三端已隔离）；
- IL 异步状态机不支持 `match` 守卫内 `await`（`TypeMatch` 守卫在 HEAD 即受此限制；`match await expr` 及 P5 的异步展开/剩余解构均已三端通过）。

---

## 7. 第 2 轮新增问题

### [R2-High-1] IL 模式结构模式绑定遮蔽同名类型化函数形参后未恢复 `LocalVarTypes`，导致后续读取形参触发 CLR `InvalidProgramException`

- **严重级别**：High
- **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs:280-294, 317-325, 522-534`
- **问题描述**：
  在 High-4 新增的 IL 本端结构模式绑定路径中（第 522-534 行），代码对每个绑定变量调用 `SaveShadowedLocal(bindingName, shadowedLocals)`，随后写入 `local.AddLocalVar(bindingName, bindingLocal)` 并将 `local.LocalVarTypes[bindingName] = typeof(object)`。
  当模式绑定变量名与当前函数的**类型化形参**（如 `px:int`）同名时：
  1. 形参位于 `local.ArgumentIndices` 而不在 `local.LocalVar` 中，`SaveShadowedLocal`（第 319 行 `local.GetLocalVar(bindingName)`）得到 `null`，因此**没有保存**形参原有的 `LocalVarTypes["px"] = typeof(int)`；
  2. 分支结束后恢复作用域（第 280-294 行）走 `else` 分支执行 `local.RemoveLocalVar("px")`，仅移除了 `LocalVar` 映射，但 **`local.LocalVarTypes["px"]` 仍残留为 `typeof(object)`**（或未恢复为 `typeof(int)`）；
  3. 后续分支（如 `case _ -> px`）或 `match` 之后的代码（如 `px.ToStr()`）通过 `ldarg` 加载的仍是未装箱的 `int32`，但类型推断误以为栈顶是 `object`，省去了 `box int32` 直接发出引用类型调用，运行期触发 CLR `InvalidProgramException`（`Common Language Runtime detected an invalid program.`）。
  注：同一 `SaveShadowedLocal` / 恢复逻辑也影响原生 `PatternType.VariableBinding` / `PatternType.TypeMatch` 遮蔽形参，本轮直接由新结构模式触发。
- **最小复现**：
  ```old8
  func f(v:object, px:int) -> string {
      r3 <- match v {
          case [px, .._] if px > 10 -> px
          case _ -> px
      }
      return r3.ToStr() + "," + px.ToStr()
  }
  PrintLine(f([1, 2], 50))
  ```
- **独立探针验证结果**（`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`）：
  - `-f`：`50,50`
  - `-vm`：`50,50`
  - **`-il`**：`[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`
- **修复建议**：
  在 `CompilerVisitor.Expressions.cs` 中将「保存/恢复 `LocalVar`」与「保存/恢复 `LocalVarTypes`」解耦：
  1. `SaveShadowedLocal` 改为同时记录 `(LocalBuilder? Local, bool HasType, Type? Type)`（即使 `outerLocal` 为 `null`，只要 `local.LocalVarTypes.TryGetValue(bindingName, out var existingType)` 为 `true` 也必须保存）；
  2. 在 `MarkLabel(nextCaseLabel)` 后的恢复循环中：若原 `Local` 非空则 `AddLocalVar` 恢复，否则 `RemoveLocalVar`；随后独立恢复 `LocalVarTypes`——若 `HasType` 为 `true` 则写回 `local.LocalVarTypes[bindingName] = shadowed.Type!`，否则从 `LocalVarTypes` 移除该键；
  3. 在 `SpreadAndRestDestructuringTests` 补充三模式回归用例，覆盖结构模式（含守卫失败与无守卫命中）遮蔽 `int`/`double`/`string` 函数形参并在 `case _` 及 `match` 之后继续使用原形参。

---

## 8. 第 2 轮未覆盖范围与剩余风险

1. **xUnit / Architecture / `run_*_tests.sh` 未在沙箱内重跑**：与首轮相同，`vstest.console` 在沙箱内因本地回环连接限制无法连接 `testhost`，本次未直接重跑 xUnit 全量（7891 项）及 Architecture（74 项），以源码直读与 `Old8Lang.App.dll` 三模式独立探针结果为准；待 `R2-High-1` 修复并复审通过后，由最终门槛阶段在无回环限制环境下全量执行。
2. **剩余风险**：
   - 修复 `R2-High-1` 时建议一并核查：若外层存在 `const` 或 `ReadonlyNames` 同名变量、或在闭包内捕获形参后被结构模式遮蔽，`SaveShadowedLocal` 恢复是否会意外影响其他元数据字典（如 `ReadonlyNames`、`ArgumentIndices`）。


---

# 语法增强与性能演进方案：独立代码复审报告（第 3 轮）

## 9. 第 3 轮审阅版本身份

- **复审日期**：2026-12-08
- **基线 HEAD**：`5449a3377ee2910784a8172e50db1ed718373b93`
- **审阅范围**：输入指纹 `changes/2026-12-07-语法增强与性能演进方案/review-round3-input.sha256`（78 项），聚焦 `R2-High-1` 修复（`CompilerVisitor.Expressions.cs`、`SpreadAndRestDestructuringTests.cs`、`TestFiles/*/param_shadow.old8`）以及作者归入 `changes/Todo.md` 的关联项对新结构模式契约的影响。
- **独立探针环境**：`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`，全部临时探针运行完毕后已清理。
- **复审结论**：**不通过（仍有 2 项 High 缺陷需修复）**。`R2-High-1` 本身（非捕获形参的 `LocalVar` 与 `LocalVarTypes` 独立保存/恢复）已关闭；但对作者归为「HEAD 既有」的关联项做独立探针核验后，确认其中 **2 项在 IL 模式下直接破坏本方案新增对象/列表结构模式的绑定隔离、守卫与结果契约（且分别触发 CLR `InvalidProgramException` 与运行期 `InvalidCastException`）**，不能仅因旧模式存在同类局限而放过新路径。

---

## 10. R2-High-1 与元数据检查结论

| 检查项 | 状态 | 独立验证依据 |
|---|---|---|
| **R2-High-1**（非捕获带注解形参遮蔽恢复） | **已关闭** | 审阅 `CompilerVisitor.Expressions.cs:225, 282-310, 333-350`：`shadowedLocals` 改为 `(LocalBuilder? Local, bool HasType, Type? Type)`，独立保存并恢复 `LocalVar` 与 `LocalVarTypes`，覆盖原无槽位但有类型条目的带注解形参，也覆盖 `else` 分支清类型。独立运行 `TestFiles/CompilerTests/param_shadow.old8`，`-f`/`-il`/`-vm` 均输出完全一致的 12 行（覆盖 `int`/`double`/`string` 形参、守卫命中/失败、后续 `case` 与 `match` 后读取、对象内嵌列表 `{items: [px, .._]}`、`const` 同名 `cx=300`）。 |
| **`ReadonlyNames` / `ArgumentIndices` 污染检查** | **通过** | `SaveShadowedLocal` 与恢复逻辑仅读写 `LocalVar` 与 `LocalVarTypes`，未修改 `ReadonlyNames` 与 `ArgumentIndices`。 |
| **VM 变量/类型绑定遮蔽与类型守卫空栈**（`Todo.md`） | **确属无关既有缺陷** | 仅涉及既有 `PatternType.VariableBinding`（`case px -> px`）与 `PatternType.TypeMatch`（`case px:int if ...`）；新增 `PatternType.Object`/`PatternType.List` 在 VM 端使用 `EnterScope`/`LeaveScope` 独立遮蔽，所有探针均通过，记入 `Todo.md` 合理。 |
| **IL 捕获优先于局部导致同名闭包遮蔽失败**（`Todo.md`） | **不接受归为无关既有（升级为 `R3-High-1`）** | 独立探针证实：在新增列表/对象结构模式中遮蔽被闭包捕获的同名形参或局部变量，在 `-il` 下直接触发 **CLR `InvalidProgramException`**，而 `-f`/`-vm` 均正常返回预期值。 |
| **IL `match` 结果类型早期统一忽略结构模式遮蔽**（`Todo.md`） | **不接受归为无关既有（升级为 `R3-High-2`）** | `TypeInferenceVisitor.VisitMatchExpression` 未同步处理新增 `PatternType.Object`/`PatternType.List` 绑定（`design.md §7` 明确要求同步 `TypeInferenceVisitor`），导致新结构模式遮蔽类型化形参并返回动态元素时在 `-il` 抛 **`InvalidCastException`**，`-f`/`-vm` 正常。 |

---

## 11. 第 3 轮剩余/新增问题

### [R3-High-1] IL 结构模式绑定遮蔽被闭包捕获的同名形参或局部变量时触发 CLR `InvalidProgramException`

- **严重级别**：High
- **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs:53-63, 280-310, 333-350, 522-536`
- **问题描述**：
  当外层函数的形参（如 `px:int`）或局部变量（如 `x <- 60`）被闭包（`get <- () -> px`）捕获时，该变量会登记在 `LocalManager.SharedCapturedLocals` / `CapturedLocals` 中。
  在新增结构模式分支（`case [px, .._] if px > 10 -> px` 或 `case {x: x} if x > 10 -> x`）内：
  1. `EmitNativeMatchCaseCheckAndBind` 将 `px` 写入 `LocalVar` 并把 `LocalVarTypes["px"]` 设为 `typeof(object)`，但 `SaveShadowedLocal` **未屏蔽** `SharedCapturedLocals` / `CapturedLocals` 中的同名条目；
  2. `CompilerVisitor.VisitLangId`（第 53-63 行）先于 `GetLocalVar` 查找捕获变量，导致守卫与结果表达式没有读取结构模式绑定槽位，反而加载了外层捕获的 `int` 单元；
  3. 与此同时，`TypeInferenceVisitor` 按 `LocalVarTypes["px"] == typeof(object)` 推断类型，造成 IL 求值栈类型（`int32`）与发射指令（按 `object` 处理）不匹配，运行期直接触发 **CLR `InvalidProgramException`**。
  4. 本轮作者在 `param_shadow.old8:56` 中将绑定名改写为 `q` 绕过了该缺陷，但 `design.md §5` 明确要求新结构模式变量在本分支守卫与结果内遮蔽外层同名绑定且三端一致，不能以旧模式亦有此问题为由豁免。
- **最小复现 1（捕获形参）**：
  ```old8
  func closureShadow(v:object, px:int) -> string {
      get <- () -> px
      r <- match v {
          case [px, .._] if px > 10 -> px
          case _ -> -1
      }
      return r.ToStr() + "," + px.ToStr() + "," + get().ToStr()
  }
  PrintLine(closureShadow([99, 4], 60))
  PrintLine(closureShadow([5, 4], 60))
  ```
- **最小复现 2（捕获局部变量 + 对象模式）**：
  ```old8
  func closureLocalShadow(v:object) -> string {
      x <- 60
      get <- () -> x
      r <- match v {
          case {x: x} if x > 10 -> x
          case _ -> -1
      }
      return r.ToStr() + "," + x.ToStr() + "," + get().ToStr()
  }
  PrintLine(closureLocalShadow({"x": 99}))
  PrintLine(closureLocalShadow({"x": 5}))
  ```
- **独立探针验证结果**（`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`）：
  - 复现 1：`-f` 与 `-vm` 均输出 `99,60,60` / `-1,60,60`；**`-il` 抛 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`**
  - 复现 2：`-f` 与 `-vm` 均输出 `99,60,60` / `-1,60,60`；**`-il` 抛 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`**
- **修复建议**：
  在 `SaveShadowedLocal` 与 `MarkLabel(nextCaseLabel)` 恢复路径中，一并临时保存、隐藏并恢复同名 `SharedCapturedLocals` 与 `CapturedLocals` 条目（可在 `LocalManager` 暴露轻量 `TryDetachCaptured(name, out ...)` / `RestoreCaptured(name, ...)` 辅助方法），确保在结构模式分支守卫与结果表达式编译期间 `VisitLangId` 正确解析到模式绑定的 `LocalVar`，分支结束后原样恢复捕获映射；并把上述两个同名闭包遮蔽用例纳入 `param_shadow.old8` 与 `SpreadAndRestDestructuringTests` 三模式回归。

---

### [R3-High-2] `TypeInferenceVisitor.VisitMatchExpression` 未感知结构模式绑定遮蔽，动态元素在 IL 模式抛 `InvalidCastException`

- **严重级别**：High
- **位置**：
  - `Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs:1424-1441`
  - `Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs:166`
- **问题描述**：
  `CompilerVisitor.VisitMatchExpression` 在第 166 行先调用 `node.Accept(new TypeInferenceVisitor(local))` 计算整个 `match` 的汇合结果类型 `matchResultType`。
  而 `TypeInferenceVisitor.VisitMatchExpression`（第 1434-1436 行）直接对每个 `matchCase.ResultExpression` 做类型推断，**完全没有将新增 `PatternType.Object` / `PatternType.List` 的模式绑定变量临时注册为 `typeof(object)`**（违反 `design.md §7`「同步 TypeInferenceVisitor」）。
  当结构模式绑定与外层类型化形参/变量（如 `ps:string`）同名且分支返回该绑定时：
  1. `TypeInferenceVisitor` 误把 `case [ps, .._] -> ps` 推断为外层形参类型 `typeof(string)`，`matchResultType` 统一为 `typeof(string)`；
  2. IL 发射端随后把运行期类型为 `object` 的动态列表元素强转（`castclass string`），导致合法的动态负载（如 `[1, 2]`）在 `-il` 运行期崩溃，而 `-f` 与 `-vm` 均正常返回 `"1,orig"`。
- **最小复现**：
  ```old8
  func listStr(v:object, ps:string) -> string {
      r <- match v {
          case [ps, .._] -> ps
          case _ -> ps
      }
      return r.ToStr() + "," + ps
  }
  PrintLine(listStr([1, 2], "orig"))
  ```
- **独立探针验证结果**（`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`）：
  - `-f`：`1,orig`
  - `-vm`：`1,orig`
  - **`-il`**：`[RUNTIME_ERROR] Unable to cast object of type 'System.Int32' to type 'System.String'.`
- **修复建议**：
  在 `TypeInferenceVisitor.VisitMatchExpression` 中遍历 `node.Cases` 推断各分支 `ResultExpression` 类型时，对 `PatternType.Object` / `PatternType.List` 分支先通过 `StructuralPatternRuntime.CollectBindingNames` 收集绑定名，临时在 `local.LocalVarTypes` 中将其遮蔽为 `typeof(object)`（与实际 IL 绑定类型一致），推断完该分支后立即恢复原 `LocalVarTypes` 状态；补充 `listStr([1, 2], "orig")` 及对象模式动态负载的三模式回归测试。

---

## 12. 第 3 轮未覆盖范围与剩余风险

1. 与前两轮一致，因沙箱环境限制 `vstest.console` 回环连接，本次未在沙箱内重跑 xUnit 全量（7893 项）与 Architecture（74 项）；上述 `R3-High-1` 与 `R3-High-2` 均已由 `Old8Lang.App.dll` 独立三模式探针直接复现证实。
2. 修复 `R3-High-1` 与 `R3-High-2` 后（均仅需少量定向修改，不涉及大范围重构），进入第 4 轮复审即可验证全部三端契约闭环。


---

# 语法增强与性能演进方案：独立代码复审报告（第 4 轮）

## 13. 第 4 轮审阅版本身份

- **复审日期**：2026-12-08
- **基线 HEAD**：`5449a3377ee2910784a8172e50db1ed718373b93`
- **审阅范围**：输入指纹 `changes/2026-12-07-语法增强与性能演进方案/review-round4-input.sha256`（80 项），聚焦 `R3-High-1`/`R3-High-2` 修复（`LocalManager.cs`、`CompilerVisitor.Expressions.cs`、`TypeInferenceVisitor.ExpressionsAndValues.cs`、`TestFiles/*/param_shadow.old8`、`SpreadAndRestDestructuringTests.cs`、`changes/Todo.md`）及完整标识符遮蔽/恢复链检查。
- **独立探针环境**：`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`，临时探针运行完毕后已清理。
- **复审结论**：**不通过（仍有 1 项 High 缺陷需修复）**。`R3-High-1` 与 `R3-High-2` 均已实质关闭（第 3 轮全部原样探针、组合探针、嵌套 `match` 与 `param_shadow.old8` 三模式完全一致）；但在核对 `TypeInferenceVisitor` 与 `CompilerVisitor` 的 `NarrowedVarTypes` 同步时，发现 **`CompilerVisitor` 遗漏了对流敏感窄化类型 `NarrowedVarTypes` 的临时遮蔽与恢复（`R4-High-1`）**，已由独立三模式探针直接复现。

---

## 14. R3-High-1 / R3-High-2 复审结论

| 编号 | 状态 | 独立验证依据 |
|---|---|---|
| **R3-High-1**（IL 结构模式遮蔽同名闭包捕获单元） | **已关闭** | 审阅 `LocalManager.cs:554-568`（`DetachCapturedLocal`/`RestoreCapturedLocal`）与 `CompilerVisitor.Expressions.cs:230-321, 366-395`（`try/finally` 内按 `CollectBindingNames` 摘除并恢复 `SharedCapturedLocals`/`CapturedLocals`）。原样复跑第三轮探针 `closureShadow([99,4],60)`/`([5,4],60)`、`closureLocalRW({"x":99})`/`({"x":5})`（含 `match` 后闭包 `set(70)` 读写）、嵌套 `match` 同名捕获 `nestedMatchCaptured([3,10],60)`/`([3,2],60)`，三模式均输出完全一致的 `99,60,60` / `-1,60,60` / `99,70,70` / `-1,70,70` / `10,60,60` / `3,60,60`；`param_shadow.old8` 已移除 `q` 重命名规避，18 行输出三模式逐行一致。 |
| **R3-High-2**（`TypeInferenceVisitor` 结构模式结果类型推断） | **已关闭** | 审阅 `TypeInferenceVisitor.ExpressionsAndValues.cs:1435-1496`：逐 `case` 在 `try/finally` 内保存并临时移除 `LocalVar`/`NarrowedVarTypes`、将 `LocalVarTypes[name]` 置为 `typeof(object)` 后推断 `ResultExpression`，再完整恢复；且经全仓检索确认 `TypeInferenceVisitor` 不读取 `CapturedLocals`/`SharedCapturedLocals`。原样复跑 `listStr([1,2],"orig")` 与组合探针 `capturedStrIntPayload([1,2],"orig")`（被闭包捕获的 `string` 形参 + 动态 `int` 负载），三模式均一致输出 `1,orig` 与 `1,orig,orig`。 |
| **`changes/Todo.md` 分类更正** | **已核实** | R3-High-1/R3-High-2 两项已更正标记为 `[x]` 已修复并附验证入口；VM 纯变量/类型绑定与类型守卫空栈仍作为无关既有缺陷保留在 Todo。 |

---

## 15. 第 4 轮新增问题

### [R4-High-1] IL 模式结构模式绑定遮蔽流敏感窄化变量（`if (x is int)`）时未临时清除 `NarrowedVarTypes`，发射端强转导致 `InvalidCastException`

- **严重级别**：High
- **位置**：`Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs:71-76, 282-320, 343-360`
- **问题描述**：
  在 `R3-High-2` 修复中，`TypeInferenceVisitor.ShadowStructuralPatternBindings` 已经正确保存、临时移除并恢复了 `local.NarrowedVarTypes`；但 **`CompilerVisitor.Expressions.cs` 的 `SaveShadowedLocal` 与恢复循环仅处理了 `LocalVar` 与 `LocalVarTypes`，遗漏了 `local.NarrowedVarTypes`**。
  当外层通过 `if (x is int)` 将 `x:object` 窄化为 `NarrowedVarTypes["x"] = typeof(int)`，并在分支内用结构模式 `case [x, .._] -> x` 遮蔽同名变量 `x` 时：
  1. `TypeInferenceVisitor` 推断 `matchResultType` 时正确移除了 `NarrowedVarTypes["x"]`，得到 `typeof(object)`；
  2. 但在 `CompilerVisitor` 发射 `case [x, .._] -> x` 的结果表达式时，`VisitLangId("x")`（第 72-76 行）仍命中残留的 `local.NarrowedVarTypes["x"] == typeof(int)`，对动态绑定槽（`typeof(object)`）发出 `unbox.any int32`；
  3. 当列表元素为非 `int` 值（如 `"hello"`）时，`-il` 运行期抛出 `InvalidCastException`，而 `-f` 与 `-vm` 均正常输出 `"hello,42"`。
- **最小复现**：
  ```old8
  func narrowedShadow(x:object, v:object) -> string {
      if (x is int) {
          r <- match v {
              case [x, .._] -> x
              case _ -> x
          }
          return r.ToStr() + "," + x.ToStr()
      }
      return "no"
  }
  PrintLine(narrowedShadow(42, ["hello"]))
  ```
- **独立探针验证结果**（`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`）：
  - `-f`：`hello,42`
  - `-vm`：`hello,42`
  - **`-il`**：`[RUNTIME_ERROR] Unable to cast object of type 'System.String' to type 'System.Int32'.`
- **修复建议**：
  在 `CompilerVisitor.Expressions.cs` 的 `shadowedLocals` 记录与 `SaveShadowedLocal` / 恢复循环中同步加入 `NarrowedVarTypes`（与 `TypeInferenceVisitor.ShadowStructuralPatternBindings` 保持对称）：
  1. 遮蔽记录扩展为 `(LocalBuilder? Local, bool HasType, Type? Type, bool HasNarrowed, Type? Narrowed)`；
  2. `SaveShadowedLocal` 保存 `local.NarrowedVarTypes.TryGetValue(bindingName, out var outerNarrowed)`，并在绑定写入时执行 `local.NarrowedVarTypes.Remove(bindingName)`；
  3. 在 `MarkLabel(nextCaseLabel)` 后的恢复循环中，若 `shadowed.HasNarrowed` 为 `true` 则写回 `local.NarrowedVarTypes[bindingName] = shadowed.Narrowed!`，否则移除；
  4. 将 `narrowedShadow(42, ["hello"])`（含守卫失败回退 `case _ -> x` 仍保留窄化语义）纳入 `param_shadow.old8` 与 `SpreadAndRestDestructuringTests` 三模式回归。

---

## 16. 第 4 轮未覆盖范围

1. 因沙箱环境限制 `vstest.console` 回环连接，本次未在沙箱内重跑 xUnit 全量（7894 项）与 Architecture（74 项）；上述 `R3-High-1`/`R3-High-2` 验证及 `R4-High-1` 复现均由 `Old8Lang.App.dll` 独立三模式探针直接证实。
2. 经完整审阅 `CompilerVisitor.VisitLangId`（第 1-115 行）全部名称解析路径，补齐 `NarrowedVarTypes` 遮蔽/恢复后，IL 结构模式绑定与外层局部/形参/捕获/窄化元数据的全部交互即完整闭环。


---

# 语法增强与性能演进方案：独立代码复审报告（第 5 轮 · 终审通过）

## 17. 第 5 轮审阅版本身份

- **复审日期**：2026-12-08
- **基线 HEAD**：`5449a3377ee2910784a8172e50db1ed718373b93`
- **审阅范围**：输入指纹 `changes/2026-12-07-语法增强与性能演进方案/review-round5-input.sha256`，聚焦 `R4-High-1` 修复、全量 `VisitLangId` 遮蔽元数据加固（`NarrowedVarTypes`、`SharedCapturedLocals`/`CapturedLocals` 推广、异步状态机计数遮蔽窗口 `BeginShadowVariables`/`EndShadowVariables`/`IsVariableShadowed`、`TypeInferenceVisitor` 推广）以及新旧模式回归。
- **独立探针环境**：`Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`，全部临时探针运行完毕后已清理。
- **复审结论**：**通过（0 剩余问题，可进入最终整体测试门槛）**。首轮 8 项、`R2-High-1`、`R3-High-1`、`R3-High-2` 与 `R4-High-1` 全部关闭，未发现新的本方案缺陷。

---

## 18. R4-High-1 与关联加固审计结论

| 检查项 | 状态 | 独立验证依据 |
|---|---|---|
| **R4-High-1**（`NarrowedVarTypes` 独立保存/移除/恢复） | **已关闭** | 审阅 `CompilerVisitor.Expressions.cs:230, 278, 325-338, 363-373, 481, 555, 575, 621`：`shadowedLocals` 独立记录 `(Local, HasType, Type, HasNarrowed, Narrowed)`，全部绑定发布点统一 `NarrowedVarTypes.Remove(name)`，分支结束按原状态还原。独立运行 `TestFiles/CompilerTests/param_shadow.old8`（含原样 `narrowedShadow(42, ["hello"])` 及列表/对象/嵌套窄化用例），`-f`/`-il`/`-vm` 均输出 29 行且内容 MD5 逐字节一致（`8af3631825810a5ccc05c405b0993629`）。 |
| **异步遮蔽计数窗口**（`BeginShadowVariables`/`EndShadowVariables`/`IsVariableShadowed`） | **通过** | 审阅 `IAsyncStateMachineGenerator.cs:32-38` 与 `AsyncStateMachineGenerator.cs:55-77, 1002, 1040`（全仓唯一实现）：使用按名引用计数（`depth + 1` / `depth - 1`），`CompilerVisitor.VisitMatchExpression:238, 296` 在 `try/finally` 中成对调用，`VisitLangId:37, 49` 在窗口内跳过删除有效性检查、提升字段加载与 `Globals` 槽位。独立探针 `asyncNestedShadow`（`async func` 内双层嵌套 `match` 两次遮蔽同一提升形参 `px`，depth 0→1→2→1→0，分支后 `await` 再读 `px`）与 `asyncGlobalShadow`（遮蔽顶层全局 `topG` 含守卫命中/失败与 `await` 后读取）在 `-f`/`-il`/`-vm` 均一致输出 `10,60` / `3,60` / `60,60` / `7,100` / `100,100`。 |
| **捕获遮蔽与 `TypeInferenceVisitor` 推广** | **通过** | `DetachCapturedLocalsForCase`（`try/finally` 配对 `RestoreCapturedLocals`）与 `TypeInferenceVisitor.VisitMatchExpression` 逐分支遮蔽推广至 `VariableBinding`/`TypeMatch`/`Tuple`/`Object`/`List`。独立探针 `existingPatterns` 验证既有 `case x:int -> x + 1`、`case (a, b) -> a + b`、`case [0~10] -> "small"` 在 `-f`/`-il`/`-vm` 均一致输出 `10,7,small` 与 `0,7,big`，无回归。 |

### 顺带观察到的无关既有缺陷（不阻塞本方案）

在组合探针中发现：IL 模式下即使**完全不含 `match`**，若变量同时被闭包捕获且进入 `if (x is int)` 窄化分支（如 `func noMatch(x:object) -> string { get <- () -> x; if (x is int) { return (x + 2).ToStr() + "," + get().ToStr() }; return "no" }`），`VisitLangId:53-57` 的 `EmitLoadSharedCapturedLocalGuarded` 未应用 `NarrowedVarTypes` 拆箱，导致 `x + 2` 读出装箱对象地址（`527242978,42`）。该问题与本方案无关，属于 HEAD 既有 IL 闭包+窄化交互缺陷，可按需补记至 `changes/Todo.md`。

---

## 19. 终审总结与未覆盖范围

1. **审核累计闭环**：第 1 轮 8 项（High-1 ~ High-6、Medium-1、Low-1）、第 2 轮 1 项（`R2-High-1`）、第 3 轮 2 项（`R3-High-1`/`R3-High-2`）、第 4 轮 1 项（`R4-High-1`），共 **12 项审核问题全部关闭，剩余问题数 0**。
2. **未在沙箱内执行的最终测试门槛**：因沙箱限制 `vstest.console` 回环连接，全量 xUnit（7896 项）、Architecture（74 项）、`TestFiles/run_{syntax,interpreter,compiler,vm}_tests.sh` 四套脚本与完整性能档按 `execution.md` 交由最终整体测试门槛阶段在完整环境中冻结代码后统一执行并记录。
3. **结论**：代码审核通过，**可进入最终整体测试阶段**。
