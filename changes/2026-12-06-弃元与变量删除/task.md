# 弃元与变量删除：执行清单

更新：2026-12-07。状态：P0–P4 完成；R1（`_` 只能作为弃元）与 R2（`_` 也不能作为成员/属性名）完成；P5–P6（`??`、`?.`）未开始，P7（循环弃元）随 R1 实现。

## 计划落库

- [x] 明确弃元、普通 `_` 与 del 的范围及兼容规则。
- [x] 建立 spec、design、plan、task、test 五份文档。
- [x] 在 AGENTS.md 文档索引加入本 change 的入口。

## P0：基线与契约

- [x] 核实 `_` 声明／作用域／解构及 Lambda 规则，补 C# 最小对照。
- [x] 审计 del 名称冲突、缓存、闭包、全局及状态机存储。
- [x] 确定 AST、绑定分析、删除状态及诊断契约。
- [x] 记录基线、用例清单及性能对照方法。

## P1：弃元

- [x] 完成 AST／解析／类型推断／捕获分析及 Visitor 生成。
- [x] 语法测试通过并记录（`SyntaxTests/discard_and_del_syntax.old8`）。
- [x] 解释模式实现与测试通过并记录。
- [x] IL 模式实现与测试通过并记录。
- [x] VM 模式实现与测试通过并记录。
- [x] 校验普通 `_`、嵌套解构、Lambda、求值次数及栈平衡。

## P2：删除基础能力

- [x] 完成 del 词法／AST／解析／共享契约及 Visitor 生成。
- [x] 语法测试通过并记录。
- [x] 解释模式实现与测试通过并记录。
- [x] IL 模式实现与测试通过并记录。
- [x] VM 模式实现与测试通过并记录。
- [x] 校验删除／恢复、只读／锁定保护、作用域屏障及所有缓存失效。

## P3：生命周期与工具

- [x] 闭包双向可见、独立实例及循环捕获隔离。
- [x] async/await、同步／异步生成器、defer/finally 路径。
- [x] VM 备用／调试执行、序列化和 IL 持久化路径。
- [x] LSP 符号、引用、诊断及语法高亮（引用/重命名含 del 目标；高亮补 `del`；符号表不登记弃元与多下划线 Lambda 参数；新增同块直线顺序下可证明的删除后读取诊断，其余情形以运行时检查为权威）。
- [x] 结果正确性、执行分配量与 GC 可回收性分别验证。
- [x] 无 del 的普通读写性能对照（结构证据：无 del 时不生成删除指令／守卫，见 test.md）。
- [x] 构建、默认 xUnit、Architecture 通过并记录（构建 0 错误；R2 后全量 7,726/0/3；Architecture 73/73；本 change 无 Performance 档用例，见 test.md §5.3/§5.6）。
- [x] 同步测试报告中 LSP 诊断（同块直线顺序可证明的删除后读取）与四级脚本最终计数。
- [x] 补充异步弃元、三模式解构数量校验、解构别名弃元与弃元符号表用例并回归（test.md §5.3）。

## P4：交付

- [x] 同步 EBNF、Grammar、MODE_SUPPORT、CHANGELOG 和相关索引。
- [x] 记录 `_` 与 del 命名迁移说明（CHANGELOG 与 Grammar §2.4/§5.4.9）。
- [x] 汇总 test.md 与剩余限制；无关失败只记 changes/Todo.md。
- [x] 补齐解释器对导入绑定删除的保护；类／函数／导入／内置符号的三模式拒绝回归已加入。
- [x] 审阅最终差异，确认所有验收项完成（R2 后四级脚本 104/231/200/123，全量 7,726/0/3，Architecture 73/73；§2–§4 验收项逐条有测试或结构证据，剩余限制见 test.md §5.4/§5.9 与 changes/Todo.md）。

## P5–P6：后续语法扩展（尚未开始）

