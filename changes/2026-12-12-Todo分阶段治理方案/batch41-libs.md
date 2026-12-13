# 批次 41：扩展库类型令牌与标签规范化契约

日期：2026-12-13
范围：`changes/Todo.md` 中 MachineLearning / Database / Serialization 三个扩展库条目。
结论类型：契约裁决（实现 + 文档化宿主专用入口）。

## 探针环境

- worktree：`.qoder/worktrees/agent-general-purpose-c0f873df`（基线 `44291e53`）
- 命令：`export PATH="/usr/local/share/dotnet:$PATH"; dotnet run --project apps/Old8Lang.App -- -f|-il|-vm <file>`
- 探针目录：`/tmp/b41-libs/`（`probe_ml.old8`、`probe_ml2.old8`、`probe_ml_text.old8`、`probe_db.old8`、`probe_ser.old8`，数据 `classify.csv` / `classify_text.csv`）

## 1. ML：分类标签 schema 不匹配与训练产物退化

### 问题（实测复现）

`classify.csv`（4 个特征 + `Single` 0/1 标签）依次执行
`InitMLContext → LoadDataFromCsv → SplitData → TrainLogisticRegression`，修复前解释器输出：

```
[ARGUMENT_ERROR] 参数错误：Schema mismatch for label column 'Label': expected Boolean, got Single (Parameter 'labelCol')
```

`ITransformer`（实际为 `TransformerChain`）实现 `IEnumerable<ITransformer>`，`ObjToValue`
把它按集合展开成语言列表，`Evaluate*` / `SaveModel` 拿不到模型本体。

### 裁决

- 标签列在**绑定层**按布尔语义规范化：`Boolean` 原样；数值非零即真；文本按 `"true"`/`"false"` 解析。
- 训练方法返回不实现集合接口的 `MlModelHandle`  opaque 句柄；语言侧只能观察类型名
  （`PrintLine(model)` → `MlModelHandle`）或原样传回 Evaluate / SaveModel。
- 该裁决对回归与 KMeans 同样适用（它们不要求标签类型，只修「返回退化」）。

### 证据（修复后，三模式一致）

`probe_ml2.old8`：分类训练 → 保存 → 加载 → 评估、回归、聚类、错误实参：

| 模式 | 关键输出 |
|------|----------|
| `-f` | `NativeObject(MlModelHandle)`；`Accuracy=0.8823529411764706`；回归 `RSquared=0.7579178618608916`；聚类 `AverageDistance=0.21025635277231533`；错误实参被 `catch`：`EvaluateRegression 的 model 参数必须是训练方法返回的模型句柄…` |
| `-il` | `MlModelHandle`；`Accuracy=0.8823529411764706`；回归 `RSquared=0.7436272294604642`；聚类 `AverageDistance=0.21064664348959922`；同一错误消息可捕获 |
| `-vm` | `MlModelHandle`；`Accuracy=0.8823529411764706`；回归 `RSquared=0.7431271293148212`；聚类 `AverageDistance=0.20613983844717343`；同一错误消息可捕获 |

补充：文本标签 CSV（`"true"/"false"`）经 `LoadDataFromCsv` 也能直接训练成功（`probe_ml_text.old8` → `NativeObject(MlModelHandle)`）；
宿主直接构造 `TextDataViewType` 标签列的路径由单测覆盖并通过（ML.NET 6 的 `ConvertType` 支持 Text→Boolean）。

### 改动

- `libs/Old8Lang.MachineLearningLib/MlModelHandle.cs`（新增）：句柄 + 不枚举语义说明。
- `libs/Old8Lang.MachineLearningLib/MachineLearningLibBinding.cs`：
  - 5 个 `Train*` 返回 `MlModelHandle`；二分类入口先调用 `NormalizeClassificationLabel`；
  - `Evaluate*` / `SaveModel` 的 `model` 改为 `object`，`UnwrapModel` 兼容句柄与宿主 `ITransformer`；
  - `LoadModel` 返回句柄；`NormalizeClassificationLabel` 对缺失列/非数值非文本类型抛 `ArgumentException`。

### 回归

`tests/Old8Lang.Tests.Libraries/MachineLearning/MachineLearningBindingContractTests.cs`（新增 5 例，`[Collection("Sequential")]`）：
CSV 数值标签规范化训练 + 评估、Text 标签 `"true"/"false"`、缺列诊断、语言列表当句柄诊断、句柄不实现 `IEnumerable`。

