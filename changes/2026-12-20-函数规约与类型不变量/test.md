# 验收计划与记录

## 提案阶段

基线 efe1e643。只做资料核对和文档检查。尚未实现语法，以下为计划，未运行构建、xUnit 或 Rattle 编译器。

## 后续验收矩阵

| 阶段 | 用例 | 必须断言 |
|---|---|---|
| P0 | 同名函数、成员、变量，大小写、单词边界、字符串、注释、旧箭头及表达式体 | 原有 AST 与绑定不变，登记身份及位置正确 |
| P1 解析 | 空子句、逆序、缺右括号、跨行、多条件 | AST 顺序、源码位置、错误恢复。绑定阶段另测非 bool、调用、同名形参 |
| P1 入口 | 示例的负下界、默认值、递归、函数值调用、实参带计数 | 实参只算一次，体内计数不变，首个失败子句和错误码准确 |
| P1 出口 | 提前返回、参数改写、带计数的返回表达式、finally 抛错、体内异常 | 入口快照不变，正常返回只算一次，原异常不被覆盖，调用者能捕获规约错误 |
| P1 VM | 字节码保存重载后重跑违规输入 | 不丢检查、阶段、错误码及源码行 |
| P2 | 同名重载、重复导出、顶层写文件、无效源码 | 标识可区分，结果稳定，无执行副作用，失败不覆盖原文件 |
| P3 | 设计中的四行判定表 × 三档 × 三目标 | 逐条比较 CLI 与 LSP 位置和严重性，未知不拦截，运行时仍检查 |
| P4 | 构造失败、临时破坏后恢复、重入、异常后再调用、外部可写字段 | 入口和出口规则一致，原异常优先，拒绝不支持组合 |

## 执行顺序

每项新增语法先构建 `dotnet build Old8Lang.slnx`。依次用 `dotnet run --project apps/Old8Lang.App -- <模式> <用例>` 跑 -s、-f、-il、-vm，前一级未通过即停止。按 [测试指南 §4](../../Docs/TESTING_GUIDE.md#4-新语法的测试顺序) 补 Parser、Backends、Conformance 和 syntax-catalog。共享文件登记 manifest，负例断言阶段、错误码、行号。若改动作用域派生或模块装配，加跑 Integration 的 Architecture 测试。

最后运行 `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj` 和 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。各阶段在此追加实际命令、结果及失败项。
