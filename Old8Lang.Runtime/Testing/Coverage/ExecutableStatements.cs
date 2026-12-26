using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Testing.Coverage;

/// <summary>
/// 从语法树收集可执行语句：顶层与各函数体、控制流块中的普通语句，包括表达式函数体
/// </summary>
/// <remarks>
/// 导入、函数和类声明、字段默认值以及解析器合成的函数体不计入。
/// 语法树没有统一的子节点接口，这里按公开成员遍历，新增节点类型不需要改动本类。
/// </remarks>
public static class ExecutableStatements
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>[]> Members = new();

    /// <summary>
    /// 收集一个文件的可执行语句；来自其他来源（如内建前导代码）的节点会跳过
    /// </summary>
    public static IReadOnlyList<OldStatement> Collect(BlockStatement program)
    {
        var walker = new Walker();
        walker.Visit(program, isExecutable: true);
        return walker.Statements;
    }

    private static Func<object, object?>[] GetMembers(Type type) => Members.GetOrAdd(type, static key =>
    [
        .. key.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanRead && property.GetIndexParameters().Length == 0 && MayContainNodes(property.PropertyType))
            .Select(property => (Func<object, object?>)property.GetValue),
        .. key.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(field => MayContainNodes(field.FieldType))
            .Select(field => (Func<object, object?>)field.GetValue)
    ]);

    private static bool MayContainNodes(Type type) =>
        !type.IsPrimitive && !type.IsEnum && type != typeof(string) && type != typeof(SourcePosition);

    private sealed class Walker
    {
        private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);

        public List<OldStatement> Statements { get; } = [];

        public void Visit(object? value, bool isExecutable)
        {
            switch (value)
            {
                case null or string:
                    return;
                case IOldLangTree { Position.FileName: { } file } when file.StartsWith('<'):
                    return;
                case BlockStatement block when _visited.Add(block):
                    if (isExecutable && !block.IsSynthesized)
                    {
                        Statements.AddRange(block.OtherStatements.Where(statement => statement.Position.Line > 0 &&
                            statement is not (ExtensionDeclaration or EnumInit or TypeAliasDeclaration)));
                    }

                    VisitAll(block.ImportStatements);
                    VisitAll(block.OtherStatements);
                    return;
                case BlockStatement:
                    return;
                case ClassInit declaration:
                    Visit(declaration.Syntax, isExecutable: false);
                    return;
                case ClassSyntax type when _visited.Add(type):
                    // 类体的直接成员是字段和方法声明，不逐条执行；方法体仍需收集。
                    Visit(type.Body, isExecutable: false);
                    return;
                case IEnumerable items:
                    VisitAll(items);
                    return;
                case ITuple tuple:
                    for (var i = 0; i < tuple.Length; i++)
                    {
                        Visit(tuple[i], isExecutable: true);
                    }

                    return;
            }

            if (value.GetType().Assembly == typeof(BlockStatement).Assembly && _visited.Add(value))
            {
                foreach (var member in GetMembers(value.GetType()))
                {
                    Visit(member(value), isExecutable: true);
                }
            }
        }

        private void VisitAll(IEnumerable items)
        {
            foreach (var item in items)
            {
                Visit(item, isExecutable: true);
            }
        }
    }
}
