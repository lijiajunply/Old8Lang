# 检查清单

## A. 新增 / 修改语法

- [ ] 特性已登记到清单和维度台账，契约用例先于实现写好，每个适用维度至少一条
- [ ] 用例只用 `Contract.Ok` / `Contract.Error`，没有自行创建后端；负例有错误码和行号
- [ ] 预期是按 `Docs/TESTING_GUIDE.md §4.3` 裁定的正确行为，不是某一端的现状
- [ ] AST 节点：继承 `LangExpression` / `OldStatement`，构造带 `SourcePosition`，实现 `Accept`，重写 `ToString`
- [ ] 节点头文件/命名空间符合所在目录；需要 `partial` 的已用 CodeGen 处理
- [ ] 手写 `Old8Lang.Syntax/AST/IVisitor.cs` 已补 `VisitXxx`
- [ ] `cd Old8Lang.CodeGen && dotnet run -- --preview` 预览无误后再 `dotnet run`
- [ ] 生成文件 `Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs` 的 diff 只含预期节点，没有手改痕迹
- [ ] 解析器已改（`Old8Lang.Syntax/LangParser/Parsers/`）
- [ ] `dotnet build Old8Lang.slnx` 通过
- [ ] `python3 tools/dev_check.py --tier small --features <特性>` 依次通过语法、解释、IL、VM、字节码往返及 `Docs/examples` 全文本运行
- [ ] 已去掉 `.Staged()`；关闭往返的用例写明了理由
- [ ] `Docs/Old8Lang.ebnf` 与 `Docs/Old8Lang_Grammar.md` 已同步
- [ ] `Docs/MODE_SUPPORT.md` 的支持矩阵/已知限制已按实测更新，新行已在 `tests/Catalog/mode-support-bindings.json` 绑定
- [ ] `Combinatorial/Matrix/SyntaxSnippets.*.cs` 已有该语法的片段
- [ ] `Docs/CHANGELOG.md` 只写了一两句「使用者看到的变化」，没有实现细节
- [ ] 解析细节在 Parser 项目，单个后端的机制在 Backends 项目
- [ ] 性能/并发用例已标 `[Trait("Category", "Performance")]`；粗阈值用例标 `PerformanceSmoke`
- [ ] 测试报告写入 `changes/<日期>-<简述>/test.md`

## B. 修单后端 bug

- [ ] 已用契约用例复现，确认失败模式和正确行为
- [ ] 已确认此行为在 `Docs/MODE_SUPPORT.md` 中是否属于「已知限制」
- [ ] 只改了相关后端，没有跨后端直接 `new` 对方类型
- [ ] 修复后四级测试中受影响的最低一级及其之后全部通过
- [ ] 契约用例已保留；后端内部机制在 Backends 补了回归测试
- [ ] 修复了已登记的缺陷时，已移除 `KnownDefect` 或矩阵规则、`known-defects.json` 条目（`known_defects.py`）和 `MODE_SUPPORT` 缺陷表中的行
- [ ] 无关问题已记入 `changes/Todo.md`，未顺手修改

## C. 改模块装配 / 作用域派生

- [ ] 官方模块仍只由组合根注册
- [ ] 新建作用域/闭包/生成器时传入了宿主的 `StandardLibraryCatalog`
- [ ] 未调用会改进程默认目录的 `RegisterAll()`
- [ ] `--filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` 通过
- [ ] 按 `references/assembly-map.md` 自查 csproj 引用

## D. 只改文档 / 配置

- [ ] 没有改代码行为
- [ ] 在当次回复里给出测试结论（通常为「未运行，纯文档」）
- [ ] 不需要建 change，也不往 `Reports/` 写报告

## E. 测试报告模板（`changes/<日期>-<简述>/test.md`）

```markdown
# 测试报告

## 环境
- 提交/分支：
- 日期：

## 命令与结果

| 命令 | 结果 | 备注 |
|------|------|------|
| `python3 tools/dev_check.py --tier small ...` | 通过 / 失败 | L1：相关测试 + Docs/examples 三模式运行 |
| `python3 tools/dev_check.py` | | L2：布局 + 编译 + Architecture + 受影响契约 + examples |
| `python3 tools/dev_check.py --tier full` | | L3：七项目默认档（Release/pr）+ examples |

## 失败项
- 用例：
- 现象：
- 原因：

## 结论
```

## F. 收尾（任何任务）

- [ ] **踩坑 → 下沉门禁**：若本次踩到 AI 容易再犯的坑，按四级优先级沉淀并防止复发：编译期 Analyzer/`.editorconfig` → `check_layout.py`/`contract_rules.py`/`Architecture` → `Conformance` 契约/性质/差分测试 → 极简文档/技能；禁止往 `AGENTS.md` 堆散文补丁
- [ ] `AGENTS.md` 未写入任务方案或单次进度（`R-DOCS-04`），文档索引无孤儿（`R-DOCS-02`）
- [ ] `dotnet build Old8Lang.slnx` 通过
- [ ] 受影响测试全部通过，失败项已如实记录
- [ ] 文档与 CHANGELOG 按规则同步
- [ ] 测试报告已落到 change 的 `test.md`（长期任务）
- [ ] 不再使用的测试文件已删除
- [ ] 无关遗留问题已进 `changes/Todo.md`
