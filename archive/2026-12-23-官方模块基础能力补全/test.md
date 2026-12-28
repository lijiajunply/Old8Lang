# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

只有 §1 已执行。

## 1. 已完成的实测

2026-12-23，macOS，现有 Debug 构建，三种模式结果相同：

| 操作 | 结果 |
|---|---|
| 注册 `/users/{id}`，请求 `/users/42` | 404 |
| 注册 `/a b`，请求 `/a%20b` | 404 |
| 处理器读取 `request.Headers` | 500 |
| 处理器返回元组 `(201, "x")` | 500 |
| 同步处理器中读取异步任务的 `.Result` | 200，返回值正确 |
| `MsgPackDeserialize(data, "Dictionary")` | `ARGUMENT_ERROR` |
| `DeepClone({"a": 1, "b": {1, 2}})` 后取 `["b"][1]` | 2 |
| `for` 循环中注册两组 `It` | 分别执行、分别报告，ID 为 `runtime:0/0:…` |
| 用 `套件/用例` 筛选上述循环用例（仅测 VM） | `no-match`，退出码 1 |
| 用例失败时的退出码 | 普通运行 0，带 `--test-events` 为 1 |

失败事件的 `error` 字段包含终端颜色代码。

## 2. 待执行的用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | 路由表：优先级、注册顺序无关、冲突、非法写法、编码、`%2F`、末尾斜杠 | Libraries `Net/` | A2 |
| T02 | 五种方法与 `Param` / `Query` / `Header`，含中文、空值、同名参数、大小写 | Conformance | A1 |
| T03 | 404、405 与 `Allow`、413、415、500、503 回归 | Libraries、Integration | A3 |
| T04 | 状态码边界、204 带正文、非法头名、值含换行、禁止的头、多个 `Set-Cookie` | Libraries、Conformance | A4 |
| T05 | 对照表中每一行的往返结果，含整数边界 | Conformance | A5 |
| T06 | 截断、随机字节、超深嵌套、声明超大长度 | Libraries `Serialization/` | A6 |
| T07 | 宿主 C# 传 `Type` 的现有用例 | Libraries | A5 |
| T08 | `Each`：展开、单值、元组、空数据、参数不符、异步、某组失败 | Conformance | A7 |
| T09 | 声明 ID、单组 ID、短名称筛选，三模式 | Integration `TestRunProtocolCliTests` | A7 |
| T10 | 静态发现识别 `Each` | Parser、LanguageServer | A7 |
| T11 | 两个编辑器的测试树：挂载、单独运行、旧事件兼容 | Integration、VS Code 测试 | A7、A9 |
| T12 | JUnit：通过、失败、脚本异常、无匹配、颜色代码、非法字符 | Runtime、Integration | A8 |
| T13 | 不使用新参数时，整理前后的事件文件逐字段比较，忽略运行 ID 和耗时 | Integration | A9 |

网络用例只监听 `127.0.0.1` 的临时端口。

## 3. 命令

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~WebApi|FullyQualifiedName~MessagePack|FullyQualifiedName~Serializ"
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~ApiWebApiServer|FullyQualifiedName~ApiSerialization|FullyQualifiedName~ApiTestRunner"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~TestRunProtocol|FullyQualifiedName~WebApi"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

## 4. 实测记录

### 全量门禁

2026-12-24，提交 `c6e69ec47`，macOS arm64，Release，`--gate pr`：8373 项全部通过。

| Parser | Conformance | Runtime | Backends | Libraries | LanguageServer | Integration |
|---|---|---|---|---|---|---|
| 1451 | 2931 | 431 | 1749 | 274 | 932 | 605 |

本批刚完成时单独跑过一次，8294 项中 1 项失败（`API-MOD-REGEX003-N1`）：标准库方法返回 `null` 的语义修正改变了预期，已更新用例并写入 CHANGELOG。

### 其他

- 拆分 Web 绑定前后，54 个测试事件文件对比无差异。
- VS Code 扩展测试全部通过。ESLint 的 8 处报错在改动前就有。
- 没有在 Windows 和 Linux 上验证。
