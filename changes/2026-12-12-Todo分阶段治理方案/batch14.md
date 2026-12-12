# 批次 14：解释器逃逸具名函数闭包 + 模块参数/静态类/解释器语义（代理并行）

本轮由主仓直接修复 2 条解释器闭包缺陷并复检 1 条疑似缺陷，另有三个并行代理
（Agent A 模块参数校验、Agent B 静态类补全、Agent C 解释器语义剩余）在独立 worktree 推进，
结果在主仓合并。

## 0. 主仓直接修复

| # | 缺陷 | 模式 | 回归 |
|---|------|------|------|
| 1 | 解释器内层具名函数逃逸后写回外层局部变量报「变量未声明」（Todo 57） | 解释器 | `InterpreterNamedClosureEscapeTests` |
| 2 | 解释器丢失逃逸具名函数闭包环境，`makeReader` 读不到外层值（Todo 890） | 解释器 | 同上 |

复检未复现（标 `[x]`，附矩阵）：

| # | 原描述 | 结论 |
|---|--------|------|
| 3 | VM async 同步 lambda 捕获报 NAME_ERROR（Todo 103） | 全矩阵（含 `TaskCompletionSource` 挂起路径）均正常，见 §0.2 |

### 0.1 解释器逃逸具名函数保留外层捕获环境

#### 探针

```text
func makeCounter(seed: int) -> object {
    count <- seed
    func bump() -> int {
        count <- count + 1
        return count
    }
    return bump
}
f <- makeCounter(10)
PrintLine(f().ToStr())
PrintLine(f().ToStr())
```

修复前 `-f`：`NAME_ERROR 变量 'count' 未声明`；`-il` / `-vm`：`11` `12`。
修复后三模式均为 `11` `12`。

独立捕获与深层逃逸：

```text
a <- makeCounter(0)
b <- makeCounter(100)
PrintLine(a().ToStr() + "," + a().ToStr() + "|" + b().ToStr())
```

```text
-f / -il / -vm: 1,2|101
```

```text
g <- outer()   // outer 内 mid 返回 inner，二者都写外层 x
PrintLine(g().ToStr() + "," + g().ToStr())
```

```text
-f / -vm: 8,9（-il 见 §0.4 记录的限制）
```

#### 根因与修复

`VisitFuncInit` 注册嵌套具名函数时不做闭包捕获：`FuncLangValue.CapturedScope` 为空，
函数逃逸后调用只能看到自身帧，外层局部变量不可见（lambda 路径 `InterpreterVisitor.Values.cs`
一直有 `manager.Clone()` + home frame 捕获）。修复：具名函数在 `manager.IsFunc`、
非空 Id、尚无捕获作用域且不含 `yield` 时，按与 lambda 相同的方式构造带
`CapturedScope` / `CapturedHomeManager` / `CapturedHomeTokens` / `CapturedFrame` 的新
`FuncLangValue`。外层帧仍存活时直接在 home frame 上执行，写回对外层可见；
逃逸后走快照/帧视图。非逃逸直接调用（`bump() + bump()`）结果不变（`23`）。

### 0.2 VM async 同步 lambda 捕获复检（未复现）

按原描述构造最接近的挂起路径：

```text
tcs <- TaskCompletionSource()
Task.Run(() -> {
    Task.Delay(20).Wait()
    tcs.TrySetResult(0)
})
await tcs.Task
f <- () -> "inner"
PrintLine("local=" + f() + "|before=" + g() + "|p=" + local + "|tcs=" + tcs.Task.Result.ToStr())
```

`-f` / `-il` / `-vm` 输出一致，含捕获变量读写与 `await` 恢复后的调用均无 NAME_ERROR。
原缺陷不可复现，Todo 103 关闭。

### 0.3 API-INS-260 恢复为已映射

批次 13 修复 `Tuple.ToDict()` 后，Conformance 中 `API-INS-260` 的已知缺陷条目文本过时。
本批新增用例 `API-INS-T016-N1`（四个维度：normal / boundary / empty_or_null_negative /
return_value_and_side_effect），覆盖元组对、列表对、嵌套值、空元组、单对边界与 `TypeOf`，
三模式输出一致；删除已知缺陷字典条目（6 → 5），`api-catalog.json` 状态改为 `Mapped`，
场景目录重生成后 `uncoveredScenarios=0`。

### 0.4 新发现（记录不改）

递归的嵌套具名函数捕获外层局部变量：`-f` / `-vm` 返回 `120`，`-il` 报
「变量 'offset' 未声明」。已按硬规则 6 记入 `changes/Todo.md`，不在本批处理。

## 1. Agent A：未完成，改动不合并

Agent A 达到回合上限（150）仍无报告，worktree 里留下未提交的 VM 闭包/注解补丁
（`ClosureEnvironment`、`UpValueCell`、`BytecodeCompiler`、`BytecodeVisitor.*`、`known-defects.json`）。
回到主仓逐项复检后决定不合并：

