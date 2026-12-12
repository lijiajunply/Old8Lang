# 验证计划与记录

## 1. 本轮记录

2026-12-12：仅新增方案和 AGENTS.md 入口索引。已静态核对相关文档、解析器、ClassSyntax、模板工厂缓存与 LSP 符号读取点。五份方案文件存在性及 AGENTS.md 新增索引链接检查通过；`git diff --check` 通过。

未执行构建、Parser、解释、IL、VM 或 xUnit 测试。新语法尚未实现，支持矩阵只作为既有能力依据，不能视为新语法测试通过。

## 2. 必测矩阵

| 范围 | 用例 |
|---|---|
| switch 解析 | 赋值、返回、实参、嵌套、括号表达式语句、旧块语句、对象模式、混写及错误位置 |
| switch 行为 | 既有模式族、目标单次求值、未选分支不执行、守卫及作用域、默认分支、无匹配、新旧等价 |
| 冒号解析 | 单/多项、泛型逗号、where 冒号边界、修饰符、缺项/尾逗号/混写/非法名称 |
| 类型分类 | 仅基类/接口/mixin、三者组合、基类非首项、同类顺序、双基类、重复、未知、自继承/循环 |
| 类行为 | super/继承成员、接口校验及默认方法、mixin 字段/方法及冲突覆盖、实例隔离、新旧等价 |
| 组合与工具 | 泛型基类及约束、嵌套、导入与声明顺序、复用 AST 的宿主隔离、VM 字节码往返、LSP 与编辑器 |

错误用例明确各模式的阶段、错误码和行号。冲突及边界规则先对旧写法建立基线，不凭方案猜测旧运行时行为。

## 3. 归属和执行顺序

每个功能按 Parser→解释→IL→VM 推进，IL 正例补齐类型注解。Parser 断言 AST 内容和位置；共享行为放 Conformance；后端专属机制放 Backends；分类器独立机制放 Runtime。

文件语料按用途放 tests/TestFiles/Parser/Syntax、Backends/{Interpreter,Compiler,VirtualMachine} 或 Conformance。共享文件入口和期望必须登记 Conformance/manifest.json；新语法条目登记 tests/Catalog/syntax-catalog.json。使用 //、PrintLine，期望失败文件最后一行写 error。

最终门禁命令（实施后执行）：

```bash
dotnet build Old8Lang.sln
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

实施时补录每一级实际命令、结果、失败项和产物，不预填通过。无关问题登记 changes/Todo.md。
