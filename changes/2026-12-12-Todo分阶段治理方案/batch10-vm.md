# 批次 10：VM 集合聚合、范围模式与元组选择器

基线：`7a31a185`（worktree 起点，不含批次 9 提交）。以下缺陷均在 `-vm` 复现后修复，三模式探针一致。

## 已修复

### 1. VM 范围模式对非数值输入按数值强制转换

- 探针：`func rng(x:object) -> string { return match x { case [1~3] -> "in" case _ -> "out" } }`，依次传入 `true`、`"hi"`、`2`、`3.5`、`null`。
- 修复前：`true` 被当作 1 匹配成功；`"hi"` 抛宿主 `FormatException`。
- 修复后三模式均为 `out out in out out`。
- 文件：`Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.FunctionCall.cs`（`CheckRange` 改用 `TryGetRangeNumeric`，仅数值/字符参与比较）。

### 2. VM `Aggregate`（含初值重载）与 `First/Last(谓词)` 抛宿主 `ArgumentException`

- 探针：`{1,2,3}.Aggregate((a,x)->a+x)`、`Aggregate(fn, 10)`、`First((x)->x>1)`、`Last((x)->x>1)`、具名函数累加器。
- 修复前 VM 抛宿主 `ArgumentException`（闭包未识别为可调用对象）。
- 修复后三模式均为 `6 / 16 / 2 / 3 / 6`。
- 文件：`ListAggregateMethod`、`ListAggregateWithSeedMethod`、`ListFirstWithPredicateMethod`、`ListLastWithPredicateMethod` 改用 `VmCollectionBridge`（`CallFunctionObject` 调用语言函数对象）。

### 3. VM `Tuple` 选择器聚合与 `IndexOf` 失效

- 探针：`(1,2,3).Sum/Average/Min/Max((x)->x*2)`、`(1,2,1).IndexOf(1)`。
- 修复前：Sum/Average 抛「选择器返回的值必须是数字类型，但得到了 IntLangValue」，Min/Max 抛 `INVALID_OPERATION_ERROR`，IndexOf 返回 -1。
- 修复后三模式均为 `12 / 4 / 2 / 6`、`0`。
- 文件：`LangListSumWithSelectorMethod`、`LangListAverageWithSelectorMethod`（选择器结果经 `IlValueBridge.ToDouble` 取数）、`LangListMinWithSelectorMethod`、`LangListMaxWithSelectorMethod`（比较前 `IlValueBridge.UnwrapDynamic`）、`LangListIndexOfMethod`（原生实参先 `Wrap` 再比较）。

### 4. VM `switch` 的 `case [1~3]` 恒不匹配

- 探针：`sw(x)` 内 `switch x { case [1~3] { "in" } default { "out" } }`，传 `true`/`"hi"`/`2`/`3.5`/`3`。
- 修复前：`-vm` 全部 `out`（用 `Equal` 拿 switch 值与整个范围数组比较）。
- 修复后三模式均为 `out out in out in`。
- 文件：`BytecodeVisitor.Statements.Loops.cs` 的 `VisitSwitchStatement`，范围 case 改发 `In`（在范围数组里按值查找）。

## 未完成（保留待办）

- VM 接口默认方法回退、父 mixin 递归合并、函数体内 select 接收写回外层/全局、`Task.Then/Catch/.ContinueWith` 结果传播：本批次未修改，保留在 `changes/Todo.md`，后续批次处理。

## 测试

新增 `tests/Old8Lang.Tests.Backends/VirtualMachine/Collections/VMCollectionAndPatternRegressionTests.cs`（5 例，含 switch 范围 case），与 `SwitchRangeRetainedTests` 合并定向运行 6/6 通过。
