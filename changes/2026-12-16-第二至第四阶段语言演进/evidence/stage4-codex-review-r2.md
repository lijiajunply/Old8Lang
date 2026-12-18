# 第四阶段 Codex 全范围审核 R2

2026-12-18，本会话直接审核，输入为 agy R1 完整报告、Claude R1 修复、相对 dd2397d 的第四阶段工作树与新增复合赋值迁移。Claude 已明确停写，用户保护文件指纹一致，暂存区为空。

结论为退回批量修复。默认门禁通过不能覆盖下面未被原测试覆盖的行为。尚未批准提交。

## 核查范围与证据边界

已核查 union 解析与合成构造、模式身份、泛型特化、JSON 与字节码元数据、Result 预置和组合、异步状态与 await using 暂缓、扩展会话作用域与官方装配、冻结容器与桥接、词法六符号迁移、语义与 LSP 接入、文档及测试证据。未进行实际 IDE 窗口或真实用户数据验证。

本会话新增 CLI 探针按 -s → -f → -il → -vm 执行。源文件及原始日志在 /tmp/old8-s4-codex-review，修复时应将相关契约补为正式回归。所有下列复现均来自现有 Release CLI，三个执行模式结果一致。

## R2-1 高优先级，union 可绕过封闭标签工厂构造非法状态

位置为 ClassParser.cs 的 ParseUnionDeclaration，约 493–499 行。合成的 init 可以通过普通类型构造入口调用，未验证标签及负载。

复现 union_forge.old8 定义 `union State { Idle Done(value:int) }`，随后调用 `State("Unknown",7)`。三端均退出 0 并输出 `State.Unknown`。这破坏封闭标签集合和穷尽分析前提，且可以绕过各标签字段类型检查。

要求禁止用户直接调用内部表示构造器，或提供不泄漏内部表示的同等校验。覆盖未知标签、已知标签错误负载、重调 init 及普通类构造不回归。不能只修打印或 JSON。

## R2-2 高优先级，JSON 丢失名义声明身份

位置为 JsonFunction.cs 的 union 序列化约 116–139 行及 RestoreUnion。序列化仅输出短类名 `$union`，没有模块声明身份或泛型身份。

复现 json_identity.old8，a.old8 与 b.old8 各定义同名 `State<T>`。序列化 A.State<string>.Done("ok")，使用 B.State<string>.Idle 作模板恢复，三端均接受且与 B.State<string>.Done("ok") 相等，退出 0。与设计要求的跨模块稳定声明身份不符。

要求持久格式区分声明和泛型身份，错误模板明确拒绝，同一声明正确往返。明确记录旧格式读取边界与迁移规则，不能用可移动源码绝对路径替代未说明的外部稳定格式。

## R2-3 中优先级，FlatMap 未检查兼容 E

位置为 ResultPrelude.cs 约 89–104 行，design.md §E2 明确要求回调返回兼容 E。

复现 flatmap.old8，`Result<int,string>.Ok(1).FlatMap((v) -> Result<int,int>.Err(7))` 三端均接受，IsFailure 输出 true。实现只检查是否匹配任意 Result 标签，用户 API 文档还省略了原设计的兼容 E 约束。

要求保持已确认设计，检查不兼容错误类型并给一致 TypeError，兼容的错误类型与 any 边界应有明确规则。Map 与 FlatMap 的结果类型/身份及 Err 原对象透传一起核对，不能通过文档删除约束掩盖。

## R2-4 中优先级，CaptureAsync 的函数值引用未注入

位置为 ResultPrelude.cs 约 164 行，仅 UsesCall 检测直接调用。

复现 capture_ref.old8，`capture <- CaptureAsync`，随后 `await capture(work)`。Parser 退出 0，解释/IL/VM 均退出 1，名称未定义或变量未声明。作为公开全局函数应可按既有函数值规则引用与传递。

要求按符号使用正确注入，并保持用户同名声明优先与模块隔离，覆盖函数引用、高阶传递及直接调用，不采用新增关键字解决 API 名称。

## R2-5 中优先级，4.4 结论需要重新评估证据

新六符号词法已经实施，design.md 351 行也已更新单 Token 事实。现有合法三元/安全访问测试通过，只能证明旧表达式仍可解析。候选 `expr?` 被当前 Parser 拒绝，也只能证明尚未发布，不能证明候选必然有歧义。

要求更新“第四阶段 4.4 传播符号评审结论”，分别记录已解除的赋值词法问题、仍需定义/验证的候选消歧与返回类型规则、await/闭包/finally/defer/显式异步释放的控制流等价性。若声称冲突，给具体 token 序列和两种合法解释，无法证明时写为尚未评估。`await using` 已暂缓，应同步修改仍将其视为已发布清理路径的表述。“旧合法语料零变化”与不保留旧复合赋值拼写的实际迁移矛盾，应限定为后缀传播未启用所致的变化范围。

不自动发布后缀问号，不以新赋值符号通过推断传播已完整验收。按本次用户要求更新已经过期的阻塞结论。

## 后续

以上按完整批次交 Claude 修复和自测。完成并明确停写后由本会话全量复审。修复证据、正式回归、门禁计数和模式边界需一起更新。受保护 Docs/README.md、Docs/examples/*、changes/Todo.md 保持不变，旧示例拼写冲突继续如实记录。
