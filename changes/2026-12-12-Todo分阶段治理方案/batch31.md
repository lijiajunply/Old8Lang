# 第三十一批：类成员 `function` 解析期拒绝 + 解释器多余实参守卫（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1975 | `public static function f()` 中的 `function` 被解析成伪静态字段，方法退化为实例方法 | `ClassParser` 在类成员位置检测到标识符 `function` 后跟标识符时直接抛 `SYNTAX_ERROR`（「类成员声明不支持 'function'，请改用 'func'」），不再落入「带修饰符的未初始化字段」分支。合法写法只有 `func f(...)` 与省略 `func`。 |
| 863 | `d.Keys(1)`、`i.ToString("X")` 等非 Vector 路径在解释器静默忽略多余实参 | `DictionaryLangValue.Dot` 的 `Keys`/`Values` 特判在 `a.Ids.Count > 0` 时抛 `ArgumentError`；`Instance.Dot` 的反射兜底按形参元数校验（静态方法扣除 `this`），删除原先「按形参个数截断多余实参」的循环。 |

## 2. 证据

**探针（`/tmp/b31/`）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `fn_keyword.old8` | `public static function f()` 类成员 | `SYNTAX_ERROR 类成员声明不支持 'function'` | 同左 | 同左 |
| `keys_extra.old8` | `d.Keys(1)` | `ARGUMENT_ERROR 期望最多 0 个参数` | 编译期「方法 'Keys' 未找到」 | `METHOD_NOT_FOUND_ERROR` |
| `tostring_x.old8` | `i.ToString("X")` | `ARGUMENT_ERROR 期望最多 0 个参数` | `NULL_REFERENCE_ERROR`（宿主 NRE） | `2A`（CLR `ToString(string)` 重载） |
| `equals_extra.old8` | `i.Equals(42, 1)` | `ARGUMENT_ERROR 期望最多 1 个参数` | 静默 `false` | 裸 `Parameter count mismatch.` |

`fn_keyword` 三模式逐列一致；`keys_extra` 三模式均拒绝但错误码不同（既有分派差异）。`tostring_x`/`equals_extra` 的 IL/VM 口径差异与解释器无关，登记到 `changes/Todo.md`「批次 31 探针顺带发现」。

**回归**

- `tests/Old8Lang.Tests.Parser/Diagnostics/ParserErrorTests.cs` 新增 `Parser_ClassMemberWithFunctionKeyword_ThrowsSyntaxError`（3 例：`public static function`、`public function`、`function`）。
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/FunctionKeywordMemberRejectedTests.cs`：4 种修饰符组合在解释器/IL/VM 三入口均为 `SyntaxError`；`ValidFuncDeclaration_StillParsesAndRunsInAllModes` 验证合法 `func` 声明三模式可运行（静态调用写在类外，类内显式 `A.f()` 的 IL 限制另记 Todo）。
- `tests/Old8Lang.Tests.Backends/Compiler/Collections/ExtraArgumentRejectionCrossModeTests.cs`：3 例（Keys/Values 多余实参三模式拒绝、`ToString` 解释器拒绝、零参形态三模式正常）。
- 语料 `tests/TestFiles/Parser/Syntax/class_member_function_keyword_error.old8`；`resource-index.json` 已刷新。
- `GenericStaticMemberCrossModeTests` 里误用的 `public function poke()` 改为 `public func poke()`，该用例恢复为真实语法。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~FunctionKeywordMemberRejectedTests|FullyQualifiedName~GenericStaticMemberCrossModeTests|FullyQualifiedName~ExtraArgumentRejectionCrossModeTests"`：12/12 通过。

`dotnet test tests/Old8Lang.Tests.Parser -c Release --filter "FullyQualifiedName~ParserErrorTests"`：15/15 通过。

## 3. 门禁

见 test.md §8.66。

## 4. 遗留

- `ToString("X")`、`Equals(42,1)` 的 IL/VM 口径差异（宿主 NRE、静默忽略、裸参数个数异常）记入 `changes/Todo.md`。
- 类体内显式 `A.f()` 调用同类静态方法在 IL 报 `NotSupportedException`、裸静态名在 VM 报 `NAME_ERROR`，记入 `changes/Todo.md`。
