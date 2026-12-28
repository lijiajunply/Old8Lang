# 设计

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 中间件

```old8
app.Before((request) -> {
    if request.Header("Authorization") == null {
        return Net.WebApiResponse(401, {"error": "未登录"})
    }
    request.Set("user", "alice")
})

app.After((request, response) -> {
    response.SetHeader("X-App", "demo")
})
```

### 规则

| 情况 | 行为 |
|---|---|
| `Before` 没有返回值或返回 `null` | 继续 |
| `Before` 返回其他值 | 作为响应，跳过后续 `Before` 和处理器 |
| `Before` 或处理器抛错 | 生成现有的通用 500 响应 |
| `After` 没有返回值或返回 `null` | 使用当前响应，包含 `SetHeader` 的修改 |
| `After` 返回其他值 | 替换响应 |
| `After` 抛错 | 返回 500，不再执行其余 `After` |

- `Before` 按注册顺序执行，`After` 按相反顺序执行。
- 提前返回和 500 响应也会经过 `After`，这样日志和公共响应头不会遗漏。
- 只对匹配到路由的请求生效。404、405、413、503 由网络线程直接返回，不进入脚本。
- 与路由相同，`Run` 之后不能再注册。

`response` 是第 2 批的 `WebApiResponse`，增加只读的 `Status`、读取用的 `Header(name)` 和修改用的 `SetHeader(name, value)`。

### 为什么不用 `next`

常见写法是 `app.Use((request, next) -> next(request))`。它需要把宿主函数变成语言函数，三个后端的函数值类型各不相同，都要新增适配。脚本忘记调用 `next` 或调用两次也容易出错。`Before` / `After` 能覆盖登录校验、日志和公共响应头，且调用形式与现有路由一致。

代价是不能用一个函数包住整个请求，例如用同一个 `try` 覆盖处理器。需要计时时，用 `request.Set` 保存开始时间。

### 请求数据

`request.Set(name, value)` 与 `request.Get(name)` 只在当前请求内有效，不存在时返回 `null`。值会经过模块边界的常规转换，因此不保证取出的列表与存入的是同一个对象。

### 回调绑定

`After` 需要两个参数，而 `IBoundNativeCallback.Invoke()` 没有参数。给它增加 `Invoke(object?[] arguments)`，原方法等同于传空数组，并在解释器和 VM 实现中补上。

实际增加的是 `InvokeRaw(params object?[] arguments)`，返回后端原始值：Web 响应需要识别循环引用，不能先转换。另加必填参数个数和“是否泛型或生成器”两项信息，供绑定时检查。

随后把 Web 的绑定改为使用 `NativeCallContext`，去掉重复的后端判断。原始委托仍单独处理，因为现有上下文不识别它。

## 2. 类实例取值

`JsonSerialize` 已能在三种模式下读取类实例的公开字段和属性，规则写在 `JsonFunction.cs` 的私有方法里。把“值转为普通字典、列表、标量”的部分抽成 Runtime 的公开类型：

```csharp
public static class LanguageValueProjection
{
    // 类实例 → 按声明顺序的字段字典；非类实例返回 false
    public static bool TryGetObjectFields(object? value, out IReadOnlyDictionary<string, object?> fields);
    // 递归转换整棵值
    public static object? ToPlain(object? value);
}
```

`JsonSerialize` 改为调用它，输出必须逐字节不变。MessagePack 和 ORM 共用它，因此私有字段都不会泄露。

`SerializationLib` 和 `DatabaseLib` 不引用 Runtime，这一点保持不变。转换放在 `Old8Lang.Modules.Official` 的绑定层，再把普通值传给两个库。

现状问题：`MsgPackToJson` 接收类实例时，解释器返回 `{}`，IL 和 VM 报错。统一后三者都输出字段。

抽取时对比发现，JSON 在三种模式下本来就不一致，已一并修正，解释器的输出逐字节不变：

- IL 缺少继承来的公开字段；VM 会输出基类的私有和受保护字段，元组输出为 `{}`。
- 解释器的 `JsonSerializeToFile` 没有使用这套规则，类实例写成 `{}`，嵌套时报错。

