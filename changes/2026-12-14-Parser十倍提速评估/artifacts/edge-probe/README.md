# 补充边界核验（审核前）

差分语料 133 份未覆盖 3A/3B/3C 触及的部分语句边界，因此补充 36 个片段，用与差分记录相同的
`parser-record v2` dumper（`tests/Old8Lang.Tests.Parser/Infrastructure/ParserRecordDumper.cs`）
在候选与原版上分别生成记录并逐字节比较。

- 原版：`/tmp/o8-parser-baseline-670bab13` worktree（HEAD 524837ef；`git diff 670bab13 HEAD`
  仅含 Docs 与 changes，解析器源码与 670bab13 相同）。
- 候选：当前工作树。
- 方法：把 dumper 复制进两个临时控制台项目，各自引用对应树的 `Old8Lang.Core` 与
  `Old8Lang.Syntax`，对 `snippets/` 逐文件生成记录；不做任何规范化，直接比较文本。

结果（2026-12-14）：36/36 逐字节一致，其中 23 份成功解析、13 份报错；错误记录的
`error-type`/`error-code`/行列/Token/消息/源码上下文全部相同。覆盖的模式：

- 合法：简单/嵌套/空参调用、调用链、管道、调用结果成员/索引赋值、调用结果带类型注解赋值、
  调用结果再调用、函数式块声明、调用后跨行块、`x <-`、类型注解赋值、单标识符。
- 失败：`foo(`、`foo(1`、`foo(bar(1)`、尾逗号、`foo(1) -> 2`、`foo(1) + 2`、
  `foo(1): int <- 2`、`x <-`、`foo(1) |>`、调用后跨行 `->`。
- 文档注释：`foo(a)` 与 `{`/`->` 之间、参数列表内插入 `///` 均与原版一致。
- 词法边界：CRLF（普通、文档注释、错误位置）、Unicode 字符串与注释、Unicode 标识符报错、
  连续空行、文件尾孤立文档注释、分号与文档注释混排。

复跑方式：任选一版构建临时控制台（引用该树的 Core/Syntax 并包含 dumper），对 `snippets/`
生成记录后与 `records/` 比较；另一版重复同样步骤即可得到对照。临时探针未入库，片段与候选
记录作为证据保留在本目录。
