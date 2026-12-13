# 第四十四批：mixin 静态字段在类方法体内按裸名读写（2026-12-13）

## 1. 现象

mixin 声明静态字段，混入类的实例方法体内直接用裸名读写：

```old8
mixin MC { static count:int <- 0 }
class MA with MC {
    func inc() -> int { count <- count + 1; return count }
    func readQualified() -> int { return MC.count }
}
a <- MA(); PrintLine(a.inc()); PrintLine(a.inc()); PrintLine(MC.count)
```

修复前：`-f` `1/2/2`，`-il` `1/2/0`（裸名写入落到实现类自己的一份静态副本，`MC.count` 仍为 0），
`-vm` 编译期 `NAME_ERROR 名称 'count' 未定义`。同一缺口也出现在 mixin **自身**实例方法体内
（`mixin MC { static count; func inc() { count <- count + 1 } }`），以及子 mixin 方法体内裸名读父 mixin 静态字段
（`mixin Q extends P` 的 `return tag`）：`-il` 编译报「变量 'tag' 未声明」，`-vm` `NAME_ERROR`。

## 2. 根因

- **IL**：`CompilerVisitor.MergeMixinMembers` 把 mixin 的 `StaticVariates` 整体复制进实现类模板，
  `DefineFields` 于是在实现类上另发一份同名静态字段，`classLocal.FieldVar` 指向该副本；
  裸名读写只动副本，限定名 `MC.count` 读的是 mixin 类型自身的字段。
- **VM**：`BytecodeCompiler.IsStaticClassField` 只查 `_currentClass.StaticFields`。mixin 静态成员（批次 40）
  登记为同名「静态外壳」类，实现类的 `ClassMetadata` 只记混入名，因此裸名落进 `LoadGlobal` → `NAME_ERROR`。
  mixin 自身方法编译用的合成类上下文也只含实例字段，父 mixin 静态字段同样不可见。
- 解释器按「注入类型级当前值 + 函数出口写回」工作（批次 41），本来就落到 mixin 的类级存储，因此 `-f` 已正确。

## 3. 裁决（记录契约方向）

**裸名读写作用于声明该字段的 mixin 的类级静态存储，与限定名 `MixinName.field` 共享同一份数据；
多实例、多个混入同一 mixin 的类都累加到同一计数。** 不采用「裸名不可见、要求限定名」的备选：
解释器已按前者工作（`-f` 是既有行为），且 mixin 实例方法体内裸名静态字段在 `-f`/`-il` 早已可用。

## 4. 修复

**IL**（`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs`）：

- `MergeMixinMembers` 改为返回「mixin 静态数据字段名 → 声明它的 mixin 类名（连同成员信息）」，
  静态数据字段**不再复制**进实现类模板；静态方法仍按原逻辑合并（`MixinName.method()` 走实现类自己的静态方法）。
- `VisitClassInit` 在建好 `classLocal.ClassVar` 后、`DefineFields/DefineMethods` 之前，
  把这些名字的 `FieldVar` 重定向到声明 mixin 类型上的静态字段（`ldsfld/stsfld` 由既有读写路径自然发出）。
  声明 mixin 类型不可解析时（类先于 mixin 声明的前向引用）退回旧的「本类单独一份存储」行为。
- 混入链上的父 mixin 静态字段同样登记归属（`source.ClassName` 为实际声明者），
  `mixin Q extends P` 的方法体与实现类方法体都能解析到 `P.tag`。

**VM**（`Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs`、`Visitors/BytecodeVisitor.*`）：

- 新增 `GetStaticFieldOwner(name)`：本类静态字段 → 按混入优先级沿 `ClassMetadata.Mixins` 与
  `MixinMetadata.Mixins` 查找同名静态外壳类的静态字段，返回声明者类名；`IsStaticClassField`/`IsClassField`
  都改用它。
- 裸名静态字段的 load/store（`VisitLangId`、`VisitSetStatement`、解构写回）改为
  `LoadGlobal GetStaticFieldOwner(name)` 后再 `GetField/SetField`，不再硬编码 `CurrentClassName`。
- `DeclareMixin` 的合成类上下文补上外壳类自身静态字段与父 mixin 列表，mixin 自身方法体内的裸名静态字段
  也按外壳解析；`CompileMixinDefinition` 调整为**先**登记静态外壳、**后**编译 mixin 方法体。

改动文件（实现）：

- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs`
- `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs`
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Expressions.Basic.cs`
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs`
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Special.cs`

## 5. 探针（/tmp/b44/，三模式前后）