成员顺序在重写属性或使用混入时仍可能不同，只影响文本顺序。

## 3. 单表 ORM

```old8
users <- Database.Table(conn, "users")        // 主键默认 "Id"
id <- users.Insert({"Name": "alice", "Age": 20})
user <- users.Find(id)
users.Update({"Id": id, "Age": 21})
adults <- users.Where("Age >= @min", {"min": 18})
users.Delete(id)
```

| 方法 | 返回 | 说明 |
|---|---|---|
| `Database.Table(conn, name, key = "Id")` | 表对象 | 不访问数据库 |
| `Insert(row)` | 主键 | `row` 未给主键或主键为 `null` 时由数据库生成 |
| `Update(row)` | 影响行数 | 必须包含主键和至少一个其他列，只更新给出的列 |
| `Delete(key)` | 影响行数 | |
| `Find(key)` | 字典或 `null` | |
| `All()` | 字典列表 | |
| `Where(condition, parameters = null)` | 字典列表 | 见下 |

`Where` 的条件有两种：

- **字典**：各项同时满足。值为 `null` 时生成 `IS NULL`，值为列表时生成 `IN`，空列表直接返回空结果。空字典报错，避免误取全表。
- **字符串**：原样作为 `WHERE` 后的 SQL，值通过 `parameters` 传入。文档必须提醒不要拼接用户输入。

类实例没有声明主键字段时，视为由数据库生成。类实例的主键字段若有默认值 `0`，会被当作真实主键插入；文档建议把这类字段声明为可空。

### SQL 生成

- 表名和列名按数据库引用：PostgreSQL 用双引号，SQLite 和 MySQL 用反引号，名称中的引号加倍。空名称和含空字符的名称报错。
- 引用后 PostgreSQL 会区分大小写，需写入文档。
- SQLite 不用双引号：它会把双引号中不存在的列名当成字符串，写错列名时条件仍可能成立，不会报错。
- `null` 直接写成 `NULL`，部分驱动无法为空参数推断类型。其他值全部使用参数，参数名自动生成，不使用列名，因此列名可以含空格或中文。
- 取回主键复用第 1 批的 `OrmInsertSql`。调用方已给出主键时直接返回该值。

### 位置

表对象和 `Table` 入口放在 `Old8Lang.Modules.Official/Database/`，SQL 生成放在 `libs/Old8Lang.DatabaseLib/`。`Database` 模块增加第二个静态类导出。已验证三种模式都支持一个模块导出多个静态类。

### 事务

沿用 `BeginTransaction`。SQLite 会自动关联当前事务。MySQL 和 PostgreSQL 的驱动是否要求每条命令显式指定事务，已用真实 MySQL 8.4 和 PostgreSQL 16 确认不需要，事务内的读写、提交和回滚均正确。

## 4. GUI

### 集合状态

- `Gui.State` 接受列表和字典，元素可以是标量、`null` 或嵌套集合，最多 32 层。
- `Set` 保存深拷贝，`Get` 返回深拷贝。必须调用 `Set` 才会刷新。
- 按内容比较，写入相同内容不刷新。
- 数组和列表统一保存为列表。语言中的 `{}` 是空列表，因此空列表与字典可以互相写入。

```old8
items.Set([...items.Get(), "新任务"])
```

没有采用“修改列表自动刷新”，因为三种模式的列表实现不同，都要加变更通知。

### 控件

| 控件 | 绑定的状态 |
|---|---|
| `Gui.Checkbox(label, binding)` | 布尔 |
| `Gui.Select(options, binding)` | 字符串，`options` 为字符串列表 |
| `Gui.Slider(min, max, binding)` | 数值 |
| `Gui.Scroll(child)` | 无 |
| `Gui.Table(columns, rows)` | 无，只读。`rows` 是字典列表，`columns` 是要显示的键 |

`Bind()` 从仅支持字符串扩展到布尔和数值，每个控件校验状态类型。集合状态不能绑定。

不增加列表控件。用推导式生成子视图，再放进 `Gui.Scroll` 即可：

