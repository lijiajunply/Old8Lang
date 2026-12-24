# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

只有 §1 已执行。

## 1. 已完成的实测

2026-12-23，macOS，现有 Debug 构建。

| 操作 | 解释 | IL | VM |
|---|---|---|---|
| `ExecuteQuery` 结果按列名取值，含空值、浮点、大整数 | 正确 | 正确 | 正确 |
| `JsonSerialize(类实例)` | 仅公开字段 | 相同 | 相同 |
| `MsgPackToJson(类实例)` | `{}` | 报错 | 报错 |
| `Gui.State([1, 2])` | 报错 | 报错 | 报错 |

说明取值规则可以复用 JSON 的实现，MessagePack 目前不能正确处理类实例。

## 2. 待执行的用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | `Before` / `After` 顺序、提前返回、三处抛错、替换响应 | Conformance | A1 |
| T02 | 连续两个请求之间数据隔离 | Conformance | A2 |
| T03 | 六个表方法，字典和类实例输入，自定义主键 | Conformance | A3 |
| T04 | `Where`：多条件、`null`、列表、空列表、空字典、SQL 字符串 | Conformance | A3 |
| T05 | 名称和值含引号、分号、注释、空格、中文 | Libraries `Database/` | A4 |
| T06 | 四种连接生成的完整 SQL | Libraries `Database/` | A3、A4 |
| T07 | 事务提交与回滚 | Libraries，真实数据库标 `EnvironmentRequired` | A3 |
| T08 | JSON 输出与抽取前逐字节比较，三模式 | Conformance | A5 |
| T09 | MessagePack 类实例：私有字段不输出，嵌套实例，循环引用报错 | Conformance | A5 |
| T10 | 集合状态：取出后修改、相同内容写入、嵌套、超深 | Libraries `Gui/` | A6 |
| T11 | 每个控件：挂载、更新、事件、类型不符、不形成循环 | Libraries、Conformance | A7 |
| T12 | `Scroll` 内的控件在状态变化后刷新 | Libraries `Gui/` | A7 |
| T13 | 真实窗口：焦点、中文输入、滚动、1 万行表格 | Integration `GuiRealWindowTests` | A7 |
| T14 | 手工标注的脚本：分支、循环、异常、类、lambda、生成器、异步、导入、未调用函数 | Integration | A8 |
| T15 | `--coverage` 与 `-il`、`-vm` 的冲突；脚本失败时仍有报告且退出码不变 | Integration | A8 |
| T16 | 有无覆盖率的执行耗时 | Benchmarks，标 `Performance` | A9 |

T14 的期望行写在用例中，不能用程序输出反推。

## 3. 命令

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~Database|FullyQualifiedName~Gui"
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~Api"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Architecture|FullyQualifiedName~Gui|FullyQualifiedName~Coverage"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

## 4. 实测记录

### 全量门禁

2026-12-24，提交 `c6e69ec47`，macOS arm64，Release，`--gate pr`：8373 项全部通过。

| Parser | Conformance | Runtime | Backends | Libraries | LanguageServer | Integration |
|---|---|---|---|---|---|---|
| 1451 | 2931 | 431 | 1749 | 274 | 932 | 605 |

本批刚完成时单独跑过一次，8347 项中 1 项失败（`Records_MatchBaselineGoldens`）：语法节点新增的公共属性改变了解析器金标准，改为内部属性后通过。

### 数据库

环境档 `mysql,postgres`（strict）12 项通过，含 `Database.Table` 与事务。

### GUI 控件

- 无窗口 Avalonia 测试通过，含 1 万行表格只绘制可见行。
- 真实窗口：`-f` 打开含输入框、复选框、下拉框、滑块和 200 行表格的窗口，后台写入状态后正常刷新并退出。
  **外观没有人工确认**：系统没有授予屏幕录制权限，无法截图。

### 覆盖率

- 逐行结果与手工标注一致。
- 解释器运行时间（5 次中位数）：改动前 0.91 秒，改动后 0.83 秒，开启覆盖率 0.94 秒。

没有在 Windows 和 Linux 上验证。
