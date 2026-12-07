# 空值合并与安全成员访问：任务清单

- [x] 审计现有 `??` 与 `?.` 的词法、解析、类型及三模式实现，记录基线。
- [x] 明确 `??` 结合性与兼容性、类型合并、`?.` 链边界及 void 调用语义。
- [x] 完成 `??` 的必要补齐；按语法、解释、IL、VM 顺序验证。
- [x] 实现 `?.`；按语法、解释、IL、VM 顺序验证，并覆盖组合用法。
- [x] 验证调试器、编辑器及必要的字节码和状态机路径：`DebugExpressionEvaluator` 支持 `?.` 并有 xUnit 用例；LSP `SemanticAnalyzer`/`SemanticTokensHandler`/`TypeResolver` 同步支持且语义分析器无假阳性用例通过；VM 字节码路径由 VM 用例覆盖；IL 异步状态机路径由 async 用例在 `-il` 下通过。
- [x] 运行适当构建和回归测试，按实测更新文档及 test.md。
- [x] 修复审核发现的 IL 异步降级缺陷：`??` / `?.` 右侧 `await` 不再无条件提升；新增四模式回归用例 `async_await_short_circuit.old8`，记录见 test.md 与 fix 小节。
- [x] 修复复审发现的接收者快照缺陷：`??` 左侧 / `?.` 接收者为纯标识符且右侧含 `await` 时也保存值快照（两条分支）；新增四模式回归用例 `async_await_snapshot.old8` 与 xUnit 回归，记录见 test.md「接收者快照」小节；三个无关的既有 IL 缺陷记入 `changes/Todo.md`。
- [x] 修复第三方独立审核发现的缺陷：语法期拒绝 `?.` 赋值目标（含嵌套，LSP 同步）、IL `this?.` 崩溃、IL/VM `super?.` 命中子类 override、`del ?.` 专用诊断、`NullIdentityCheck` void 防御、11 个 LSP 编辑器路径与 `??` 类型推断缺口；补充四模式回归（安全赋值拒绝、this/super 继承覆写、安全索引键）、VM `IsNull` 序列化往返与 LSP xUnit；删除已被覆盖的 `review_nullish_async.old8`。记录见 test.md「独立审核缺陷修复」小节；await void 跨模式差异记入 `changes/Todo.md`。未提交。
