using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Statement;

namespace Old8Lang.AST.Visitor;

/// <summary>可独立于执行后端使用的语法节点访问契约。</summary>
/// <typeparam name="TResult">访问结果类型。</typeparam>
public interface IVisitor<out TResult>
{
    /// <summary>访问标量字面量表达式。</summary>
    TResult VisitScalarLiteralExpression(ScalarLiteralExpression node);

    /// <summary>访问嵌套索引表达式。</summary>
    TResult VisitNestedIndexExpression(NestedIndexExpression node);

    /// <summary>访问嵌套切片表达式。</summary>
    TResult VisitNestedSliceExpression(NestedSliceExpression node);

    /// <summary>访问索引表达式。</summary>
    TResult VisitIndexExpression(IndexExpression node);

    /// <summary>访问切片表达式。</summary>
    TResult VisitSliceExpression(SliceExpression node);

    /// <summary>访问范围字面量表达式。</summary>
    TResult VisitRangeLiteralExpression(RangeLiteralExpression node);

    /// <summary>访问元组字面量表达式。</summary>
    TResult VisitTupleLiteralExpression(TupleLiteralExpression node);
    TResult VisitWithExpression(WithExpression node);

    /// <summary>访问字典字面量表达式。</summary>
    TResult VisitDictionaryLiteralExpression(DictionaryLiteralExpression node);

    /// <summary>访问字典推导式表达式。</summary>
    TResult VisitDictionaryComprehensionExpression(DictionaryComprehensionExpression node);

    /// <summary>访问列表字面量表达式。</summary>
    TResult VisitListLiteralExpression(ListLiteralExpression node);

    /// <summary>访问数组字面量表达式。</summary>
    TResult VisitArrayLiteralExpression(ArrayLiteralExpression node);

    /// <summary>访问集合展开元素表达式。</summary>
    TResult VisitSpreadElementExpression(SpreadElementExpression node);

    /// <summary>访问 await 表达式。</summary>
    TResult VisitAwaitExpression(AwaitExpression node);

    /// <summary>访问 throw 语句。</summary>
    TResult VisitThrowStatement(ThrowStatement node);

    /// <summary>访问 throw 表达式。</summary>
    TResult VisitThrowExpression(ThrowExpression node);

    /// <summary>访问文件头指令节点。</summary>
    TResult VisitFileHeaderDirective(FileHeaderDirective node);

    /// <summary>访问块语句。</summary>
    TResult VisitBlockStatement(BlockStatement node);

    /// <summary>访问 if 语句。</summary>
    TResult VisitIfStatement(IfStatement node);

    /// <summary>访问 defer 语句。</summary>
    TResult VisitDeferStatement(DeferStatement node);

    /// <summary>访问 while 语句。</summary>
    TResult VisitWhileStatement(WhileStatement node);

    /// <summary>访问 using 语句。</summary>
    TResult VisitUsingStatement(UsingStatement node);

    /// <summary>访问赋值语句。</summary>
    TResult VisitSetStatement(SetStatement node);

    /// <summary>访问 del 语句。</summary>
    TResult VisitDelStatement(DelStatement node);

    /// <summary>访问 for 语句。</summary>
    TResult VisitForStatement(ForStatement node);

    /// <summary>访问表达式语句。</summary>
    TResult VisitFuncRunStatement(FuncRunStatement node);

    /// <summary>访问 switch 语句。</summary>
    TResult VisitSwitchStatement(SwitchStatement node);

    /// <summary>访问 case 分支。</summary>
    TResult VisitCaseStatement(CaseStatement node);

    /// <summary>访问 try 语句。</summary>
    TResult VisitTryStatement(TryStatement node);

    /// <summary>访问枚举声明。</summary>
    TResult VisitEnumInit(EnumInit node);

    /// <summary>访问 select 语句。</summary>
    TResult VisitSelectStatement(SelectStatement node);

    /// <summary>访问 for-in 语句。</summary>
    TResult VisitForInStatement(ForInStatement node);

    /// <summary>访问异步 for-in 语句。</summary>
    TResult VisitAsyncForInStatement(AsyncForInStatement node);

    /// <summary>访问列表推导式。</summary>
    TResult VisitListComprehension(ListComprehension node);

    /// <summary>访问惰性推导式。</summary>
    TResult VisitLazyComprehension(LazyComprehension node);

    /// <summary>访问 match 表达式。</summary>
    TResult VisitMatchExpression(MatchExpression node);

