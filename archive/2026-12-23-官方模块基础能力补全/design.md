# 设计

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 路由

### 规则

- 参数必须占据完整的一段：`/users/{id}` 有效，`/user-{id}`、`/a/{}` 在注册时报 `ARGUMENT_ERROR`。
- 同一路径内参数名不能重复。
- 逐段匹配，每段固定文字优先于参数。`/users/me` 总是先于 `/users/{id}`，与注册顺序无关。
- 只有参数名不同的两条路径视为同一条，重复注册报现有的 `INVALID_OPERATION_ERROR`。
- 区分大小写，末尾斜杠有意义，与现在相同。
- 某条路径匹配但方法不匹配时返回 405，`Allow` 列出所有匹配路径支持的方法。

### 编码

现在请求 `/a%20b` 匹配不到注册的 `/a b`。改为先按 `/` 切分，再对每段解码，因此 `%2F` 不会变成新的分段。注册路径也做同样处理，已写成 `/a%20b` 的脚本继续可用。

`request.Path` 保持返回未解码的路径。

### 结构

匹配逻辑放进新文件 `libs/Old8Lang.NetLib/WebApiRouteTable.cs`，不访问网络，可单独测试。路由表仍在 `Run` 之后冻结，匹配时无需加锁。

兼容影响：此前注册的 `/users/{id}` 按字面匹配，现在变为参数。需写入 CHANGELOG。

## 2. 请求

```old8
app.Get("/users/{id}", (request) -> {
    id <- request.Param("id")
    page <- request.Query("page") ?? "1"
    token <- request.Header("authorization")
    return {"id": id, "page": page}
})
```

| 方法 | 返回 |
|---|---|
| `Param(name)` | 字符串。路径中没有声明该参数时报 `ARGUMENT_ERROR` |
| `Query(name)` | 字符串，不存在时为 `null`。同名多次出现取第一个 |
| `Header(name)` | 字符串，不存在时为 `null`。名称不区分大小写 |

使用方法而不是字典，有两个原因：请求头不区分大小写，转成语言字典后无法保留这一点；字典会在每次请求时整体转换，即使脚本没有用到。

参数一律是字符串，不自动转换类型。转换失败应由脚本决定怎样回应。

## 3. 响应

```old8
return Net.WebApiResponse(201, {"id": 7}, {"Location": "/users/7"})
return Net.WebApiResponse(204)
```

- 参数为 `(status)`、`(status, body)`、`(status, body, headers)`。
- `body` 的转换规则与直接返回值相同。直接返回值的现有写法不变。
- 状态码必须在 200 到 599 之间。204 和 304 不允许带正文。
- 头的值可以是字符串或字符串列表，列表用于多个 `Set-Cookie`。
- 名称必须是合法的 HTTP 名称。值只允许可见 ASCII 字符和空格：除回车、换行和控制字符外，非 ASCII 字符也拒绝，因为写入连接时可能被截断成换行。
- 同一个头不能用大小写不同的两个键重复设置。语言中的 `{}` 是空列表，按没有响应头处理。
- 不允许设置 `Content-Length`、`Transfer-Encoding`、`Connection`，它们由服务器决定。可以覆盖 `Content-Type`。

不合法的参数在构造时报 `ARGUMENT_ERROR`。脚本没有捕获时返回 500。

解释器会把宿主对象包装成 `NativeAnyLangValue`，转换响应时需先取出其中的 `WebApiResponse`。

已确认（macOS，.NET 10）：`HttpListenerResponse` 可以设置 `WWW-Authenticate`，多个 `Set-Cookie` 会分别成行。Windows 使用另一套实现，尚未实测。

### 文件拆分

`WebApiServerBinding.cs` 有 686 行，`WebApiHttpServer.cs` 有 658 行，都超过 600 行上限，不能继续加代码。先做一次不改行为的拆分：

| 新文件（`Old8Lang.Modules.Official/WebApi/`） | 内容 |
|---|---|
| `WebApiRequest.cs` | 请求对象 |
| `WebApiResponse.cs` | 响应对象与校验 |
| `WebApiServer.cs` | 注册与生命周期 |
| `WebApiHandlerBinder.cs` | 回调绑定 |
| `WebApiResponseConverter.cs` | 返回值转响应 |

`tests/Catalog/api-catalog.json` 中的 `implFile` 要同步更新。

## 4. MessagePack 反序列化

把 `MsgPackDeserialize` 和 `MsgPackDeserializeFromFile` 的 `targetType` 改为可选参数：

- 不传：按数据自身结构还原，语言侧使用。
- 传宿主 `Type`：行为不变，C# 使用。
- 传其他值：仍报现有的 `ARGUMENT_ERROR`。

| MessagePack | 语言值 |
|---|---|
| 整数，在 32 位范围内 | `Int` |
| 整数，超出范围 | `Double`，与现有宿主整数转换规则相同，绝对值超过 2^53 时会损失精度 |
| 浮点、布尔、字符串、空 | `Double`、`Bool`、`String`、`null` |
| 数组 | `List` |
| 字典 | `Dictionary` |
| 二进制 | 与现有接口返回 `byte[]` 时相同 |
| 时间戳 | ISO 8601 字符串 |
| 其他扩展类型 | 报错 |

