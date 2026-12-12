# 设计与取舍

## 1. 已核对依据

| 文件或章节 | 当前事实 |
|---|---|
| Docs/Old8Lang_Grammar.md §4.9、§5.4.5、§5.7.3–§5.7.6 | 既有 Match、switch 语句、extends、implements、with 形式 |
| Docs/MODE_SUPPORT.md 支持矩阵与已知限制 | 上述能力均列为三模式支持；部分错误阶段存在后端差异 |
| Docs/Old8Lang.ebnf | matchExpression、switchStatement、classDeclaration 及 where 位置 |
| PrimaryParser.Main.cs / PrimaryParser.PatternMatching.cs | Match 表达式入口及模式解析 |
| StatementParser.Main.cs / StatementParser.ControlFlow.cs | 语句位置 switch 优先路由与块分支 |
| ClassParser.cs / ClassSyntax.cs | 单个父类、接口列表、mixin 列表分别保存，Parser 不具备符号种类信息 |
| Old8Lang.Runtime/Execution/ClassSyntaxRuntimeFactory.cs | 模板工厂及按 ClassSyntax 缓存 TypeTemplate 的现有机制 |
| Old8Lang.LanguageServer/Services/SymbolTableBuilder.cs | 直接读取 ParentClassName / ImplementsNames 建符号 |

语法手册 mixin 小节的 VM 警告标记与支持矩阵存在旧标记差异，能力判断按 MODE_SUPPORT 为准。本轮只静态核查，尚未执行三模式测试。

## 2. switch 表达式：共用 Match AST

让 Match、Switch token 在表达式位置进入同一个模式匹配解析入口，生成现有 MatchExpression / MatchCase。内部节点和 Visitor 方法名保留 Match，文档以 switch 为主、match 为兼容别名。

switch 已是关键字，无需新增 token。位置与诊断保留原 token 值和行列；如源码展示需要保留关键字，可以添加纯语法元数据。

语句入口继续路由到旧 switch 解析器，避免失败后捕获异常再回退。表达式使用箭头分支，语句使用块分支；独立表达式用括号明确上下文。测试验证嵌套、对象模式花括号与分支边界。

不选择新增 SwitchExpression 并复制四个 Visitor：重复执行链容易语义漂移。若实施确实新增 Visitor 节点，必须按 DEVELOPMENT_WORKFLOW §1–§2 更新基础接口并运行 CodeGen，不手改生成文件。

## 3. 冒号列表：语法记录与类型绑定分离

### 3.1 Syntax

ClassSyntax 增加未分类的冒号类型引用列表（例如 BaseTypeReferences），各项保留名称、可用类型实参和 SourcePosition，并记录类头形式。旧 ParentClassName / ImplementsNames / MixinNames 字段继续服务旧写法。

Parser 只检查列表结构、逗号、类体边界、where 边界与混写错误。不访问 Runtime/后端，不扫描源码猜类型种类，不把首项直接填入 ParentClassName。

### 3.2 Runtime 与三端适配

新增共享分类/校验契约，输入类型引用及当前上下文提供的符号查找抽象，输出单个基类及其实参、接口列表、mixin 列表和位置。按实际种类分类，保持同类顺序；共享重复、未知、多个基类等校验，并与既有继承循环检查衔接。

三个后端各自在现有类型绑定入口提供符号查找适配，随后复用现有继承、接口和 mixin 执行链。共享服务位于 Runtime，不引用任一后端；三个后端互不引用。解析器只引用 Syntax/Core。

未知与重复类型等诊断沿用既有错误体系；需要新增的错误码在实施时统一登记，测试明确每端错误阶段、错误码、行号。不同作用域的同名符号必须按实际绑定身份处理。

### 3.3 缓存、注册与元数据

现有 GetTypeTemplate 按语法节点缓存，类型注册读取模板。不能把依赖某次宿主/作用域的分类结果写回共享 AST 或不带上下文的缓存，也不能在类型注册之后才补继承关系。

实施前盘点三端“创建模板→绑定继承→注册类型→合并成员”的调用顺序。推荐缓存纯语法信息，绑定结果由执行/编译上下文持有；类型注册、泛型特化、嵌套类型及元数据生成都消费绑定完成的视图。旧语法继续原有路径。

VM 将已分类关系写入现有元数据，并用字节码保存再加载测试确认。目标是不改字节码格式，但必须在实施时核验，方案阶段不承诺格式已兼容。

## 4. 工具和文档

- LSP 更新冒号列表引用位置、基类/接口/mixin 符号关系；静态未知符号保留未解析状态，不按名称猜种类。
- VS Code 更新 switch 表达式、冒号类头片段和类型高亮，保留 switch 语句片段。
- 实施并验证后同步 Grammar、EBNF、MODE_SUPPORT、syntax-catalog 和精简 CHANGELOG；本轮不修改正式支持声明。
- 不批量改写旧脚本，不增加旧语法弃用警告。转换新旧类头时保持每类列表顺序。
