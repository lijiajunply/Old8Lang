# 任务清单

状态：方案完成，代码未开始。

## 方案

- [x] 三模式实测四个问题，记录到 [test.md §1](test.md#1-已完成的实测)
- [x] 定位原因，确定改法

## P0 复现用例

- [ ] `Api/ApiTestRunnerStaticClassConformanceTests.cs` 增加 T01–T05
- [ ] `Api/ApiWebApiServerConformanceTests.cs` 增加 T06
- [ ] `Api/ApiDatabaseModuleConformanceTests.cs` 增加 T07
- [ ] 确认修改前失败，记录输出

## P1 等待异步任务

- [ ] 新增 `CallbackCompletion`
- [ ] 修改 `It` / `Test` / `RunTest`
- [ ] 修改 `Assert.Throws` / `Assert.NotThrows`
- [ ] 修改 VM 的两处回调入口
- [ ] `Describe` 拒绝异步函数和返回任务的函数，并移除半成品套件
- [ ] 验证失败用例能写入事件文件并使退出码非零

## P2 异步路由

- [ ] 确认 IL 实例方法调用时 `NativeCallContext.Current` 可用
- [ ] 在 `BindHandler` 最前面加异步检查

## P3 ORM

- [ ] `IsLanguageCarriedType` 改为沿继承链检查
- [ ] 抽出 `OrmInsertSql.Build`，补 T08
- [ ] 按数据库类型取回主键，补 T09

## P4 收口

- [ ] `python3 tools/dev_check.py`
- [ ] 默认档全量测试
- [ ] 更新 `Docs/API_REFERENCE.md` §4.11、§6.1、§6.2
- [ ] 更新 `Docs/MODE_SUPPORT.md` 的 TestRunner 说明
- [ ] 更新 `Docs/CHANGELOG.md`，写明假通过的测试会变红
- [ ] 实测结果写回 [test.md](test.md)
