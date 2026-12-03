# 分阶段实施计划

本次只完成评审；以下阶段尚未实施。每阶段独立提交，避免把风格替换与契约变化混入一个大补丁。

| 阶段 | 工作 | 依赖与验收 | 回滚点 |
| --- | --- | --- | --- |
| 1 | N1 调试字典键；N2 互操作列表和字符串输出契约 | 补边界测试，正常/null 值往返；Runtime nullable 警告清零；核对外部调用样例 | 两项分别提交，可单独回退 |
| 2 | N3 Try 输出；N4 模型初始化、生成器、Visitor 语义；N5 struct default | 先内部后公开 API；成功/失败流分析样例；default 状态回归；生成器功能回归 | 按程序集拆分，不全局改 Visitor |
| 3 | N6 Tests 分目录启用分析 | 以 238 条基线分类，不用批量 ! 清零；默认测试档通过，最后切 enable | 保留未迁移文件现状，每批独立回退 |
| 4 | N7 nullable 门禁；M1 LSP 对齐 C# 14 | 前置清零；确认门禁拦截新增诊断；LSP 编译与相关测试通过 | 配置变更独立提交 |
| 5 | M2 局部 field/集合表达式；Span 候选与库互操作补查 | 无行为变化；缓存/通知语义测试；性能改动必须有前后基准；nil 合约先测试再标注 | 单类型/单热点独立提交 |

验证命令按任务选取：

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet build Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore --no-incremental -p:Nullable=enable
```

接口/注解变化增加 nullable-enabled 消费者编译检查；分析特性的测试需检查“成功分支可直接使用”和“失败分支有诊断”，不能只跑运行时断言。

若涉及模块装配或作用域派生，额外执行仓库 Architecture 测试。性能用例按指南放 Performance/PerformanceSmoke 对应档。若实施中新增 Old8Lang 语法，必须按语法→解释→IL→VM 顺序推进；本评审没有新增语言语法，不触发四级执行要求。

## 补充阶段：未使用代码清理

按 unused-code.md 的分类，先局部纯值、初值和 discard，再核查私有成员，最后处理公共参数及可能未接线的逻辑。调用有副作用时只移除返回值绑定。每批按所属程序集跑相关测试；涉及解析和三后端时验证原有行为，公共签名变化额外验证消费者。测试和基准中的未使用结果必须保留测试动作。完整 245 条诊断仍待实施，不进行全仓自动修复。

## 补充阶段：资源与网络边界

按 runtime-quality.md 优先处理 Q1/Q2 数据损坏及释放异常，再处理 Q3/Q4 消息和异步事件，最后推进 Q5–Q7 所有权与异常策略。Q8 的 EOF/半关闭状态先定契约。每项独立提交并保留回滚点；本次只完成检查、复现和留痕。
