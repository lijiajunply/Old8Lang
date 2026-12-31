using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
namespace Old8Lang.Bytecode.Closures;

public partial class ClosureCaptureAnalyzer
{
    private void AnalyzeNestedFunction(List<string> nestedParameters, BlockStatement body)
    {
        // 记录本层需要为它准备的名字（本层局部变量若在其中就要按引用捕获）
        RecordNestedClosureNeeds(body, nestedParameters);
        // 嵌套闭包内部的赋值属于嵌套闭包自身，不应算作当前闭包的赋值，
        // 否则会把 "只有内层闭包才写回外层变量" 的情况误判到当前层。
        // 嵌套闭包在编译到它自己时会被单独分析，因此这里做快照隔离。
        var outerAssignedSnapshot = new HashSet<string>(_localVariables, StringComparer.Ordinal);

        // 将嵌套 Lambda 的参数临时添加到局部变量集合（避免被捕获）
        foreach (var param in nestedParameters)
        {
            _localVariables.Add(param);
        }

        // 嵌套声明不能覆盖外层捕获槽的类型。
        _nestedDepth++;
        AnalyzeNode(body);
        _nestedDepth--;

        // 内层闭包自己声明的名字（形参、以及它内部赋值建立的局部变量）只属于它自己。
        // 若把它们留在当前闭包的捕获集合里，外层闭包就会凭空多出一个同名局部变量：
        // 内层闭包随后在“闭包写外层局部变量”的检查里看到这个名字，会误判成写回外层变量
        // 而直接报错（典型触发：内层闭包里的 result <- f(x)，外层恰有同名全局/局部）。
        var nestedDeclared = new HashSet<string>(_localVariables, StringComparer.Ordinal);
        nestedDeclared.ExceptWith(outerAssignedSnapshot);
        _capturedVariables.ExceptWith(nestedDeclared);

        // 恢复赋值集合：嵌套闭包的赋值不回传给当前闭包
        _localVariables.Clear();
        _localVariables.UnionWith(outerAssignedSnapshot);
    }

    private void RecordExpressionCaptureNeeds(LangExpression expression, List<string> boundParameters)
    {
        var nested = new ClosureCaptureAnalyzer();
        var body = new BlockStatement([new ReturnStatement(expression, expression.Position)]);
        var freeVariables = nested.AnalyzeCaptures(body, new List<string>(boundParameters));

        _namesNeededByNestedClosures.UnionWith(freeVariables);
        _namesNeededByNestedClosures.UnionWith(nested.AssignedVariables);
        _namesNeededByNestedClosures.UnionWith(nested.NamesNeededByNestedClosures);

        if (nested.ReferencesThis)
        {
            _namesNeededByNestedClosures.Add("this");
        }
    }
}
