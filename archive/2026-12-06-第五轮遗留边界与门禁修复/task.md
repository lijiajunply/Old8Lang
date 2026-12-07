# 执行清单：第五轮遗留边界与门禁修复

- [x] 调研三个开放问题的根因与源码位置，创建 change 文档（`spec.md`、`design.md`、`plan.md`、`task.md`）
- [x] 阶段 1：扩展 `CapturedLocal` 与 `LocalManager` 共享捕获与 `CanEmitCastClass` 辅助，更新 CompilerVisitor / Compiler 调用点
- [x] 阶段 2：修复内存 IL 同函数内多闭包新增局部变量的共享写回，并保留 `DirectFields` 优化
- [x] 阶段 3：修复持久化 DLL 的 `TypeBuilder` `castclass` / `stfld` 缺陷与共享捕获环境接入，恢复 `ClosureAppBenchmarkRunner` 持久化 DLL 验证
- [x] 阶段 4：在 `CompileChurnRunner` 实现独立验收判定 `EvaluateAcceptance` 并纳入退出码，补充 `CompileChurnAcceptanceTests` 故障注入与端到端测试
- [x] 阶段 5：补充 `MultiClosureSharedCaptureTests` 与 `MultiClosureSharedCaptureTest.old8`，通过全量构建、四级 `.old8`、持久化 DLL 独立进程、Architecture（73/73）、Benchmarks（67/67）与默认档（7,658/0/3）测试
- [x] 阶段 5 收尾：编写 `test.md` 测试报告，更新 `Docs/MODE_SUPPORT.md` 与 `changes/Todo.md`
