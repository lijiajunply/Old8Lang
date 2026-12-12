using Xunit;

// VM 的 Task/Thread 静态分发在跨集合并发时存在调度竞态（见 changes/Todo.md），
// 逐断言证据要求判定可复现，因此整套 Conformance 串行执行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
