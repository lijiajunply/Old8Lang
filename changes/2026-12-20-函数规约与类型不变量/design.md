# 设计依据与语义

## Rattle 实际提供了什么

调研固定在 Anthropic Rattle 的 `3237c149`。查阅官方文档和证明源码，未构建外部工具链。

| 主题 | Rattle 的做法 | Old8Lang 的取舍 |
|---|---|---|
| 前置和后置条件 | [Guide · Contracts](https://github.com/anthropics/rattle/blob/3237c1496bb7566637d2bacf51c67d8c984d4e56/rattle/docs/GUIDE.md#contracts) 以 AnTT 表达规约。经验证的调用方证明前置条件，运行时不检查它。正常返回时满足后置条件，返回值叫 result。可变借用有旧值与新值 | 沿用子句和 result。动态分派可能到执行时才能确定目标，因此把运行时检查放在被调方 |
| 类型不变量 | [Guide · Invariants and models](https://github.com/anthropics/rattle/blob/3237c1496bb7566637d2bacf51c67d8c984d4e56/rattle/docs/GUIDE.md#invariants-and-models) 用只存在于证明中的 ghost 字段保存约束证据，用模型表达抽象值 | 新增 invariant 子句检查对象边界。不能推断任意时刻都成立 |
| 编译期验证 | [编译器概览](https://github.com/anthropics/rattle/blob/3237c1496bb7566637d2bacf51c67d8c984d4e56/rattle/README.md#how-it-works) 描述从 MIR 生成证明义务，自动处理部分目标，剩余目标交给证明策略或[手写证明](https://github.com/anthropics/rattle/blob/3237c1496bb7566637d2bacf51c67d8c984d4e56/rattle/tests/programs/separate/a/proofs/Lib.antt) | 先做可靠的局部判断，不把检查通过解释为程序已验证 |
| AI 协作 | [官方介绍](https://github.com/anthropics/rattle/blob/3237c1496bb7566637d2bacf51c67d8c984d4e56/README.md) 给出规约示例和面向代理的技能入口 | 本提案自行定义 JSON 导出。所查资料未确认 Rattle 提供同类稳定 JSON 接口 |

## 语法与绑定

沿用 [基本函数声明](../../Docs/Old8Lang_Grammar.md#561-基本函数声明) 的推荐返回注解。子句固定在签名后、块体前，花括号内只有一条布尔表达式，允许跨行。类的不变量放在类体成员位置。相较装饰器，声明上的子句可在执行前解析，能分别指出每条条件的位置。

```text
contractedFunction = explicitTypedSignature, (requiresClause+, ensuresClause* | ensuresClause+), block
requiresClause     = "requires", "{", predicate, "}"
ensuresClause      = "ensures", "{", predicate, "}"
invariantClause    = "invariant", "{", predicate, "}"
```

- P1 限顶层具名、显式 func、块体、无装饰器、无泛型、无可变参数的同步函数。形参和返回值显式标注 int 或 bool，返回采用 `:类型`，允许同类型字面量默认值。旧式箭头返回、表达式体、void、异步、生成器、extern、接口等组合先报明确的暂不支持诊断。无子句时沿用原解析，特别保留箭头消歧。
- 按 [关键字规范](../../Docs/DEVELOPMENT_WORKFLOW.md#42-关键字登记与识别规范) 在 Core 统一登记身份，精确小写，保持已有 Token 编号。requires 和 ensures 仅在函数签名尾部引导子句，invariant 仅在类成员位置接左花括号时引导子句，保留同名函数及字段。三者在其他位置是普通名字。result 在现有脚本中常见，仅在 ensures 中作为上下文返回值登记，含 ensures 的函数拒绝同名形参并提示改名，函数体中的同名局部量不受影响。requires 中的 result 只能绑定真实形参。Parser 按身份分派，LSP 依绑定高亮。
- 使用现有表达式解析器，再绑定到受限操作集。仅允许 int、bool 字面量、参数、返回值、括号、布尔取反和短路与或、同型相等或不等、整数大小比较，支持负整数字面量。禁止赋值、调用、属性 getter、索引、用户重载、全局或闭包读取。P4 另允许直接读取本类私有标量字段。类型必须严格为 bool，禁止真值转换。先排除算术以避免溢出、除零及后端语义分歧。
- 参数在绑定默认值和合法转换后按值保存，前后条件都读入口值，即使函数体改写参数。只保存用到的标量，不引入 old 语法。动态实参若不符合标量要求，先报类型错误，不能调用用户重载来求值。

## 调用和错误

1. 实参按原语言规则求值一次。选定函数并完成参数绑定后，依源码顺序检查 requires，首个失败即停止。直接调用、递归及通过函数值调用均经过同一入口。
2. 返回表达式只计算一次。等 finally 完成并确定最终结果，按已有返回类型规则处理后绑定 result，按顺序检查 ensures，再把同一结果交给调用方。无有效返回值沿用类型错误。异常逃逸跳过 ensures。检查置于被调函数自身处理区之外，调用者可捕获。
3. 拟新增可捕获的 `PRECONDITION_ERROR`、`POSTCONDITION_ERROR`、`INVARIANT_ERROR`。主位置取失败子句，附函数限定名、子句序号和可获得的调用位置。静态调用违规以调用点为主位置，关联子句位置。默认不输出实参值。规约不会撤销实参求值或函数体副作用。

## P4 对象边界

```old8
class Counter {
    private count:int <- 0
    invariant { this.count >= 0 }

    public func set(n:int):int
        requires { n >= 0 }
        ensures { result == n }
    {
        this.count <- n
        return this.count
    }
}
```

先限无继承关系、无 mixin 的普通类，拒绝派生自带不变量的类。被引用字段必须私有、非静态、直接存储。禁止通过属性、外部绑定或未覆盖的异步、生成器方法修改受约束状态，无法确定覆盖时拒绝该组合。首次只允许无参默认构造或简单同步 init，拒绝构造期泄露 this 或调用实例方法的路径。

构造正常完成后检查一次。每次实例方法调用按入口不变量、requires、方法体、ensures、出口不变量执行，包含类内调用和重入。方法中间可以暂时不满足条件，但再次调用前必须恢复。异常退出保留原异常，下一次方法入口重新检查。例中若删掉 requires 与 ensures，set(-1) 会在出口失败，字段仍为 -1。直接字段读取不触发检查，外部互操作与并发可见性不在保证内。相比每次写入都检查，该方案允许一次方法内协调更新多个字段。

## P2 机器可读格式

提议扩展现有命令为 `check sample.old8 --emit-contracts contracts.json`。沿用 [CLI §3.1](../../Docs/CLI_GUIDE.md#31-无执行语义检查与检查级别) 的无执行约束。只导出目标源码中带规约的声明，不执行模块、求值默认表达式或调用 AI 服务。示例对应 [floorAt](spec.md) 的三条子句。

```json
{
  "schemaVersion": 1,
  "functions": [{
    "id": "sample.old8::floorAt(int,int)",
    "parameters": [{"name":"x","type":"int"},{"name":"lower","type":"int"}],
    "returns": "int",
    "clauses": [
      {"kind":"requires","line":2,"text":"lower >= 0","expr":{"op":"ge","args":[{"param":1},{"int":0}]}},
      {"kind":"ensures","line":3,"text":"result >= lower","expr":{"op":"ge","args":[{"result":true},{"param":1}]}},
      {"kind":"ensures","line":4,"text":"result >= x","expr":{"op":"ge","args":[{"result":true},{"param":0}]}}
    ]
  }],
  "types": []
}
```

标识取项目相对路径、限定名和形参类型序列，源行从 1 开始，形参序号从 0 开始。按标识排序，子句保持声明顺序。文本供人阅读，工具消费绑定后的树，禁止 eval 文本。P4 在 types 中写入类型标识与子句，字段用 field 引用。导出的是声明，不能标成已经证明。解析或绑定失败返回非零并保留旧文件，调用方只在成功后读取。格式破坏性变更升级主版本，未知操作拒绝解释。

示例消费者从第一个条件提取 lower 的边界 -1、0、1，再改变 x 覆盖两条返回路径。只根据后置条件生成下界断言，不推断精确返回值。后续可让 LSP 悬停和代理复用同一份绑定结果。

## P3 编译期判定

复用 [StaticSemanticAnalysis](../../Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.cs)、[CLI](../../apps/Old8Lang.App/Commands/TypeCheckCli.cs) 和 [LSP](../../Old8Lang.LanguageServer/Services/Stage3SemanticService.cs)。先检查本文件内目标唯一的直接调用，将已知字面量及默认值代入 requires。对无分支、无 finally、直接返回字面量的函数，代入 result 检查可判定的 ensures。使用相同的严格类型比较与短路规则。缺乏信息、未解析分派或无法确认控制流时返回未知，不执行用户代码。

| 示例 | 结论 | 处理 |
|---|---|---|
| floorAt(4, -1) | 确定违反第一条前置条件 | checked 警告，strict 拒绝 |
| floorAt(4, 0) | 该次前置条件满足 | 不代表两个返回分支都正确 |
| floorAt(4, n) 且 n 来自输入 | 未知 | 保留运行时检查 |
| 函数承诺 result > 0 且唯一语句为 return 0 | 确定违反后置条件 | 定位到 return，并关联 ensures |

dynamic 跳过新增静态推断。非法规约结构、未绑定名字及不支持的操作在所有级别拒绝执行。所有级别都保留运行时检查，包括静态已满足的情况。-s 只解析。跨模块推断推迟到能将被依赖规约变化纳入缓存失效以后。
