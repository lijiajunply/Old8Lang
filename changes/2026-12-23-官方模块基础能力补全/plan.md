# 实施计划

[需求](spec.md) · [设计](design.md) · [任务](task.md) · [验证](test.md)

```text
P0 拆分与合并 ─┬→ P1 路由与请求 → P2 响应
               ├→ P3 MessagePack
               └→ P4 Each → P5 JUnit
```

三条线互不依赖，可以分别提交和发布。

| 阶段 | 内容 | 完成条件 | 回滚 |
|---|---|---|---|
| P0 | 拆分 WebApi 文件，合并测试会话代码，不改行为 | 现有测试全过，事件文件内容不变 | 还原该提交 |
| P1 | 路由表、三种新方法、`Param` / `Query` / `Header` | A1–A3 | 还原后仍是固定路径 |
| P2 | `Net.WebApiResponse` | A4 | 移除导出 |
| P3 | MessagePack 反序列化 | A5、A6 | `targetType` 恢复必填 |
| P4 | `Each`、静态发现、两个编辑器 | A7、A9 | 移除方法登记 |
| P5 | `--test-junit` | A8 | 移除参数 |
| P6 | 文档与全量回归 | 门禁通过 | — |

## 需要停下来的情况

- **P0 出现任何行为差异**：先查清，不在拆分提交里顺手修。
- **P2 发现 `HttpListener` 禁止设置 `WWW-Authenticate`**：先确认 .NET 提供的替代写法。确实做不到时，在文档中列为限制并告知使用者，不要静默忽略该头。
