# 任务清单

状态：已完成，待合并。实测见 [test.md §4](test.md#4-实测记录)。

## 方案

- [x] 三模式实测四个问题，记录到 [test.md §1](test.md#1-已完成的实测)
- [x] 定位原因，确定改法

## P0 复现用例

- [x] 新增 `Api/ApiAsyncCallbackConformanceTests.cs`（T01–T04），`TestRunProtocolCliTests` 增加 T05
- [x] `WebApiCrossModeContractTests` 增加 T06
- [x] `Api/ApiDatabaseModuleConformanceTests.cs` 增加 T07
- [x] 确认修改前失败，记录输出

## P1 等待异步任务

- [x] 新增 `CallbackCompletion`
- [x] 修改 `It` / `Test` / `RunTest`
- [x] 修改 `Assert.Throws` / `Assert.NotThrows`
- [x] 修改 VM 的两处回调入口
- [x] `Describe` 拒绝异步函数和返回任务的函数，并移除半成品套件
- [x] 验证失败用例能写入事件文件并使退出码非零

## P2 异步路由

- [x] 确认 IL 实例方法调用时 `NativeCallContext.Current` 可用
- [x] 在 `BindHandler` 最前面加异步检查

## P3 ORM

- [x] `IsLanguageCarriedType` 改为沿继承链检查
- [x] 抽出 `OrmInsertSql.Build`，补 T08
- [x] 按数据库类型取回主键，补 T09 的 SQLite 部分
- [x] T09 的 MySQL、PostgreSQL 真实插入（`EnvironmentRequired`）

## P4 收口

- [x] `python3 tools/dev_check.py`
- [x] 默认档全量测试（1 项已知偶发失败，单独重跑通过）
- [x] 更新 `Docs/API_REFERENCE.md` §6.1、§6.2（§4.11 原有描述已与修复后的行为一致，无需改动）
- [x] 更新 `Docs/MODE_SUPPORT.md` 的 TestRunner 说明
- [x] 更新 `Docs/CHANGELOG.md`，写明假通过的测试会变红
- [x] 实测结果写回 [test.md](test.md)