## 2. Database：ORM 的 `Type`/CLR 实体参数无法由语言构造

### 问题（实测）

`probe_db.old8` 修复前/后对同一组入口取证：

- `Insert(orm, {"Name": "bob"})`：语言字典不是 CLR 实体，ORM 反射无法映射列；
- `Insert(orm, User())`：解释器/VM 传语言值、IL 传动态程序集生成的 `User` 类（只有字段、无属性）；
- `QueryAll(orm, "User")`、`QueryAll(orm, GetType("User"))`、`QueryById(orm, GetType("int"), 1)`：
  `entityType` 形参是 `System.Type`，语言侧没有构造能力；`GetType("X")` 交给宿主时只是字符串
  （修复前报 `Unable to cast object of type 'System.String' to type 'System.Type'`）。

同时发现：`ExecuteNonQuery(..., {"name": "alice"})` 修复前报
`Must add values for the following parameters: @name`——语言字典是 `Dictionary<object, object?>`，
Dapper 只认 `IDictionary<string, object>`，参数根本没绑上。

### 裁决

- ORM 的 `Insert/Update/Delete(entity)`、`QueryAll/QueryById(entityType)` **明确为宿主专用**：
  语言侧没有带 `[Table]`/`[Key]` 标注的 CLR 实体，也没有 `System.Type`；不设计语言侧实体描述符。
- 绑定层统一给出可被语言 `try/catch` 捕获的 `ARGUMENT_ERROR`，消息注明「仅供宿主 C# 调用」。
- 语言侧推荐路径：`ExecuteQuery/ExecuteNonQuery/ExecuteScalar` + SQL；绑定层把语言字典规范化为
  Dapper 命名参数（键转字符串、嵌套字典/列表递归），使这条路径真正可用。

### 证据（修复后）

| 入口 | 三模式结果 |
|------|-----------|
| `ExecuteNonQuery(..., {"name":"alice"})` + `ExecuteScalar` | `count = 1`（解释器/IL/VM 一致） |
| `Insert(orm, 字典)` | `ARGUMENT_ERROR`：`…必须是宿主 CLR 实体对象（带 [Table]/[Key] 标注的 C# 类实例）…` |
| `Insert(orm, User())` | 同上（IL 的动态模式类也统一到该消息） |
| `QueryAll(orm, "User")` / `QueryById(orm, "User", 1)` | `ARGUMENT_ERROR`：`…entityType 必须是宿主 System.Type…该入口仅供宿主 C# 调用` |
| `QueryAll(orm, GetType("User"))` | 解释器进入同一校验并报错；IL/VM 在语言层先报「类型表达式求值失败」（见遗留） |

### 改动

- `libs/Old8Lang.DatabaseLib/DatabaseLibBinding.cs`：
  - `ExecuteQuery/ExecuteNonQuery/ExecuteScalar` 增加 `NormalizeParameters`（语言字典→Dapper 命名参数）；
  - `Insert/Update/Delete` 增加 `ValidateOrmEntity`（字典/列表/语言值/无公共属性一律参数错误）；
  - `QueryAll/QueryById` 形参 `Type` → `object`，`RequireEntityType` 给出宿主专用诊断；
  - 语言值识别按程序集（Runtime/Syntax/Interpreter/Compiler/VirtualMachine 或动态程序集），
    不用命名空间前缀，避免误判 `Old8Lang.Tests.*` 宿主实体。

### 回归

`tests/Old8Lang.Tests.Libraries/Database/DatabaseBindingContractTests.cs`（新增 3 例）：
语言风格字典命名参数插入/计数、字典实体诊断、字符串类型名 `QueryAll/QueryById` 诊断。
原有 `InMemoryDatabaseTests`（含真实 CLR 实体 ORM 全流程）保持通过。

## 3. Serialization：Protobuf 与 `Type` 参数入口对语言不可用

### 问题（实测）

`GetType("Person")` 交给宿主时是字符串 `"Person"`；修复前报
`Unable to cast object of type 'System.String' to type 'System.Type'`。
Protobuf 的 `Serialize/SerializeToFile/ToJson` 虽然形参是 `object`，但要求 protoc 生成的 `IMessage`，
语言字典/类实例必然报「类型 Object 必须实现 IMessage 接口」。

