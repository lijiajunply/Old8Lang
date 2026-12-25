# Old8Lang 高级主题

本文档汇总 Old8Lang 的高级主题，包括 Extern 功能工厂架构、渐进式类型推断系统和包开发指南。

## 目录

- [Extern 功能工厂架构](#extern-功能工厂架构)
  - [架构设计](#架构设计)
  - [已实现的提供者](#已实现的提供者)
  - [工厂使用方式](#工厂使用方式)
  - [扩展示例：添加一门新语言](#扩展示例添加一门新语言)
- [渐进式类型推断系统](#渐进式类型推断系统)
  - [功能特性](#功能特性)
  - [架构设计](#架构设计-1)
  - [使用方法](#使用方法)
  - [限制和已知问题](#限制和已知问题)
- [包开发和发布指南](#包开发和发布指南)
  - [包结构](#包结构)
  - [创建包](#创建包)
  - [o8package.json 配置](#o8packagejson-配置)
  - [测试包](#测试包)
  - [发布包](#发布包)
  - [最佳实践](#最佳实践)
- [DSL 插件开发](#dsl-插件开发)

---

## Extern 功能工厂架构

### 概述

Extern 功能基于工厂模式实现：已内置 C/C++ 原生库、C# 托管程序集、Python、JavaScript 四类提供者；新增语言只需实现一个 `IExternProvider` 并在工厂注册。

### 架构设计

#### 核心组件

```
┌──────────────────────────────────────────────────┐
│                ExternStatement                   │
│  （纯数据节点：DllName / ExternType / Functions） │
└───────────────────┬──────────────────────────────┘
                    │ 由后端 Visitor 读取节点并调用工厂
                    ▼
┌──────────────────────────────────────────────────┐
│            ExternProviderFactory                 │
│  ├─ CreateProvider(ExternType) → IExternProvider │
│  ├─ RegisterProvider(ExternType, Func<...>)      │
│  ├─ IsSupported(ExternType) → bool               │
│  └─ GetSupportedTypes() → IEnumerable<ExternType>│
└───────────────────┬──────────────────────────────┘
                    │
   ┌────────────┬───┴────────┬─────────────┬──────────────┐
   ▼            ▼            ▼             ▼              ▼
NativeDll    CSharpDll    Python       JavaScript      （自定义）
Provider     Provider     Provider     Provider        Provider
（P/Invoke） （托管 DLL）  （脚本/模块） （Jint 引擎）
```

#### 文件结构

```
Old8Lang.Runtime/
├── ExternProviders/                    # Extern 提供者（全部位于 Runtime）
│   ├── IExternProvider.cs              # 提供者接口
│   ├── ExternProviderFactory.cs        # 工厂：ExternType → 提供者
│   ├── NativeDllProvider.cs            # C/C++ P/Invoke 提供者
│   ├── CSharpDllProvider.cs            # .NET 托管程序集提供者
│   ├── PythonProvider.cs               # Python 脚本 / 模块提供者
│   └── JavaScriptProvider.cs           # JavaScript 提供者（Jint）
├── AST/Expression/Value/Special/
│   ├── PythonFunctionLangValue.cs      # Python 函数包装器
│   └── JavaScriptFunctionLangValue.cs  # JavaScript 函数包装器
Old8Lang.Syntax/AST/Statements/
└── ExternStatement.cs                  # 语法节点：只保存导入声明，不含执行逻辑
```

### 接口定义

#### IExternProvider

```csharp
public interface IExternProvider
{
    /// <summary>
    /// 解释模式执行：加载外部函数并注册到变量管理器
    /// </summary>
    void LoadFunctions(
        string source,
        List<ExternFunctionDeclaration> functions,
        CallingConventionType defaultCallingConvention,
        VariateManager manager);

    /// <summary>
    /// 是否支持 IL / Roslyn 编译模式
    /// </summary>
    bool SupportsCompilation { get; }
}
```

### 已实现的提供者

#### 1. NativeDllProvider（C/C++ P/Invoke）

**功能：**
- 加载原生 DLL 中的函数
- 支持三种调用约定：Cdecl、StdCall、WinApi
- 完全支持 IL 模式和解释模式

**实现特点：**
- 使用 `System.Runtime.InteropServices.NativeLibrary`
- 动态创建委托类型
- 高性能直接调用
- 解析时点：三种模式都在**首次调用**时解析原生符号（只声明不调用不报错），缺符号报可捕获的 `METHOD_NOT_FOUND_ERROR`，缺库/库格式错误报可捕获的 `IO_ERROR`

**示例：**
```old8lang
extern "msvcrt.dll" func abs(x:int):int
extern "kernel32.dll" stdcall func GetCurrentThreadId():int
```

#### 2. CSharpDllProvider（.NET 托管程序集）

**功能：**
- 从托管程序集导入静态方法（`System`、外部 `.dll` 等）
- 用 `C#:` / `cs:` / `csharp:` / `dotnetdll:` 前缀指定程序集与类
- 解释模式与 IL 模式都支持（`SupportsCompilation => true`）

**示例：**
```old8lang
extern "C#:System" Math {
    func Pow(x:double, y:double):double
}
```

#### 3. PythonProvider

**功能：**
- 导入 Python 脚本文件（`.py` 或 `py:` 前缀）
- 导入 Python 全局模块（`pymodule:` 前缀）
- 自动检测和初始化 Python 运行时
- 支持跨平台（Windows/macOS/Linux）

**实现特点：**
- 使用 Python.NET (pythonnet 3.2.1)
- 自动 Python/Old8Lang 类型转换
- 仅支持解释模式（`SupportsCompilation = false`）

**示例：**
```old8lang
// Python 脚本文件
extern "math_utils.py" {
    func add(a:int, b:int):int,
    func multiply(a:int, b:int):int
}

// Python 标准库模块
extern "pymodule:math" {
    func sqrt(x:double):double,
    func pow(base:double, exp:double):double
}
```

#### 4. JavaScriptProvider

**功能：**
- 导入 JavaScript 脚本文件（`.js` 或 `js:` 前缀）
- 使用 Jint 引擎执行 JavaScript 代码
- 支持跨平台（Windows/macOS/Linux）

**实现特点：**
- 使用 Jint 4.18.1（纯 C# 实现的 JavaScript 解释器）
- 自动 JavaScript/Old8Lang 类型转换
- 仅支持解释模式（`SupportsCompilation = false`）
- 支持 ES5.1 标准

**示例：**
```old8lang
// JavaScript 脚本文件
extern "math_utils.js" {
    func add(a:int, b:int):int,
    func multiply(a:int, b:int):int
}

// 使用 js: 前缀
extern "js:utils.js" {
    func greet(name:string):string,
    func getArray():object
}
```

### 工厂使用方式

#### 创建提供者

```csharp
// 自动根据 ExternType 创建提供者
var native = ExternProviderFactory.CreateProvider(ExternType.NativeDll);
var python = ExternProviderFactory.CreateProvider(ExternType.PythonModule);
var javaScript = ExternProviderFactory.CreateProvider(ExternType.JavaScript);
```

#### 注册自定义提供者

```csharp
// 运行时注册或替换某类型的提供者
ExternProviderFactory.RegisterProvider(
    ExternType.JavaScript,
    () => new MyJavaScriptProvider()
);
```

#### 检查支持

```csharp
// 检查是否支持某种类型
bool isSupported = ExternProviderFactory.IsSupported(ExternType.PythonModule);

// 获取所有已注册类型
var types = ExternProviderFactory.GetSupportedTypes();
```

### ExternStatement 与执行路径

`ExternStatement` 是纯语法节点：只保存 `DllName`、`ExternType` 与函数声明列表，并提供 `Accept`；
它不再实现 `Run` / `GenerateIl`。真正创建提供者的是各后端的 Visitor / 转译器：

- 解释模式：`Old8Lang.Interpreter/Visitors/` 创建提供者后委托 `LoadFunctions`
- IL 模式：`Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.Externs.cs`
  创建提供者并检查 `SupportsCompilation`，原生 extern 生成 `IlExternIntrinsics.InvokeNative` 调用，
  托管 extern 生成 `IlExternIntrinsics.InvokeManaged` 调用

因此新增语言不需要改语法节点，只增加提供者与一条注册项。

### 优势

#### 1. 可扩展性
- **添加新语言**只需：
  1. 创建新的 `IExternProvider` 实现类
  2. 在工厂中注册（或运行时注册）
  3. 无需修改 `ExternStatement` 核心代码

#### 2. 解耦
- 每种语言的具体实现完全独立
- 核心逻辑（`ExternStatement`）与具体实现分离
- 便于单元测试和维护

#### 3. 统一接口
- 所有语言提供者遵循相同的接口契约
- IL 模式支持通过 `SupportsCompilation` 属性明确声明
- 错误处理统一规范

#### 4. 类型安全
- 工厂方法返回具体的 `IExternProvider` 接口
- 编译时类型检查
- 运行时类型转换由各提供者内部处理

### 扩展示例：添加一门新语言

以 Lua 为例，固定四步：

```csharp
// 1. 实现提供者
public class LuaProvider : IExternProvider
{
    public bool SupportsCompilation => false;

    public void LoadFunctions(string source, List<ExternFunctionDeclaration> functions,
        CallingConventionType defaultCallingConvention, VariateManager manager)
    {
        // 用 Lua 引擎执行脚本，把函数包装成 LangValueType 注册到 manager
    }

    // IL 模式能力由 SupportsCompilation 声明；为 false 时转译器在编译期拒绝
}

// 2. 在 ExternType 枚举（Old8Lang.Syntax/Models/ExternType.cs）加成员 Lua

// 3. 在工厂注册（也可运行时调用）
ExternProviderFactory.RegisterProvider(ExternType.Lua, () => new LuaProvider());

// 4. 在 extern 类型识别处加上 .lua 后缀判断
```

### 测试

#### 构建测试

```bash
dotnet build Old8Lang.slnx
```

#### 语法测试

```bash
dotnet run --project apps/Old8Lang.App -- -s tests/TestFiles/Backends/Interpreter/test_python_extern_basic.old8
```

#### 功能测试

```old8lang
// test_extern_factory.old8
extern "pymodule:math" {
    func sqrt(x:double):double,
    func pow(base:double, exp:double):double
}

result <- sqrt(16.0)
PrintLine("sqrt(16.0) = " + result.ToStr())

result2 <- pow(2.0, 3.0)
PrintLine("pow(2.0, 3.0) = " + result2.ToStr())
```

```bash
dotnet run --project apps/Old8Lang.App -- -f test_extern_factory.old8
```

### 兼容性

#### 向后兼容
- 重构完全向后兼容
- 所有现有的 extern 语句无需修改
- 语法和行为保持不变

#### IL 模式支持

| Provider | 解释模式 (-f) | IL 模式 (-il) |
|----------|--------------|--------------|
| NativeDllProvider | ✅ 支持 | ✅ 支持 |
| CSharpDllProvider | ✅ 支持 | ✅ 支持 |
| PythonProvider | ✅ 支持 | ❌ 不支持 |
| JavaScriptProvider | ✅ 支持 | ❌ 不支持 |

### 技术细节

#### 依赖注入
- 工厂使用简单的字典注册表
- 支持运行时动态注册新提供者
- 提供者实例由工厂方法创建

#### 错误处理
- 不支持的 ExternType：抛出 `NotSupportedException`
- IL 模式检查：转译器在生成 extern 调用前验证 `SupportsCompilation`
- 具体错误由各提供者内部处理

#### 性能影响
- 工厂创建开销：极小（字典查找 + 委托调用）
- 运行时性能：与重构前相同
- P/Invoke 性能：无变化（直接调用）
- Python 性能：无变化（Python.NET 开销）

### 维护建议

1. **添加新语言时**：
   - 继承 `IExternProvider` 接口
   - 实现 `LoadFunctions` 和 `GenerateIL` 方法
   - 正确设置 `SupportsCompilation` 属性
   - 在工厂中注册

2. **修改现有提供者时**：
   - 只需修改对应的 Provider 类
   - 无需触及其他提供者或核心代码

3. **测试要求**：
   - 为每个新提供者添加单元测试
   - 测试解释模式和 IL 模式（如支持）
   - 测试错误处理和边界条件

---

## 渐进式类型推断系统

### 概述

Old8Lang 编译器现在支持 TypeScript 风格的渐进式类型推断系统，可以智能推断函数参数和返回值类型，减少 IL 模式下的类型注解负担。

### 功能特性

#### 1. 智能类型推断

系统可以从多个来源推断类型：

- **默认值推断**：从参数默认值推断类型
- **return 语句推断**：从函数体的 return 语句推断返回类型
- **函数调用推断**：从函数调用处的实参类型推断参数类型；多个调用点按 `TypeUnifier` 合并（int + double → double，int + string → object）
- **赋值推断**：从赋值表达式推断变量类型

#### 2. 类型约束求解

使用约束求解系统：

- **约束收集**：遍历 AST 收集类型约束
- **约束求解**：多轮迭代求解类型约束
- **类型精化**：合并多个约束选择最具体的类型
- **置信度机制**：每个约束都有置信度评分

#### 3. 渐进式类型系统

类似 TypeScript 的设计理念：

- **可选类型注解**：类型注解是可选的，推断失败时回退到 `object` 类型
- **显式优先**：显式类型注解优先级高于推断类型
- **向后兼容**：不影响现有代码的运行

### 架构设计

#### 核心组件

```
StaticSemanticAnalyzer / TypeConstraintCollector (静态语义与约束收集)
├── TypeConstraintCollector (约束收集器)
├── TypeConstraintSolver (约束求解器)
├── TypeInferenceContext (推断上下文)
└── TypeInferenceConfig (配置)
```

#### 类型约束种类

```csharp
public enum TypeConstraintKind
{
    Equality,      // 相等约束：T = SomeType
    Subtype,       // 子类型约束：T <: SomeType
    Call,          // 调用约束：从函数调用推断
    Assignment,    // 赋值约束：从赋值操作推断
    Return         // 返回约束：从return语句推断
}
```

### 使用方法

#### 1. 启用/禁用类型推断

```csharp
// 方式1：通过 Compiler 类
Compiler.EnableTypeInference = true;  // 启用（默认启用）
Compiler.TypeInferenceDebugOutput = true;  // 启用调试输出

// 方式2：通过配置类
TypeInferenceConfig.Instance.EnableTypeInference = true;
TypeInferenceConfig.Instance.DebugOutput = true;
```

#### 2. 配置选项

```csharp
var config = TypeInferenceConfig.Instance;

// 启用/禁用类型推断
config.EnableTypeInference = true;

// 从函数调用处推断参数类型
config.InferParameterTypesFromCalls = true;

// 从return语句推断返回类型
config.InferReturnTypesFromBody = true;

// 无法推断时回退到动态类型
config.FallbackToDynamic = true;

// 置信度阈值（0.0-1.0）
config.MinimumConfidence = 0.5;

// 调试输出
config.DebugOutput = false;
```

#### 3. IL 模式下使用

##### 无类型注解（需启用推断）

```old8lang
// 启用类型推断后，可省略类型注解
func add(a, b):int {
    return a + b
}

// 从调用处推断参数类型
result <- add(10, 20)  // 推断 a:int, b:int
```

##### 部分类型注解

```old8lang
// 混合使用：返回类型自动推断
func multiply(x:int, y:int) {
    return x * y  // 推断返回类型为 int
}
```

##### 默认值推断

```old8lang
// 从默认值推断参数类型
func greet(name:string, message <- "Hello"):void {
    // message 推断为 string 类型
    PrintLine(message + ", " + name)
}
```

### 实现细节

#### 约束收集阶段

1. **函数声明分析**
   - 收集显式类型注解
   - 收集默认值类型约束
   - 收集返回类型约束

2. **函数调用分析**
   - 从调用处实参推断形参类型
   - 记录函数调用信息

3. **赋值语句分析**
   - 从赋值右值推断左值类型

#### 约束求解阶段

1. **按置信度排序约束**
2. **多轮迭代求解**
   - 每轮处理可解决的约束
   - 传播约束信息
   - 类型精化
3. **验证解决方案**
4. **输出推断结果供静态语义与各后端复用**

#### 类型精化规则

- `object` 可被任何类型精化
- `int` 可被 `double` 精化
- 子类型优先于父类型
- 考虑类型兼容性（IsAssignableFrom）

### 限制和已知问题

#### 当前限制

1. **默认启用**：类型推断默认启用，可用 `EnableTypeInference = false` 关闭
2. **不做全局多态推断**：不实现 Hindley–Milner 式推断，也不自动单态化
3. **动态类型优先**：无法收敛的约束回退到动态类型（`object`）

#### 未来改进

- [x] 完善从调用处推断参数类型
- [x] 支持泛型类型推断（多实参合并、泛型类构造推断）
- [x] 支持联合类型 (Union Types)
- [x] 改进多分支控制流的类型推断
- [x] 添加类型缩窄 (Type Narrowing)

### 示例代码

#### 示例 1：简单类型推断

```old8lang
// 启用类型推断
// TypeInferenceConfig.Instance.EnableTypeInference = true;

func add(a, b):int {
    return a + b
}

result <- add(10, 20)
PrintLine("10 + 20 = " + result.ToStr())
```

#### 示例 2：多类型推断

```old8lang
// 从默认值推断
func calculate(x, y:int, operation:"add") {
    if operation == "add" {
        return x + y
    } elif operation == "multiply" {
        return x * y
    } else {
        return 0
    }
}

result1 <- calculate(10, 20)            // operation = "add"
result2 <- calculate(10, 20, "multiply")
```

#### 示例 3：混合注解

```old8lang
// 部分显式注解 + 部分推断
func max(a:int, b:int) {
    // 返回类型从 return 语句推断为 int
    if a > b {
        return a
    } else {
        return b
    }
}

result <- max(10, 20)
PrintLine("Max: " + result.ToStr())
```

### API 参考

#### TypeInferenceConfig

类型推断配置类（单例）。

**属性**：
- `EnableTypeInference: bool` - 启用类型推断
- `InferParameterTypesFromCalls: bool` - 从调用处推断参数
- `InferReturnTypesFromBody: bool` - 从函数体推断返回类型
- `FallbackToDynamic: bool` - 回退到动态类型
- `MinimumConfidence: double` - 最小置信度阈值
- `DebugOutput: bool` - 调试输出

#### StaticSemanticAnalyzer / TypeConstraintCollector

静态语义与类型约束收集组件（不再依赖 `LocalManager`）。

**入口**：
- `StaticSemanticAnalysis.AnalyzeText(...)` - 不执行脚本的语义分析（供 `check` 与 LSP 使用）
- `StaticSemanticFrontend` - Roslyn 转译前的静态类型证据
- `TypeConstraintCollector` + `TypeConstraintSolver` - 收集/求解函数参数与返回类型约束

#### Compiler

编译器类的新增属性。

**属性**：
- `EnableTypeInference: bool` - 启用/禁用类型推断
- `TypeInferenceDebugOutput: bool` - 类型推断调试输出
- `TypeInferenceConfig: TypeInferenceConfig` - 获取配置实例

### 调试和诊断

#### 启用调试输出

```csharp
Compiler.TypeInferenceDebugOutput = true;
TypeInferenceConfig.Instance.DebugOutput = true;
```

#### 调试信息示例

```
=== 开始渐进式类型推断 ===
注册函数: add
分析函数调用: add

=== 类型推断迭代 1 ===
  ✓ 绑定类型: add$param$0$a = Int32 (置信度: 0.80)
  ✓ 绑定类型: add$param$1$b = Int32 (置信度: 0.80)
  ✓ 绑定类型: add$return = Int32 (置信度: 0.90)

=== 类型推断结果 ===
总约束数: 3
已解决类型变量数: 3

类型绑定:
  add$param$0$a = Int32
  add$param$1$b = Int32
  add$return = Int32

✓ 函数 add 类型推断成功
```

### 性能考虑

- 类型推断在编译阶段执行，不影响运行时性能
- 约束求解使用多轮迭代，最多 10 轮
- 可以通过 `TypeInferenceConfig.Instance.EnableTypeInference = false` 跳过推断开销（默认启用；关闭后无注解参数恢复严格报错）

### 贡献指南

欢迎贡献改进类型推断系统：

1. 改进约束收集算法
2. 优化约束求解性能
3. 添加更多类型推断场景
4. 改进错误提示信息
5. 添加测试用例

---

## 包开发和发布指南

### 目录

1. [包结构](#包结构)
2. [创建包](#创建包)
3. [o8package.json 配置](#o8packagejson-配置)
4. [包依赖管理](#包依赖管理)
5. [测试包](#测试包)
6. [发布包](#发布包)
7. [最佳实践](#最佳实践)

### 包结构

一个标准的 Old8Lang 包应该包含以下结构：

```
MyPackage/
├── o8package.json         # 包元数据（必需）
├── index.old8           # 主入口文件（也可由 o8package.json 的 main 指定）
├── README.md            # 包文档
├── LICENSE              # 许可证（默认为 MIT）
├── src/                 # 源代码目录（可选）
│   ├── utils.old8
│   └── helper.old8
├── test/                # 测试目录（可选）
└── dll/                 # 预编译文件目录/需要的 C# 原生dll文件（可选）
```

### 创建包

#### 步骤 1：初始化包结构

```bash
mkdir MyPackage
cd MyPackage
old8lang init
```

该命令在当前目录生成 `o8package.json`、`src/main.old8`、`tests/test_main.old8`、
`.old8env` / `.old8env.development` / `.old8env.production` 与 `.gitignore`。
`old8lang init -y` 使用默认配置，`--template library|application` 可选模板。

#### 步骤 2：编写主入口文件

创建 `index.old8`：

```old8lang
// MyPackage/index.old8

// 导出函数
func greet(name:string):string {
    return "Hello, " + name + "!"
}

// 导出常量
version:const <- "1.0.0"

// 导出类
class Helper {
    public func calculate(a:int, b:int):int {
        return a + b
    }
}

// 包初始化代码（可选）
PrintLine("MyPackage loaded successfully") //不会显示
```

### o8package.json 配置

配置文件名固定为 `o8package.json`。打包/解包读取元数据时，找不到它会回退读 `package.json`；
项目配置的发现与加载（`run`/`install`/`env` 走的那条路径）只认 `o8package.json`，没有回退。

#### 基本配置

`old8lang init -y` 生成的默认配置（键名照抄，注意大小写并不统一）。注意 `init` 模板给 `scripts`
加了 `old8lang ` 前缀，而脚本执行器只接受 `-s`/`-f`/`-il`/`-c`/`run` 开头的命令，所以这里按可用写法给出：

```json
{
  "description": "MyPackage project",
  "author": "",
  "license": "MIT",
  "tags": [],
  "old8lang": {
    "version": "^1.0.0",
    "runtime": "interpreter",
    "environments": {
      "development": { "env": {}, "runtime": "interpreter", "debug": true, "logLevel": "debug" },
      "production": { "env": {}, "runtime": "il", "debug": false, "logLevel": "error" }
    }
  },
  "main": "src/main.old8",
  "scripts": {
    "start": "run src/main.old8",
    "test": "run tests/test_main.old8",
    "dev": "run src/main.old8 --env development",
    "prod": "run src/main.old8 --env production"
  },
  "Version": "1.0.0",
  "ProjectName": "mypackage",
  "Framework": "interpreter",
  "Sources": [],
  "References": [],
  "InstallPath": "packages"
}
```

#### 完整配置选项

```json
{
  "description": "包描述",
  "author": "作者名",
  "license": "MIT",
  "tags": ["标签1", "标签2"],
  "projectUrl": "https://example.com/mypackage",
  "registry": "https://package.old8lang.site",
  "old8lang": {
    "version": "^1.0.0",
    "runtime": "interpreter",
    "environments": {
      "development": {
        "env": { "API_URL": "http://localhost:3000" },
        "runtime": "interpreter",
        "debug": true,
        "logLevel": "debug"
      }
    }
  },
  "main": "index.old8",
  "scripts": {
    "start": "old8lang run src/main.old8",
    "test": "old8lang -f tests/test_main.old8"
  },
  "Version": "1.0.0",
  "ProjectName": "MyPackage",
  "Framework": "interpreter",
  "Sources": [
    { "Name": "official", "Source": "https://package.old8lang.site", "IsEnabled": true }
  ],
  "References": [
    { "PackageId": "Logger", "Version": "^1.2.0", "IsDevDependency": false }
  ],
  "InstallPath": "packages"
}
```

说明：
- 小写键（`description`、`author`、`license`、`tags`、`projectUrl`、`registry`、`old8lang`、
  `main`、`scripts`、`environments`）来自 `ProjectConfig` 上的 `JsonPropertyName`；
- `Version`、`ProjectName`、`Framework`、`Sources`、`References`、`InstallPath` 沿用
  包管理库 `PackageConfiguration` 的 PascalCase 序列化，键名首字母大写；
- `old8lang.runtime` 取值 `interpreter` / `il`（旧值 `compiler` 仍被识别为 IL）；
- `Sources` 是包源列表（`Name` / `Source` / `IsEnabled`），`References` 是依赖列表。

### 包依赖管理

#### 添加依赖

依赖写在 `References` 数组里，`old8lang install <包名>` 会自动追加：

```json
{
  "References": [
    { "PackageId": "Logger", "Version": "^1.2.0", "IsDevDependency": false },
    { "PackageId": "TestFramework", "Version": "^2.0.0", "IsDevDependency": true }
  ]
}
```

`IsDevDependency` 为 `true` 的项等价于 devDependencies，`old8lang install --production` 会跳过。

#### 版本范围说明

- `1.2.3` - 精确版本
- `^1.2.3` - 兼容版本（允许次版本和补丁版本更新）
- `~1.2.3` - 补丁版本（只允许补丁版本更新）
- `>=1.2.3` - 大于等于指定版本
- `*` - 任意版本（不推荐）

#### 在代码中使用依赖

```old8lang
// 导入依赖包
import "Logger"

// 使用包中的功能
Logger.info("这是一条日志消息")
```

### 测试包

#### 1. 本地测试

在开发过程中进行本地测试：

```bash
# 在包目录中
cd MyPackage

# 测试主入口文件
old8lang -f index.old8

# 测试特定功能
old8lang -f test/test_greet.old8
```

#### 2. 在其他项目中测试

```bash
# 在另一个项目中
old8lang init                     # 初始化项目
old8lang install MyPackage@1.0.0  # 从配置的包仓库安装并写入 References
old8lang restore                  # 按 References 恢复依赖
```

创建测试文件：

```old8lang
// test_usage.old8
import "MyPackage"

result <- MyPackage.greet("World")
PrintLine(result)  // 输出: Hello, World!
```

运行测试：

```bash
old8lang -f test_usage.old8
```

### 发布包

#### 准备发布

1. **更新版本号**（在 `o8package.json` 的 `Version` 字段）
2. **更新 README.md** - 确保文档完整
3. **检查依赖** - 确保所有依赖都已声明
4. **运行测试** - 确保所有测试通过

#### 发布到本地仓库

```bash
# 只打包（在源路径旁边生成产物，或 -o 指定输出）
old8lang pack /path/to/MyPackage

# 只做本地打包与签名，不上传
old8lang publish --local-only

# 发布到远程包仓库（需先配置 API Key）
old8lang publish
```

#### 发布到远程仓库

```bash
# 配置远程包仓库与 API Key（默认写入 ~/.old8lang/config.json）
old8lang registry set https://package.old8lang.site
old8lang registry set-key <API密钥>

# 发布包（-r 可临时覆盖目标地址，--prerelease 标记预发布）
old8lang publish
```

### 最佳实践

#### 1. 命名规范

- **包名**：使用 PascalCase（如 `MyPackage`）
- **函数名**：使用 camelCase（如 `greet`, `calculateTotal`）
- **类名**：使用 PascalCase（如 `Helper`, `DataProcessor`）
- **常量**：使用 camelCase 或 UPPER_CASE

#### 2. 导出规范

明确标记公共 API：

```old8lang
// ✅ 好的做法
public func publicFunction():void {
    privateHelper()
}

func privateHelper():void {
    // 内部使用，不导出
}

// ❌ 不好的做法 - 所有内容都默认导出
func shouldBePrivate():void {
    // 这会被导出，可能造成命名冲突
}
```

#### 3. 依赖管理

- 尽量减少依赖数量
- 使用精确的版本范围
- 避免循环依赖

#### 4. 文档规范

在 README.md 中包含：

- 安装说明
- 使用示例
- API 文档
- 贡献指南
- 许可证信息

#### 5. 版本控制

遵循 [语义化版本](https://semver.org/lang/zh-CN/)：

- **主版本号**（Major）：不兼容的 API 变更
- **次版本号**（Minor）：向后兼容的功能添加
- **修订号**（Patch）：向后兼容的问题修正

---

## DSL 插件开发

原文嵌入语法 `dsl <id> """…"""` 由独立插件执行。插件是普通 .NET 程序集，引用 `Old8Lang.Runtime`
（共享契约）并按包发布；核心、官方模块与各后端不引用具体插件，新增 DSL 不需要修改核心。

### 最小插件

```csharp
using Old8Lang.Runtime.Dsl;

public sealed class EchoPluginFactory : IDslPluginFactory
{
    public DslPluginDescriptor Descriptor { get; } = new(
        pluginId: "demo.echo",
        implementationVersion: "1.0.0",
        contractMajorVersion: DslPluginDescriptor.CurrentContractMajorVersion,
        dslIds: ["echo"]);

    public IDslPluginExecution CreateExecution() => new EchoExecution();

    private sealed class EchoExecution : IDslPluginExecution
    {
        public DslPluginResult Execute(DslPluginRequest request) => new(request.Body);
    }
}
```

- 工厂必须可公共无参构造；每次求值调用 `CreateExecution()` 创建独立执行实例，不要求执行实例可并发共享。
- `Descriptor.ContractMajorVersion` 必须等于宿主支持的 `DslPluginDescriptor.CurrentContractMajorVersion`；DSL id 区分大小写。
- 请求包含原文 `Body`（逐字符保真）、真实源文件 `SourceFile`、正文起点 `BodyPosition` 与相对导入基准目录
  `SourceDirectory`；无文件入口时 `SourceFile` 为空、基准目录为进程当前目录。
- 正常结果用 `DslPluginResult(payload)` 返回，运行时包装为插件所属 `DslValue`；插件内错误抛
  `DslPluginException(code, message, bodyLine, bodyColumn, ...)`，正文行列映射回宿主源文件；诊断来自导入文件时
  用 `relatedFile` / `relatedLine` / `relatedColumn` 给出关联位置。其他 CLR 异常统一包装为 `DSL_EXECUTION_FAILED`。
- 领域操作（摘要、导出等）建议做成普通 Old8Lang 模块：插件模块按身份调用 `DslValue.Unwrap(pluginId, ownerKey)`
  解包，其他插件或宿主不能误用同一个包装。工厂同时实现 `IDslPluginModuleProvider` 并返回模块列表后，
  `RegisterDsl` 会把它们一并注册进宿主标准库目录，三种模式与 `build-dll` 产物都随插件自动装配。

### 编辑器功能

工厂同时实现 `IDslLanguageService` 后，桌面 IDE 和 VS Code 会检查、补全和高亮 DSL 正文。只有 `Analyze` 必须实现，契约主版本不变，现有插件不受影响。

```csharp
public sealed class EchoPluginFactory : IDslPluginFactory, IDslLanguageService
{
    // Descriptor 与 CreateExecution 同上

    public IReadOnlyList<DslTextDiagnostic> Analyze(DslTextDocument document, CancellationToken token) =>
        document.Text.StartsWith("bad")
            ? [new DslTextDiagnostic("ECHO001", "不能以 bad 开头", new DslTextPosition(1, 0), new DslTextPosition(1, 3))]
            : [];

    public IReadOnlyList<DslCompletion> Complete(DslTextDocument document, DslTextPosition position, CancellationToken token) =>
        [new DslCompletion("hello", Detail: "问候")];
}
```

- **不得产生副作用**：输入时会反复调用，不能写文件、访问网络或执行 DSL。编辑器从不调用 `Execute`。
- 位置相对正文：行从 1 开始，列从 0 开始，按 UTF-16 计数。超出正文的位置会移到最近的有效位置。
- 时限：检查 2 秒，高亮 1 秒，补全和悬停 500 毫秒。超时会取消 `token`，1 秒内仍不返回就结束插件进程。
- 同一插件不会被并发调用。正文超过 1 MiB 时不调用。
- 高亮种类使用 LSP 语义标记类型，如 `keyword`、`string`、`number`、`comment`、`function`、`variable`；不能跨行。
- 插件在独立进程中运行，可以向标准输出打印内容，打印的内容会被丢弃。

### 宿主装配与包配置

- 代码内嵌宿主：`new Old8HostBuilder()` → 注册官方模块（如需要）→ `RegisterDsl(factory)` → `Build()`；
  `Build` 后目录冻结，重复 DSL id 或重复插件 id 直接失败。
- 项目运行：在 `o8package.json` 的 `old8lang.plugins` 声明 `packageId` / `entryAssembly` / `entryType`，
  版本写在 `References`；CLI 从已还原包目录加载，详见 [CLI_GUIDE.md](./CLI_GUIDE.md#dsl-插件配置与加载)。
- `build-dll --type exe` 会把启用的插件依赖嵌入产物，运行时不读取 `o8package.json`；
  `--type lib` 只导出静态方法与类，不引导插件。
- 契约程序集（`Old8Lang.Runtime` 等）必须与宿主共享同一程序集身份；加载器校验失败会拒绝插件。
- 插件包目录除入口程序集外可携带普通依赖 DLL（例如适配插件随包附带的领域库），宿主在默认
  程序集解析失败时按包目录查找同名文件；契约程序集即使出现在包目录也不会从那里加载。
- 仓库内的 `libs/Old8Lang.SonqelraDsl` 是包依赖形态的完整示例：入口程序集不引用 Sonqelra 源码，
  运行时从包目录解析 `Sonqelra.Lang` 及随包依赖，导出 `Sonqelra.Summary` / `Export` / `ExportTo` /
  `ExportCount` 模块方法。用 `python3 tests/Tools/pack_sonqelra_dsl.py --output packages` 可从相邻
  `Sonqelra` 构建生成 `Old8Lang.SonqelraDsl@0.1.0/`；放入项目 `packages/` 或 `~/.old8lang/packages/` 即可加载。

---

## 扩展 Old8Lang (Extending Old8Lang)

### 概述

Old8Lang 的架构设计使其易于扩展。本章节介绍如何扩展语言功能、添加新的执行模式和自定义标准库。

### 目录

1. [扩展 Visitor 模式](#扩展-visitor-模式)
2. [添加新的语言特性](#添加新的语言特性)
3. [创建自定义标准库](#创建自定义标准库)
4. [添加新的执行模式](#添加新的执行模式)

---

### 扩展 Visitor 模式

#### 为什么使用 Visitor 模式

Old8Lang 使用 Visitor 模式作为核心设计模式，这使得添加新的 AST 处理方式变得简单，无需修改现有的 AST 节点类。

#### 创建自定义 Visitor

**步骤 1：实现 IVisitor 接口**

```csharp
using Old8Lang.AST.Visitor;

// 统计函数调用次数

public class CallCounter : IVisitor<int>
{
    public int Count { get; private set; }

    public int VisitFunctionCallExpression(FunctionCallExpression node)
    {
        Count++;
        return Count;
    }

    // 其余 Visit 方法按需实现，不需要的返回默认值即可
    public int VisitBlockStatement(BlockStatement node) => 0;
    // ...
}
```

> `IVisitor<TResult>` 为每个 AST 节点声明一个 `Visit` 方法（无默认实现），
> 实现时要写全签名；只关心个别节点时，其余方法返回默认值即可。需要完整遍历逻辑时，参考 `InterpreterVisitor` 和 `BytecodeVisitor` 的写法。

**使用自定义 Visitor**

```csharp
// 词法与解析：LangTokenizer 是 Old8Lang.Core 里的静态类
var tokens = LangTokenizer.Tokenize(sourceCode);
var program = new LangParser(tokens, sourceCode, "main.old8").ParseProgram();

var counter = new CallCounter();
program.Accept(counter);
Console.WriteLine($"函数调用 {counter.Count} 次");
```

#### Visitor 应用场景

| Visitor 类型 | 用途 | 返回类型 |
|-------------|------|---------|
| InterpreterVisitor | 解释执行 | `LangValueType` |
| CSharpTranspiler（Roslyn 后端） | C# 14 代码生成 | 生成源码文本 |
| BytecodeVisitor | 字节码生成 | `Instruction?` |
| CallCounter（示例） | 统计函数调用 | `int` |

内置执行 Visitor 只有 `InterpreterVisitor` 与 `BytecodeVisitor`；IL 后端通过 `CSharpTranspiler` 转译为 C# 14 后交给 Roslyn 编译。`CodeFormatterVisitor`、`ASTDumperVisitor`、`OptimizationVisitor`、
`SecurityAnalyzerVisitor` 属于可以在自己项目里按同样方式写的工具 Visitor，本仓库并不包含。

---

### 添加新的语言特性

#### 完整流程

添加新的语言特性需要以下步骤：

1. **定义 AST 节点**
2. **更新 Parser**
3. **实现解释模式执行**
4. **实现 IL 模式 IL 生成**
5. **实现 VM 模式字节码生成**
6. **添加 Visitor 支持**
7. **编写测试**

#### 示例：新增语法节点的完整链路

以已实现的 `switch` 为例，新增一个语句节点按五步走：

1. **定义节点**：在 `Old8Lang.Syntax/AST/Statements/` 新建类继承 `OldStatement`，
   只保存数据并实现 `Accept<TResult>(IVisitor<TResult>)`。执行逻辑不在节点里。
2. **更新解析器**：在 `Old8Lang.Syntax/LangParser/Parsers/` 的对应解析器里产出新节点。
3. **重生成访问接口**：运行 `Old8Lang.CodeGen`（配置见 `Old8Lang.CodeGen/visitor-codegen.json`），
   它会扫描 AST 目录并补齐 `IVisitor` 的生成部分与 Visitor 骨架。
4. **实现各后端**：`InterpreterVisitor`、`BytecodeVisitor` 补 `VisitXxx`；`CSharpTranspiler` 补对应 AST 分支，静态语义分析补类型证据。
5. **按模式顺序测试**：语法 → 解释 → IL → VM，用例分别放进
   `tests/TestFiles/Parser/Syntax`、`tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}`。

```csharp
// Old8Lang.Syntax/AST/Statements/SwitchStatement.cs（现状）
public partial class SwitchStatement(
    LangExpression switchExpression,
    List<CaseStatement> switchCaseList,
    BlockStatement? defaultBlockStatement = null,
    SourcePosition position = default)
    : OldStatement(position)
{
    public LangExpression SwitchExpression => switchExpression;
    public List<CaseStatement> SwitchCaseList => switchCaseList;
    public BlockStatement? DefaultBlockStatement => defaultBlockStatement;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitSwitchStatement(this);

    public override OldStatement this[int index] => switchCaseList[index];
    public override int Count => switchCaseList.Count;
}
```

分支节点 `CaseStatement`（同文件）承载 `case` 的值与语句块；`select` 语句则用 `SelectCase`（`SelectCase.cs`）。

```old8lang
// test_switch.old8
func getDayName(day: int):string {
    switch day {
        case 1 {
            return "Monday"
        }
        case 2 {
            return "Tuesday"
        }
        default {
            return "Unknown"
        }
    }
}

PrintLine(getDayName(1))  // Monday
```

---

### 创建自定义标准库

#### 标准库结构

Old8Lang 的标准库位于独立的项目中，可以轻松扩展。

**标准库项目**:
- `libs/Old8LangLib/` - 核心标准库
- `libs/Old8Lang.NetLib/` - 网络库
- `libs/Old8Lang.DatabaseLib/` - 数据库库
- `libs/Old8Lang.SerializationLib/` - 序列化库
- `libs/Old8Lang.MachineLearningLib/` - 机器学习库

#### 创建新的标准库模块

**步骤 1：写模块类**

标准库模块就是一组静态类，宿主把它们的公开静态成员挂到模块名下：

```csharp
// 你自己的项目里，例如 MyLib/MyCustomLib.cs
namespace MyLib;

public static class MyCustomLib
{
    public static string Hello(string name) => $"Hello, {name}!";

    public static double Calculate(double a, double b) => a * b + 10;
}
```

**步骤 2：向宿主注册模块描述**

模块不自己往 `VariateManager` 里塞函数，而由宿主（`Old8Lang.Hosting`）装配。
在宿主侧调用 `IStandardLibraryRegistry.Register`：

```csharp
using Old8Lang.Modules.Abstractions;

registry.Register(new StandardLibraryModuleDescriptor(
    "MyCustom",          // import "MyCustom" 用的名字
    "MyLib",             // 所在程序集
    [StandardLibraryTypeExport.StaticClass(typeof(MyCustomLib))]));
```

官方模块的登记写法见 `Old8Lang.Modules.Official/OfficialModules.cs`
（`Math`/`File`/`OS`/`Net`/`Vector` 等都在这里）。

**步骤 3：在 Old8Lang 中使用**

```old8lang
import "MyCustom"

PrintLine(MyCustom.Hello("Old8Lang"))              // Hello, Old8Lang!
PrintLine(MyCustom.Calculate(5.0, 3.0).ToStr())    // 25
```

#### 标准库最佳实践

1. **命名空间**: 使用模块名作为前缀（如 `MyCustom.function`）
2. **参数验证**: 始终验证参数数量和类型
3. **错误处理**: 抛出有意义的异常
4. **文档**: 为每个函数添加 XML 文档注释
5. **性能**: 避免不必要的类型转换和内存分配

---

### 添加新的执行模式

#### 执行模式架构

Old8Lang 目前支持三种执行模式：
- 解释模式 (InterpreterVisitor)
- IL 模式 (CSharpTranspiler + Roslyn)
- VM 模式 (BytecodeVisitor)

添加新的执行模式需要创建新的 Visitor 实现。

#### 示例：添加 JIT IL 模式

**步骤 1：创建 JIT Visitor**

```csharp
// Old8Lang/JIT/JITVisitor.cs
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Visitor;

namespace Old8Lang.JIT
{
    /// <summary>
    /// JIT 编译 Visitor - 运行时动态生成机器码
    /// </summary>
    public class JITVisitor : IVisitor<DynamicMethod>
    {
        private readonly ILGenerator _ilGenerator;
        private readonly DynamicMethod _method;

        public JITVisitor(string methodName, Type returnType, Type[] parameterTypes)
        {
            _method = new DynamicMethod(
                methodName,
                returnType,
                parameterTypes,
                typeof(JITVisitor).Module);

            _ilGenerator = _method.GetILGenerator();
        }

        public DynamicMethod VisitFuncInit(FuncInit func)
        {
            // 生成函数体的 IL 代码
            foreach (var stmt in func.Body.OtherStatements)
            {
                stmt.Accept(this);
            }

            // 返回编译好的动态方法
            return _method;
        }

        public DynamicMethod VisitOperation(Operation expr)
        {
            // 生成左操作数
            expr.Left?.Accept(this);

            // 生成右操作数
            expr.Right?.Accept(this);

            // 生成运算符指令（Opera 是 LangTokenType）
            switch (expr.Opera)
            {
                case LangTokenType.Plus:
                    _ilGenerator.Emit(OpCodes.Add);
                    break;
                case LangTokenType.Minus:
                    _ilGenerator.Emit(OpCodes.Sub);
                    break;
                case LangTokenType.Star:
                    _ilGenerator.Emit(OpCodes.Mul);
                    break;
                case LangTokenType.Slash:
                    _ilGenerator.Emit(OpCodes.Div);
                    break;
            }

            return _method;
        }

        // ... 实现其他 Visit 方法
    }
}
```

**步骤 2：创建 JIT 执行器**

```csharp
// Old8Lang/JIT/JITExecutor.cs
namespace Old8Lang.JIT
{
    public class JITExecutor
    {
        public static object? Execute(BlockStatement ast)
        {
            // 为每个函数生成 JIT 代码
            var compiledFunctions = new Dictionary<string, Delegate>();

            foreach (var stmt in ast.OtherStatements)
            {
                if (stmt is FuncInit funcDecl && funcDecl.Id is not null)
                {
                    var name = funcDecl.Id.IdName;
                    var visitor = new JITVisitor(
                        name,
                        typeof(object),
                        funcDecl.Parameters.Select(_ => typeof(object)).ToArray());

                    var dynamicMethod = funcDecl.Accept(visitor);
                    var compiledFunc = dynamicMethod.CreateDelegate(typeof(Func<object[], object>));
                    compiledFunctions[name] = compiledFunc;
                }
            }

            // 执行主函数或入口点
            if (compiledFunctions.TryGetValue("main", out var mainFunc))
            {
                return ((Func<object[], object>)mainFunc).Invoke(Array.Empty<object>());
            }

            return null;
        }
    }
}
```

**步骤 3：添加命令行支持**

```csharp
// apps/Old8Lang.App/Commands/JITCommand.cs
public class JITCommand : ICommand
{
    public string Name => "jit";
    public string Description => "JIT compile and execute Old8Lang code";

    public int Execute(string[] args)
    {
        var filePath = args[0];
        var code = File.ReadAllText(filePath);

        // 解析代码：先词法再构造解析器
        var tokens = LangTokenizer.Tokenize(code);
        var program = new LangParser(tokens, code, filePath).ParseProgram();

        // JIT 编译并执行
        var result = JITExecutor.Execute(program);

        Console.WriteLine($"Result: {result}");
        return 0;
    }
}
```

**步骤 4：注册命令**

```csharp
// apps/Old8Lang.App/Program.cs
CommandRegistry.Register(new JITCommand());
```

**步骤 5：使用 JIT 模式**

```bash
dotnet run --project apps/Old8Lang.App -- jit test.old8
```

#### 执行模式对比

| 模式 | 启动速度 | 运行性能 | 内存占用 | 适用场景 |
|------|---------|---------|---------|---------|
| 解释模式 | 最快 | 中等 | 低 | 开发、脚本 |
| IL 模式 | 慢 | 最高 | 中等 | 生产、性能 |
| VM 模式 | 中等 | 中等偏高 | 中等 | 分发、调试 |
| JIT 模式 | 中等 | 高 | 高 | 长时间运行 |

---

### 扩展资源

#### 相关文档

- [ARCHITECTURE.md](ARCHITECTURE.md) - 详细架构文档
- [LANGUAGE_FEATURES.md](LANGUAGE_FEATURES.md) - 语言特性文档
- [API_REFERENCE.md](API_REFERENCE.md) - API 参考文档

#### 示例代码

- `Old8Lang.Interpreter/Visitors/`、`Old8Lang.VirtualMachine/Visitors/` - Visitor 实现示例；`Old8Lang.Compiler/Roslyn/Transpilation/` - C# 转译示例
- `libs/Old8LangLib/` - 标准库实现示例
- `tests/` - 七个测试项目与测试用例示例

#### 贡献指南

欢迎为 Old8Lang 贡献代码：

1. Fork 项目仓库
2. 创建功能分支
3. 实现新功能并添加测试
4. 提交 Pull Request

---

## 总结

Old8Lang 提供了丰富的高级特性：

- **Extern 工厂架构**: 高可扩展的外部语言支持
- **渐进式类型推断**: TypeScript 风格的类型推断
- **包管理系统**: 完整的包开发和发布工具

通过掌握这些高级特性，开发者可以充分发挥 Old8Lang 的潜力。
