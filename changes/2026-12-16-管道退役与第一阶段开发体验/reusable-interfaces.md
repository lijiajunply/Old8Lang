# 第一阶段可复用接口清单（供方案二）

本清单只收集当前 change 已落地、三模式可复用且不依赖单一后端的接口；不包含范围外的异常增强或 VM 优化。所有条目均对应本 change 的实现与证据。

## 1. 惰性序列（A1/M1）

共享描述与运行时：

- `Old8Lang.Runtime.LazySequenceCatalog`
  - `LazySequenceOperationDescriptor(Name, ParameterNames, MinParameterCount, MaxParameterCount, IsTerminal, ReturnShape, Documentation, RequiresPredicate)`
  - 操作：`AsLazy`、`Where(predicate)`、`Select(selector)`、`SelectMany(selector)`、`Take(count)`、`Skip(count)`、`ToList()`、`Any(predicate?)`、`Fold(accumulator)`、`ForEach(action)`。
  - `GlobalParameterNames(name)` 返回 `["source", ...]`；`TryGet` / `Get`。
- `Old8Lang.Runtime.LazySequenceLanguageRuntime`、`LazySequenceInstanceRuntime`
  - `AsLazy` 接受列表、数组、范围、同步生成器与惰性序列（幂等）；建链不执行回调；可重复来源每次消费重算，单次来源二次消费报 `INVALID_OPERATION_ERROR`。
  - `Take(0)` 不读取上游；`Where` 谓词须为 bool；`Fold` 空序列报错；`Any()` 省略谓词判非空，命中即短路。
- 实例方法入口：`Old8Lang.Runtime.InstanceMethods.Implementations.LazySequence`
  - `LazySequenceInstanceMethodBase`、`AsLazyInstanceMethod`、`LazySequenceOperationInstanceMethod`，同时实现解释器、IL 原生值桥与 VM 原生对象路径。
- 类型：`LazySequenceLangValue`（解释器）、`NativeLazySequenceValue`（IL/VM 共享原生值）；全局函数旧签名保持不变。

## 2. 异步序列（A2/M2）

共享描述与运行时：

- `Old8Lang.Runtime.AsyncSequenceCatalog`
  - `AsyncSequenceOperationDescriptor(Name, ParameterNames, MinParameterCount, MaxParameterCount, IsTerminal, ReturnShape, Documentation)`
  - 操作：`AsAsync()`、`ParallelMap(callback, concurrency, capacity, ordered)`、`Buffer(capacity)`、`WithCancellation(token)`、`ToListAsync()`、`ForEachAsync(action)`。
  - 全局形式参数首项固定为 `source`，签名保持旧全局函数。
- `Old8Lang.Runtime.AsyncSequenceLanguageRuntime`、`AsyncSequenceInstanceRuntime`
  - `concurrency`/`capacity` 必须大于 0；回调必须返回任务；创建只建链不调度。
  - 每次消费建立独立会话；`ordered` 决定交付顺序；首个回调故障取消整条流水线并保留原异常；外部取消单独上报；清理异常不覆盖主故障。
  - 只关闭自建 Channel，不关闭调用方传入的外部 Channel；`WithCancellation` 不接管外部令牌生命周期。
- 实例方法入口：`Old8Lang.Runtime.InstanceMethods.Implementations.AsyncSequence`
  - `AsyncSequenceInstanceMethodBase`、`AsAsyncInstanceMethod`、`AsyncSequenceOperationInstanceMethod`。
- 类型：`AsyncSequenceLangValue`（解释器）、`NativeAsyncSequenceValue`（IL/VM）；异步生成器单次消费经 `IAsyncSequenceProvider` 守卫（IL `IlAsyncGeneratorStream`、VM `BytecodeAsyncGeneratorLangValue`/`BytecodeAsyncStreamLangValue`）。

## 3. 文本、格式与安全转换（D6/D8/D9）

- `Old8Lang.Runtime.CommonTextRuntime`
  - 转换：`ParseIntOrNull(string?)`、`ParseDoubleOrNull(string?)`、`ParseBoolOrNull(string?)`
  - 文本：`IsBlank(string)`、`RemovePrefix(value, prefix)`、`RemoveSuffix(value, suffix)`、`SubstringBefore(value, separator, position)`、`SubstringAfter(value, separator, position)`、`Lines(string)`、`Indent(value, count, position)`、`Truncate(value, maxLength, position)`
  - 格式：`FormatObject(object? value, string? format, int? alignment, SourcePosition position)`、`FormatTemplatePart(object? value, string? format, int alignment, int line, int column)`、`Wrap(object?)`
  - 规则：固定 InvariantCulture；整数仅十进制 32 位范围且拒绝分组/下划线；浮点拒绝 NaN/Infinity/非有限溢出；布尔仅大小写无关 true/false；`Truncate` 按字素簇；`Indent`/`Truncate` 负数报 `ARGUMENT_ERROR`。