### 裁决与 7 项逐条

反序列化目标类型没有语言侧等价物（`TypeLangValue` 只是类型名，语言类也不是 CLR/IMessage 类型），
不为它引入类型名令牌；**反序列化与 Protobuf 系列明确为宿主专用**，绑定层给出 `ARGUMENT_ERROR` 诊断。
MessagePack 的序列化/JSON/DeepClone 保持语言可用。

| 目录 ID | 入口 | 裁决 | 未由语言执行的原因 |
|---------|------|------|--------------------|
| API-MOD-274 | `MsgPackDeserialize` | 宿主专用 | `targetType` 需 `System.Type`，语言无构造语法 |
| API-MOD-275 | `MsgPackDeserializeFromFile` | 宿主专用 | 同上 |
| API-MOD-279 | `ProtobufDeserialize` | 宿主专用 | 需 `System.Type` 且必须是 protoc `IMessage` 类型 |
| API-MOD-280 | `ProtobufDeserializeFromFile` | 宿主专用 | 同上 |
| API-MOD-281 | `ProtobufSerialize` | 宿主专用 | 被序列化对象必须是 protoc `IMessage`，语言值不满足 |
| API-MOD-282 | `ProtobufSerializeToFile` | 宿主专用 | 同上 |
| API-MOD-283 | `ProtobufToJson` | 宿主专用 | 同上 |

### 证据

`probe_ser.old8` 三模式一致：

```
[130, 164, 110, 97, 109, 101, ...]                     // MsgPackSerialize(语言字典) 成功
MsgPackDeserialize(string) -> 参数错误：MsgPackDeserialize 的 targetType 必须是宿主 System.Type…该入口仅供宿主 C# 调用
ProtobufSerialize -> 类型 Object 必须实现 IMessage 接口。请使用 protoc 生成相应的类。
ProtobufDeserialize(type) -> 同上（宿主专用诊断；IL/VM 在 GetType("Person") 处先报「类型表达式求值失败」）
```

### 改动

- `libs/Old8Lang.SerializationLib/SerializationLibBinding.cs`：4 个反序列化入口 `Type` → `object` +
  `RequireTargetType` 宿主专用诊断；序列化入口不变。

### 回归

`tests/Old8Lang.Tests.Libraries/Serialization/SerializationTypeTokenContractTests.cs`（新增 4 例）：
3 个反序列化入口的字符串类型名诊断 + 宿主 `System.Type` 路径仍可反序列化 `Dictionary<string,int>`。

## 文档落地

- `Docs/API_REFERENCE.md` §4.11：重写三模块的语言可用范围、ORM/反序列化宿主专用入口、
  ML 标签规范化与 `MlModelHandle` 句柄；附录模块名对照表同步指向 §4.11。
- `Docs/MODE_SUPPORT.md`「已知限制」新增「扩展库宿主专用入口（2026-12-13）」表与
  `ExecuteQuery` 行转换的残留限制。

## 测试结果

```
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj
Passed! - Failed: 0, Passed: 143, Skipped: 0, Total: 143
```

探针：MachineLearning 与 Database 在 `-f`/`-il`/`-vm` 三模式全部通过；
Serialization 三模式一致（宿主专用入口均给出可捕获诊断）。

## 遗留（已登记 changes/Todo.md）

1. `Database.ExecuteQuery` 返回的 Dapper 行是 `DapperRow`（实现 `IDictionary<string, object>`），
   运行时字典转换只识别 `Dictionary<,>`/非泛型 `IDictionary`，语言侧打印为「字典转换失败」字符串。
   批量取行需改用 `ExecuteScalar` 或宿主 C#。
2. IL/VM 下 `GetType("User")` 报「类型表达式求值失败」（解释器可执行）；与本批次裁决无关，
   属类型表达式后端缺口。
3. `tests/Catalog/api-catalog.json` 中 API-MOD-260..272 仍标 `MappedKnownDefect`、
   API-MOD-274..283/293..304 仍标 `MappedUnexecuted`，本批次未刷新目录状态（需与 mappedCases 一起更新）。
4. ORM 仍不支持语言字典实体；如后续需要，应在绑定层生成 SQL，而不是扩展运行时的 CLR 映射。
