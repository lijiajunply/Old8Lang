# 检查清单

## A. 新增 / 修改语法

- [ ] AST 节点：继承 `LangExpression` / `OldStatement`，构造带 `SourcePosition`，实现 `Accept`，重写 `ToString`
- [ ] 节点头文件/命名空间符合所在目录；需要 `partial` 的已用 CodeGen 处理
- [ ] 手写 `Old8Lang.Syntax/AST/IVisitor.cs` 已补 `VisitXxx`
- [ ] `cd Old8Lang.CodeGen && dotnet run -- --preview` 预览无误后再 `dotnet run`
- [ ] 生成文件 `Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs` 的 diff 只含预期节点，没有手改痕迹
- [ ] 解析器已改（`Old8Lang.Syntax/LangParser/Parsers/`）
- [ ] `dotnet build Old8Lang.slnx` 通过
- [ ] 语法测试 `-s` 通过，文件在 `tests/TestFiles/Parser/Syntax/`
- [ ] 解释测试 `-f` 通过，文件在 `tests/TestFiles/Backends/Interpreter/`
- [ ] IL 测试 `-il` 通过（类型注解已补齐），文件在 `tests/TestFiles/Backends/Compiler/`
- [ ] VM 测试 `-vm` 通过，文件在 `tests/TestFiles/Backends/VirtualMachine/`
- [ ] `Docs/Old8Lang.ebnf` 与 `Docs/Old8Lang_Grammar.md` 已同步
- [ ] `Docs/MODE_SUPPORT.md` 的支持矩阵/已知限制已按实测更新
- [ ] `Docs/CHANGELOG.md` 只写了一两句「使用者看到的变化」，没有实现细节
- [ ] xUnit 覆盖：语法、三模式、边界、异常
- [ ] 性能/并发用例已标 `[Trait("Category", "Performance")]`；粗阈值用例标 `PerformanceSmoke`
- [ ] 测试报告写入 `changes/<日期>-<简述>/test.md`

## B. 修单后端 bug

- [ ] 已用最小 `.old8` 用例复现，确认失败模式
- [ ] 已确认此行为在 `Docs/MODE_SUPPORT.md` 中是否属于「已知限制」
- [ ] 只改了相关后端，没有跨后端直接 `new` 对方类型
- [ ] 修复后四级测试中受影响的最低一级及其之后全部通过
- [ ] 补了 xUnit 回归测试（对应后端目录）
- [ ] 补了对应模式目录的 `.old8` 用例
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
| `dotnet build Old8Lang.slnx` | 通过 / 失败 | |
| `-s tests/TestFiles/Parser/Syntax/xxx.old8` | | |
| `-f tests/TestFiles/Backends/Interpreter/xxx.old8` | | |
| `-il tests/TestFiles/Backends/Compiler/xxx.old8` | | |
| `-vm tests/TestFiles/Backends/VirtualMachine/xxx.old8` | | |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | | 七项目默认档 |

## 失败项
- 用例：
- 现象：
- 原因：

## 结论
```

## F. 收尾（任何任务）

- [ ] `dotnet build Old8Lang.slnx` 通过
- [ ] 受影响测试全部通过，失败项已如实记录
- [ ] 文档与 CHANGELOG 按规则同步
- [ ] 测试报告已落到 change 的 `test.md`（长期任务）
- [ ] 不再使用的测试文件已删除
- [ ] 无关遗留问题已进 `changes/Todo.md`