    /// <summary>访问泛型实例化表达式。</summary>
    TResult VisitGenericInstanceExpression(GenericInstanceExpression node);

    /// <summary>访问字符串模板。</summary>
    TResult VisitStringTemplateValue(StringTemplateValue node);

    /// <summary>访问 lambda 表达式。</summary>
    TResult VisitLambdaExpression(LambdaExpression node);

    /// <summary>访问函数声明。</summary>
    TResult VisitFuncInit(FuncInit node);

    /// <summary>访问异步函数声明。</summary>
    TResult VisitAsyncFuncInit(AsyncFuncInit node);

    /// <summary>访问类声明。</summary>
    TResult VisitClassInit(ClassInit node);

    /// <summary>访问扩展方法声明。</summary>
    TResult VisitExtensionDeclaration(ExtensionDeclaration node);

    /// <summary>访问 native 导入声明。</summary>
    TResult VisitNativeStatement(NativeStatement node);

    /// <summary>访问 extern 声明。</summary>
    TResult VisitExternStatement(ExternStatement node);

    /// <summary>访问简单函数调用表达式。</summary>
    TResult VisitCallExpression(CallExpression node);

    /// <summary>访问异步流表达式。</summary>
    TResult VisitAsyncStreamExpression(AsyncStreamExpression node);

    /// <summary>访问导入语句。</summary>
    TResult VisitImportStatement(ImportStatement node);

    /// <summary>访问 LINQ 查询表达式。</summary>
    TResult VisitLinqExpression(LinqExpression node);

    /// <summary>访问 return 语句。</summary>
    TResult VisitReturnStatement(ReturnStatement node);

    /// <summary>访问 yield 语句。</summary>
    TResult VisitYieldStatement(YieldStatement node);

    /// <summary>访问 break 语句。</summary>
    TResult VisitBreakStatement(BreakStatement node);

    /// <summary>访问 continue 语句。</summary>
    TResult VisitContinueStatement(ContinueStatement node);

    /// <summary>访问函数调用表达式。</summary>
    TResult VisitFunctionCallExpression(FunctionCallExpression node);

    /// <summary>访问运算表达式。</summary>
    TResult VisitOperation(Operation node);

    /// <summary>访问链式比较表达式。</summary>
    TResult VisitChainedComparisonExpression(ChainedComparisonExpression node);

    /// <summary>访问后缀自增/自减表达式。</summary>
    TResult VisitPostfixUpdateExpression(PostfixUpdateExpression node);

    /// <summary>访问标识符节点。</summary>
    TResult VisitLangId(LangId node);

    /// <summary>访问 ThisExpression 节点。</summary>
    TResult VisitThisExpression(ThisExpression node);

    /// <summary>访问 SuperExpression 节点。</summary>
    TResult VisitSuperExpression(SuperExpression node);

    /// <summary>访问 TernaryExpression 节点。</summary>
    TResult VisitTernaryExpression(TernaryExpression node);

    /// <summary>访问 DslExpression 节点。</summary>
    TResult VisitDslExpression(DslExpression node);

    /// <summary>访问 nameof 名称查询表达式。</summary>
    TResult VisitNameOfExpression(NameOfExpression node);

    /// <summary>访问编译期计算表达式。</summary>
    TResult VisitComptimeExpression(ComptimeExpression node);

    /// <summary>访问类型声明语句。</summary>
    TResult VisitTypeAliasDeclaration(TypeAliasDeclaration node);

    /// <summary>访问结构化并发块。</summary>
    TResult VisitAsyncScopeStatement(AsyncScopeStatement node);

    /// <summary>访问 Result 后缀传播表达式。</summary>
    TResult VisitResultPropagationExpression(ResultPropagationExpression node);

    /// <summary>访问 Result 传播校验表达式。</summary>
    TResult VisitResultValidationExpression(ResultValidationExpression node);

    /// <summary>访问 await using 资源协议校验表达式。</summary>
    TResult VisitAwaitUsingValidateExpression(AwaitUsingValidateExpression node);

    /// <summary>访问 await using 主体与释放双故障合并表达式。</summary>
    TResult VisitAwaitUsingCombineExpression(AwaitUsingCombineExpression node);

    /// <summary>访问 await using 清理异常重抛表达式。</summary>
    TResult VisitAwaitUsingRethrowExpression(AwaitUsingRethrowExpression node);
}