**p1 类实例方法裸名累加（题述探针）**

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 1/2/2 | 1/2/**0** | **NAME_ERROR 'count'** |
| 修复后 | 1/2/2 | 1/2/2 | 1/2/2 |

**p2 mixin 自身实例方法裸名累加**（`class MA with MC` 无自有方法）

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 1/2/2 | 1/2/**0** | **NAME_ERROR 'count'** |
| 修复后 | 1/2/2 | 1/2/2 | 1/2/2 |

**p3 两个类共享同一 mixin**（`MA` 与 `MB` 各自裸名 `count <- count + 1`）

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 1/2/2 | 1/2/**0** | **NAME_ERROR** |
| 修复后 | 1/2/2 | 1/2/2 | 1/2/2 |

**p4 形参同名遮蔽**（`func shadow(count:int) { return count }`，`MC.count` 初值 7）

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 3/7 | 3/7 | 3/7 |
| 修复后 | 3/7 | 3/7 | 3/7 |

**p5 父 mixin 静态字段裸名读**（`mixin Q extends P` 的 `return tag` + 实现类 `who3` 同读）

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | ptag/ptag/ptag | **编译错误「变量 'tag' 未声明」** | **NAME_ERROR 'tag'** |
| 修复后 | ptag/ptag/ptag | ptag/ptag/ptag | ptag/ptag/ptag |

**p6 前向引用**（`class MA with MC` 先于 `mixin MC` 声明）

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 1/1 | 1/0 | NAME_ERROR |
| 修复后 | 1/1 | 1/0 | NAME_ERROR |

前向引用未对齐，见 §7 遗留 1。

## 6. 回归用例

`tests/Old8Lang.Tests.Backends/Compiler/Classes/MixinStaticFieldBareNameCrossModeTests.cs`
（`[Collection("Sequential")]`，解释器 / IL / VM 同跑，IL 段剥离 `[编译信息]` 横幅）：

1. `BareNameInClassMethod_SharesMixinStorage`：两实例裸名累加，限定名读到同一存储（`1/2/2/2`）；
2. `BareNameInMixinMethod_SharesMixinStorage`：mixin 自身实例方法体内裸名累加（`1/2/2`）；
3. `MultipleClassesSharingMixin_AccumulateSameStorage`：两个混入类共享同一计数（`1/2/2`）；
4. `ParameterShadowsMixinStaticField_DoesNotWriteBack`：形参同名遮蔽（`3/7`）；
5. `ParentMixinStaticField_ReadableByBareName`：父 mixin 静态字段在子 mixin 与类方法体内裸名可读。

把实现回退后，前 3 例 IL 段为 `1/2/0`、VM 段 `NAME_ERROR`；第 5 例 IL 段编译失败、VM 段 `NAME_ERROR`。

## 7. 测试结果

- 新增定向：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~MixinStaticFieldBareNameCrossModeTests"` → 5/5 通过。
- 邻近回归：`MixinStaticFieldBareNameCrossModeTests` + `MixinStaticAndMroCrossModeTests` +
  `StaticFieldBareNameCrossModeTests` + `InheritedFieldBareNameCrossModeTests` + 其余 `Mixin` 用例 → 36/36 通过。
- 全量 Backends：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release`
  → 首轮 **2285 通过 / 2 跳过 / 2 失败**（失败均来自 `ModuleTopLevelVariableCrossModeTests` 的 IL 段，
  单独复跑该 4 例 4/4 通过）；复跑全量 → **2287 通过 / 2 跳过 / 0 失败**（2289 例）。
  失败项与本批改动无可对应关系，判为共享工作区并发跑测的偶发。
- 一致性语料（Conformance）：受工作区并发改动影响，当前 `Old8Lang.Runtime/AST/Expression/AnyValues/TypeTemplate.cs`
  存在他人未完成的编译错误（`CS0165 ownMapping`），Conformance 项目无法构建，**本批未取得结果**。
  本批改动的编译产物与 Backends 全量（含 IL/VM 类、mixin、模块语料）均已通过。

## 8. 遗留（未在本批处理）

1. **类先于 mixin 声明（前向引用）仍不一致**：`-f` `1/1`（裸名写入已在 mixin 存储），`-il` `1/0`（退回实现类副本），
   `-vm` `NAME_ERROR`。IL/VM 都在类编译期内解析静态字段归属，声明 mixin 类型尚未生成时无法绑定；
   彻底解决需要延迟类体绑定或两阶段编译，改动面大。建议混入声明顺序为「mixin 先、类后」。
2. **`实现类名.混入静态字段`（`MA.count`）三模式不一致**：解释器 `NAME_ERROR`（位置报在类声明处）、
   VM `ATTRIBUTE_ERROR`、IL 本批后编译报「变量 'MA' 未声明」（此前会静默读到副本的 1）。
   批次 40 已确定「按 mixin 名限定是唯一一致形式」，该形态未纳入契约；若要对齐需另行裁决。
