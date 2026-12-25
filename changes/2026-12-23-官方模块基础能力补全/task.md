# 任务清单

状态：已完成（2026-12-24），实测见 [test.md](test.md)。

## P0 整理

- [x] 按 [设计 §3](design.md#文件拆分) 拆分 `WebApiServerBinding.cs`，更新 `api-catalog.json` 的 `implFile`
- [x] `TestRunSession` 改为复用 `TestRunRecorder`
- [x] 对比整理前后的事件文件内容

## P1 路由与请求

- [x] 新增 `WebApiRouteTable` 及单元测试
- [x] 服务端改用路由表，支持 `PUT`、`DELETE`、`PATCH`
- [x] 语言侧增加 `Put`、`Delete`、`Patch`
- [x] 增加 `Param`、`Query`、`Header`
- [x] 三模式契约用例

## P2 响应

- [x] 确认 `WWW-Authenticate` 可以设置
- [x] 新增并导出 `WebApiResponse`
- [x] 状态码、头、正文校验
- [x] 三模式契约用例与头注入用例

## P3 MessagePack

- [x] `targetType` 改为可选
- [x] 数组还原为 `List`，处理时间戳和未知扩展
- [x] 启用不可信数据保护
- [x] 往返、损坏数据、深层嵌套用例

## P4 参数化测试

- [x] 按 [设计 §7](design.md#7-登记位置) 登记 `Each`
- [x] 单组 ID、筛选、`parentCaseId`
- [x] `TestDiscovery` 识别 `Each`
- [x] 桌面 IDE 测试树显示并单独运行
- [x] VS Code 测试树显示并单独运行

## P5 JUnit

- [x] 新增 `JUnitReportWriter`
- [x] 解析 `--test-junit`
- [x] 覆盖通过、失败、脚本异常、筛选无匹配

## P6 收口

- [x] `tests/Catalog/api-catalog.json` 登记新 API
- [x] `Docs/API_REFERENCE.md` §4.11、§6.2；Protobuf 注明仅供宿主使用
- [x] `Docs/MODE_SUPPORT.md` 的 WebAPI 行与宿主专用入口表
- [x] `Docs/CLI_GUIDE.md` 的 `--test-junit`、`Each` 的筛选方式、CI 示例
- [x] `Docs/DEVELOPER_TOOLS.md` 的测试发现说明
- [x] `Docs/CHANGELOG.md`，包括 `{id}` 含义变化
- [x] `python3 tools/dev_check.py` 与默认档全量测试
- [x] 实测结果写回 [test.md](test.md)
