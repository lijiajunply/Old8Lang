# 2026-12-28 验证

## 首轮独立审核

独立审核初审发现发布阻塞级漏检：VM 全局函数注册表不区分大小写，而 `BytecodePreflight.ConcurrentGlobals` 使用 `Ordinal`，导致 `buffer`、`toListAsync`、`foreachasync`、`parallelmap`、`withCancellation`、`SPAWN` 以及展开/命名实参形式绕过执行前检查；另发现 `Thread.Sleep`、`Sleep`、`Thread.CurrentThread` 等线程入口未拦截，以及参数类型注解和用户类 `extension object` 同步方法被误拒。

## 修复后复测

- `dotnet test tests/Old8Lang.Tests.Integration -c Release --filter FullyQualifiedName~Playground`：**352/352** 通过。新增的 `PlaygroundPreflightTests` 覆盖大小写变体、展开/命名实参、`try/catch` 包裹、`Spawn`/`Sleep`/`Thread.Sleep`/`GetCurrentThreadId`、`extension object` 正例，以及参数注解被 `Map` 回调/可调用字段/运算符重载绕过时的拒绝；`PlaygroundPreflightBindingTests` 增加 `CallNative` 受限名称大小写变体。参数类型注解因 VM 回调入口不校验而不作为接收者依据，缺口登记见 [Todo](../../changes/Todo.md)。
- `dotnet build Old8Lang.slnx -c Release`：0 警告、0 错误。
- Chrome 159 浏览器测试 **117/117** 通过（新增大小写/线程变体拒绝断言，以及递归错误重建 Worker 的 fake worker 用例）；`_framework` Brotli 5.77 MB。详见 [Playground 测试记录](../2026-12-23-WebAssembly在线Playground/test.md#2026-12-28-后续独立复审修复与复测)。
- 独立复审：**已签收**（2026-12-28，提交 `964d8a272`）。审核确认 FIX-09 预检与接收者分析同最终 VM 分派一致，大小写变体、线程入口及四类参数注解绕过路径均被拒绝；FIX-07 的 VM 递归保护部分一并签收。
