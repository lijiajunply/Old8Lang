# 设计

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. F1：等待异步任务

### 原因

- `TestRunner.RunTest` 的参数是 `Action`，函数的返回值被丢弃，返回的任务没人等。
- 解释器的 `It` 只认 `FuncLangValue`。异步函数是另一个类型 `AsyncFuncLangValue`，因此报类型错误。
- IL 和 VM 的异步函数能通过类型检查，调用后得到任务，随后同样被丢弃。
- `Assert.Throws` / `NotThrows` 是同一个问题。

### 改法

在 `Old8Lang.Runtime/Testing/` 新增一个内部辅助类，只做一件事：回调返回任务时等它结束，并抛出任务里的原始异常。

```csharp
internal static class CallbackCompletion
{
    // TaskLangValue → Await()；原生 Task → GetAwaiter().GetResult()；其他值直接返回
    public static void Wait(object? result);
}
```

| 位置 | 改动 |
|---|---|
| `TestRunnerClassLangValue` 的 `It` / `Test` / `RunTest` | 接受 `AsyncFuncLangValue`，用 `RunAsync` 调用。所有返回值交给 `Wait` |
| `AssertClassLangValue` 的 `AssertThrows` / `AssertNotThrows` | 同上 |
| `VirtualMachine.Helpers.StaticClasses.cs` 的 `InvokeTestRunnerCallback` / `InvokeAssertThrows` | `CallCallableSafely` 目前没有返回值，改为清理求值栈之前先取出结果并返回，再对结果调用 `Wait` |
| IL | 走 `InvokeFromIl`，共用解释器实现，无需另改 |

`TestRunner.TestCase.TestAction` 保持 `Action`，宿主 C# 代码不受影响。

判断依据是**返回值**，不是函数有没有写 `async`。这样 `() -> bad()` 也能覆盖。

### `Describe` 为什么拒绝异步

套件函数负责注册用例，执行期间依赖静态字段 `_currentSuite`。异步执行会让注册发生在 `Describe` 返回之后，用例要么丢失，要么挂到别的套件下。拒绝比等待更清楚。

检查分两步：能从函数本身看出是异步的，调用前就报错；否则调用后如果返回了任务，也报错。第二种情况下函数体已经执行，因此要从 `_testSuites` 移除这个套件，避免留下半成品。

### 取舍

| 方案 | 结论 |
|---|---|
| 把 `TestAction` 改成返回 `Task` | 不选。要改公开类型，三个后端和宿主代码都受影响，本次用不上并行执行 |
| 只识别 `async` 函数 | 不选。漏掉返回任务的普通函数 |
| 异步用例一律报错 | 不选。异步 API 需要能直接测试 |

## 2. F2：IL 异步路由

`WebApiServer.BindHandler` 依次判断委托、VM 闭包、`AsyncFuncLangValue`、`FuncLangValue`。IL 的函数值包装类 `IlCallableFuncLangValue` 继承自 `FuncLangValue`，因此落入最后的同步分支，没有检查异步标记。

该类是 Runtime 的内部类型，`Old8Lang.Modules.Official` 不能直接引用。`Gui` 模块已通过公开的 `NativeCallContext.TryBindCallback` 正确识别异步，这里采用同一做法：

```csharp
if (NativeCallContext.Current?.TryBindCallback(handler, out var probe) == true && probe!.IsAsync)
    throw /* 现有的“必须是同步函数”错误 */;
```

放在 `BindHandler` 的最前面，只用于判断，不改变现有绑定方式。整体迁移到 `NativeCallContext` 留到第 3 批。

需先确认：IL 调用实例方法 `app.Get(...)` 时 `NativeCallContext.Current` 不为空。`Gui.Button` 是静态方法，已实测可用；实例方法的调用路径不同，尚未单独验证。

## 3. F3：ORM 实体校验

`DatabaseLibBinding.IsLanguageCarriedType` 用两个条件识别语言类实例：程序集是动态程序集，或程序集名属于固定列表。IL 后端改为 Roslyn 编译后，生成的类两个条件都不满足。

改为沿继承链检查：任一基类来自 `Old8Lang.Runtime` 等程序集，就是语言类实例。IL 生成的类都继承 `Old8Lang.Runtime.IlSupport.IlClassInstance`，可以命中。

- 只比较程序集名，不让 `DatabaseLib` 引用 Runtime。
- 宿主实体如果自己继承了 Runtime 类型也会被拒绝。这种用法没有合理场景。

## 4. F4：自增主键

`OrmWrapper.Insert<T>` 固定执行 `SELECT last_insert_rowid()`。改为按连接类型处理：

| 数据库 | 做法 |
|---|---|
| SQLite、内存库 | 不变，插入后执行 `SELECT last_insert_rowid()` |
| MySQL | 插入后在同一连接执行 `SELECT LAST_INSERT_ID()` |
| PostgreSQL | 在插入语句末尾加 `RETURNING <主键>`，一次取回 |

SQL 拼接抽成不访问数据库的纯函数 `OrmInsertSql.Build`，放在 `libs/Old8Lang.DatabaseLib/`，便于没有真实数据库时测试。第 3 批的新 ORM 复用它。

返回值保持“影响行数”。PostgreSQL 取回一行即视为影响 1 行。

## 5. 受影响的程序集

| 程序集 | 改动 |
|---|---|
| `Old8Lang.Runtime` | F1 |
| `Old8Lang.VirtualMachine` | F1，仅 `VM/Helpers/` 下的 `VirtualMachine.Helpers.StaticClasses.cs` 和 `VirtualMachine.Helpers.StaticClasses.AssertionHelpers.cs` |
| `Old8Lang.Modules.Official` | F2 |
| `libs/Old8Lang.DatabaseLib` | F3、F4 |

VM 目录有其他任务正在修改。本批涉及的两个文件目前不在其改动列表中，合并前仍需再确认一次。
