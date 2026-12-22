using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 原生语句类，用于处理Old8Lang中的native导入语句
/// 支持导入原生DLL、类和方法
/// </summary>
public class NativeStatement : OldStatement, IBlockDeclaration
{
    /// <summary>
    /// DLL名称
    /// </summary>
    public readonly string DllName;

    /// <summary>
    /// 类名称
    /// </summary>
    public readonly string ClassName;

    /// <summary>
    /// 方法名称（可选）
    /// </summary>
    public readonly string? MethodName;

    /// <summary>
    /// 原生方法名称别名（可选）
    /// </summary>
    public string? NativeName { get; set; }

    /// <summary>
    /// 导入名称（可选）
    /// </summary>
    public readonly string? Name;

    /// <summary>
    /// 函数签名语法（可选）
    /// </summary>
    public readonly FunctionSyntax? Function;

    /// <summary>
    /// 是否导入所有方法 (*)
    /// </summary>
    public readonly bool ImportAll;

    /// <summary>
    /// 选择性导入的方法列表
    /// </summary>
    public readonly List<string>? MethodList;

    /// <summary>
    /// 类导入别名
    /// </summary>
    public readonly string? ClassAlias;

    /// <summary>导入符号名称在源码中的位置。</summary>
    public SourcePosition NamePosition { get; }

    /// <summary>
    /// 构造函数：导入单个方法
    /// </summary>
    /// <param name="dllName">DLL名称</param>
    /// <param name="className">类名称</param>
    /// <param name="methodName">方法名称</param>
    /// <param name="nativeName">原生方法别名</param>
    /// <param name="position">语句位置</param>
    /// <param name="namePosition">符号名位置</param>
    public NativeStatement(
        string dllName,
        string className,
        string methodName,
        string nativeName,
        SourcePosition position = default,
        SourcePosition namePosition = default) : base(position)
    {
        DllName = dllName;
        ClassName = className;
        MethodName = methodName;
        NativeName = nativeName;
        ImportAll = false;
        MethodList = null;
        NamePosition = namePosition.Line > 0 ? namePosition : position;
    }

    /// <summary>
    /// 构造函数：导入单个方法并指定函数值
    /// </summary>
    /// <param name="dllName">DLL名称</param>
    /// <param name="className">类名称</param>
    /// <param name="methodName">方法名称</param>
    /// <param name="nativeName">原生方法别名</param>
    /// <param name="function">函数语法模型</param>
    /// <param name="position">语句位置</param>
    /// <param name="namePosition">符号名位置</param>
    public NativeStatement(
        string dllName,
        string className,
        string methodName,
        string nativeName,
        FunctionSyntax function,
        SourcePosition position = default,
        SourcePosition namePosition = default) : base(position)
    {
        DllName = dllName;
        ClassName = className;
        MethodName = methodName;
        NativeName = nativeName;
        Function = function;
        ImportAll = false;
        MethodList = null;
        NamePosition = namePosition.Line > 0 ? namePosition : position;
    }

    /// <summary>
    /// 构造函数：导入类
    /// </summary>
    /// <param name="dllName">DLL名称</param>
    /// <param name="className">类名称</param>
    /// <param name="name">导入名称</param>
    /// <param name="position">语句位置</param>
    /// <param name="namePosition">符号名位置</param>
    public NativeStatement(
        string dllName,
        string className,
        string name = "",
        SourcePosition position = default,
        SourcePosition namePosition = default) : base(position)
    {
        DllName = dllName;
        ClassName = className;
        Name = name;
        ImportAll = false;
        MethodList = null;
        NamePosition = namePosition.Line > 0 ? namePosition : position;
    }

    /// <summary>
    /// 构造函数：批量导入所有方法
    /// </summary>
    /// <param name="dllName">DLL名称</param>
    /// <param name="className">类名称</param>
    /// <param name="importAll">是否导入所有方法</param>
    /// <param name="position">语句位置</param>
    public NativeStatement(string dllName, string className, bool importAll, SourcePosition position = default) : base(position)
    {
        DllName = dllName;
        ClassName = className;
        ImportAll = importAll;
        MethodList = null;
        NamePosition = position;
    }

    /// <summary>
    /// 构造函数：选择性导入多个方法
    /// </summary>
    /// <param name="dllName">DLL名称</param>
    /// <param name="className">类名称</param>
    /// <param name="methodList">要导入的方法列表</param>
    /// <param name="position">语句位置</param>
    public NativeStatement(string dllName, string className, List<string> methodList, SourcePosition position = default) : base(position)
    {
        DllName = dllName;
        ClassName = className;
        MethodList = methodList;
        ImportAll = false;
        NamePosition = position;
    }

    /// <summary>
    /// 构造函数：带别名的类导入
    /// </summary>
    /// <param name="dllName">DLL名称</param>
    /// <param name="className">类名称</param>
    /// <param name="classAlias">类别名</param>
    /// <param name="isAliasImport">是否为别名导入</param>
    /// <param name="position">语句位置</param>
    /// <param name="namePosition">符号名位置</param>
    public NativeStatement(
        string dllName,
        string className,
        string classAlias,
        bool isAliasImport,
        SourcePosition position = default,
        SourcePosition namePosition = default) : base(position)
    {
        _ = isAliasImport;
        DllName = dllName;
        ClassName = className;
        ClassAlias = classAlias;
        ImportAll = false;
        MethodList = null;
        NamePosition = namePosition.Line > 0 ? namePosition : position;
    }

    /// <summary>
    /// 获取指定索引处的语句（实现OldStatement接口）
    /// </summary>
    /// <returns>返回当前语句本身，因为NativeStatement是单个语句</returns>
    /// <param name="visitor">参数。</param>
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitNativeStatement(this);

    public override OldStatement this[int index] => this;

    /// <summary>
    /// 获取语句数量（实现OldStatement接口）
    /// </summary>
    /// <returns>返回0，因为NativeStatement是单个语句</returns>
    public override int Count => 0;

    /// <summary>
    /// 将原生语句转换为字符串表示
    /// </summary>
    /// <returns>原生语句的字符串表示</returns>
    public override string ToString()
    {
        if (!string.IsNullOrEmpty(Name))
        {
            return $"import extern {DllName}.{ClassName} as {Name}";
        }

        if (!string.IsNullOrEmpty(MethodName))
        {
            var funcName = string.IsNullOrEmpty(NativeName) ? MethodName : NativeName;
            return $"import extern {DllName}.{ClassName}.{MethodName} as {funcName}\n{Function}";
        }

        // 批量导入所有方法
        if (ImportAll)
        {
            return $"extern \"{DllName}\" {ClassName} *";
        }

        // 选择性导入多个方法
        if (MethodList is { Count: > 0 })
        {
            var methods = string.Join(", ", MethodList);
            return $"extern \"{DllName}\" {ClassName} {{ {methods} }}";
        }

        // 类导入（可能带别名）
        if (!string.IsNullOrEmpty(ClassAlias))
        {
            return $"extern \"{DllName}\" {ClassName} as {ClassAlias}";
        }

        return $"import extern {DllName}.{ClassName}";
    }
}