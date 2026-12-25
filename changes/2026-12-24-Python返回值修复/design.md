# Python 返回值修复

## 问题

`SYN-MOD-004-N1` 在虚拟机下输出 `3.0`，解释器输出 `3`。`ExternFunctionWrapper` 的脚本与模块两条
Python 调用路径都直接返回 `result.ToString()`，Python 的 `float` 因此变成字符串，算术和格式化也随之出错。

## 方案

两条路径共用同文件的私有方法 `ConvertPythonResult`：

| Python 返回值 | 虚拟机值 |
|---|---|
| 内建 `float` | `double`，数值不变（含负零、极大值和极小值） |
| 其他类型 | 与修复前相同的字符串表示，字符串 `"3.0"` 原样返回 |

`float` 的子类不算内建 `float`，仍为字符串。

## 不做的部分

- 不转换 `int`、`bool`、`None` 和容器。它们在解释器中有各自的类型，在虚拟机中仍为字符串，这是原有差异。
- 不改浮点格式化、IL 拒绝规则与原有断言。

## 测试

- 原契约 `SYN-MOD-004-N1`，需要 `PYTHONNET_PYDLL`。
- `VMPythonExternReturnTests`：两条路径的返回类型、算术与格式化，以及与字符串的区分。属于环境档（`Service=python`），默认档不运行：

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj \
  --settings tests/RunSettings/environment.runsettings --filter "Service=python"
```