- `StringMethodsRuntime` / `CommonStringMethod`
  - 实例方法：`ToIntOrNull`、`ToDoubleOrNull`、`ToBoolOrNull`、`TryToInt`、`TryToDouble`、`TryToBool`、`IsBlank`、`EqualsIgnoreCase`、`ContainsIgnoreCase`、`RemovePrefix`、`RemoveSuffix`、`SubstringBefore`、`SubstringAfter`、`Lines`、`Indent`、`Truncate`。
  - 返回约定：`To*OrNull` 失败返回语言 null；`TryTo*` 返回 `(bool, 值或 null)` 二元组；`Lines` 返回 `list<string>`。
- `CommonStringNullCheckFunction`
  - 全局 `IsNullOrEmpty(value)` / `IsNullOrWhiteSpace(value)`，仅接受 string 或 null，否则 `TYPE_ERROR`。
- 模板 AST/解析：
  - `Old8Lang.AST.Expression.TemplateFormatSpec(Format, Alignment, Position)`；`StringTemplateValue.FormatSpecs`、`IsRaw`。
  - `PrimaryParser.StringTemplate.cs` 仅对插值顶层拆分对齐/格式；格式字母后精度 0–99，宽度绝对值 ≤ 4096，越界/非法说明符解析期 `SYNTAX_ERROR`，类型不匹配运行期 `TYPE_ERROR`。
  - 原始字符串 `"""…"""` / 原始模板 `$"""…"""` 保留 `LiteralKind.RawString`，DSL 原文块 `dsl id """…"""` 不走去缩进/规范化/插值。

## 4. 字典安全操作（D10）

`Old8Lang.Runtime.InstanceMethods.Implementations.Dictionary.DictSafeMethods`：

- `GetOrNull(key)`：缺失或存 null 均返回 null。
- `TryGetValue(key)`：返回 `(found, value 或 null)`。
- `TryAdd(key, value)`：不存在插入并 true；已存在（含值为 null）不覆盖并 false。
- `TryRemove(key)`：返回 `(removed, 旧值或 null)`。
- `GetOrAdd(key, factory)`：缺失才调用零参 factory；已存在（含值为 null）不调用；factory 抛异常不插入；同键重入保留先写入值。
- `DictionarySafeRuntime.TryFind`、`CreateTuple`、`CreateVmTuple` 为跨后端共享辅助；旧 `GetOrElse(key, default)` / `TryGet(key, default)` 双参语义保持不变。

## 5. 名称、模式与解析元数据（D4/D5/D7）

- `Old8Lang.Runtime.NameOfResolver`：仅解析可见名字、导入、类/继承/混入/接口成员及待处理类语法，不执行 getter 或用户函数；失败时报名字错误（解释期/编译期按模式）。
- `NameOfExpression` + `PrimaryParser.NameOf.cs`：上下文语法仅接受名字或可证明点链；存在用户函数 `nameof` 时回退普通调用；丢弃 `_`。
- `IfPatternRuntime` / `IfPatternRegistry` / `PatternConditionExpression` / `PrimaryParser.IfPattern.cs`：if/elif 条件模式绑定类型、对象、列表；成功前绑定写入临时环境失败不泄漏；or/xor/否定/分支外读取在解析期拒绝。
- `FunctionSyntax` 表达式体字段：`IsExpressionBody`、`ArrowPosition`、`ExpressionBodyPosition`、`ExpressionBodyEndPosition`，供断点、格式化与 LSP 复用。
- `IndexExpression.IsSafe` 与 `TokenEnumCompatibilityTests` 固定的 token 数值锚点；`LangTokenType.Pipeline` 槽位保留为 `ReservedToken`，新增 token 只追加在 `RawString` 之后，避免遗留字节码编号漂移。

## 6. 复用时必须保持的约束

- 共享契约放 `Old8Lang.Runtime`，解析元数据放 `Old8Lang.Syntax`；三后端互不引用，官方模块由 `Old8Lang.Hosting` 组合根注册。
- 实例方法需同时覆盖解释器、IL 生成/原生值桥、VM 原生对象路径；新增命名参数顺序处理复用 `IIlNamedArgumentSourceOrderInstanceMethod` / `InstanceMethodArgumentBinder`。
- 新增 `list`/`async` 序列操作应同时更新 `LazySequenceCatalog`/`AsyncSequenceCatalog` 与 `SequenceEditorSupport`，保证补全、悬停、签名帮助和 `await` 解包一致。
