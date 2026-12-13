# 批次 42：DapperRow → 语言字典转换修复

## 现象

`libs/Old8Lang.DatabaseLib` 的 `Database.ExecuteQuery` 返回 Dapper 的 `IEnumerable<dynamic>`，每行是
`DapperRow`。语言侧取行并打印时得到字符串而不是字典：

```text
["字典转换失败: Unable to cast object of type 'DapperRow' to type 'System.Collections.IDictionary'."]
```

`rows[0]["Name"]` 也因此按字符串处理，报 `TYPE_ERROR`（期望 IntValue，但得到 StringLangValue）。

## 根因

`Old8Lang.Runtime/AST/Expression/LangValueType.cs`：

- `IsDictionaryType` 通过反射查找 `System.Collections.Generic.IDictionary\`2`，DapperRow 命中，进入字典转换分支；
- `HandleDictionaryConversionGeneric` 却把对象强转成**非泛型** `System.Collections.IDictionary` 枚举条目。
  DapperRow 只显式实现泛型接口，不实现非泛型接口，`InvalidCastException` 被 catch 后返回
  `"字典转换失败: ..."` 字符串。

## 修复

`Old8Lang.Runtime/AST/Expression/LangValueType.cs`：

1. 新增私有 `EnumerateDictionaryEntries(object)`：优先按非泛型 `IDictionary` 枚举（既有 `Dictionary<,>` 路径不变）；
   否则按 `IEnumerable` 枚举，读取条目的 `Key`/`Value` 属性。这覆盖了只显式实现
   `IDictionary<string, object>` 的宿主类型（DapperRow）以及只实现 `IReadOnlyDictionary<string, object>` 的类型。
2. `HandleDictionaryConversionGeneric` 改用该枚举器，键经 `ObjToValue` 成 `StringLangValue`，值递归 `ObjToValue`
   后写入 `DictionaryLangValue`（原有「手动填充 Value 字段」逻辑保留）。
3. `IsDictionaryType` 追加 `IReadOnlyDictionary<,>` 接口识别，使只实现只读字典接口的宿主对象同样按字典转换
   （此前会被当成 `IEnumerable<KeyValuePair>` 集合）。

未改动扩展库公开签名，也未触碰批次 41 已裁决的 ORM 宿主专用类型令牌契约。

## 探针

`/tmp/dapper_probe.old8`：内存库建表插一行，`PrintLine(rows)`、`PrintLine(rows[0])`、`PrintLine(rows[0]["Name"])`。

修复前（`-f`）：

```text
["字典转换失败: Unable to cast object of type 'DapperRow' to type 'System.Collections.IDictionary'."]
字典转换失败: Unable to cast object of type 'DapperRow' to type 'System.Collections.IDictionary'.
[TYPE_ERROR] 类型不匹配: 期望 IntValue，但得到 StringLangValue
```

修复后三种模式一致：

```text
-f : [{"Id": 1, "Name": "alice"}]
     {"Id": 1, "Name": "alice"}
     alice
-il: [{"Id": 1, "Name": "alice"}]
     {"Id": 1, "Name": "alice"}
     alice
-vm: [{"Id": 1, "Name": "alice"}]
     {"Id": 1, "Name": "alice"}
     alice
```

NULL 列探针（`VALUES (1, NULL)`）输出 `{"Id": 1, "Name": null}`：Dapper 把 NULL 呈现为 null，
`ObjToValue(null)` 得到 `NullLangValue`，未新增 DBNull 专项分支（现状即如此）。

## 测试

新增：

- `tests/Old8Lang.Tests.Runtime/TypeSystem/HostDictionaryConversionTests.cs`
  - 只显式实现 `IDictionary<string, object>` 的模拟 DapperRow → `DictionaryLangValue`（键/值递归转换）；
  - 只实现 `IReadOnlyDictionary<string, object>` 的只读行 → `DictionaryLangValue`；
  - `Dictionary<string, object>` 既有行为不变。
- `tests/Old8Lang.Tests.Libraries/Database/DatabaseBindingContractTests.cs`
  - 真实 DapperRow（内存库 `ExecuteQuery` 行）先断言不实现非泛型 `IDictionary`，再断言转换为语言字典。
- `tests/Old8Lang.Tests.Backends/Interpreter/Modules/StandardLibrary/DatabaseRowDictionaryTests.cs`
  - 解释器路径跑 `.old8` 源码（`import Database`），断言 stdout 为 `alice` 与 `{"Id": 1, "Name": "alice"}`，
    且不含「字典转换失败」。

实测命令与结果：

- `dotnet build Old8Lang.sln`：0 错误。
- `dotnet test tests/Old8Lang.Tests.Runtime/...`：212 通过。
- `dotnet test tests/Old8Lang.Tests.Libraries/...`：144 通过。
- `dotnet test tests/Old8Lang.Tests.Backends/...`：2252 通过、2 跳过（含新增 1 条）。
- `dotnet test tests/Old8Lang.Tests.Conformance/...`：996 通过（含 `ApiDatabaseModuleConformanceTests` 6 条）。
  注：与 Backends 项目并行跑时曾出现 1 条失败，单独复跑 996/996 通过，属并行跑共享临时目录的干扰，与本改动无关。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：gate 通过
  （七项目 `failures` 为空，exit code 0）。

## 遗留

- `Docs/API_REFERENCE.md` §4.11 与 `Docs/MODE_SUPPORT.md` 仍写「`ExecuteQuery` 行是 DapperRow，
  运行时字典转换暂不识别」，本次按要求不改 `Docs/`，需后续同步撤掉该限制说明。
- `changes/Todo.md` 中对应待办未勾销（本次不改该文件）。
- 宿主若直接给出 `DBNull.Value`（而非 null），运行时无专项分支，会落到 `NativeAnyLangValue`；本次按约束不新增处理。
