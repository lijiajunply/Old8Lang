# Old8Lang 语言能力增强与语法/API 演进实施计划

整体按依赖关系和风险收益拆分为 6 个独立可交付、可回滚的里程碑（M1–M6）。每个里程碑内部严格遵循 `AGENTS.md` 硬规则 1：**先契约用例 → 语法 → 解释 → IL → VM → LSP/文档 → 分级自检**。

---

## 里程碑总览与依赖关系

```text
M1: W1 Result 传播运算符 <-?          （独立，风险最低，先清语法债）
        ↓
M2: W2 类/接口 async func + const 核对 （完成后打通 DisposeAsync 与异步类方法 <-?）
        ↓
M3: W3 旧 API 现代化与并发类入口       （独立，纯增量兼容，零破坏）
        ↓
M4: W4 原生 Set<T> 与 Bytes            （依赖 W3 的文件/网络接口风格统一）
        ↓
M5: W5 or 模式（|）与形参解构          （语法与三后端中度改动）
        ↓
M6: W6 Path/Log/Args + @test + 异步底座（生态收口与运行时深度优化）
```

---

## 各里程碑详细步骤与验收档位

### M1（W1：`<-?` 重构）
1. 迁移现有 Parser / Runtime / Conformance 测试至 `<-?`，补充异步裸 `await`、与 `?.`/`?[`/`? :` 共存、非法左值及旧语法 `v <- expr?` 拒绝（无迁移提示）用例。
2. 实现 `Core`（`ResultPropagationAssignment` 词法与一元负号前驱）+ `Syntax`（`StatementParser` 改造 + `ExpressionParser` 后缀 `?` 回退代码清理）。
3. 同步 Runtime 与三后端文案，逐级验证 语法 → 解释 → IL → VM（含 `.o8c` 往返）。
4. 适配 `LanguageServer` 与 `vscode-old8lang`，更新 `Old8Lang_Grammar.md` / `Old8Lang.ebnf` / `MODE_SUPPORT.md` / `CHANGELOG.md`。
5. **门禁**：`python3 tools/dev_check.py`（`standard` 档）。**回滚点**：单里程碑独立提交。

### M2（W2：类/接口 `async func` + `const` 核对）
1. 编写跨模式契约用例：普通类/继承类/接口/Mixin/Record 中的 `async func`、静态 `async func`、异常/取消传播、`await using` + `async func DisposeAsync()`、类异步方法内 `<-?`、`async func init` 解析拒绝。
2. 逐级打通 Parser → 解释器 → IL → VM（含字节码序列化往返）。
3. 核对 `const` 在三模式下的声明、重写拒绝与 `del` 拒绝行为，补入 `MODE_SUPPORT.md`。
4. **门禁**：`python3 tools/dev_check.py`（`standard` 档）。

### M3（W3：旧 API 现代化与并发类入口）
1. 编写 API 契约用例覆盖新旧别名等价性与并发类入口（含 `using` 释放与 `select` 联动）。
2. 在 `Old8LangLib` 新增现代别名方法/属性，在 `Runtime` 注册并发类包装器。
3. 更新 `API_REFERENCE.md` 与 `CHANGELOG.md`。
4. **门禁**：`python3 tools/dev_check.py --tier small --project Libraries` + `python3 tools/dev_check.py`（`standard` 档）。

### M4（W4：`Set<T>` 与 `Bytes`）
1. 编写 `Set<T>` 与 `Bytes` 跨模式契约用例（含 `in`、遍历、集合运算、`.AsLazy()`、编解码、以及 `File`/`Crypto`/`Net` 二进制互操作）。
2. 在 `Runtime` 实现 `SetLangValue` 与 `BytesLangValue` 及实例方法；在三后端补齐 `in`/索引/切片/拼接/`HostCollectionConverter` 支持。
3. 更新 `API_REFERENCE.md`、`MODE_SUPPORT.md`、`CHANGELOG.md`。
4. **门禁**：`python3 tools/dev_check.py --tier full`（涉及 `Runtime` 公共值类型）。

### M5（W5：`or` 模式与形参解构）
1. 编写 Parser 与三模式 Conformance 契约用例（含 `switch` 穷尽检查、`is` 匹配、绑定合法性检查、函数/Lambda 形参元组与对象解构）。
2. 实现 `StructuralOrPattern` 与形参解构前端降级；同步 `StaticSemanticAnalyzer` 与三后端。
3. 适配 LSP 诊断/补全/悬停，更新语法文档与 EBNF。
4. **门禁**：`python3 tools/dev_check.py`（`standard` 档）。

### M6（W6：工程标准库、`@test` 与异步底座）
1. 依次交付 `Path`、`Log`、`Args` 模块（带跨平台契约用例与文档），并在 `Hosting` / `Modules.Official` 注册。
2. 实现 `@test` / `@beforeEach` / `@afterEach` 与 `apps/Old8Lang.App` 的 `test` 子命令。
3. 独立子分支/提交推进解释器与 VM 的非阻塞 `await using` / 异步生成器等待重构，附并发压力与取消/双故障回归测试。
4. **门禁**：`python3 tools/dev_check.py --tier full`，汇总验收记录写入 `test.md`。