MessagePack 不区分列表、数组和元组，读回来统一是 `List`。

数据可能来自外部，因此使用 `MessagePackSecurity.UntrustedData`。格式错误统一报可捕获错误，不暴露库内部的异常类型。

抗碰撞只覆盖解析阶段。还原后的语言字典使用普通哈希，来源不可信且含大量数字键的数据仍可能变慢；字符串键不受影响。

末尾有多余数据、字典的键为空或为容器时，同样按格式错误处理。`targetType` 用可选参数而不是重载，因为静态模块方法在语言侧不支持按参数个数选择重载。

实现时发现宿主调用的公共路径会丢失 `null`：字典和元组中的 `null` 传入时变成空对象，方法返回 `null` 时语言侧得到不可访问的空值。A5 要求 `null` 往返正确，因此在公共路径上修复，所有标准库模块都受益。

已有证据：`DeepClone` 走的就是库的无类型还原，嵌套列表在三种模式下均能正确取值。

## 5. 参数化测试

```old8
TestRunner.Describe("数学", () -> {
    TestRunner.Each("加法", [[1, 2, 3], [2, 2, 4]], (a, b, sum) -> {
        Assert.Equal(sum, a + b)
    })
})
```

- 某组数据是列表、数组或元组时，展开为多个参数；其他值作为单个参数。要把列表整体传入，就再包一层。
- 每组数据单独执行、单独计时，一组失败不影响其他组。
- 参数个数不符，记为该组失败。
- `cases` 为空时报 `ARGUMENT_ERROR`。否则数据意外为空时，测试会悄悄通过。
- 异步函数的规则与 `It` 相同。
- 数据是类实例时，显示名只写类名，三种模式一致，也不会每次运行都变化。

选新方法 `Each`，不给 `It` 加第三个参数。`It` 的参数名已登记给命名实参使用，插入中间参数会使 `It(testAction: …)` 的含义变得含糊。

### 名称与 ID

| 项目 | 例子 |
|---|---|
| 显示名 | `加法 #1 [1, 2, 3]`，数据部分最多 60 个字符 |
| 声明 ID | `tests/a.old8:2:20:数学/加法` |
| 单组 ID | `tests/a.old8:2:20:数学/加法#1` |

序号从 1 开始。`--test-filter` 传声明 ID 运行全部，传单组 ID 只运行一组。也接受 `数学/加法` 和 `数学/加法#1`。

事件中每组的 `caseId` 为单组 ID，`runtimeDiscovered` 为 `true`，另加可选字段 `parentCaseId`。协议版本仍为 1，现有客户端会忽略不认识的字段。

静态发现需要识别 `Each`，这样编辑器在运行前就能看到声明。IDE 和 VS Code 根据 `parentCaseId` 把各组挂到声明下面。

## 6. JUnit 报告

新增 `--test-junit <文件>`，可与 `--test-events` 同时使用。单独使用时也进入显式测试运行，因此失败会返回非零退出码。

| JUnit | 来源 |
|---|---|
| `testsuite` | `Describe` 套件 |
| `testcase` 的 `classname` | 相对路径加套件名 |
| `testcase` 的 `name`、`time`、`file`、`line` | 用例名、耗时、位置 |
| `failure` | 断言或执行失败 |
| `error` | 脚本本身异常退出，写成一个单独的用例 |

- 错误文本带有终端颜色代码，写入前去掉，并替换 XML 不允许的字符。
- 先写临时文件再改名，避免 CI 读到写了一半的文件。
- 选项解析时就删除同名旧报告。否则脚本在测试开始前失败时，CI 会读到上次的结果。
- 筛选无匹配时写一个 `error`，而不是空报告。空报告在部分 CI 平台上显示为成功。

### 先合并重复代码

CLI 的 `TestRunSession` 与 Runtime 的 `TestRunRecorder` 几乎相同，前者供三个命令使用，后者供调试器使用。先让 `TestRunSession` 复用 `TestRunRecorder`，再加 `Each` 和 JUnit，否则每处都要改两遍。

报告写入器放在 `Old8Lang.Runtime/Testing/JUnitReportWriter.cs`。

普通运行（不带任何测试参数）在用例失败时仍返回 0，这一行为不变。CI 应使用 `--test-junit` 或 `--test-events`，在 CLI 文档中写明。

## 7. 登记位置

`TestRunner` 的方法名分散登记在多处，新增 `Each` 时都要改：

- `TestRunnerClassLangValue` 的三处分派表
- `StaticClassNamedArguments`
- `VmStaticClassRegistry` 与 VM 的 `InvokeTestRunnerCallback`
- `TestDiscovery`
- 语言服务器中按名称处理 `TestRunner` 的地方

`Each` 是方法名，不是关键字，不涉及词法登记。
