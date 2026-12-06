# 资源、异步与边界行为专项评审

日期：2026-12-03。延续用户的整体代码评审，本轮排除已记录的 nullable 与未使用代码问题，检查资源所有权、异步回调、网络边界及异常处理。仅新增评审材料和复现工具，不修生产实现。

## 已复现的功能问题

### Q1 / P1：TCP 文本接收破坏跨读取边界的 UTF-8 字符

位置：`Old8Lang.NetLib/SocketClient.cs:64–66`。

每次 ReadAsync 都独立执行 Encoding.UTF8.GetString；TCP 读取边界不等于字符边界。回环端发送一个“中”，客户端连续三次 ReceiveAsync(1)，结果拼接为“���”。这不是只有调用者选小缓冲区才存在的缺陷；正常网络拆包同样可能在任意字符的字节之间断开。

建议：明确字节流与文本流 API。文本读取使用跨调用保留状态的 Decoder 或 StreamReader，再决定按分隔符、长度还是字节块返回。只把缓冲区调大不能修复。测试覆盖一到四字节字符、混合 ASCII、跨多次读取及 EOF 时的不完整字符。

### Q2 / P1：WebSocket 释放路径直接 Dispose 未结束的任务

位置：`Old8Lang.NetLib/WebSocketClient.cs:230–243`。

DisposeAsync 依次释放客户端、CTS、接收 Task，没有先取消并 await 接收循环。Task.Dispose 不能用于等待任务结束，未完成时会抛 InvalidOperationException。探针通过反射给实际 WebSocketClient 注入未完成 Task，调用真实 DisposeAsync，稳定得到该异常；这验证了释放路径对“接收仍在运行”状态的不正确处理，尚不是网络竞态压力测试。

建议：给释放定义幂等状态；保存 CTS/Task 局部快照，取消接收、按连接状态结束/中止底层 IO、await 接收任务并处理预期取消，最后释放资源。不要在任意状态直接 Dispose 接收任务。还需测试回调内触发释放的重入，避免等待自己导致死锁。

### Q3 / P2：WebSocket 空消息丢失

位置：`Old8Lang.NetLib/WebSocketClient.cs:87–111`。

EndOfMessage 分支位于 result.Count>0 分支内部。合法空文本消息的长度为零，因此不会触发事件；分片消息若以空的最终片结束，也可能延迟派发并污染下一条消息的缓冲。

回环 WebSocket 服务端发送空文本和“barrier”后正常关闭，预期两次文本回调，实际只有一次。建议将“追加本片数据”和“按 EndOfMessage 派发、清空缓冲”分开；补空文本、空二进制和空终止片测试。空终止片风险本次仅由源码判断，未单独执行探针。

## 源码确认的问题与风险

### Q4 / P1：MQTT 异步多播事件只等待最后一个订阅者

位置：`Old8Lang.NetLib/MqttClientWrapper.cs:69、77、91`。

三个 public event 都是返回 Task 的委托，却直接 await Event.Invoke(...)。C# 多播调用会调用各订阅者，但只返回最后一次调用的返回值，所以前面的异步 Task 没有被等待；异常也不会作为该次 await 的结果传回。这在多个异步订阅者时造成事件处理完成时序和失败传播错误。属于源码与语言规则确认，本次没有连接 MQTT broker 做端到端验证。

建议：先捕获委托快照，再对 GetInvocationList 顺序 await，或在明确定义并发及异常聚合语义后 Task.WhenAll；不要顺便假设订阅者之间互不依赖。

### Q5 / P2：单次预测创建的 PredictionEngine 没有释放

位置：`Old8Lang.MachineLearningLib/ModelPredictor.cs:24–25`。

PredictSingle 每次创建可释放的 PredictionEngine 并直接返回预测结果，无 using/finally。官方类型实现 IDisposable，释放过程涉及内部行游标/映射器。这里确认的是没有确定性释放，不是已经实测内存泄漏；本轮分析器也没有报告此点，说明零诊断不能代替 API 所有权核查。

建议：确认本地 6.0.0 版本 PredictionEngineOptions.OwnsTransformer 的实际语义，在“调用者继续拥有 model”的前提下释放 engine；不能只加 using 后意外释放共享模型。若引入池，另验线程安全，PredictionEngine 不可直接共享给多个并发调用。

### Q6 / P2：CLI 的 PackageService 多条路径没有释放

代表位置：`Old8Lang.App/Commands/CertCommand.cs:102、153、212`，以及 PackCommand:63、SignCommand:74、UnpackCommand:82、VerifyCommand:69。

