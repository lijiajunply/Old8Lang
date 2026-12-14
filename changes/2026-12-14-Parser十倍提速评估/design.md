分离词法、语法与全流程。用独立副本做消融实验，禁止用删功能的结果作为可交付成绩。

## 成本与取舍

- StatementParser.Main.cs 约 441–591 行会先构造可能的左值，再回退。StatementParser.SimpleStatements.cs 的 ParseIdentifierLeftParen 又按形参尝试解析，失败后捕获异常并重新解析实参。合法调用也会产生诊断开销。实验同时绕过两步，无法把全部收益归给异常。
- 实验 A 在左值探测前把单个 Number 或 String 实参且紧跟右括号的调用直接交给 ParseFuncRunStatement。实验 B 替代 A，将 Identifier Assignment 直接交给 ParseSet，并扫描 Identifier LeftParen 后的配对括号，若其后是文件结束、Identifier、分号或右花括号则直接走调用。两者仅用于估算收益。A 未检查调用后缀，B 可能跨行误判，深层嵌套也可能重复扫描。均不得直接合并。
- 优先验证普通赋值和可明确排除声明、链式左值的调用。歧义时保留旧路径，避免吞掉重复形参、默认值、params、类型注解的诊断。限制前瞻长度，超限回退。对表达式只解析一次的改造另行评估。
- 词法单测约 1.04 ms，已超过全流程十倍预算 0.52 ms。若词法成本不变，假设各阶段可加且语法成本降至零，估计上限约 5 倍。进一步用分配剖析验证 LangToken.cs 的注释合并逐 Token 临时列表、ParserContext.cs 的 Split 和 Token 列表扩容。未测得各项占比，不预报收益。