```old8
Gui.Scroll(Gui.VStack([Gui.Text(x) for x in items.Get()]))
```

表格使用 Avalonia 自带的可虚拟化列表实现，不引入新的依赖包。

纵向堆叠给子项的高度是无限的，滚动区域和表格在其中既不会滚动，也无法只绘制可见行。遇到无限高度时把它们限制在 320 以内，其他情况填满可用空间。

实现时发现上面这种写法在解释器中无法运行：函数体内的列表推导式找不到循环变量。另外，数组中靠后的元素含推导式时会被误判为语法错误。两处都在本批修复。

### 每个控件要改的位置

| 文件 | 内容 |
|---|---|
| `GuiViews.cs` | 视图描述 |
| `GuiViewValidator.cs` | 校验，并递归进入 `Scroll` 的子视图 |
| `GuiChildReconciler.cs` | 种类名称 |
| `GuiSession.cs` | `CollectTextFieldStates` 目前只识别输入框，需改为收集所有绑定，并进入 `Scroll` |
| `GuiBinding.cs` | 语言入口 |
| Avalonia 渲染 | 创建、更新、释放 |
| `HeadlessGuiDesktop` | 测试替身的事件触发 |

实现时改为由视图自己报告子视图和绑定（`ChildViews`、`ValueBinding`），校验、状态收集与测试替身统一遍历，不再逐个识别控件类型。

`AvaloniaRenderHost.cs` 已有 412 行，新增控件放进 `Controls/` 下的独立文件，避免超过 600 行。

程序更新控件时会触发控件自己的变更事件，写回状态后可能形成循环。复用输入框现有的 `SuppressTextWrite` 做法。

## 5. 解释器覆盖率

### 收集

解释器已有 `IDebugExecutionHook`，执行每条语句前、进入每个函数时都会回调。未设置时只有一次空判断，因此不使用覆盖率时没有额外开销。

- 新增 `CoverageHook`，记录文件和行的执行次数。异步函数可能在其他线程执行，计数必须线程安全。
- `-> 表达式` 形式的函数体不是语句，由函数进入回调记录。
- 生成器走另一条执行路径（`RunWithGeneratorContext`），需确认是否回调。不回调则补上。

### 分母

哪些行“可以执行”由语法树决定，不由执行情况决定，否则从未调用的函数不会出现在报告中。解释器每解析完一个文件就通知钩子，由它从同一棵语法树收集语句的起始行，不重新解析。计数按语句节点本身对应，不靠运行时的当前路径判断归属。表达式函数体在语法树中就是 `return` 语句。

- 空行、注释、单独的括号不计入。导入、函数与类的声明、字段默认值，以及解析器合成的函数体（自动属性、记录构造函数）也不计入。
- 没有被导入的文件不出现在报告中。
- `packages/` 下的依赖默认排除。

收集器和行集合放在 `Old8Lang.Runtime/Testing/Coverage/`，供第 6 批复用。钩子放在 `Old8Lang.Interpreter`。

### 输出

`--coverage <文件>` 写出 Cobertura XML，并在终端显示总行覆盖率。选 Cobertura 是因为主流 CI 平台能直接读取，只提供这一种格式。

- 脚本失败时仍写出报告，退出码不变。
- 与 `-il`、`-vm`、`--perf-detailed` 同时使用时报错退出，不生成误导性的空报告。脚本有语法错误时也不写报告，否则会显示为 100%。
- 不能与调试同时使用，两者占用同一个钩子。

## 6. 受影响的程序集

| 程序集 | 改动 |
|---|---|
| `Old8Lang.Runtime` | 取值规则、回调参数、覆盖率收集器 |
| `Old8Lang.Interpreter` | 覆盖率钩子 |
| `Old8Lang.VirtualMachine` | 仅 `VmNativeCallContext` 的带参数调用 |
| `Old8Lang.Modules.Official` | Web、数据库、序列化、GUI 绑定 |
| `libs/Old8Lang.NetLib`、`DatabaseLib`、`GuiLib`、`GuiLib.Avalonia` | 各自能力 |
| `apps/Old8Lang.App` | `--coverage` |