- 其目标（SYN-FN-003-N4 的 VM 私有成员写回、N5 的函数类型注解默认值）在主仓 HEAD 上
  三模式均已是期望输出（`1,2,2` / `14,30,15,32`，探针 `/tmp/b14c/n4.old8`、`n5.old8`）；
- 「不同外层函数中的同名嵌套函数」与「外层 `del` 后闭包写回」两项在 Todo 中已标记修复；
- 补丁无新增回归测试、未通过任何套件，且基于旧 HEAD，属重复修复，按「不做猜测式修复」丢弃。

顺带复检发现 strict 档下 5 条 `KnownDefectLink` 已是「缺陷已修复」状态（`UNEXPECTED_PASS`）：
`SYN-FN-003-N4/N5/N9`、`API-GLB-011-N1/012-N1`。三模式原始输出均与公共期望一致，
删除这 5 处链接及 `known-defects.json` 中对应两条（N9 解释器、GLB-012 IL）登记。

原先计划的「模块非法实参跨模式对齐」（`char("A")`/`Len(42)`/`OS.Process("")`/Csv/TemplateEngine/Vector/ML 等入口）
本批未开始，相关 Todo 保持打开，留待后续批次。

## 2. Agent B：静态类补全（4 条）

Agent B 在回合上限前完成实现但未提交、未更新 Todo；主仓接管其未提交改动，合入后逐项验证。

| # | 缺陷 | 模式 | 回归 |
|---|------|------|------|
| 4 | 静态类方法命名参数跨模式不一致（Todo 742） | 解释器 / IL / VM | `StaticClassNamedArgumentTests` |
| 5 | Mock 验证失败抛宿主 Exception（Todo 747） | 解释器 / VM | 同上 |
| 6 | MockObject 实例方法在 VM 未分派（Todo 752） | VM | 同上 |
| 7 | Task 故障任务传播抛宿主 Exception（Todo 757） | 解释器 / IL / VM | 同上 |

### 2.1 命名参数统一到 Runtime 单一形参名表

新增 `Old8Lang.Runtime/AST/Expression/StaticValues/StaticClassNamedArguments.cs`：

- 形参名表覆盖 Assert（含短名→`AssertXxx` 折叠）、Task、Thread、TaskScheduler、TestRunner、Mock；
- `TryReorder` 把「位置实参 + 命名实参」排成连续位置实参，缺参/未知/重复参数给出 `ARGUMENT_ERROR` 文案；
- 解释器：五个静态类的 `Dot` 改为先 `Evaluate`（重排后再求值）；
- VM：`VmStaticClassRegistry` 删除私有副本，直接转发同一张表；
- IL：`DotOperatorILHelper.GenerateInstanceMethodCall` 在静态类分派前 `ReorderInstance`。

表项按实现签名校正（旧 VM 表与实现不一致处）：`TestRunner.Describe(suiteName, suiteSetup)`、`It(testName, testAction)`、
`RunSuite(suite)`；`Mock.CreateMockWithReturns(name, returnValues)`、`StubReturns(stub, methodReturns)`、
`PrintCalls(mock, methodName)`；补 `PrintSummary/PrintDetailed/GetStatistics` 等原先「不支持命名参数」的入口。

探针（三模式一致）：

```text
Assert.Equal(expected: 2, actual: 1 + 1)
r <- Task.FromResult(result: 7)
tr <- TestRunner.Describe(suiteName: "s", suiteSetup: () -> {
    TestRunner.It(testName: "t", testAction: () -> {})
})
```

```text
task=7
tr=1/1
```

缺参探针 `Assert.Equal(actual: 1)`：解释器运行期 `ARGUMENT_ERROR`；IL/VM 编译期 `ARGUMENT_ERROR`
（静态类在编译期解析，阶段差异为既有行为）。Mock 静态类在 IL 仍未实现，Mock 维度保持既有排除项。

### 2.2 Mock 验证失败改语言级断言错误

五个 `Verify*` 捕获 `AssertLib.AssertionException` 后改抛 `AssertionError`（`ASSERTION_ERROR`）。

```text
try { Mock.VerifyCalled(mock: m, methodName: "foo") } catch (e) { PrintLine("verify=" + e.ErrorCode) }
```

```text
-f / -vm: verify=ASSERTION_ERROR
```

### 2.3 VM 分派 MockObject 实例方法

`VirtualMachine.Helpers.ReflectionAndTasks` 在实例方法注册表之前识别 `MockObjectLangValue`，
把实参/命名实参转回语言值后交给 `Dot`（与解释器同一逻辑）。`m.Call("foo", 1, 2)`、
`m.GetCallCount("foo")` 与命名 Verify* 在 VM 均可用：

```text
m <- Mock.CreateMock(name: "m")
m.Call("foo", 1, 2)
Mock.PrintCalls(mock: m, methodName: "foo")
PrintLine("calls=" + m.GetCallCount("foo").ToStr())
```

```text
[1] (1, 2)
calls=1
```

### 2.4 Task.WaitAll 故障折叠为语言错误