CA2000 报告局部 new PackageService 未释放。源码核对 PackageService.Dispose 会释放 RemoteSource，命令方法没有 using/finally。建议为这些局部拥有的 service 增加 using，覆盖成功和异常出口。短命 CLI 进程退出并不能替代清晰的所有权；但未实测句柄增长，不把每条警告都夸大为长期泄漏。

### Q7 / P2：MQTT 断开吞掉全部异常和取消

位置：`Old8Lang.NetLib/MqttClientWrapper.cs:143–157`。

公开 DisconnectAsync(ct) catch(Exception) 后无条件正常返回，包含 OperationCanceledException。调用者无法区分成功、取消或协议/传输失败。建议区分显式断开与 DisposeAsync 内部尽力清理策略，明确取消传播与错误通知。本轮只核查源码，未模拟 broker 故障。

## 观察项与排除项

- **Q8 / 待定，EOF 状态**：`SocketClient.cs:65–66` 收到零字节仍保持 IsConnected=true，回环探针已观察到。TCP 允许半关闭，不能单凭该标志宣布“整条连接已经断开”的确定缺陷。应先定义 IsConnected 是传输对象状态、可读状态还是完整双向可用，再设计 EOF/半关闭 API；不要直接把零读取一律变成全关闭。
- **CA2000 所有权转移**：ResourceManager 将 SemaphoreSlim 等放入 ResourceWrapper/字典，并有释放路径；HttpWebClient 将子内容交给 using 的 MultipartFormDataContent。不能直接根据诊断认定所有正常路径都泄漏。Http 上传在 Add 前异常时的资源归属还可进一步检查，不在本次直接给泄漏结论。
- **CA2213 测试监听器**：LoopbackHttpTestServer 的 Dispose 实际调用 listener.Stop；分析器未识别这种释放等价路径，本次不将其计入确认缺陷。
- **CA1068 七条**只是 CancellationToken 参数顺序建议，不是行为错误；调整公开签名需要兼容性检查，不应与优先修复项混为一谈。
- **throw ex 的误报候选**：VM/VirtualMachine.Core.cs:1056 位于 replacedException 分支，抛出的是已经替换的新异常；原异常分支使用 throw。不能按文本搜索命中就要求改为 throw。

## 分析器与证据强度

显式启用 CA2000、CA2213、CA2012、CA2016、CA2200、CA2021、CA2241、CA2018、CA2202、CA2022、CA1068。全解重编译成功，49 条警告：新增规则 47 条（CA2000=39、CA1068=7、CA2213=1），另有已记录的两条 CS8604。新增规则中生产 44 条、测试 3 条；完整原始诊断见 quality-diagnostics.tsv。

本次是定向评审，不覆盖全部 Roslyn 规则、Rider inspection、安全审计或完整运行时语义。Q1–Q3 有最小复现，Q4–Q7 是源码/契约判断，Q8 是已观察行为但产品契约待定。没有实测长期资源泄漏、MQTT broker 或 ML 训练流程。

复现入口为 `python3 changes/2026-12-03-CSharp现代化与空值契约评审/run-quality-probe.py`。脚本只在临时目录创建 .NET 项目，引用真实 NetLib 项目，网络通信限定 127.0.0.1。探针不是回归修复，不代表缺陷已解决。

## 后续实施与验证

先修 Q1/Q2，再修 Q3/Q4；资源所有权和异常策略分提交推进。新增测试分别覆盖 TCP 拆包字符、WebSocket 释放进行中的接收任务与消息边界、多个 MQTT handler 的完成与异常、共享 ML model 的生命周期。保持程序集边界，官方模块注册不变；若调整公开 API，补 nullable-enabled 消费者编译与兼容性检查。后续实现再运行相关 xUnit 和默认档；当前没有生产实现变更，不执行全量语言脚本或性能套件。

## 外部依据

- [Task.Dispose 官方契约](https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.dispose?view=net-10.0)：未完成任务不可 Dispose。
- [C# 委托调用规则](https://learn.microsoft.com/dotnet/csharp/programming-guide/delegates/using-delegates)：多播委托返回最后一个调用结果。
- [PredictionEngine 官方类型说明](https://learn.microsoft.com/en-us/dotnet/api/microsoft.ml.predictionengine-2?view=ml-dotnet)：具有 Dispose，且非线程安全。
- [PredictionEngine 官方源码](https://source.dot.net/Microsoft.ML.Data/Prediction/PredictionEngine.cs.html)：解释 disposer 与 transformer 所有权；落地修复仍须以本地 6.0.0 程序集确认。