- [ ] 核实 `??` 的词法、优先级和 IL 类型合并；实现并完成四级测试。
- [ ] 核实 `?.` 的访问、调用与 void 语义；实现并完成四级测试。

## R1：弃元规则收紧（2026-12-07）

需求变更：`_` 不能作为变量名，只能作为弃元；废止原上下文规则（可见普通 `_` 时按普通赋值、单个 Lambda `_` 为普通参数、`for _ in` 普通绑定）。

- [x] 解析：`_ : T <- ...` 声明在解析期拒绝。
- [x] Runtime：`FuncLangValue`/`AsyncFuncLangValue` 的 `_` 形参判定扩大为“任一 `_` 形参”；`VariateManager.Set/SetParameter/SetLocal` 跳过 `_`。
- [x] 解释模式：赋值、元组/数组/对象解构目标、循环、catch/using/select 绑定位置均不建立 `_` 绑定。
- [x] IL 模式：赋值/解构/`for-in`/`async for-in`/using/select/catch 绑定与函数形参（含生成器、async 状态机、实例/扩展方法、闭包显示类）跳过 `_`。
- [x] VM 模式：赋值/解构/循环（含字典多标识符与 `async for-in`）/catch/using/select 绑定与 `CompileFunction`/`CompileAsyncFunction`/`CompileAsyncGeneratorFunction` 的弃元形参（含类/扩展/泛型特化路径）。
- [x] LSP：赋值、函数/async/方法形参、`for`/`for-in`/`async for-in` 循环变量与 Lambda 形参中的 `_` 不进入符号表。
- [x] 四级测试（语法 → 解释 → IL → VM）按序通过：新增 `discard_typed_declaration_error`、`discard_lambda_param_read_error`、`discard_named_param_read_error`、`discard_for_in`，并改写既有用例。
- [x] 边界实测：`async for _ in` 与 `catch (_)` 三模式通过；select 接收 `_` 解释/VM 通过；对象解构 IL/VM 为既有缺口（不含弃元同样失败），记入 `changes/Todo.md`。当时记录的“类字段 `_` 仍是普通成员”已由 R2 取消。
- [x] xUnit：定向 `DiscardAndDelete` 57 通过；全量默认档与 Architecture 见 test.md §5.3。
- [x] 同步 spec、Grammar、EBNF、MODE_SUPPORT、CHANGELOG 与测试报告。

## R2：成员/属性名收紧（2026-12-07）

更正：`_` 是保留弃元，属性/成员名也不能使用；R1 中“类字段 `_` 与对象解构属性键 `_` 保持原语义”的例外取消。

- [x] 解析：成员访问 `obj._` 的读取、调用与赋值在点号后统一拒绝（含 `this._`、静态成员与字典点访问）。
- [x] 解析：类/接口/mixin 类型名、类字段与方法名（含 static/abstract/接口/扩展方法）、枚举成员名、函数名（含 async）写 `_` 报错。
- [x] 解析：对象解构属性键 `{_: value}` 报错；别名 `{name: _}` 保持弃元。
- [x] 负例：字段、方法、属性读取、属性赋值、属性调用、解构键、函数名、类名、枚举成员共 9 组，放入语法与三个模式目录。
- [x] 正例：`_name`/`__` 成员与普通字典键 `d["_"]` 三模式通过；`{name: _}` 解释器通过（IL/VM 对象解构为既有缺口）。
- [x] 绕过核查：带引号或动态点访问语法本身不可用；反射 `SetField/GetField` 对未声明 `_` 字段报错；字典索引 `d["_"]` 保留。
- [x] 文档同步：spec、Grammar、EBNF、CHANGELOG、MODE_SUPPORT 与 test.md 旧例外。
- [x] 四级回归与 xUnit 复跑结果：`discard` 过滤 12/12、19/19、19/19、19/19；整套脚本 104/231/200/123 全过；xUnit 定向 68/68、全量 7,726/0/3、Architecture 73/73（见 test.md §5.2/§5.3/§5.8）。
