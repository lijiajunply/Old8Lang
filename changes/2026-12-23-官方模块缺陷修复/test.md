# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

只有 §1 已执行。§2 以后都是待执行的计划。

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

## 2. 待执行的用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | 异步用例：等待后失败、立即失败、成功，三模式 | Conformance | A1 |
| T02 | 普通函数返回失败任务、成功任务、非任务值 | Conformance | A1 |
| T03 | `Assert.Throws` / `NotThrows` 的异步函数和返回任务的函数 | Conformance | A1 |
| T04 | `Describe` 传入异步函数、返回任务的函数。断言错误码，且套件数为 0 | Conformance | A1 |
| T05 | `--test-events` 下异步用例失败：事件状态、耗时、退出码 | Integration `TestRunProtocolCliTests` | A2 |
| T06 | 三模式注册异步路由：错误码相同，端口未监听 | Conformance | A3 |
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

尚未执行。完成后填写日期、提交、命令、通过/失败数和结论。
