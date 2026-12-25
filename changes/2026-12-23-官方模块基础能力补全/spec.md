# 官方模块基础能力补全

2026-12-23 · 已完成（2026-12-24） · 调研基线 `335615e9`

| 阅读顺序 | 内容 |
|---|---|
| 本文 | 要加什么、不加什么、怎样算完成 |
| [设计](design.md) | API 形式、规则和取舍 |
| [计划](plan.md) · [任务](task.md) | 顺序、回滚点、进度 |
| [验证](test.md) | 已有实测和待执行的用例 |

第 2 批。依赖 [第 1 批缺陷修复](../2026-12-23-官方模块缺陷修复/spec.md)，全部批次见 [其 §5](../2026-12-23-官方模块缺陷修复/spec.md#5-与其他批次的关系)。

## 1. 要解决的问题

| 模块 | 现在的情况 |
|---|---|
| WebApiServer | 只有 `GET`、`POST` 和固定路径。读不到请求头、查询参数，也不能设置状态码和响应头 |
| Serialization | MessagePack 能写不能读，除非调用方是 C# |
| TestRunner | 用 `for` 循环能注册多组数据，但用例没有稳定 ID，不能单独筛选运行。没有 CI 通用的报告格式 |

## 2. 范围

| 编号 | 需求 | 例子 |
|---|---|---|
| R1 | 新增 `Put`、`Delete`、`Patch` | `app.Put("/users/{id}", handler)` |
| R2 | 路径参数 | `request.Param("id")` |
| R3 | 查询参数、请求头 | `request.Query("page")`、`request.Header("Authorization")` |
| R4 | 自定义状态码和响应头 | `return Net.WebApiResponse(201, user)` |
| R5 | 读取 MessagePack | `Serialization.MsgPackDeserialize(data)` |
| R6 | 参数化测试 | `TestRunner.Each("加法", cases, (a, b, sum) -> {...})` |
| R7 | JUnit 报告 | `--test-junit result.xml` |

所有新能力在解释、IL、VM 三种模式下行为一致。

### 明确不做

- 通配路径、正则路径、可选参数、`OPTIONS` / `HEAD`、文件上传、流式响应。
- 中间件（第 3 批）、异步回调（第 4 批）。
- Protobuf 反序列化。语言侧无法构造 protoc 生成的类型，C# 官方库也没有动态消息。现有 Protobuf 入口保留，文档注明仅供宿主 C# 使用。
- 把 MessagePack 数据直接还原成类实例。
- 一次运行多个测试文件并合并报告。CI 为每个文件生成一份 XML，由 CI 平台汇总。

## 3. 验收条件

| 编号 | 必须证明的结果 |
|---|---|
| A1 | 五种方法、路径参数、查询参数、请求头在三种模式下结果一致 |
| A2 | 固定路径优先于参数路径，结果与注册顺序无关 |
| A3 | 404、405（含 `Allow`）、413、415、500、503 的现有行为不变 |
| A4 | 响应头不能被用来注入额外的头或正文 |
| A5 | MessagePack 往返后，标量、列表、字典、`null` 的值与语言类型符合 [设计 §4](design.md#4-messagepack-反序列化) 的对照表 |
| A6 | 损坏或恶意构造的 MessagePack 数据返回可捕获错误，不会耗尽资源 |
| A7 | `Each` 的每组数据有稳定 ID，可只运行其中一组。IDE 和 VS Code 能显示并单独运行 |
| A8 | 生成的 XML 能被 JUnit 解析器读取。失败、脚本异常、筛选无匹配都有体现 |
| A9 | 不传新参数时，现有事件文件内容不变 |
