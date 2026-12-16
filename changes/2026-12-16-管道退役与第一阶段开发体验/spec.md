# 方案一 · 退役管道、迁移链式 API 与第一阶段日常编码体验

2026-12-16 · 设计提案，尚未实施。基线为 `ce15b95b` 及调研时工作树。本文的新增语法、签名和诊断均为目标契约，实际可用能力以现行文档和实测为准。

[详细设计与迁移表](design.md) · [批次与回滚](plan.md) · [执行清单](task.md) · [验收与报告](test.md) · [方案二](../2026-12-16-第二至第四阶段语言演进/spec.md)

## 1. 要解决的问题

用户拿到一组数据，输入点号就应当能发现下一个操作，知道结果能否再次遍历、何时执行回调和是否要等待。普通函数组合仍可写成嵌套调用或分步赋值。去掉 `|>` 后，用户不用为了数据处理再学习一种表达式优先级、换行规则和参数插入方式。

交付顺序为先建立替代能力，再迁走真实案例，最后停止接受管道语法。其余第一阶段功能按独立批次验收。删除语法属于源码不兼容变更。默认安排一个可运行迁移的过渡版本，下一个允许破坏性变更的版本删除语法。版本号和日期由发版时确定。

### 必须作出的区分

- `|>` 可以把值交给任意合法调用。要提供链式入口的是 [API §2.7](../../Docs/API_REFERENCE.md#27-惰性序列) 和 [§2.9](../../Docs/API_REFERENCE.md#29-异步数据流) 的 9 个同步和 5 个异步操作。其他普通函数、模块函数、用户方法按原绑定改写。禁止把所有首参函数自动注册为扩展方法。
- 退役对象只有管道运算符及其专用实现。保留原有全局函数和命名参数，旧版直接调用继续受支持。标准库文档、示例和补全优先推荐链式入口。今后若删除全局入口须另作兼容性决策。
- 直接在集合上调用 `Where`、`Select` 已可能走立即求值实现。惰性入口选择 `AsLazy()`，异步入口选择 `AsAsync()`。这两个名称是设计建议。现有序列可以直接续链，转换入口在相同种类的序列上保持语义不变。
- 不把 `Map`、`Filter`、推导式、LINQ 查询、普通点号、`?.`、`??`、联合类型 `|`、逻辑或 `||` 或 DSL 正文纳入删除范围。

## 2. 仓库证据与影响边界

从根目录执行以下只读排查。实施前重新跑一遍并记录差异。

```sh
git grep -l -F '|>' -- '*.old8' ':!archive/**'
git grep -l -F '|>' -- '*.old8' ':!archive/**' ':!tests/**'
git grep -n -E 'PipelineExpression|PipelineCallLowering|LangTokenType\.Pipeline|SYN-OP-009' -- ':!archive/**' ':!changes/**'
```

本次命中 13 个已跟踪的 `.old8` 文件，全部位于测试目录。另有 C# 内联语料、解析差分快照、清单、编辑器着色和文档引用。这一结果无法衡量外部项目或依赖包的使用量。

| 基线 | 影响与处置 |
|---|---|
| [语法 §4.11](../../Docs/Old8Lang_Grammar.md#411-管道运算符-) 与 [模式矩阵](../../Docs/MODE_SUPPORT.md#2-运算符) | 三端已有左值单次求值、先于显式参数、左结合等契约。用旧实现作迁移对照 |
| [集合过滤](../../Old8Lang.Runtime/InstanceMethods/Implementations/Generic/LangListFilterMethod.cs)、[映射](../../Old8Lang.Runtime/InstanceMethods/Implementations/Generic/LangListMapMethod.cs) | 保留已有别名和返回形态。链式入口按接收者类型分派 |
| [同步全局实现](../../Old8Lang.Runtime/GlobalFunctions/Implementations/LazySequenceFunctions.cs)、[异步全局实现](../../Old8Lang.Runtime/GlobalFunctions/Implementations/AsyncSequenceFunctions.cs) | 复用底层操作、来源枚举、回调与异常语义。避免复制两套实现 |
| [延迟绑定语料](../../tests/TestFiles/Backends/Interpreter/lazy_late_binding_r2.old8) | 原始回归涉及闭包、惰性、异步和消费顺序，迁走语法后仍要输出 10、20 |
| [字典实现](../../Old8Lang.Runtime/InstanceMethods/Implementations/Dictionary/DictGetOrElseMethod.cs) | `TryGet(key, defaultValue)` 已是别名。新 `TryGetValue(key)` 使用元组区分缺失和已存 null |
| [Rider 式开发体验](../2026-12-15-Rider式开发体验/spec.md) | 接入已有签名、诊断、重命名、快速修复和项目模式选择。编辑器基础设施独立交付 |

## 3. 需求与验收编号

| 编号 | 用户可观察的交付 | 最低验收 |
|---|---|---|
| M1 | 惰性同步链 | 9 个操作均有对应实例入口。短路、重复消费、空源、晚绑定和生成器释放与原调用一致 |
| M2 | 异步数据流链 | 5 个操作可组合。保留有界并发、背压、顺序、取消、故障和资源所有权 |
| M3 | 迁移体验 | 过渡期定位旧语法，准确给出安全改写或人工迁移原因。13 份语料、内联代码和清单逐项结清 |
| M4 | 正式删除 | 三端统一在解析阶段拒绝旧语法，明确提示替代方法。生产 AST、四个 Visitor 和后端不再出现可执行管道路径 |
| D1 | `??<-` | 只在当前值为 null 时写回，其他值不触发 RHS |
| D2 | `?[]` | 空接收者不计算索引。非空时沿用普通索引错误和负索引 |
| D3 | `+= -= *= /= %=` | 支持可写变量、成员及单索引，目标求值一次，沿用普通运算与赋值校验 |
| D4 | 表达式函数体 | 具名函数、方法、扩展方法用 `=>` 返回表达式，返回类型规则不变 |
| D5 | `is` 模式绑定 | 类型、列表、对象模式复用现有匹配，只有成功路径能读取绑定 |
| D6 | 格式化插值 | 对齐、数值格式、转义及错误位置三端一致。多行原始字符串另列 D11 |
| D7 | `nameof` | 可解析符号生成名称，支持重命名，不执行目标 |
| D8 | 安全转换 | 失败返回 null 或明确的成功标记，合法的零值与失败分离 |
| D9 | 字符串补充 | 空白、比较、分隔、行与截断操作有明确边界 |
| D10 | 字典补充 | 读、增、删和延迟默认值区分缺失键、存在 null、键已存在等情况 |
| D11 | 多行原始字符串 | 普通和插值两种形式，确保 DSL 原文无变化。作为第一阶段最后一个可独立回退的增量 |

## 4. 验收场景

### 数据处理

```old8
func positive(x:int) -> bool => x > 0
func square(x:int) -> int => x * x

values <- [-1, 2, 3, 4]
result <- values.AsLazy()
    .Where(positive)
    .Select(square)
    .Take(2)
    .ToList()
PrintLine(result)
```

语义结果为只包含 4 和 9 的列表，投影只调用两次。输入 `.Where(` 时展示 `predicate`，不显示已绑定的 `source`。没有类型证明时不虚构成员。

### WebAPI 配置

以 [WebAPI 模板](../../templates/webapi/content/src/main.old8) 的端口读取为例。缺失或空串才使用默认值，显式填写的非法值必须报错。示例中的默认端口仅用于说明。

```old8
func Port(raw:string?) -> int {
    if IsNullOrEmpty(raw) {
        return 8080
    }
    if raw?.ToIntOrNull() is n:int and n >= 1 and n <= 65535 {
        return n
    }
    throw $"无效端口 {raw}"
}
PrintLine(Port(GetEnv("OLD8_WEB_PORT")))
```

### 模式切换

同一份带完整注解的示例在解释、IL、VM 下产生相同的结果、回调轨迹和清理次数。错误阶段遵循各模式已有边界，新增可静态判定的语法错误统一由解析器指出。不可为了满足示例而回退到解释器。

## 5. 边界与交接

第一阶段保留现有 Lambda 形态和 `->`，不引入单参 `x => expr`、UFCS、通用查询重写、自动并行或新的字节码操作码作为前提。D11 纳入早先语法清单中的多行字符串。大规模类型推断、Record、属性、集合扩展与 Result 在[方案二](../2026-12-16-第二至第四阶段语言演进/spec.md)处理。

方案一交付给后续阶段的接口包括序列签名与返回形态、可写目标求值规则、模式成功路径、符号身份、诊断位置以及三端对照用例。每个接口都要有实际调用样例和错误样例。
