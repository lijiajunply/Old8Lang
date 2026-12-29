# 任务清单

[需求](spec.md) · [方案](design.md) · [计划](plan.md) · [验证](test.md)

每条完成的定义：契约用例四种执行方式通过 → 删除 known-defects 登记 → 从 [Todo](../Todo.md) 移除 → 同步 MODE_SUPPORT。「（Rn）」表示须先完成对应裁定。

## P0 裁定与基线

- [ ] P0-01 维护者确认 [design §2](design.md#2-裁定清单) 的 R1–R16，写入契约专项裁定表
- [ ] P0-02 已裁定的 6 个 Undecided 用例（CMD-056、057、085、106×2、107）改为断言，违反方登记 KnownDefect
- [ ] P0-03 记录严格档开工基线与 IL 性能基线，写入 test.md
- [ ] P0-04 为下列尚无用例编号的 Todo 条目补契约用例，登记 CMD-116 起：不可变列表 `SetItem` null、CSV 往返、VM 宿主任务类型名与 `.Result`、`WhenAll`/`WhenAny`、VM 模块源码片段、VM `Map(5)`、无实参语句调用行号、函数类型变量实参数量、`字典 as 类`、`double` 字段、解释器生成器内局部函数、`using` 释放读全局、IL 内置函数个数错误码、IL 非原生字段写入、VM lambda 返回数组、VM 回调形参校验、VM 异步生成器关闭、字符串 `x++`、lambda 块体 `yield`、扩展方法/运算符错误码、`async scope`/`f<>`、IL 宿主回调签名、VM 宿主实例方法命名实参、抛出字符串的回调包装类型

## P1 WP-A 单点修复

- [ ] A-01 CMD-035 极小除数被当作零（解释器，IL `%`）
- [ ] A-02 不可变列表 `SetItem(i, null)` 保留 `null`
- [ ] A-03 CSV 写出后读回保留双引号
- [ ] A-04 `-s` 执行预处理并支持 `-D`
- [ ] A-05 Grammar §8 预编译条件示例改为 `&&`、`||`、`!`
- [ ] A-06 EBNF 补 `async { ... }` 异步流块
- [ ] A-07 删除未使用的 `FileHeaderDirective` 节点并重跑 CodeGen
- [ ] A-08 CodeGen 不再生成 `CompilerVisitor`、`TypeInferenceVisitor` 骨架

## P1 WP-T 测试与门禁

- [ ] T-01 `run_tests.py` 拒绝全 Passed 但退出 1 的子项目，补回归测试
- [ ] T-02 `VMTaskStaticApiTests.TaskCompleted_WaitAll_WaitAny_WorkInVM` 改用同步点
- [ ] T-03 `ScopeExtensionsCrossModeTests.ImportedLetAlso_...` 改用同步点
- [ ] T-04 VM 值表示分配冒烟改测本线程分配
- [ ] T-05 复核 42 个场景与 API 的关联
- [ ] T-06 API-MOD-240 VM 网络失败：循环复现并给出结论

## P2 WP-B 解析器与预处理

- [ ] B-01 CMD-028 逻辑优先级 `not` > `and` > `xor` > `or`，同步 Grammar §4.1、EBNF、CHANGELOG
- [ ] B-02 CMD-029 `await` 只取基本表达式，同步 EBNF、CHANGELOG
- [ ] B-03 CMD-115 导入模块执行预处理
- [ ] B-04 （R14）无块 `async scope`、空类型参数 `func f<>` 报 `SYNTAX_ERROR`
- [ ] B-05 附录 CMD-063、094

## P2 WP-C 数值与运算符

- [ ] C-01 CMD-026 整数幂与 `Sum()` 溢出
- [ ] C-02 CMD-027、032 浮点除零与零的负数次幂
- [ ] C-03 CMD-052 正负无穷相加得 `NaN`
- [ ] C-04 CMD-043 VM `/`、`%` 接受枚举右操作数
- [ ] C-05 CMD-092 IL 表达式中自增布尔/字符串的错误码
- [ ] C-06 （R9）字符串变量 `x++` 报 `INVALID_OPERATION_ERROR`

## P3 WP-D 类型校验与注解

- [ ] D-01 Runtime 统一「按注解校验并转换」入口
- [ ] D-02 CMD-009 `double` 变量/形参接收整数
- [ ] D-03 （R6）`double` 字段接收整数
- [ ] D-04 CMD-007 `:int` 返回值校验
- [ ] D-05 CMD-008 形参改写为其他类型
- [ ] D-06 CMD-011、012、013、017 静态字段、属性、`list<int>` 字段、带注解局部声明
- [ ] D-07 CMD-010 IL 字段 `+<-` 校验
- [ ] D-08 IL 非原生存储字段的动态写入校验（`GetConstrainedFieldAnnotation`）
- [ ] D-09 CMD-003 IL 解构绕过别名约束
- [ ] D-10 CMD-053 IL 枚举写入 `int` 变量或形参
- [ ] D-11 CMD-050 IL 类型别名遮蔽标量注解名
- [ ] D-12 CMD-051 IL 单字母类名被当作泛型形参
- [ ] D-13 （R5）`字典 as 类` 写入错误类型统一 `TYPE_ERROR`
- [ ] D-14 CMD-113 解释器异步函数内联合类型赋值
- [ ] D-15 CMD-001、002 VM 函数值形参注解
- [ ] D-16 VM 回调入口统一校验参数类型注解
- [ ] D-17 VM 不再把整数当作函数索引（`Map(5)`）
- [ ] D-18 附录 CMD-062、065–070
- [ ] D-19 函数类型变量直接调用的静态参数诊断（可延期）
- [ ] D-20 IL 性能对照写入 test.md

## P4 WP-E 作用域、闭包、推导式与生成器

- [ ] E-01 CMD-018 `using` 块内变量块外不可见
- [ ] E-02 CMD-019 推导式内 lambda 逐轮捕获（IL `__lambda_N`、VM 捕获）
- [ ] E-03 CMD-097 VM 推导式循环变量不覆盖外层
- [ ] E-04 VM lambda 返回含外层变量的数组
- [ ] E-05 CMD-114 VM 推导式元素为函数调用
- [ ] E-06 CMD-016 函数名重新赋值后调用新值
- [ ] E-07 CMD-005 生成器内 `defer`
- [ ] E-08 解释器生成器内具名局部函数读外层形参
- [ ] E-09 CMD-112 解释器生成器内 `select` 发送分支
- [ ] E-10 （R10）解释器 lambda 块体 `yield`
- [ ] E-11 附录 CMD-076、077、078、081

## P4 WP-F 函数、类与访问控制

- [ ] F-01 字节码格式升级：CMD-030、044（VM 运行期初始化）、039、084
- [ ] F-02 CMD-044 IL 静态字段默认值引用顶层变量
- [ ] F-03 CMD-021 类中 `async func` 可调用
- [ ] F-04 CMD-022 私有方法访问判定（IL、VM）
- [ ] F-05 CMD-015 派生类同名不同参方法
- [ ] F-06 CMD-040 IL 接口类型形参调用方法
- [ ] F-07 CMD-031 IL 拒绝默认值引用其他形参
- [ ] F-08 CMD-014 VM 泛型实例 `is`
- [ ] F-09 CMD-046 VM 泛型类构造命名参数
- [ ] F-10 （R16）CMD-085 函数体内声明类
- [ ] F-11 附录 CMD-060、061、071、074、080

## P5 WP-G 异常、资源释放与控制流

- [ ] G-01 CMD-004 解释器 `using` 调用 `Dispose()`
- [ ] G-02 （R4）`using` 释放读全局变量与释放异常传播（解释器、IL）
- [ ] G-03 CMD-100 解释器宿主只读属性赋值报错
- [ ] G-04 CMD-108、109、110 IL `finally`/`defer` 内的 `del`、`break`/`continue`、嵌套 `try`
- [ ] G-05 CMD-023 IL 无限递归可捕获
- [ ] G-06 CMD-041 IL `spawn(f).Retry(n)`
- [ ] G-07 （R1）CMD-056 启动前 `Thread.Cancel()`
- [ ] G-08 （R2）CMD-057 `Assert.Throws` 不吞断言失败
- [ ] G-09 （R3）回调抛出字符串时 `catch` 得到原值
- [ ] G-10 VM 异步生成器提前关闭不吞清理异常
- [ ] G-11 附录 CMD-073、075

## P5 WP-H 宿主互操作、任务与模块

- [ ] H-01 CMD-099 超过 7 个元素的元组传给宿主
- [ ] H-02 VM 宿主任务 `typeof` 与失败任务 `.Result`
- [ ] H-03 VM `Task.WhenAll`/`WhenAny` 接受宿主任务
- [ ] H-04 （R15）宿主任务超时后 `.Result`
- [ ] H-05 CMD-101 VM 选择性导入宿主函数命名实参
- [ ] H-06 VM 宿主实例方法命名实参
- [ ] H-07 IL 记录宿主回调的逐参默认值与生成器标记
- [ ] H-08 CMD-091 解释器经模块别名读当前值
- [ ] H-09 CMD-111 解释器模块函数内使用 `Task`
- [ ] H-10 CMD-048 VM `TestRunner` 结果字符串
- [ ] H-11 （R12、R13）CMD-106 `ShowValues` 文档；CMD-107 `TaskScheduler.Default()` 错误码
- [ ] H-12 附录 CMD-024（复核）、079、082、083、089、095、096

## P6 WP-I 错误定位与错误码

- [ ] I-01 无实参语句调用的行号
- [ ] I-02 VM 导入模块后恢复主脚本源码上下文
- [ ] I-03 CMD-102 异步按钮抛出字符串的行号
- [ ] I-04 （R7）函数类型变量实参数量错误码
- [ ] I-05 （R8）IL 内置函数参数个数错误码
- [ ] I-06 （R11）缺失扩展方法/未重载运算符的错误码
- [ ] I-07 CMD-047 IL 缺失枚举成员报 `NAME_ERROR`
- [ ] I-08 附录 CMD-037、038、049、054、055、058、086、087、088、090

## P7 收口

- [ ] P7-01 `known-defects.json` 的 `conformanceEntries` 为 0，无 Undecided
- [ ] P7-02 严格档本机通过；`dev_check --tier full` 通过
- [ ] P7-03 MODE_SUPPORT、Grammar、EBNF、CHANGELOG 同步
- [ ] P7-04 Todo 遗留问题全部移除或写明去向
- [ ] P7-05 通知契约专项与云端专项复验