解释器 `TaskClassLangValue` 与 IL 等待路径捕获整段 `AggregateException`，经
`TaskFaultError.FromAggregate` 抛 `RUNTIME_ERROR`（消息含各故障任务）。三模式 `try/catch` 均输出
`caught/done`；`WaitAny` 保持不抛的既有语义。IL 读取 `e.ErrorCode`/`e.Message` 仍是既有
`ExceptionWrapper` 成员缺口，见 Todo。

### 2.5 命名参数相关的 Conformance 期望同步（11 例）

统一形参名表后，原先记录「解释器忽略 / IL 拒绝 / VM 接受」差异的用例不再成立，按新契约改写：

| 用例 | 旧期望 | 新契约 |
|------|--------|--------|
| API-STC-ASSERT003-N1 | 解释器 `named=0`、IL 编译错、VM `named=24` | 三模式 `named=24`（24 个 Assert 入口全接受命名实参） |
| API-STC-TASK005/006/007-N1 | 解释器 `n=0`、IL 拒绝 | 三模式 `n6=6` / `n2=2` / `n2=2` |
| API-STC-THREAD002-N1 | 解释器 `named-err`、IL 拒绝 | 三模式 `sleep-named-ok` |
| API-STC-TR005/006/007-N1 | 预期语言错误 | 三模式成功（`PrintSummary/PrintDetailed/GetStatistics` 接受 `results`） |
| API-STC-TR004-N1 | 解释器 `n=0`、VM `n=6` | 解释器 `n=0`（逐条捕获）；IL/VM 编译期 `ARGUMENT_ERROR`（`name` 不是 `Describe` 的形参） |
| API-STC-MOCK002-N1 | IL/VM 均不支持 | 仅 IL 不支持；VM 已分派 MockObject |
| API-STC-MOCK003-N1 | 解释器 `n7=0`、VM `n7=7` | 解释器 `n7=6`；IL/VM 编译期 `ARGUMENT_ERROR`（`returns` 应为 `returnValues`） |

`MockModeLimitations_AreDeclared` 同步收敛为仅 IL Mock 一条。
解释器与 IL/VM 的「运行期逐条捕获 vs 编译期一次拒绝」是静态类解析阶段的既有差异，
用例以 `ModeOverrides` 显式登记，ScenarioKind 改为 `Normal`/`Difference` 以匹配现况。

## 3. Agent C：解释器语义剩余（未完成，未合并）

Agent C 同样在回合上限前停在中途，且其改动基于批次 13 之前的 HEAD：

- `FixedDestructuringRuntime` 新增后未接入任何调用点；
- VM 注解守卫 `Pop ×2` 在主仓当前 HEAD 上会造成求值栈下溢（主线该缺陷已由批次 13 修复）；
- 生成器共享全局帧改动对应的缺陷（Todo 396「创建时即执行/全局写入不可见」）在主仓已复检为
  `created=0/after=1`，三模式一致，无需该改动。

因此本轮不合并 C 的改动。其目标「短解构原子性与 const 守卫 / IL 解构错误可捕获」在主仓仍可复现
（`(a,b,c) <- (1,2)` 解释器/VM 部分写入 `a=1|b=2`，IL 编译期报错不可捕获），留给后续批次。

## 4. 合并与验证

### 4.1 合并过程

- 主仓直接完成 §0（解释器逃逸具名函数闭包、API-INS-260 恢复）。
- Agent B 的静态类改动以 `git diff` 补丁带入主仓（其 worktree 基于旧 HEAD `7a31a185`，
  直接在旧 HEAD 上验证会命中批次 13 已修问题，故一律回到主仓验证）；
  唯一冲突 `VirtualMachine.Helpers.ReflectionAndTasks.cs` 只保留新增的 `MockObjectLangValue` 分派块，
  丢弃与主仓重复的零参属性块。
- Agent C 的改动整体不合并（见 §3）。
- 旧测试 `TestUtilitiesTests.Mock_VerifyCalledOnUncalledMethod_ThrowsException` 原断言精确匹配宿主 `Exception`，
  与本批 Mock 验证错误改为 `AssertionError` 的契约冲突，同步改为 `Assert.Throws<AssertionError>`。

### 4.2 验证

```text
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1851 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 991 passed / 4 failed：全部是策略允许的活跃已知缺陷
     （API-MOD-VECTOR-STATIC、API-STC-TASK002/004、API-STC-THREAD001），无 UNEXPECTED_PASS
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0（848 条目，mappingRate 0.8748）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
  -> 七个项目全绿：947 / 995 / 99 / 1851 / 109 / 556 / 148 passed，failed 均为 0；gate 退出码 0
```

strict 档同时清掉 6 处失效 `KnownDefectLink`：`SYN-FN-003-N4/N5/N9`、`API-GLB-011/012-N1` 与
`API-INS-TV004-N1`（后者 IL/VM 缺陷已按模式登记在 `known-defects.json`，用例级链接属重复）。
`API-INS-TV004-N1` 在默认档仍按模式级已知缺陷放行，不再是 UNEXPECTED_PASS。

