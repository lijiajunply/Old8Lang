# 批 11：IL group join 分组对象不暴露 Length / Count

工作树：`agent-general-purpose-batch11`（基线 `f539f4e3`）。探针目录：`/tmp/o8probe-b11/`。
全部 `-il` 探针 JIT 执行通过（无 `IL001` / InvalidProgram）。

## 1. 复现与修复后对照

探针 `gj_len.old8` / `gj_cnt.old8` / `gj_into.old8`（`a={1,2,3,4}`、`b={2,4,4,5}`，
`join y in b on x == y into g`；`gj_into` 再经 `select g into h select h.Length`）。

| 探针 | 模式 | 修复前 | 修复后 |
|------|------|--------|--------|
| `gj_len`（`g.Length`） | `-f` | `[0, 1, 0, 2]` | `[0, 1, 0, 2]` |
| | `-il` | `[INVALID_OPERATION_ERROR] 类型 LangValueType 没有属性 Length` | `[0, 1, 0, 2]` |
| | `-vm` | `[0, 1, 0, 2]` | `[0, 1, 0, 2]` |
| `gj_cnt`（`g.Count()`） | `-f` | `[0, 1, 0, 2]` | `[0, 1, 0, 2]` |
| | `-il` | `[INVALID_OPERATION_ERROR] 方法 'Count' 未找到` | `[0, 1, 0, 2]` |
| | `-vm` | `[0, 1, 0, 2]` | `[0, 1, 0, 2]` |
| `gj_into`（`select … into`） | `-f` | `[0, 1, 0, 2]` | `[0, 1, 0, 2]` |
| | `-il` | `[INVALID_OPERATION_ERROR] 类型 LangValueType 没有属性 Length` | `[0, 1, 0, 2]` |
| | `-vm` | `[0, 1, 0, 2]` | `[0, 1, 0, 2]` |

`regress.old8` 汇总（同一份代码在解释器与 IL 都跑通，含空组、多组、`select into`、
`group … by … into g`、非分组 `join … select x` 与列表字面量）：修复前 `-il` 在第一条
`g.Length` 处编译失败，修复后 `-f` / `-il` 均输出 `ok`。

非分组查询与列表字面量未被回退改坏：`join … select x` 结果 `[2, 4, 4]`，`.Length` / `.Count()`
均为 3；`lst.Length` / `lst.Count()` 均为 3（三模式一致）。

受控性反例（`neg_int_len.old8`，inner 范围变量的运行期值是整数）：修复前 `-il` 同样是
`类型 LangValueType 没有属性 Length` 的编译错误，修复后改为运行期
`[ATTRIBUTE_ERROR] 类型 'IntLangValue' 没有属性 'Length'`，与解释器逐字一致；
`y.Count()` 同理（解释器/IL 均 `类型 'IntLangValue' 没有属性 'Count'`，VM 为
`METHOD_NOT_FOUND_ERROR`）。即回退只对「运行期是语言层集合」的接收者生效。

## 2. 根因

IL 的查询绑定变量统一由 `LinqExpression.Compiler.BindLinqVariable` 声明为 `LangValueType`，
group join 的分组值经 `LinqCompilerHelper.ConvertToListLangValue` 写入，运行期是
`ListLangValue`，但编译期看到的静态类型只有基类：

- `g.Length` 走 `DotOperatorILHelper.GenerateFieldOrPropertyAccess`，既不是
  `ListLangValue` 也不是 CLR `ICollection`，直接按反射查 `LangValueType.Length` 失败。
- `g.Count()` 走 `GenerateRegularInstanceMethodCall`，`InstanceMethodTypeResolver`
  按 `LangValueType` 查不到 `Count`（注册表里 `Count` 的目标类型是 `ILangList`）。

解释器/VM 在运行期按真实值分派，因此只有 IL 失败。

## 3. 改动

- `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`
  - 新增运行期助手 `RuntimeLangValueLength(LangValueType)` / `RuntimeLangValueCount(LangValueType)`：
    接收者实现 `ILangList` 时返回 `GetLength()`（与解释器 `ListLangValue` 的
    `Length` / `Count()` 等价），否则抛 `AttributeError`，错误码与消息与解释器一致。
  - `GenerateFieldOrPropertyAccess`：`leftType == typeof(LangValueType)` 且成员名为
    `Length` 时改为调用上述助手（此前该组合必然编译失败，不影响既有可用路径）。
  - `GenerateRegularInstanceMethodCall`：`leftType == typeof(LangValueType)` 且无参
    `Count` 且无命名实参时改为调用上述助手。
- `Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs`
  - 同步类型推断：`LangValueType` 接收者的 `.Length` 与无参 `.Count()` 推断为 `int`，
    与发射阶段的返回类型保持一致（否则 `Length` 参与比较会按 object 处理）。
- `tests/Old8Lang.Tests.Backends/Compiler/IlTodoBatch11RegressionTests.cs`（新增 7 例）。

未改动 `changes/Todo.md`、`Docs/`，也未改 VM（见下方观察）。

## 4. 回归

- `dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~IlTodoBatch11RegressionTests"`
  → `Failed: 0, Passed: 7`。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`
  → `Failed: 0, Passed: 1785, Skipped: 2`（整项目无回归）。
- `dotnet test tests/Old8Lang.Tests.Runtime -c Release`
  → 100 例通过后测试主机崩溃中止，崩溃来自既有并发用例
  `Concurrency/NativeCollectionWriteTests.ConcurrentRemoveAtAndAdd_ThenSequentialAdd_NoCorruption`
  （后台线程 `RemoveAt` 抛 `索引 0 超出范围`），与本改动无关（本次只改类型推断分支）。

## 5. 观察（未修，超出本批范围）

`from x in nums group x by x % 2 into g select g.Length`：解释器 / IL 输出 `[2, 2]`，
VM 报 `[ATTRIBUTE_ERROR] 类型 'BytecodeObject' 没有属性 'Length'`——VM 的 `group … into g`
延续变量未按集合暴露 `Length`，与批 10 修好的「group 终止子句结果 `.Length`」不是同一路径。
