# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

§1 是修改前的实测，§4 是修改后的结果。

## 1. 已完成的实测

2026-12-23，macOS，现有 Debug 构建，脚本放在临时目录，未改仓库。

### 异步回调

`bad` 是先等待 1 毫秒再抛错的异步函数。

| 调用 | 解释 | IL | VM |
|---|---|---|---|
| `It(async () -> { Assert.AssertEqual(1, 2) })` | TYPE_ERROR | passed=true | passed=true |
| `RunTest("…", () -> bad())` | passed=true | passed=true | passed=true |
| `Assert.NotThrows(async () -> { throw "x" })` | TYPE_ERROR | 通过 | 通过 |
| `Assert.NotThrows(() -> bad())` | 通过 | 通过 | 通过 |
| `Assert.Throws(async () -> { throw "x" })` | TYPE_ERROR | ASSERTION_ERROR | ASSERTION_ERROR |
| `Describe(async () -> { await …; It(…) })` | TYPE_ERROR | 接受，用例数 0 | 接受，用例数 0 |

### 异步路由

| 操作 | 解释 | IL | VM |
|---|---|---|---|
| 注册 `async (request) -> …` | 报错 | **不报错** | 报错 |
| 请求该路由 | — | 500 | — |

### 类实例传给 ORM

| 模式 | `Database.Insert(orm, User())` |
|---|---|
| 解释、VM | `ARGUMENT_ERROR`，说明实体必须是宿主对象 |
| IL | `SQLite Error 1: 'no such table: __cls_User'` |

F4 只读过代码，没有连接 MySQL 或 PostgreSQL 验证。

## 2. 用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | 异步用例：等待后失败、立即失败、成功，三模式 | Conformance | A1 |
| T02 | 普通函数返回失败任务、成功任务、非任务值 | Conformance | A1 |
| T03 | `Assert.Throws` / `NotThrows` 的异步函数和返回任务的函数 | Conformance | A1 |
| T04 | `Describe` 传入异步函数、返回任务的函数。断言错误码，且套件数为 0 | Conformance | A1 |
| T05 | `--test-events` 下异步用例失败：事件状态、耗时、退出码 | Integration `TestRunProtocolCliTests` | A2 |
| T06 | 三模式注册异步路由：错误码相同，同步路由仍可注册 | Integration `WebApiCrossModeContractTests` | A3 |
| T07 | 类实例、字典、列表传给三个写入方法 | Conformance | A4 |
| T08 | `OrmInsertSql.Build` 对四种连接生成的完整 SQL | Libraries `Database/` | A5 |
| T09 | SQLite 主键回填不变。MySQL、PostgreSQL 真实插入标 `EnvironmentRequired` | Libraries `Database/` | A5 |

用例必须断言具体结果和错误码，不能只断言“抛出异常”。

## 3. 命令

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~ApiTestRunner|FullyQualifiedName~ApiWebApiServer|FullyQualifiedName~ApiDatabase"
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~Database"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

## 4. 实测记录

2026-12-23，macOS，分支 `fix/official-module-defects`，基于 `f23e5b5a`。

| 项目 | 结果 |
|---|---|
| 新增用例，修改前 | T01–T07 按预期失败 |
| 新增用例，修改后 | 全部通过 |
| `python3 tools/dev_check.py` | 通过，0 警告，77 个架构边界测试通过 |
| 默认档全量，Release，`--gate pr` | 8192 项，8191 通过，1 失败，退出码 1 |
| 契约报告 | 通过 |
| `--profile environment --environment mysql,postgres` | 通过，含 MySQL 与 PostgreSQL 真实插入 |

**唯一失败项**：`VMValueRepresentationTests.ClosureUpValueWriteBackLoop_ZeroPerIterationAllocation`，实测分配 166456 B，阈值 64 KB。随后单独运行 5 次、整个 Backends 项目运行 3 次（每次 1749 项）均通过。该用例的偶发超限此前已记入 [Todo](../Todo.md)，本批没有改动闭包写回代码。没有再跑一次全量门禁来得到零失败的结果。

**没有发现仓库内原本假通过的测试**：除上述一项外，现有测试没有因为开始等待任务而失败。

契约用例涉及 Ctrl+C 停止服务。在 shell 中用 `&` 后台运行测试会忽略中断信号，使 `H03_To_H09` 超时，需在前台运行。
